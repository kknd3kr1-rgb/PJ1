using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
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
        /// (목록은 새로 만들 뿐 고치지 않으므로, 돌면서 명령을 내려도 안전하다).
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
            var list = new List<UnitView>(entities.Length);
            for (int i = 0; i < entities.Length; i++)
                list.Add(new UnitView
                {
                    Entity = entities[i], Position = positions[i].Value, Team = teams[i].Value, Core = cores[i], Order = orders[i],
                    Combat = combats[i], Motion = motions[i], Stealth = stealths[i], Strategy = strategies[i],
                });
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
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
        /// 숲 은신 갱신 (시야 갱신과 같은 주기). 정찰대만 보고, 은신 중인 유닛 주변 <see cref="ForestStealth.RevealRange"/> 안의
        /// 적 팀을 "보는 팀"으로 표시한다. 주변 유닛은 대상 찾기 격자(8m)로 찾고 지금 위치로 거리를 잰다.
        /// </summary>
        void UpdateConcealment(float elapsed)
        {
            var em = EntityManager;
            using var entities = _stealthUnits.ToEntityArray(Allocator.Temp);
            using var positions = _stealthUnits.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _stealthUnits.ToComponentDataArray<Team>(Allocator.Temp);
            using var cores = _stealthUnits.ToComponentDataArray<UnitCore>(Allocator.Temp);
            using var combats = _stealthUnits.ToComponentDataArray<UnitCombat>(Allocator.Temp);
            var stealths = _stealthUnits.ToComponentDataArray<UnitStealth>(Allocator.Temp);
            bool any = false;
            for (int i = 0; i < entities.Length; i++)
            {
                if (!ForestStealth.CanConceal(cores[i].Stats)) continue;
                any = true;
                var s = stealths[i];
                var pos = positions[i].Value;
                bool still = math.distancesq(pos, s.CheckPosition) < 0.05f
                             && combats[i].Target == Entity.Null && combats[i].TimeSinceAttack >= ForestStealth.ConcealDelay;
                s.CheckPosition = pos;
                s.StillInForest = still && Terrain.TypeAt(pos) == TerrainType.Forest ? s.StillInForest + elapsed : 0f;
                s.Concealed = s.StillInForest >= ForestStealth.ConcealDelay;
                s.RevealedTo = 0;
                if (s.Concealed)
                {
                    float reach = ForestStealth.RevealRange + 1f;
                    var c0 = _gridInfo.CellOf(pos - reach);
                    var c1 = _gridInfo.CellOf(pos + reach);
                    for (int y = c0.y; y <= c1.y; y++)
                        for (int x = c0.x; x <= c1.x; x++)
                        {
                            if (!_targetGrid.TryGetFirstValue(_gridInfo.Key(new int2(x, y)), out var e, out var it)) continue;
                            do
                            {
                                if (e.Team == teams[i].Value || !IsAlive(e.Entity)) continue;
                                if (math.distance(em.GetComponentData<Position>(e.Entity).Value, pos) <= ForestStealth.RevealRange)
                                    s.RevealedTo |= 1 << (e.Team & 31);
                            } while (_targetGrid.TryGetNextValue(out e, ref it));
                        }
                }
                stealths[i] = s;
            }
            if (any)
            {
                _stealthUnits.CopyFromComponentDataArray(stealths);
                Changed();
            }
            stealths.Dispose();
        }
    }
}
