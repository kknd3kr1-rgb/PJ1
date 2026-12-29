using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 규칙 시뮬레이션 한 판 (core GameWorld 를 옮기는 중). ECS World·지형·흐름장·피해 목록을 갖고,
    /// 명령(이동·공격 이동·공격·순찰·정지)을 받아 <see cref="Tick"/> 마다 시스템을 정해진 순서로 돌린다.
    /// 화면 쪽은 World 의 엔티티(Position·Team·Facing·UnitMotion 등)를 읽기만 한다.
    ///
    /// 결정성: 흐름장은 다른 스레드에서 만들지만 항상 명령 후 <see cref="FlowApplyDelayTicks"/> 틱이 지난 틱에 붙인다.
    /// 피해·밀어내기는 정해진 순서로 더한다. 같은 명령이면 같은 결과가 나온다.
    /// </summary>
    public sealed partial class Battlefield : IDisposable
    {
        /// <summary>흐름장을 명령 후 이 틱 수가 지난 틱에 붙인다 (그동안은 슬롯을 향해 직선으로 간다).</summary>
        public const int FlowApplyDelayTicks = 20;

        public readonly World World;
        public EntityManager EntityManager => World.EntityManager;
        public TerrainMap Terrain { get; }
        public int TickNumber { get; private set; }

        /// <summary>지금까지 만든 흐름장 수 (확인용).</summary>
        public int FlowBuilds { get; private set; }

        TerrainGrid _grid;
        readonly int _cells;
        NativeArray<FlowFieldHeader> _flowHeaders;
        NativeArray<float> _flowCosts;
        NativeList<DamageEvent> _damage;
        NativeParallelMultiHashMap<int, TargetGridEntry> _targetGrid;
        readonly UnitGridInfo _gridInfo;
        NativeArray<int> _gridUnitCounts;
        NativeParallelHashMap<long, ChaseEntry> _chaseCache;
        NativeList<ChaseRequest> _chaseRequests;
        NativeQueue<DeadUnit> _deadQueue;
        NativeList<DeadUnit> _deadThisTick;
        NativeList<Entity> _hitThisTick;
        NativeList<Entity> _rearHitThisTick;
        readonly List<UnitHit> _hitsThisTick = new List<UnitHit>();
        int _nextWidenTick;

        /// <summary>
        /// 이번 틱에 죽어 지워진 유닛 (위치·병종·팀·방향, Id 순). 화면의 쓰러짐용 읽기 전용, 다음 틱 시작에 비운다.
        /// 엔티티는 이미 지워졌으니 Entity 는 화면 쪽 보간 기록을 찾는 열쇠로만 쓴다.
        /// </summary>
        public NativeArray<DeadUnit>.ReadOnly DeadThisTick => _deadThisTick.AsReadOnly();

        /// <summary>
        /// 이번 틱에 피해를 받은 유닛·건물 (맞음 번쩍용). 같은 대상이 여러 번 들어갈 수 있고, 이 틱에 죽은 유닛도 들어 있다.
        /// 읽기 전용, 다음 틱 시작에 비운다.
        /// </summary>
        public NativeArray<Entity>.ReadOnly HitThisTick => _hitThisTick.AsReadOnly();

        /// <summary>이번 틱에 부대 뒤쪽에서 맞은 유닛 (후방 공격, <see cref="HitThisTick"/> 의 일부). 읽기 전용, 다음 틱 시작에 비운다.</summary>
        public NativeArray<Entity>.ReadOnly RearHitThisTick => _rearHitThisTick.AsReadOnly();

        /// <summary>
        /// 이번 틱의 맞음마다 때린 쪽 (화면의 무기별 타격 효과용, <see cref="HitThisTick"/> 와 같은 순서·같은 수).
        /// 때린 유닛의 병종 번호와 그때 자리 — 투사체를 쏜 유닛이 이미 죽었거나 알 수 없으면 병종 -1. 읽기 전용, 다음 틱 시작에 비운다.
        /// </summary>
        public IReadOnlyList<UnitHit> HitsThisTick => _hitsThisTick;

        /// <summary>_systems 안 피해 시스템 순번 (그 직전에 피해 대상을 모은다).</summary>
        const int DamageSystemIndex = 4;

        /// <summary>_systems 안 투사체 시스템 순번 (숲 은신 갱신이 유닛 찾기를 빌린다).</summary>
        const int ProjectileSystemIndex = 3;
        readonly Dictionary<byte, VisionMap> _visions = new Dictionary<byte, VisionMap>();
        readonly EntityQuery _visionUnits;

        /// <summary>시야를 다시 계산하는 간격 (틱).</summary>
        public const int VisionIntervalTicks = 10;
        readonly List<PendingFlow> _pending = new List<PendingFlow>();
        readonly Dictionary<byte, int> _teamCounts = new Dictionary<byte, int>();
        int _nextId;
        readonly Entity _context;
        readonly EntityQuery _orders;
        readonly EntityQuery _unitTeams;
        readonly SystemHandle[] _systems;

        struct PendingFlow
        {
            public int Slot;
            public int ApplyTick;
            public JobHandle Handle;
            public NativeArray<float> Cost;
            public NativeArray<FlowFieldHeader> Header;
        }

        public Battlefield(TerrainMap terrain)
        {
            Terrain = terrain;
            World = new World("전장");
            _grid = TerrainGrid.From(terrain, Allocator.Persistent);
            _gridMapVersion = terrain.ContentVersion;
            _cells = terrain.Width * terrain.Height;
            _flowHeaders = new NativeArray<FlowFieldHeader>(0, Allocator.Persistent);
            _flowCosts = new NativeArray<float>(0, Allocator.Persistent);
            _damage = new NativeList<DamageEvent>(256, Allocator.Persistent);
            _terrainDamage = new NativeArray<float>(TerrainEdge.MaxTeams * TerrainEdge.PerTeam, Allocator.Persistent);
            _targetGrid = new NativeParallelMultiHashMap<int, TargetGridEntry>(1024, Allocator.Persistent);
            _gridInfo = UnitGridInfo.For(terrain);
            _gridUnitCounts = new NativeArray<int>(UnitGridSystem.TotalSlot + 1, Allocator.Persistent);
            _chaseCache = new NativeParallelHashMap<long, ChaseEntry>(UnitCombatRules.MaxChaseFields, Allocator.Persistent);
            _chaseRequests = new NativeList<ChaseRequest>(64, Allocator.Persistent);
            _deadQueue = new NativeQueue<DeadUnit>(Allocator.Persistent);
            _deadThisTick = new NativeList<DeadUnit>(64, Allocator.Persistent);
            _hitThisTick = new NativeList<Entity>(256, Allocator.Persistent);
            _rearHitThisTick = new NativeList<Entity>(64, Allocator.Persistent);

            var em = EntityManager;
            _context = em.CreateEntity(typeof(BattleContext));
            _orders = em.CreateEntityQuery(typeof(UnitOrder), typeof(UnitCore));
            _unitTeams = em.CreateEntityQuery(typeof(UnitCore), typeof(Team));
            _visionUnits = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore), typeof(UnitStrategy));
            CreateScoutingQueries();
            _systems = new[]
            {
                World.CreateSystem<UnitBeginTickSystem>(),
                World.CreateSystem<UnitGridSystem>(),
                World.CreateSystem<UnitUpdateSystem>(),
                World.CreateSystem<ProjectileSystem>(),
                World.CreateSystem<DamageSystem>(),
                World.CreateSystem<SeparationSystem>(),
                World.CreateSystem<UnitCleanupSystem>(),
            };
            UpdateContext();
        }

        public void Dispose()
        {
            foreach (var p in _pending)
            {
                p.Handle.Complete();
                p.Cost.Dispose();
                p.Header.Dispose();
            }
            _pending.Clear();
            foreach (var v in _visions.Values) v.Dispose();
            _visions.Clear();
            // 게임을 끌 때는 Entities 가 모든 World 를 먼저 정리하므로, 아직 있을 때만 정리한다 (두 번 정리하면 예외)
            if (World.IsCreated) World.Dispose();
            DisposeHillGuard();
            _grid.Dispose();
            _flowHeaders.Dispose();
            _flowCosts.Dispose();
            _damage.Dispose();
            _terrainDamage.Dispose();
            _targetGrid.Dispose();
            _gridUnitCounts.Dispose();
            _chaseCache.Dispose();
            _chaseRequests.Dispose();
            _deadQueue.Dispose();
            _deadThisTick.Dispose();
            _hitThisTick.Dispose();
            _rearHitThisTick.Dispose();
        }

        // ── 유닛 ──────────────────────────────────────────────

        /// <summary>유닛을 만든다. 자리가 통행 불가면 가장 가까운 통행 가능 지점에 놓는다.</summary>
        public Entity Spawn(UnitStats stats, byte team, float2 position, float2? facing = null) => Spawn(stats, -1, team, position, facing);

        public Entity Spawn(UnitType type, byte team, float2 position, float2? facing = null) => Spawn(type.Stats, type.Id, team, position, facing);

        Entity Spawn(UnitStats stats, int typeId, byte team, float2 position, float2? facing)
        {
            _teamCounts.TryGetValue(team, out int teamIndex);
            _teamCounts[team] = teamIndex + 1;

            var em = EntityManager;
            var entity = em.CreateEntity(typeof(Position), typeof(Team), typeof(Health), typeof(UnitCore), typeof(Facing),
                                         typeof(UnitMotion), typeof(UnitOrder), typeof(IncomingDamage),
                                         typeof(TickStart), typeof(UnitCombat), typeof(UnitStealth), typeof(UnitStrategy));
            var pos = Terrain.NearestPassable(position);
            var face = facing ?? new float2(0, 1);
            face = math.lengthsq(face) > 1e-6f ? face / math.length(face) : new float2(0, 1);
            em.SetComponentData(entity, new Position { Value = pos });
            em.SetComponentData(entity, new Team { Value = team });
            em.SetComponentData(entity, new Health { Value = stats.MaxHp });
            em.SetComponentData(entity, new UnitCore { Stats = stats, TeamIndex = teamIndex, TypeId = typeId, Id = _nextId++ });
            em.SetComponentData(entity, new UnitStealth { CheckPosition = pos });
            em.SetComponentData(entity, UnitStrategy.Initial);
            ApplyResearch(entity, team);   // 병영 연구 (TroopResearch.cs)
            Changed();
            em.SetComponentData(entity, new Facing { Value = face });
            em.SetComponentData(entity, new TickStart { Value = pos });
            em.SetComponentData(entity, UnitOrder.Idle(teamIndex));
            em.SetComponentData(entity, UnitCombat.Initial);
            return entity;
        }


        public bool IsAlive(Entity unit) => EntityManager.Exists(unit) && EntityManager.HasComponent<UnitCore>(unit);

        public float2 PositionOf(Entity unit) => EntityManager.GetComponentData<Position>(unit).Value;

        public float HealthOf(Entity unit) => EntityManager.GetComponentData<Health>(unit).Value;

        /// <summary>이 종류 건물의 남은 체력에 factor 를 곱한다 (최대 체력을 넘지 않게). 옛 저장을 불러올 때만 쓴다 (<see cref="SaveGame"/>).</summary>
        public void ScaleBuildingHealth(BuildingKind kind, float factor)
        {
            float max = BuildingCatalog.Of(kind).MaxHp;
            foreach (var b in AllBuildingEntities().Where(e => BuildingOf(e).Kind == kind))
            {
                float hp = HealthOf(b);
                if (hp > 0f) EntityManager.SetComponentData(b, new Health { Value = math.min(hp * factor, max) });
            }
            Changed();
        }

        public UnitMotion MotionOf(Entity unit) => EntityManager.GetComponentData<UnitMotion>(unit);

        public UnitOrder OrderOf(Entity unit) => EntityManager.GetComponentData<UnitOrder>(unit);

        public UnitCombat CombatOf(Entity unit) => EntityManager.GetComponentData<UnitCombat>(unit);

        /// <summary>공격 대상 (없으면 Entity.Null).</summary>
        public Entity TargetOf(Entity unit) => CombatOf(unit).Target;

        public bool IsPatrolling(Entity unit) => OrderOf(unit).Patrolling;

        /// <summary>병종 (능력치로만 만든 유닛이면 null).</summary>
        public UnitType TypeOf(Entity unit)
        {
            int id = EntityManager.GetComponentData<UnitCore>(unit).TypeId;
            return id >= 0 && id < UnitCatalog.All.Count ? UnitCatalog.All[id] : null;
        }

        /// <summary>팀의 살아 있는 유닛 (생성 순서 = 팀 안 순번 순).</summary>
        public List<Entity> UnitsOf(byte team)
        {
            using var entities = _unitTeams.ToEntityArray(Allocator.Temp);
            using var teams = _unitTeams.ToComponentDataArray<Team>(Allocator.Temp);
            using var cores = _unitTeams.ToComponentDataArray<UnitCore>(Allocator.Temp);
            var list = new List<(int Index, Entity Entity)>();
            for (int i = 0; i < entities.Length; i++)
                if (teams[i].Value == team) list.Add((cores[i].TeamIndex, entities[i]));
            list.Sort((a, b) => a.Index.CompareTo(b.Index));
            return list.Select(x => x.Entity).ToList();
        }

        public int CountAlive(byte team)
        {
            using var teams = _unitTeams.ToComponentDataArray<Team>(Allocator.Temp);
            int n = 0;
            foreach (var t in teams) if (t.Value == team) n++;
            return n;
        }

        // ── 명령 ──────────────────────────────────────────────

        /// <summary>이동 명령. 격자 대열로 가장 느린 유닛 속도에 맞춰 이동한다.</summary>
        public void IssueMove(IEnumerable<Entity> units, float2 target)
        {
            units = Commandable(units);
            OrderGroupMove(units, target, OrderKind.Move);
        }

        /// <summary>공격 이동 명령. 대열로 이동하다 시야 안에 적이 들어오면 싸우고, 다 잡으면 다시 목표로 간다.</summary>
        public void IssueAttackMove(IEnumerable<Entity> units, float2 target)
        {
            units = Commandable(units);
            OrderGroupMove(units, target, OrderKind.AttackMove);
        }

        /// <summary>공격 명령. 대상이 죽으면 근처의 다른 적을 자동으로 공격한다.</summary>
        public void IssueAttack(IEnumerable<Entity> units, Entity target)
        {
            if (!IsAlive(target) && !IsBuilding(target)) return;   // 유닛이나 건물
            units = Commandable(units);
            Changed();
            var em = EntityManager;
            byte targetTeam = em.GetComponentData<Team>(target).Value;
            foreach (var unit in units.Where(IsAlive))
            {
                if (em.GetComponentData<Team>(unit).Value == targetTeam) continue;
                var order = em.GetComponentData<UnitOrder>(unit);
                var combat = em.GetComponentData<UnitCombat>(unit);
                UnitCombatRules.ClearOrders(ref order, ref combat);
                combat.Target = target;
                combat.TargetIsManual = true;
                combat.RepathTimer = 0f;
                em.SetComponentData(unit, order);
                em.SetComponentData(unit, combat);
            }
        }

        /// <summary>
        /// 순찰 명령. 지금 자리와 목표 사이를 공격 이동으로 오간다 (가는 길에 적을 만나면 싸운다). 정지·다른 명령으로 끝난다.
        /// </summary>
        public void IssuePatrol(IEnumerable<Entity> unitList, float2 target)
        {
            var em = EntityManager;
            var units = Commandable(unitList).Distinct().ToList();
            if (units.Count == 0) return;
            var home = float2.zero;
            var starts = units.Select(PositionOf).ToList();
            foreach (var p in starts) home += p;
            home = Terrain.NearestPassable(home / units.Count);

            OrderGroupMove(units, target, OrderKind.AttackMove);

            // 돌아올 길: 출발 무리의 중심으로 가는 흐름장을 병종(보병·기병)별로 하나씩
            var backFields = new Dictionary<bool, int>();
            for (int i = 0; i < units.Count; i++)
            {
                bool mounted = em.GetComponentData<UnitCore>(units[i]).Stats.Mounted;
                if (!backFields.TryGetValue(mounted, out int back))
                    backFields[mounted] = back = RequestFlow(home, mounted);
                var order = em.GetComponentData<UnitOrder>(units[i]);
                order.Patrolling = true;
                order.PatrolSlot = Terrain.NearestPassable(starts[i], mounted);
                order.PatrolFlow = back;
                em.SetComponentData(units[i], order);
            }
            Changed();
        }

        /// <summary>
        /// 뛰기 (오른쪽 클릭 두 번, 설계 12장 "행군과 뛰기"): 이미 받은 이동·공격 이동을 그대로 두고 함께 가는 속도 제한만 풀어
        /// 각자 자기 속도로 진형 자리에 뛰어간다. 흐름장·자리는 새로 만들지 않는다.
        /// </summary>
        public void Sprint(IEnumerable<Entity> units)
        {
            Changed();
            var em = EntityManager;
            foreach (var unit in units.Where(IsAlive))
            {
                var order = em.GetComponentData<UnitOrder>(unit);
                if (order.Kind != OrderKind.Move && order.Kind != OrderKind.AttackMove) continue;
                order.GroupSpeed = 0f;
                em.SetComponentData(unit, order);
            }
        }

        /// <summary>정지: 명령과 대상, 교전 기록을 지우고 그 자리에 선다.</summary>
        public void Stop(IEnumerable<Entity> units)
        {
            units = Commandable(units);
            StopCore(units);
        }

        /// <summary>캐기를 그만두게 하지 않고 세운다 (캐는 일꾼이 자리에 닿았을 때).</summary>
        void StopCore(IEnumerable<Entity> units)
        {
            Changed();
            var em = EntityManager;
            foreach (var unit in units.Where(IsAlive))
            {
                var order = em.GetComponentData<UnitOrder>(unit);
                var combat = em.GetComponentData<UnitCombat>(unit);
                UnitCombatRules.ClearOrders(ref order, ref combat);
                combat.Target = Entity.Null;
                combat.HasEngaged = false;
                em.SetComponentData(unit, order);
                em.SetComponentData(unit, combat);
            }
        }

        void OrderGroupMove(IEnumerable<Entity> unitList, float2 target, OrderKind kind)
        {
            Changed();
            var em = EntityManager;
            var units = unitList.Where(IsAlive).Distinct().ToList();
            if (units.Count == 0) return;

            target = Terrain.NearestPassable(target);

            // 흐름장은 보병용·기병용 각각 한 번만
            var fields = new Dictionary<bool, int>();
            int FieldFor(bool mounted)
            {
                if (!fields.TryGetValue(mounted, out int slot))
                    fields[mounted] = slot = RequestFlow(target, mounted);
                return slot;
            }

            var cores = units.Select(u => em.GetComponentData<UnitCore>(u)).ToList();
            if (units.Count == 1)
            {
                StartMove(units[0], cores[0], target, FieldFor(cores[0].Stats.Mounted), 0f, kind);
                SetSquadFront(units, target - PositionOf(units[0]));
                return;
            }

            var positions = units.Select(PositionOf).ToList();
            float groupSpeed = cores.Min(c => c.Stats.MoveSpeed);
            var center = float2.zero;
            foreach (var p in positions) center += p;
            center /= units.Count;
            float spacing = cores.Max(c => c.Stats.Radius) * 2.4f;
            var slots = Formation.Grid(units.Count, spacing, target - center);

            // 슬롯 배정: 진행 방향 기준으로 유닛과 슬롯을 같은 순서로 정렬해 짝짓는다 (수천 기에서도 O(n log n))
            var forward = target - center;
            forward = math.lengthsq(forward) > 1e-6f ? forward / math.length(forward) : new float2(0, 1);
            var right = new float2(-forward.y, forward.x);
            float Rank(float2 p) => (float)Math.Round(math.dot(p, forward) / spacing, MidpointRounding.ToEven) * 100000f + math.dot(p, right);

            var orderedUnits = Enumerable.Range(0, units.Count)
                .OrderByDescending(i => Rank(positions[i] - center)).ThenBy(i => cores[i].TeamIndex).ToList();
            var orderedSlots = slots.OrderByDescending(Rank).ToList();

            for (int k = 0; k < orderedUnits.Count; k++)
            {
                int i = orderedUnits[k];
                bool mounted = cores[i].Stats.Mounted;
                StartMove(units[i], cores[i], Terrain.NearestPassable(target + orderedSlots[k], mounted), FieldFor(mounted), groupSpeed, kind);
            }
            SetSquadFront(units, forward);
        }

        /// <summary>
        /// 후방 공격 판정용 부대 앞 방향을 정한다 (이동·진형 명령 때). 부대에 든 유닛만 판정을 켜고, 부대 밖 유닛은 끈다.
        /// 길이가 거의 0 인 방향(제자리 명령)이면 바꾸지 않는다.
        /// </summary>
        public void SetSquadFront(IEnumerable<Entity> units, float2 forward)
        {
            if (math.lengthsq(forward) < 1e-4f) return;
            forward = math.normalize(forward);
            var em = EntityManager;
            foreach (var u in units)
            {
                if (!IsAlive(u) || !em.HasComponent<UnitStrategy>(u)) continue;
                var s = em.GetComponentData<UnitStrategy>(u);
                var roster = SquadsOf(em.GetComponentData<Team>(u).Value);
                var squad = roster.SquadOf(u);
                s.HasFront = squad.HasValue;
                s.Front = forward;
                s.Formation = squad is int q ? roster.Squads[q].Formation : default;   // 진형별 전투 효과
                s.Veterancy = squad is int v ? (byte)roster.Squads[v].Veterancy : (byte)0;   // 부대 숙련
                em.SetComponentData(u, s);
                if (squad is int k) roster.Squads[k].Front = forward;   // 새 부대원이 물려받을 부대 앞
            }
        }

        /// <summary>부대원 한 명의 앞 방향을 정한다 (null 이면 후방 판정 끔). 부대 편입·이탈 때 <see cref="SquadRoster"/> 가 부른다.</summary>
        internal void SetFrontOfMember(Entity unit, float2? front, FormationKind formation = default, byte veterancy = 0)
        {
            var em = EntityManager;
            if (!IsAlive(unit) || !em.HasComponent<UnitStrategy>(unit)) return;
            var s = em.GetComponentData<UnitStrategy>(unit);
            s.HasFront = front.HasValue;
            s.SquadFighting = false;   // 편입·이탈 때 지우고, 싸우는 부대면 다음 갱신에 다시 켠다
            if (front is float2 f) s.Front = f;
            s.Formation = formation;
            s.Veterancy = veterancy;   // 부대 숙련 (부대를 떠나면 0)
            em.SetComponentData(unit, s);
        }

        /// <summary>앞 방향이 한 번도 없던 부대의 기본 앞: 자기 사령부 → 맵 가운데. 사령부가 없으면 null.</summary>
        internal float2? DefaultSquadFront(byte team)
        {
            if (!_economyQueries) return null;   // 건물이 하나도 없던 판 (건물 조회를 새로 켜지 않는다)
            foreach (var b in AllBuildings())
                if (b.Team == team && b.Building.Kind == BuildingKind.CommandCenter)
                    return math.lengthsq(b.Position) > 1f ? math.normalize(-b.Position) : (float2?)null;   // 맵 가운데 = 원점
            return null;
        }

        void StartMove(Entity unit, UnitCore core, float2 slot, int flowSlot, float groupSpeed, OrderKind kind)
        {
            var em = EntityManager;
            var order = em.GetComponentData<UnitOrder>(unit);
            var combat = em.GetComponentData<UnitCombat>(unit);
            UnitCombatRules.StartMove(ref order, ref combat, core.TeamIndex, slot, flowSlot, groupSpeed, kind);
            em.SetComponentData(unit, order);
            em.SetComponentData(unit, combat);
        }

        // ── 흐름장 ────────────────────────────────────────────

        /// <summary>흐름장을 다른 스레드에서 만들기 시작한다 (<see cref="FlowApplyDelayTicks"/> 틱 뒤에 붙음). 흐름장 번호를 돌려준다.</summary>
        int RequestFlow(float2 goal, bool mounted)
        {
            int slot = AllocateFlowSlot();
            var header = _flowHeaders[slot];
            header.Ready = false;
            _flowHeaders[slot] = header;

            var cost = new NativeArray<float>(_cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var result = new NativeArray<FlowFieldHeader>(1, Allocator.Persistent);
            var handle = new FlowFieldJob
            {
                Terrain = _grid, Goal = goal, Mounted = mounted, MaxCost = float.PositiveInfinity,
                Cost = cost, Header = result,
            }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            _pending.Add(new PendingFlow { Slot = slot, ApplyTick = TickNumber + FlowApplyDelayTicks, Handle = handle, Cost = cost, Header = result });
            NoteFlowGrid(slot);
            FlowBuilds++;
            return slot;
        }

        /// <summary>아무 유닛도 따르지 않는 흐름장 번호를 찾고, 없으면 늘린다.</summary>
        int AllocateFlowSlot()
        {
            var used = new bool[_flowHeaders.Length];
            using (var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp))
                foreach (var o in orders)
                {
                    if (o.Kind != OrderKind.None && o.FlowSlot >= 0 && o.FlowSlot < used.Length) used[o.FlowSlot] = true;
                    if (o.Patrolling && o.PatrolFlow >= 0 && o.PatrolFlow < used.Length) used[o.PatrolFlow] = true;
                }
            foreach (var p in _pending) used[p.Slot] = true;
            using (var chase = _chaseCache.GetValueArray(Allocator.Temp))
                foreach (var e in chase) used[e.Slot] = true;
            for (int i = 0; i < used.Length; i++)
                if (!used[i]) return i;

            int oldCount = _flowHeaders.Length;
            int newCount = math.max(4, oldCount * 2);
            var headers = new NativeArray<FlowFieldHeader>(newCount, Allocator.Persistent);
            NativeArray<FlowFieldHeader>.Copy(_flowHeaders, headers, oldCount);
            var costs = new NativeArray<float>(newCount * _cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            NativeArray<float>.Copy(_flowCosts, costs, oldCount * _cells);
            _flowHeaders.Dispose();
            _flowCosts.Dispose();
            _flowHeaders = headers;
            _flowCosts = costs;
            return oldCount;
        }

        /// <summary>흐름장을 붙일 때 아직 안 끝난 흐름장 잡을 기다린 시간 누적 (ms, 성능 확인용).</summary>
        public double FlowWaitMs { get; private set; }

        /// <summary>끝난 흐름장 비용을 흐름장 모음으로 옮겨 담은 시간 누적 (ms, 성능 확인용).</summary>
        public double FlowCopyMs { get; private set; }

        /// <summary>정해진 틱이 된 흐름장을 붙이고, 그 흐름장을 기다리던 유닛의 직선 확인을 팀 안 순번으로 흩어 다시 하게 한다.</summary>
        void ApplyFlowRequests()
        {
            List<int> applied = null;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                if (p.ApplyTick > TickNumber) continue;
                _pending.RemoveAt(i);
                long waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
                p.Handle.Complete();
                FlowWaitMs += (System.Diagnostics.Stopwatch.GetTimestamp() - waitStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                long copyStart = System.Diagnostics.Stopwatch.GetTimestamp();
                NativeArray<float>.Copy(p.Cost, 0, _flowCosts, p.Slot * _cells, _cells);
                FlowCopyMs += (System.Diagnostics.Stopwatch.GetTimestamp() - copyStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                _flowHeaders[p.Slot] = p.Header[0];
                p.Cost.Dispose();
                p.Header.Dispose();
                (applied ??= new List<int>()).Add(p.Slot);
            }
            if (applied == null) return;

            // 유닛마다 EntityManager 를 부르면 수천 기에서 수 ms 가 걸리므로, 배열로 한 번에 꺼내 Burst 잡으로 고치고 되돌려 쓴다
            using var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.TempJob);
            using var cores = _orders.ToComponentDataArray<UnitCore>(Allocator.TempJob);
            using var slots = new NativeArray<int>(applied.ToArray(), Allocator.TempJob);
            new RestaggerJob { Orders = orders, Cores = cores, Applied = slots }.Schedule(orders.Length, 256).Complete();
            _orders.CopyFromComponentDataArray(orders);
        }

        /// <summary>방금 붙인 흐름장을 따르는 유닛의 직선 확인을 팀 안 순번으로 흩는다 (유닛마다 자기 값만 바꾸므로 결과는 순서와 무관).</summary>
        [Unity.Burst.BurstCompile]
        struct RestaggerJob : IJobParallelFor
        {
            public NativeArray<UnitOrder> Orders;
            [ReadOnly] public NativeArray<UnitCore> Cores;
            [ReadOnly] public NativeArray<int> Applied;

            public void Execute(int i)
            {
                var order = Orders[i];
                if (order.Kind == OrderKind.None || !Applied.Contains(order.FlowSlot)) return;
                order.CheckTimer = UnitMovement.SpreadDelay(Cores[i].TeamIndex);
                Orders[i] = order;
            }
        }

        /// <summary>
        /// 지난 틱에 나온 추격 흐름장 요청을 틱당 <see cref="UnitCombatRules.ChaseFieldBuildsPerTick"/> 개까지 만든다 (유닛 번호 순).
        /// 처음에는 요청한 유닛까지 돌아갈 만큼만 계산하고(가까운 추격은 아주 싸다), 그래도 닿지 않는 유닛이 있으면
        /// <see cref="UnitCombatRules.WidenIntervalTicks"/> 틱에 한 번 넓혀서 다시 만든다.
        /// </summary>
        void BuildChaseFields()
        {
            // 유효 시간이 지난 흐름장은 캐시에서 빼서 슬롯을 돌려준다 (캐시가 차야만 지우면 슬롯이 계속 잡혀 있다)
            if (!_chaseCache.IsEmpty)
                using (var keys = _chaseCache.GetKeyArray(Allocator.Temp))
                    foreach (var k in keys)
                        if (TickNumber - _chaseCache[k].BuiltTick >= UnitCombatRules.ChaseFieldLifetimeTicks) _chaseCache.Remove(k);

            int budget = UnitCombatRules.ChaseFieldBuildsPerTick;
            var flows = new FlowFieldSet { Headers = _flowHeaders, Costs = _flowCosts, CellCount = _cells };
            for (int i = 0; i < _chaseRequests.Length && budget > 0; i++)
            {
                var r = _chaseRequests[i];
                bool exists = _chaseCache.TryGetValue(r.Key, out var entry);
                bool fresh = exists && TickNumber - entry.BuiltTick < UnitCombatRules.ChaseFieldLifetimeTicks;
                bool widen = false;
                if (fresh)
                {
                    bool covers = flows.IsComplete(entry.Slot) || flows.Reachable(entry.Slot, _grid, r.Requester);
                    if (covers || TickNumber < _nextWidenTick || Widening(entry.Slot)) continue;   // 넓히는 중이면 붙을 때까지 기다린다
                    widen = true;
                    _nextWidenTick = TickNumber + UnitCombatRules.WidenIntervalTicks;
                }
                budget--;

                int slot;
                if (exists) slot = entry.Slot;
                else if (_chaseCache.Count() >= UnitCombatRules.MaxChaseFields)
                {
                    // 가장 오래된 것을 지우고 그 자리를 쓴다
                    long oldestKey = 0;
                    var oldest = new ChaseEntry { BuiltTick = int.MaxValue };
                    using (var keys = _chaseCache.GetKeyArray(Allocator.Temp))
                        foreach (var k in keys)
                        {
                            var e = _chaseCache[k];
                            if (e.BuiltTick < oldest.BuiltTick || (e.BuiltTick == oldest.BuiltTick && k < oldestKey)) { oldest = e; oldestKey = k; }
                        }
                    _chaseCache.Remove(oldestKey);
                    slot = oldest.Slot;
                    CancelWidening(slot);   // 그 자리에 붙으려던 넓힌 흐름장은 버린다 (다른 대상의 흐름장이 된다)
                }
                else
                {
                    slot = AllocateFlowSlot();
                    flows = new FlowFieldSet { Headers = _flowHeaders, Costs = _flowCosts, CellCount = _cells };
                }

                float maxCost = widen ? r.RequesterDistance * 4f + 200f : r.RequesterDistance * 1.5f + 40f;
                if (widen)
                {
                    // 넓힌 흐름장은 맵 거의 전체를 계산해 한 번에 85ms 까지 걸린다 (2026-12-29 측정, 틱 4136).
                    // 그래서 뒤에서 만들어 FlowApplyDelayTicks 뒤에 붙인다 (보통 흐름장과 같은 길). 그동안은 좁은 흐름장을 그대로 쓴다.
                    // 유효 시간은 지금부터 센다 (붙는 틱을 따로 적지 않아 저장 형식이 그대로다).
                    WidenChase(slot, r.TargetPosition, r.Mounted, maxCost);
                    _chaseCache[r.Key] = new ChaseEntry { Slot = slot, BuiltTick = TickNumber };
                    ChaseBuilds++;
                    continue;
                }
                using (var header = new NativeArray<FlowFieldHeader>(1, Allocator.TempJob))
                {
                    new FlowFieldJob
                    {
                        Terrain = _grid, Goal = r.TargetPosition, Mounted = r.Mounted, MaxCost = maxCost,
                        Cost = _flowCosts.GetSubArray(slot * _cells, _cells), Header = header,
                    }.Run();
                    _flowHeaders[slot] = header[0];
                }
                NoteFlowGrid(slot);
                _chaseCache[r.Key] = new ChaseEntry { Slot = slot, BuiltTick = TickNumber };
                ChaseBuilds++;
            }
            _chaseRequests.Clear();
        }

        /// <summary>slot 에 붙을 넓힌 추격 흐름장을 뒤에서 만든다. 끝나면 <see cref="ApplyFlowRequests"/> 가 보통 흐름장처럼 붙인다.</summary>
        void WidenChase(int slot, float2 goal, bool mounted, float maxCost)
        {
            var cost = new NativeArray<float>(_cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var result = new NativeArray<FlowFieldHeader>(1, Allocator.Persistent);
            var handle = new FlowFieldJob { Terrain = _grid, Goal = goal, Mounted = mounted, MaxCost = maxCost, Cost = cost, Header = result }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            _pending.Add(new PendingFlow { Slot = slot, ApplyTick = TickNumber + FlowApplyDelayTicks, Handle = handle, Cost = cost, Header = result });
            // NoteFlowGrid 는 부르지 않는다: 이 칸의 좁은 흐름장은 예전 지형으로 만들었을 수 있어, 지금 지형으로 적으면
            // 저장 때는 건너뛰고 불러올 때만 다시 계산해 이어 하기와 불러오기가 달라진다 (RebuildFlows).
        }

        /// <summary>이 칸에 붙을 흐름장을 만드는 중인지 (추격 칸에서는 넓히는 중).</summary>
        bool Widening(int slot)
        {
            foreach (var p in _pending) if (p.Slot == slot) return true;
            return false;
        }

        /// <summary>이 칸에 붙으려던 흐름장을 버린다 (추격 흐름장 칸을 다른 대상에게 넘길 때).</summary>
        void CancelWidening(int slot)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                if (p.Slot != slot) continue;
                p.Handle.Complete();
                p.Cost.Dispose();
                p.Header.Dispose();
                _pending.RemoveAt(i);
            }
        }

        /// <summary>지금까지 만든 추격 흐름장 수 (확인용).</summary>
        public int ChaseBuilds { get; private set; }

        /// <summary>지형이 바뀌었으면(산 단계 등) 잡용 지형 사본을 다시 만든다. 만들던 흐름장은 먼저 끝낸다.</summary>
        public void RefreshTerrain()
        {
            if (_grid.IsCreated && Terrain.ContentVersion == _gridMapVersion) return;   // 지형이 그대로면 사본도 그대로
            foreach (var p in _pending) p.Handle.Complete();
            _gridMapVersion = Terrain.ContentVersion;
            TerrainRebuilds++;
            var fresh = TerrainGrid.From(Terrain, Allocator.Persistent);
            if (!SameGrid(_grid, fresh)) _gridSerial++;
            _grid.Dispose();
            _grid = fresh;
            UpdateContext();
        }

        // ── 투사체 ────────────────────────────────────────────

        /// <summary>owner 가 target 에게 투사체를 쏜다 (속도는 owner 의 투사체 속도). 날아가는 피해는 대상의 IncomingDamage 에 더한다.</summary>
        public Entity FireProjectile(Entity owner, Entity target, float damage)
        {
            var em = EntityManager;
            var core = em.GetComponentData<UnitCore>(owner);
            var start = PositionOf(owner);
            var entity = em.CreateEntity(typeof(Projectile));
            em.SetComponentData(entity, new Projectile
            {
                Owner = owner,
                OwnerTeam = em.GetComponentData<Team>(owner).Value,
                OwnerTeamIndex = core.TeamIndex,
                Target = target,
                Start = start,
                Position = start,
                TargetPosition = PositionOf(target),
                Speed = core.Stats.ProjectileSpeed,
                Damage = damage,
            });
            var incoming = em.GetComponentData<IncomingDamage>(target);
            incoming.Value += damage;
            em.SetComponentData(target, incoming);
            return entity;
        }

        /// <summary>이번 틱 피해 목록에 피해를 더한다 (근접 공격 등. 틱 안 ④ 단계에서 적용).</summary>
        public void AddDamage(Entity attacker, Entity target, float amount)
        {
            var em = EntityManager;
            _damage.Add(new DamageEvent
            {
                Target = target, Amount = amount, Attacker = attacker,
                AttackerTeam = em.GetComponentData<Team>(attacker).Value,
                AttackerTeamIndex = em.GetComponentData<UnitCore>(attacker).TeamIndex,
            });
        }

        // ── 진행 ──────────────────────────────────────────────

        /// <summary>한 틱(<see cref="SimTime.TickSeconds"/>) 진행한다.</summary>
        public void Tick()
        {
            long t0 = Profile != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            TickNumber++;
            _tickViews = null;   // 이번 틱 사본은 규칙 진행 뒤 처음 부를 때 다시 만든다 (UnitsThisTick)
            // 시스템 그룹 없이 시스템을 직접 돌리므로 World 갱신용 할당기를 틱마다 직접 되감는다 (안 하면 틱마다 쌓임)
            World.Unmanaged.ResetUpdateAllocator();
            Changed();
            ApplyFlowRequests();
            BuildChaseFields();
            UpdateContext();
            _deadThisTick.Clear();
            _hitThisTick.Clear();
            _rearHitThisTick.Clear();
            _hitsThisTick.Clear();
            _destroyedThisTick.Clear();
            Profile?.Add(Profile.Length - 4, ref t0);
            for (int i = 0; i < _systems.Length; i++)
            {
                if (i == DamageSystemIndex) CollectHits();
                _systems[i].Update(World.Unmanaged);
                if (Profile != null)
                {
                    // 단계별 시간을 재려면 단계마다 잡을 끝까지 기다려야 한다 (재지 않을 때는 마지막에 한 번만 기다린다)
                    EntityManager.CompleteAllTrackedJobs();
                    Profile.Add(i, ref t0);
                }
            }
            EntityManager.CompleteAllTrackedJobs();
            CollectDead();
            LootDeadCarts();   // 보급 수레 약탈 (13-2 2단계)
            UpdateVeterancy();   // 처치 집계·부대 숙련 (13-6 A)
            Changed();

            // 요충지 주둔, 숲 은신, 팀별 시야는 몇 틱에 한 번만 (사람 눈에는 충분히 자주, 수천 기에서도 싸게)
            if (TickNumber % FrontTurnIntervalTicks == 4 && _rosters.Count > 0) UpdateSquadFronts();   // 교전 중 부대 앞 돌리기
            if (TickNumber % HoldIntervalTicks == 2 && (Strategic != null || _garrisonApplied || HasGarrisonBuilding())) ApplyHolds();
            if (TickNumber % HillGuardRules.IntervalTicks == HillGuardRules.Phase) UpdateHillGuard();   // 언덕 지킴 보너스
            if (TickNumber % ReturnIntervalTicks == ReturnPhase) UpdateReturns();   // 멀리 벗어난 유닛 제자리로
            if (TickNumber % QueueIntervalTicks == QueuePhase && (_queues.Count > 0 || _viaPoints.Count > 0)) UpdateQueues();   // 명령 예약 차례·집결 지점
            if (TickNumber % VisionIntervalTicks == 1)
            {
                Profile?.Add(Profile.Length - 1, ref t0);
                UpdateConcealment(SimTime.TickSeconds * VisionIntervalTicks);
                Profile?.Add(Profile.Length - 3, ref t0);
                UpdateVisions();
                Profile?.Add(Profile.Length - 2, ref t0);
            }
            UpdateEconomy();   // 건설·식량 생산·훈련·보급 (자원·건물 1차)
            UpdateVictory();   // 잃은 병력, 사령부 유예·패배·승리 (13-1 B)
            Profile?.Add(Profile.Length - 1, ref t0);
            Ticked?.Invoke();
        }

        /// <summary>
        /// 틱이 끝날 때마다 (<see cref="DeadThisTick"/>·<see cref="HitThisTick"/> 이 채워진 뒤) 부른다.
        /// 한 프레임에 틱을 여러 번 돌려도 화면이 틱마다 기록을 모을 수 있게. 구독하는 쪽은 읽기만 한다.
        /// </summary>
        public event Action Ticked;

        /// <summary>단계 이름 (<see cref="Profile"/> 순서). 마지막 넷은 시스템 앞(흐름장 적용·추격 흐름장)과 뒤(숲 은신, 팀 시야, 주둔·경제 등 나머지).</summary>
        public static readonly string[] ProfileNames =
            { "틱 시작", "격자", "유닛 판단·이동", "투사체", "피해", "밀어내기", "정리", "흐름장 적용·추격 흐름장", "숲 은신", "팀 시야", "주둔·경제" };

        /// <summary>
        /// 단계별 누적 시간(ms). null 이 아니면 <see cref="Tick"/> 이 단계마다 시간을 더한다 (성능 시험용, 재는 동안 조금 느려짐).
        /// 길이는 <see cref="ProfileNames"/> 와 같아야 한다.
        /// </summary>
        public TickPhaseProfile Profile;

        // ── 시야 ──────────────────────────────────────────────

        /// <summary>팀의 시야 격자. 처음 요청할 때 만들고 바로 한 번 계산한다.</summary>
        public VisionMap VisionOf(byte team)
        {
            if (!_visions.TryGetValue(team, out var vision))
            {
                _visions[team] = vision = new VisionMap(Terrain, team);
                UpdateVisions(vision);
            }
            return vision;
        }

        void UpdateVisions(VisionMap only = null)
        {
            if (_visions.Count == 0) return;
            using var positions = _visionUnits.ToComponentDataArray<Position>(Allocator.TempJob);
            using var teams = _visionUnits.ToComponentDataArray<Team>(Allocator.TempJob);
            using var cores = _visionUnits.ToComponentDataArray<UnitCore>(Allocator.TempJob);
            using var strategies = _visionUnits.ToComponentDataArray<UnitStrategy>(Allocator.TempJob);
            using var buildings = BuildingSightSources();   // 건물 시야 (BattlefieldEconomy.cs)
            var handles = new NativeList<JobHandle>(_visions.Count, Allocator.Temp);
            foreach (var vision in _visions.Values)
                if (only == null || vision == only)
                    handles.Add(vision.CreateJob(_grid, positions, teams, cores, strategies, buildings).Schedule());
            JobHandle.CompleteAll(handles.AsArray());
            handles.Dispose();
        }

        /// <summary>seconds 초만큼 틱을 돌린다.</summary>
        public void Run(float seconds)
        {
            int ticks = (int)math.round(seconds / SimTime.TickSeconds);
            for (int i = 0; i < ticks; i++) Tick();
        }

        /// <summary>피해 시스템이 피해 목록을 비우기 전에 대상만 옮겨 둔다.</summary>
        void CollectHits()
        {
            EntityManager.CompleteAllTrackedJobs();
            if (_hitThisTick.Capacity < _damage.Length) _hitThisTick.Capacity = _damage.Length;
            for (int i = 0; i < _damage.Length; i++)
            {
                _hitThisTick.AddNoResize(_damage[i].Target);
                if (_damage[i].Rear) _rearHitThisTick.Add(_damage[i].Target);
                var attacker = _damage[i].Attacker;
                bool known = attacker != Entity.Null && EntityManager.Exists(attacker) && EntityManager.HasComponent<UnitCore>(attacker);
                _hitsThisTick.Add(new UnitHit
                {
                    Target = _damage[i].Target,
                    AttackerType = known ? EntityManager.GetComponentData<UnitCore>(attacker).TypeId : -1,
                    AttackerPosition = known ? EntityManager.GetComponentData<Position>(attacker).Value : float2.zero,
                });
            }
        }

        /// <summary>정리 단계가 모은 죽은 유닛을 Id 순으로 옮긴다 (병렬로 모아 순서가 매번 다르므로).</summary>
        void CollectDead()
        {
            while (_deadQueue.TryDequeue(out var d)) _deadThisTick.Add(d);
            if (_deadThisTick.Length > 1) _deadThisTick.Sort(new DeadById());
        }

        struct DeadById : IComparer<DeadUnit>
        {
            public int Compare(DeadUnit a, DeadUnit b) => a.Id.CompareTo(b.Id);
        }

        void UpdateContext()
        {
            EntityManager.SetComponentData(_context, new BattleContext
            {
                Terrain = _grid,
                Flows = new FlowFieldSet { Headers = _flowHeaders, Costs = _flowCosts, CellCount = _cells },
                Damage = _damage,
                TerrainDamage = _terrainDamage,
                Tick = TickNumber,
                Grid = _targetGrid,
                GridInfo = _gridInfo,
                GridUnitCounts = _gridUnitCounts,
                ChaseCache = _chaseCache,
                ChaseRequests = _chaseRequests,
                Dead = _deadQueue,
            });
        }
    }

    /// <summary>단계별 누적 시간 (성능 시험용).</summary>
    public sealed class TickPhaseProfile
    {
        public readonly double[] Ms;
        public TickPhaseProfile(int phases) => Ms = new double[phases];
        public int Length => Ms.Length;

        /// <summary>since 부터 지금까지 걸린 시간을 phase 에 더하고, since 를 지금으로 옮긴다.</summary>
        public void Add(int phase, ref long since)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            Ms[phase] += (now - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            since = now;
        }
    }
}
