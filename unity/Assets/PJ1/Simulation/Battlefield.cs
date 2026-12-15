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
    /// 명령(이동·정지)을 받아 <see cref="Tick"/> 마다 시스템을 정해진 순서로 돌린다.
    /// 화면 쪽은 World 의 엔티티(Position·Team·Facing·UnitMotion 등)를 읽기만 한다.
    ///
    /// 결정성: 흐름장은 다른 스레드에서 만들지만 항상 명령 후 <see cref="FlowApplyDelayTicks"/> 틱이 지난 틱에 붙인다.
    /// 피해·밀어내기는 정해진 순서로 더한다. 같은 명령이면 같은 결과가 나온다.
    /// </summary>
    public sealed class Battlefield : IDisposable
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
        readonly List<PendingFlow> _pending = new List<PendingFlow>();
        readonly Dictionary<byte, int> _teamCounts = new Dictionary<byte, int>();
        readonly Entity _context;
        readonly EntityQuery _orders;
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
            _cells = terrain.Width * terrain.Height;
            _flowHeaders = new NativeArray<FlowFieldHeader>(0, Allocator.Persistent);
            _flowCosts = new NativeArray<float>(0, Allocator.Persistent);
            _damage = new NativeList<DamageEvent>(256, Allocator.Persistent);

            var em = EntityManager;
            _context = em.CreateEntity(typeof(BattleContext));
            _orders = em.CreateEntityQuery(typeof(UnitOrder), typeof(UnitCore));
            _systems = new[]
            {
                World.CreateSystem<UnitBeginTickSystem>(),
                World.CreateSystem<UnitMoveSystem>(),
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
            World.Dispose();
            _grid.Dispose();
            _flowHeaders.Dispose();
            _flowCosts.Dispose();
            _damage.Dispose();
        }

        // ── 유닛 ──────────────────────────────────────────────

        /// <summary>유닛을 만든다. 자리가 통행 불가면 가장 가까운 통행 가능 지점에 놓는다.</summary>
        public Entity Spawn(UnitStats stats, byte team, float2 position, float2? facing = null)
        {
            _teamCounts.TryGetValue(team, out int teamIndex);
            _teamCounts[team] = teamIndex + 1;

            var em = EntityManager;
            var entity = em.CreateEntity(typeof(Position), typeof(Team), typeof(Health), typeof(UnitCore), typeof(Facing),
                                         typeof(UnitMotion), typeof(UnitOrder), typeof(IncomingDamage));
            var pos = Terrain.NearestPassable(position);
            var face = facing ?? new float2(0, 1);
            face = math.lengthsq(face) > 1e-6f ? face / math.length(face) : new float2(0, 1);
            em.SetComponentData(entity, new Position { Value = pos });
            em.SetComponentData(entity, new Team { Value = team });
            em.SetComponentData(entity, new Health { Value = stats.MaxHp });
            em.SetComponentData(entity, new UnitCore { Stats = stats, TeamIndex = teamIndex });
            em.SetComponentData(entity, new Facing { Value = face });
            em.SetComponentData(entity, new UnitMotion { TickStart = pos });
            em.SetComponentData(entity, UnitOrder.Idle(teamIndex));
            return entity;
        }

        public Entity Spawn(UnitType type, byte team, float2 position, float2? facing = null) => Spawn(type.Stats, team, position, facing);

        public bool IsAlive(Entity unit) => EntityManager.Exists(unit) && EntityManager.HasComponent<UnitCore>(unit);

        public float2 PositionOf(Entity unit) => EntityManager.GetComponentData<Position>(unit).Value;

        public float HealthOf(Entity unit) => EntityManager.GetComponentData<Health>(unit).Value;

        public UnitMotion MotionOf(Entity unit) => EntityManager.GetComponentData<UnitMotion>(unit);

        public UnitOrder OrderOf(Entity unit) => EntityManager.GetComponentData<UnitOrder>(unit);

        public int CountAlive(byte team)
        {
            using var query = EntityManager.CreateEntityQuery(typeof(UnitCore), typeof(Team));
            using var teams = query.ToComponentDataArray<Team>(Allocator.Temp);
            int n = 0;
            foreach (var t in teams) if (t.Value == team) n++;
            return n;
        }

        // ── 명령 ──────────────────────────────────────────────

        /// <summary>이동 명령. 격자 대열로 가장 느린 유닛 속도에 맞춰 이동한다.</summary>
        public void IssueMove(IEnumerable<Entity> units, float2 target) => OrderGroupMove(units, target, OrderKind.Move);

        /// <summary>정지: 명령을 지우고 그 자리에 선다.</summary>
        public void Stop(IEnumerable<Entity> units)
        {
            var em = EntityManager;
            foreach (var unit in units.Where(IsAlive))
            {
                var order = em.GetComponentData<UnitOrder>(unit);
                UnitMovement.Clear(ref order);
                em.SetComponentData(unit, order);
            }
        }

        void OrderGroupMove(IEnumerable<Entity> unitList, float2 target, OrderKind kind)
        {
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
        }

        void StartMove(Entity unit, UnitCore core, float2 slot, int flowSlot, float groupSpeed, OrderKind kind)
        {
            EntityManager.SetComponentData(unit, new UnitOrder
            {
                Kind = kind,
                Slot = slot,
                GroupSpeed = groupSpeed,
                FlowSlot = flowSlot,
                // 첫 직선 확인 시점을 팀 안 순번으로 흩는다. 그 전까지(흐름장이 붙기 전에는 계속) 슬롯을 향해 직선으로 간다.
                Direct = false,
                CheckTimer = UnitMovement.SpreadDelay(core.TeamIndex),
                BestDistance = float.MaxValue,
                StallTime = 0f,
            });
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
            FlowBuilds++;
            return slot;
        }

        /// <summary>아무 유닛도 따르지 않는 흐름장 번호를 찾고, 없으면 늘린다.</summary>
        int AllocateFlowSlot()
        {
            var used = new bool[_flowHeaders.Length];
            using (var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp))
                foreach (var o in orders)
                    if (o.Kind != OrderKind.None && o.FlowSlot >= 0 && o.FlowSlot < used.Length) used[o.FlowSlot] = true;
            foreach (var p in _pending) used[p.Slot] = true;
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

        /// <summary>정해진 틱이 된 흐름장을 붙이고, 그 흐름장을 기다리던 유닛의 직선 확인을 팀 안 순번으로 흩어 다시 하게 한다.</summary>
        void ApplyFlowRequests()
        {
            List<int> applied = null;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                if (p.ApplyTick > TickNumber) continue;
                _pending.RemoveAt(i);
                p.Handle.Complete();
                NativeArray<float>.Copy(p.Cost, 0, _flowCosts, p.Slot * _cells, _cells);
                _flowHeaders[p.Slot] = p.Header[0];
                p.Cost.Dispose();
                p.Header.Dispose();
                (applied ??= new List<int>()).Add(p.Slot);
            }
            if (applied == null) return;

            var em = EntityManager;
            using var entities = _orders.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var order = em.GetComponentData<UnitOrder>(e);
                if (order.Kind == OrderKind.None || !applied.Contains(order.FlowSlot)) continue;
                order.CheckTimer = UnitMovement.SpreadDelay(em.GetComponentData<UnitCore>(e).TeamIndex);
                em.SetComponentData(e, order);
            }
        }

        /// <summary>지형이 바뀌었으면(산 단계 등) 잡용 지형 사본을 다시 만든다. 만들던 흐름장은 먼저 끝낸다.</summary>
        public void RefreshTerrain()
        {
            foreach (var p in _pending) p.Handle.Complete();
            _grid.Dispose();
            _grid = TerrainGrid.From(Terrain, Allocator.Persistent);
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
            TickNumber++;
            ApplyFlowRequests();
            UpdateContext();
            foreach (var system in _systems)
                system.Update(World.Unmanaged);
            EntityManager.CompleteAllTrackedJobs();
        }

        /// <summary>seconds 초만큼 틱을 돌린다.</summary>
        public void Run(float seconds)
        {
            int ticks = (int)math.round(seconds / SimTime.TickSeconds);
            for (int i = 0; i < ticks; i++) Tick();
        }

        void UpdateContext()
        {
            EntityManager.SetComponentData(_context, new BattleContext
            {
                Terrain = _grid,
                Flows = new FlowFieldSet { Headers = _flowHeaders, Costs = _flowCosts, CellCount = _cells },
                Damage = _damage,
                Tick = TickNumber,
            });
        }
    }
}
