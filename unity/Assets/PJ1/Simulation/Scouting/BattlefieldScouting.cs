using System.Collections.Generic;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI·정찰이 읽는 유닛 한 기의 사본 (틱 사이 값). 관리 코드 쪽 판단(<see cref="TeamAi"/>·<see cref="ScoutExplorer"/>·
    /// <see cref="EnemySightings"/>)은 몇 틱에 한 번만 돌므로 이 사본 목록으로 본다.
    /// </summary>
    public struct UnitView
    {
        public Entity Entity;
        public float2 Position;
        public byte Team;
        public UnitCore Core;
        public UnitOrder Order;
        public UnitCombat Combat;
        public UnitMotion Motion;
        public UnitStealth Stealth;
        public UnitStrategy Strategy;

        public UnitStats Stats => Core.Stats;
        public int Id => Core.Id;

        /// <summary>이동·공격 이동 명령이 있는지 (core 의 MoveTarget != null).</summary>
        public bool HasMoveOrder => Order.Kind != OrderKind.None;

        public bool IsHiddenFrom(byte team) => Stealth.IsHiddenFrom(Team, team);
    }

    public sealed partial class Battlefield
    {
        /// <summary>요충지 주둔 판정 간격 (틱).</summary>
        public const int HoldIntervalTicks = 30;

        /// <summary>맵의 요충지 (없으면 null). 있으면 <see cref="HoldIntervalTicks"/> 마다 주둔 팀과 보너스를 갱신한다.</summary>
        public StrategicPoints Strategic { get; set; }

        /// <summary>요충지별 주둔 팀 (-1 = 없음).</summary>
        public int[] StrategicHolders { get; private set; } = new int[0];

        EntityQuery _viewUnits;
        EntityQuery _stealthUnits;
        List<UnitView> _views;
        int _viewsVersion = -1, _version;

        /// <summary><see cref="Units"/> 가 만든 목록들과 만든 틱. 목록 하나가 8,000기에서 3MB 라 매번 새로 만들면 메모리 청소가 잦아진다.</summary>
        readonly List<(List<UnitView> List, int Tick)> _viewPool = new List<(List<UnitView>, int)>();

        const int MaxPooledViews = 4;

        /// <summary>담을 빈 목록: 이번 틱에 준 목록은 아직 돌고 있을 수 있으므로 지난 틱 것만 다시 쓴다.</summary>
        List<UnitView> TakeViewList(int capacity)
        {
            for (int i = 0; i < _viewPool.Count; i++)
            {
                var (old, tick) = _viewPool[i];
                if (tick == TickNumber) continue;
                _viewPool[i] = (old, TickNumber);
                old.Clear();
                if (old.Capacity < capacity) old.Capacity = capacity;
                return old;
            }
            var list = new List<UnitView>(capacity);
            if (_viewPool.Count < MaxPooledViews) _viewPool.Add((list, TickNumber));   // 넘치면 보관하지 않는다 (일시정지 중 명령을 계속 내려도 늘지 않게)
            return list;
        }

        void CreateScoutingQueries()
        {
            var em = EntityManager;
            _viewUnits = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore), typeof(UnitOrder), typeof(UnitCombat),
                                              typeof(UnitMotion), typeof(UnitStealth), typeof(UnitStrategy));
            _stealthUnits = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore), typeof(UnitCombat), typeof(UnitStealth));
        }

        /// <summary>유닛 상태가 바뀌었음 (사본 목록을 다시 만들게).</summary>
        void Changed() => _version++;

        /// <summary>
        /// 살아 있는 모든 유닛의 사본, 만든 순서(Id) 순. 상태가 바뀌지 않았으면 같은 목록을 돌려준다
        /// (같은 틱에는 준 목록을 고치지 않으므로, 돌면서 명령을 내려도 안전하다). 다음 틱부터는 같은 메모리를 다시 쓰므로
        /// 틱을 넘겨 들고 있으려면 ToList 로 옮겨 담는다.
        /// </summary>
        public IReadOnlyList<UnitView> Units()
        {
            if (_views != null && _viewsVersion == _version) return _views;
            using var entities = _viewUnits.ToEntityArray(Allocator.Temp);
            using var positions = _viewUnits.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _viewUnits.ToComponentDataArray<Team>(Allocator.Temp);
            using var cores = _viewUnits.ToComponentDataArray<UnitCore>(Allocator.Temp);
            using var orders = _viewUnits.ToComponentDataArray<UnitOrder>(Allocator.Temp);
            using var combats = _viewUnits.ToComponentDataArray<UnitCombat>(Allocator.Temp);
            using var motions = _viewUnits.ToComponentDataArray<UnitMotion>(Allocator.Temp);
            using var stealths = _viewUnits.ToComponentDataArray<UnitStealth>(Allocator.Temp);
            using var strategies = _viewUnits.ToComponentDataArray<UnitStrategy>(Allocator.Temp);
            // 번호만 정렬하고 사본은 한 번에 제자리에 담는다 (사본 하나가 408바이트라 목록째 정렬하면 옮기는 데만 몇 배가 든다)
            var ids = new int[entities.Length];
            var order = new int[entities.Length];
            for (int i = 0; i < ids.Length; i++) { ids[i] = cores[i].Id; order[i] = i; }
            System.Array.Sort(ids, order);
            var list = TakeViewList(entities.Length);
            foreach (int i in order)
                list.Add(new UnitView
                {
                    Entity = entities[i], Position = positions[i].Value, Team = teams[i].Value, Core = cores[i], Order = orders[i],
                    Combat = combats[i], Motion = motions[i], Stealth = stealths[i], Strategy = strategies[i],
                });
            _views = list;
            _viewsVersion = _version;
            return list;
        }

        public UnitStealth StealthOf(Entity unit) => EntityManager.GetComponentData<UnitStealth>(unit);

        public UnitStrategy StrategyOf(Entity unit) => EntityManager.GetComponentData<UnitStrategy>(unit);

        /// <summary>이 유닛이 이 팀에게 숲 은신으로 숨겨져 있는지.</summary>
        public bool IsHiddenFrom(Entity unit, byte team)
            => StealthOf(unit).IsHiddenFrom(EntityManager.GetComponentData<Team>(unit).Value, team);

        /// <summary>정찰대 자동 탐색을 켜고 끈다.</summary>
        public void SetAutoExplore(Entity unit, bool on)
        {
            if (!IsAlive(unit)) return;
            var s = StrategyOf(unit);
            if (s.AutoExplore == on) return;
            s.AutoExplore = on;
            EntityManager.SetComponentData(unit, s);
            Changed();
        }

        /// <summary>AI 가 지키라고 둔 요충지 위치를 정하거나(null 이면) 지운다.</summary>
        public void SetGarrison(Entity unit, float2? point)
        {
            if (!IsAlive(unit)) return;
            var s = StrategyOf(unit);
            if (s.HasGarrison == point.HasValue && (!point.HasValue || math.all(s.GarrisonPoint == point.Value))) return;
            s.HasGarrison = point.HasValue;
            s.GarrisonPoint = point ?? float2.zero;
            EntityManager.SetComponentData(unit, s);
            Changed();
        }

        /// <summary>지난 <see cref="ApplyHolds"/> 때 산성 목책 보너스를 붙인 유닛이 있었는지 (산성이 부서지면 한 번 더 돌아 지운다).</summary>
        bool _garrisonApplied;

        /// <summary>
        /// 주둔 팀을 정하고, 주둔 팀 유닛 중 반경 안 유닛에 주둔 보너스를 붙인다 (나머지는 지운다).
        /// 완성된 산성 목책 안의 같은 팀 유닛은 받는 피해 배율을 한 번 더 곱한다 (산성 수는 적어 유닛 × 산성).
        /// </summary>
        void ApplyHolds()
        {
            var holders = Strategic != null ? Strategic.Holders(Units()) : new int[0];
            StrategicHolders = holders;
            var garrisons = GarrisonBuildings();
            var counts = new int[garrisons.Count];
            var defenders = new int[garrisons.Count];
            var invaders = new int[garrisons.Count * MaxCaptureTeams];
            bool applied = false;
            using var positions = _viewUnits.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _viewUnits.ToComponentDataArray<Team>(Allocator.Temp);
            var strategies = _viewUnits.ToComponentDataArray<UnitStrategy>(Allocator.Temp);
            for (int i = 0; i < strategies.Length; i++)
            {
                var s = strategies[i];
                var held = Strategic?.HeldBy(positions[i].Value, teams[i].Value, holders);
                s.HeldPoint = held?.Index ?? -1;
                s.SightBonus = held?.SightBonus ?? 0f;
                float taken = held?.DamageTakenMultiplier ?? 1f;
                bool bonus = false;
                for (int k = 0; k < garrisons.Count; k++)
                {
                    var g = garrisons[k];
                    if (math.distancesq(g.Position, positions[i].Value) > g.Radius * g.Radius) continue;
                    if (g.Team != teams[i].Value)
                    {
                        if (teams[i].Value < MaxCaptureTeams) invaders[k * MaxCaptureTeams + teams[i].Value]++;
                        continue;
                    }
                    defenders[k]++;
                    if (bonus || counts[k] >= g.Garrison) continue;   // 주둔 수가 차면 더 받지 않는다, 겹친 산성은 한 번만
                    taken *= g.DamageTaken;
                    counts[k]++;
                    applied = true;
                    bonus = true;
                }
                s.DamageTakenMultiplier = taken;
                strategies[i] = s;
            }
            _viewUnits.CopyFromComponentDataArray(strategies);
            strategies.Dispose();
            _garrisonApplied = applied;
            _garrisonCounts.Clear();
            for (int k = 0; k < garrisons.Count; k++) _garrisonCounts[garrisons[k].Entity] = counts[k];
            if (garrisons.Count > 0) UpdateFortressControl(garrisons, defenders, invaders, HoldIntervalTicks * SimTime.TickSeconds);
            Changed();
        }

        /// <summary>
        /// 숲 은신 갱신 (시야 갱신과 같은 주기). 계산은 <see cref="ConcealmentJob"/>: 유닛 자료를 복사하지 않고 청크에서 바로 읽는다
        /// (전에는 8,000기를 통째로 복사해 관리 코드로 훑느라 이 틱만 약 5ms 튀었다, 2026-12-24).
        /// </summary>
        void UpdateConcealment(float elapsed)
        {
            if (_stealthUnits.IsEmpty) return;
            var em = EntityManager;
            // 다른 유닛 찾기(Lookup)는 시스템을 거쳐야 얻는다. 투사체 단계는 이미 위치·능력치를 읽는 시스템이다
            ref var state = ref World.Unmanaged.ResolveSystemStateRef(_systems[ProjectileSystemIndex]);
            // 칸마다 어느 팀 유닛·정찰대가 있는지 (숲 매복으로 숨는 보병이 수천이어도 적이 없는 칸은 비트만 보고 넘긴다)
            var cellTeams = new NativeArray<int>(_gridInfo.Cols * _gridInfo.Rows, Allocator.TempJob);
            var marked = new CellTeamsJob { Grid = _targetGrid, CoreOf = state.GetComponentLookup<UnitCore>(true), Cells = cellTeams }.Schedule();
            new ConcealmentJob
            {
                Positions = em.GetComponentTypeHandle<Position>(true),
                Teams = em.GetComponentTypeHandle<Team>(true),
                Cores = em.GetComponentTypeHandle<UnitCore>(true),
                Combats = em.GetComponentTypeHandle<UnitCombat>(true),
                Stealths = em.GetComponentTypeHandle<UnitStealth>(false),
                PositionOf = state.GetComponentLookup<Position>(true),
                CoreOf = state.GetComponentLookup<UnitCore>(true),
                Terrain = _grid, Grid = _targetGrid, GridInfo = _gridInfo, CellTeams = cellTeams, Elapsed = elapsed,
            }.ScheduleParallel(_stealthUnits, marked).Complete();
            cellTeams.Dispose();
            Changed();

        }
    }

    /// <summary>
    /// 칸마다 유닛이 있는 팀 비트 (아래 16비트)와 정찰대가 있는 팀 비트 (위 16비트). 건물·이번 틱에 죽은 유닛은 뺀다.
    /// 유닛 수에 비례하고, 한 스레드에서 격자를 한 번 훑는다.
    /// </summary>
    [BurstCompile]
    struct CellTeamsJob : IJob
    {
        [ReadOnly] public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
        [ReadOnly] public ComponentLookup<UnitCore> CoreOf;
        public NativeArray<int> Cells;

        public void Execute()
        {
            foreach (var kv in Grid)
            {
                var e = kv.Value;
                int key = kv.Key;
                if (e.IsBuilding || key < 0 || key >= Cells.Length || !CoreOf.HasComponent(e.Entity)) continue;
                int bit = 1 << (e.Team & 15);
                Cells[key] |= e.IsScout ? bit | (bit << 16) : bit;
            }
        }
    }

    /// <summary>
    /// 숲 은신 (정찰대 + 숲 매복 보병, <see cref="ForestStealth"/>): 숲에 멈춘 유닛만 숨기고, 숨은 유닛 둘레에서 보이는 거리 안의 적 팀을 "보는 팀"으로 표시한다.
    /// 주변 유닛은 대상 찾기 격자(8m)로 찾고 지금 위치로 거리를 잰다. 칸 팀 비트(<see cref="CellTeamsJob"/>)로 적이 없는 칸은 건너뛴다.
    /// 유닛마다 자기 상태만 쓰므로 순서와 상관없이 결과가 같다.
    /// </summary>
    [BurstCompile]
    struct ConcealmentJob : IJobChunk
    {
        [ReadOnly] public ComponentTypeHandle<Position> Positions;
        [ReadOnly] public ComponentTypeHandle<Team> Teams;
        [ReadOnly] public ComponentTypeHandle<UnitCore> Cores;
        [ReadOnly] public ComponentTypeHandle<UnitCombat> Combats;
        public ComponentTypeHandle<UnitStealth> Stealths;
        [ReadOnly] public ComponentLookup<Position> PositionOf;
        [ReadOnly] public ComponentLookup<UnitCore> CoreOf;
        [ReadOnly] public TerrainGrid Terrain;
        [ReadOnly] public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
        [ReadOnly] public NativeArray<int> CellTeams;
        public UnitGridInfo GridInfo;
        public float Elapsed;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            var positions = chunk.GetNativeArray(ref Positions);
            var teams = chunk.GetNativeArray(ref Teams);
            var cores = chunk.GetNativeArray(ref Cores);
            var combats = chunk.GetNativeArray(ref Combats);
            var stealths = chunk.GetNativeArray(ref Stealths);
            for (int i = 0; i < chunk.Count; i++)
            {
                var stats = cores[i].Stats;
                if (!ForestStealth.CanConceal(stats, cores[i].TypeId)) continue;
                var s = stealths[i];
                var pos = positions[i].Value;
                var c = combats[i];
                // 정찰대: 치고 1.5초 지나야 멈춘 시간을 잰다 (전과 같음). 보병: 멈춘 시간과 조용한 시간이 함께 흐른다 (ForestStealth.Concealed)
                bool still = math.distancesq(pos, s.CheckPosition) < 0.05f && c.Target == Entity.Null
                             && (!stats.IsScout || c.TimeSinceAttack >= ForestStealth.ConcealDelay);
                s.CheckPosition = pos;
                s.StillInForest = still && Terrain.InfoAt(pos).Type == TerrainType.Forest ? s.StillInForest + Elapsed : 0f;
                s.Concealed = ForestStealth.Concealed(stats, s.StillInForest, c.TimeSinceAttack, c.TimeSinceHit);
                s.AmbushLeft = s.Concealed ? (byte)ForestStealth.AmbushWindowChecks : (byte)math.max(0, s.AmbushLeft - 1);   // 측정용 (매복 덕)
                s.RevealedTo = s.Concealed ? TeamsNear(pos, teams[i].Value, stats) : 0;
                stealths[i] = s;
            }
        }

        int TeamsNear(float2 pos, byte own, in UnitStats hidden)
        {
            int mask = 0;
            float near = ForestStealth.RevealRangeFor(hidden, false), far = ForestStealth.RevealRangeFor(hidden, true);
            float reach = math.max(near, far) + 1f;
            int others = 0xFFFF & ~(1 << (own & 15));
            var c0 = GridInfo.CellOf(pos - reach);
            var c1 = GridInfo.CellOf(pos + reach);
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                {
                    int key = GridInfo.Key(new int2(x, y));
                    int bits = key >= 0 && key < CellTeams.Length ? CellTeams[key] : -1;
                    int enemies = bits & others & ~mask;   // 아직 못 찾은 적 팀
                    if (enemies == 0) continue;
                    // 여느 적이 볼 수 있는 거리보다 먼 칸이면 정찰대가 있는 팀만 본다
                    if (far > near && CellGap(x, y, pos) > near && ((bits >> 16) & others & ~mask) == 0) continue;
                    if (!Grid.TryGetFirstValue(key, out var e, out var it)) continue;
                    do
                    {
                        if (e.Team == own || e.IsBuilding || !CoreOf.HasComponent(e.Entity)) continue;   // 건물·이번 틱에 죽은 유닛 제외
                        float range = ForestStealth.RevealRangeFor(hidden, e.IsScout);
                        if (math.distancesq(PositionOf[e.Entity].Value, pos) <= range * range) mask |= 1 << (e.Team & 31);
                    } while (Grid.TryGetNextValue(out e, ref it));
                }
            return mask;
        }

        /// <summary>칸 (x, y) 에서 pos 까지 가장 가까운 거리 (칸 안이면 0).</summary>
        float CellGap(int x, int y, float2 pos)
        {
            var lo = new float2(x, y) * GridInfo.CellSize - GridInfo.Half;
            var d = math.max(math.max(lo - pos, pos - (lo + GridInfo.CellSize)), 0f);
            return math.length(d) - 1f;   // 지금 위치가 격자 사본에서 조금 움직였을 몫
        }
    }
}
