using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 플레이어가 아닌 팀의 기본 AI (core TeamAi 와 같은 규칙). 일정 주기마다 할 일 없는(대기) 유닛을 가장 가까운 적 무리로 공격 이동시킨다.
    /// · 유닛과 적을 큰 칸(<see cref="ClusterSize"/>)으로 묶어 대기 무리마다 가장 가까운 적 칸을 고른다 (모든 유닛 쌍을 보지 않음).
    /// · 같은 적 무리를 노리는 대기 무리는 한 번의 그룹 명령으로 묶는다.
    /// · 싸우는 중이거나 명령을 수행 중인 유닛은 건드리지 않는다.
    /// · 정찰: 대기 중인 정찰대 중 <see cref="MaxExplorers"/> 기까지 자동 탐색을 켠다. 본대가 <see cref="RecallArmySize"/> 기 아래로 줄면 불러들인다.
    /// · 정찰 차단: <see cref="HuntInterval"/> 마다 자기 군대 근처에 들어온 적 정찰대에 가장 빨리 닿는 유닛 <see cref="HuntersPerScout"/> 기를 붙인다.
    /// · 실제 게임 모드: <see cref="UseFog"/> (자기 시야·마지막 목격으로만 판단), <see cref="SeizeStrategicPoints"/> (아는 요충지 확보).
    /// · 부대 단위 운용 (2026-12-16): 부대에 든 병력은 부대째로만 명령한다. 부대원 절반 이상이 대기면 부대 전체가 대기 부대가 되고,
    ///   공격 이동은 부대마다 한 번, 요충지·산성 병력은 필요한 수가 찰 때까지 가까운 부대를 통째로 보낸다.
    ///   사령부 근처에서 편입을 기다리는 미지정 병력은 움직이지 않는다 (부대 밖 병력은 전처럼 유닛 단위).
    /// </summary>
    public sealed partial class TeamAi
    {
        public const float DefaultInterval = 5f;
        public const float ClusterSize = 64f;
        public const float HuntInterval = 1f;
        public const float HuntRadius = 40f;
        public const int HuntersPerScout = 2;
        public const int MaxExplorers = 6;
        public const int RecallArmySize = 20;
        public const int GarrisonSize = 20;
        public const int MaxGarrisons = 3;
        const int MaxHuntsPerThink = 6;

        readonly Battlefield _world;
        readonly float _interval;
        float _timer, _huntTimer;
        readonly Dictionary<Entity, (Entity Target, float2 Start)> _huntTargetOf = new Dictionary<Entity, (Entity, float2)>();
        readonly Dictionary<int, List<Entity>> _garrisonOrders = new Dictionary<int, List<Entity>>();
        VisionMap _vision;
        EnemySightings _sightings;

        public TeamAi(Battlefield world, byte team, float interval = DefaultInterval)
        {
            _world = world;
            Team = team;
            _interval = interval;
            // 팀마다 판단 시점을 조금씩 어긋나게 (여러 팀이 한 틱에 몰리지 않게)
            _timer = 0.5f + team * 0.37f;
            _huntTimer = SimPhase.HuntOffset(team);   // 정찰 사냥도 팀마다 다른 틱에 (순간 멈춤 줄이기, SimPhase.cs)
        }

        public byte Team { get; }

        /// <summary>실제 게임 모드: 맵이 안 보이고 자기 시야·마지막 목격으로만 판단한다.</summary>
        public bool UseFog { get; set; }

        /// <summary>실제 게임 모드: 아는 요충지를 확보·유지한다 (<see cref="Battlefield.Strategic"/> 이 있어야 함).</summary>
        public bool SeizeStrategicPoints { get; set; }

        /// <summary>이 AI 가 쓰는 적 마지막 목격 기록 (<see cref="UseFog"/> 일 때만).</summary>
        public EnemySightings Sightings => UseFog ? _sightings ??= new EnemySightings(_world, Vision) : null;

        VisionMap Vision => UseFog ? _vision ??= _world.VisionOf(Team) : null;

        /// <summary>이 AI 가 이 적 유닛을 지금 아는지: 숲에 숨지 않았고, 안개 모드면 자기 시야 안.</summary>
        public bool Knows(in UnitView enemy) => !enemy.IsHiddenFrom(Team) && (Vision == null || Vision.IsVisible(enemy.Position));

        public bool Knows(Entity enemy) => Knows(ViewOf(enemy));

        UnitView ViewOf(Entity unit)
        {
            foreach (var u in _world.UnitsThisTick()) if (u.Entity == unit) return u;   // Knows 에만 쓴다 (위치·은신)
            throw new ArgumentException("살아 있는 유닛이 아님");
        }

        public int GarrisonUnitsSent { get; private set; }
        public int KnownEnemyGroups { get; private set; }
        public int OrdersIssued { get; private set; }
        public int UnitsOrdered { get; private set; }
        public int Thinks { get; private set; }
        public int HuntersSent { get; private set; }
        public int ScoutsSent { get; private set; }

        /// <summary>일꾼은 AI 가 싸우러 보내지 않는다 (짓는 중인 건물로 보내는 것은 <see cref="ManageEconomy"/>).</summary>
        public static bool IsWorker(in UnitView u) => u.Core.TypeId == UnitCatalog.Worker.Id || u.Core.TypeId == SupplyCartRules.TypeId   // 보급 수레도 싸우지 않는다
               || SiegeRules.IsSiege(u.Core.TypeId);   // 공성 병기는 따로 보낸다 (TeamAiSiege.cs)

        /// <summary>대기 유닛: 공격 대상도, 이동·공격 이동·순찰 명령도 없음. 자동 탐색 중인 정찰대와 일꾼은 제외.</summary>
        public static bool IsIdle(in UnitView u)
            => !IsWorker(u) && !u.Strategy.AutoExplore && u.Combat.Target == Entity.Null && !u.HasMoveOrder && !u.Order.Patrolling;

        /// <summary>대기 유닛인지 (지금 상태로).</summary>
        public static bool IsIdle(Battlefield world, Entity unit)
        {
            if (!world.IsAlive(unit) || world.TypeOf(unit)?.Id == UnitCatalog.Worker.Id || world.IsSupplyCart(unit) || world.IsSiege(unit)) return false;
            var order = world.OrderOf(unit);
            return !world.StrategyOf(unit).AutoExplore && world.TargetOf(unit) == Entity.Null
                   && order.Kind == OrderKind.None && !order.Patrolling;
        }

        /// <summary>게임 시간 dt 만큼 진행. 주기가 되면 판단한다.</summary>
        public void Update(float dt)
        {
            Sightings?.Update(dt);
            WatchHomeHits(dt);   // 본진에서 맞으면 시야 밖 적도 알고 판단을 앞당긴다 (TeamAiDefense.cs)
            _huntTimer -= dt;
            if (_huntTimer <= 0f)
            {
                _huntTimer += HuntInterval;
                if (_homes.Count > 0) WatchHomeSeen(_world.UnitsThisTick());   // 위치·은신만 본다
                StrikeFromHill();   // 언덕에서 기다리던 근접 병력 (TeamAiGround.cs)
                if (HuntsScouts) HuntScouts();
            }
            _timer -= dt;
            if (_timer > 0f) return;
            _timer += _interval;
            Think();
        }

        int Cols => Math.Max(1, (int)MathF.Ceiling(2f * _world.Terrain.HalfWidth / ClusterSize));
        int Rows => Math.Max(1, (int)MathF.Ceiling(2f * _world.Terrain.HalfHeight / ClusterSize));

        int2 ClusterOf(float2 p)
            => new int2(Math.Clamp((int)((p.x + _world.Terrain.HalfWidth) / ClusterSize), 0, Cols - 1),
                        Math.Clamp((int)((p.y + _world.Terrain.HalfHeight) / ClusterSize), 0, Rows - 1));

        /// <summary>
        /// 자기 군대 근처의 적 정찰대를 잡는다. 유닛을 <see cref="ClusterSize"/> 칸으로 묶고,
        /// 적 정찰대마다 자기 칸과 이웃 칸의 유닛만 본다. 이미 사냥 중인 정찰대에는 다시 붙이지 않는다.
        /// </summary>
        public void HuntScouts()
        {
            int cols = Cols, rows = Rows;
            var units = _world.Units();
            List<UnitView> enemyScouts = null;
            foreach (var u in units)
                if (u.Team != Team && u.Stats.IsScout && Knows(u)) (enemyScouts ??= new List<UnitView>()).Add(u);

            // 끝난 사냥은 지우고, 출발점에서 너무 멀어진 사냥꾼은 멈춘다 (빠른 정찰대를 끝없이 쫓지 않게)
            List<Entity> giveUp = null;
            foreach (var hunter in _huntTargetOf.Keys.ToList())
            {
                var (target, start) = _huntTargetOf[hunter];
                if (!_world.IsAlive(hunter) || _world.TargetOf(hunter) != target || !_world.IsAlive(target))
                    _huntTargetOf.Remove(hunter);
                else if (math.distance(_world.PositionOf(hunter), start) > HuntRadius * 2f)
                {
                    (giveUp ??= new List<Entity>()).Add(hunter);
                    _huntTargetOf.Remove(hunter);
                }
            }
            if (giveUp != null) _world.Stop(giveUp);
            if (enemyScouts == null) return;

            var ownCells = new Dictionary<int, List<int>>();   // 칸 → units 안 번호 (유닛 사본은 408바이트라 옮겨 담지 않는다)
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.Team != Team) continue;
                var c = ClusterOf(u.Position);
                int cell = c.y * cols + c.x;
                if (!ownCells.TryGetValue(cell, out var own)) ownCells[cell] = own = new List<int>();
                own.Add(i);
            }

            var hunted = new HashSet<Entity>(_huntTargetOf.Values.Select(v => v.Target));
            int hunts = 0;
            float r2 = HuntRadius * HuntRadius;
            foreach (var scout in enemyScouts.OrderBy(s => s.Id))
            {
                if (hunts >= MaxHuntsPerThink) break;
                if (hunted.Contains(scout.Entity)) continue;
                var sc = ClusterOf(scout.Position);

                // 근처 자기 유닛 중 "닿는 시간"이 짧은 순. 대기 유닛과 탐색 중인 자기 정찰대만 쓴다
                var near = new List<(UnitView U, float Time)>();
                bool inTerritory = false;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = sc.x + dx, ny = sc.y + dy;
                        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                        if (!ownCells.TryGetValue(ny * cols + nx, out var own)) continue;
                        foreach (int i in own)
                        {
                            var u = units[i];
                            float d2 = math.distancesq(u.Position, scout.Position);
                            if (d2 > r2 * 4f) continue;
                            if (d2 <= r2 && !u.Strategy.AutoExplore) inTerritory = true;
                            if (!(IsIdle(u) || u.Strategy.AutoExplore) || u.Combat.Target != Entity.Null || _huntTargetOf.ContainsKey(u.Entity) || _sentries.ContainsKey(u.Entity)) continue;
                            near.Add((u, math.sqrt(d2) / math.max(u.Stats.MoveSpeed, 0.5f)));
                        }
                    }
                if (!inTerritory || near.Count == 0) continue;

                var hunters = near.OrderBy(n => n.Time).ThenBy(n => n.U.Id).Take(HuntersPerScout).Select(n => n.U.Entity).ToList();
                // 가장 빨리 닿는 유닛이 정찰대원이면 그 정찰대가 통째로 쫓는다 (정찰대는 팀 단위로 움직인다, 설계 9장)
                if (_world.ScoutsOf(Team).TeamOf(hunters[0]) is ScoutTeam scoutTeam)
                    hunters = scoutTeam.Units.Where(m => _world.IsAlive(m) && _world.TargetOf(m) == Entity.Null && !_huntTargetOf.ContainsKey(m)).ToList();
                foreach (var h in hunters)
                {
                    _world.SetAutoExplore(h, false);
                    _huntTargetOf[h] = (scout.Entity, _world.PositionOf(h));
                }
                _world.IssueAttack(hunters, scout.Entity);
                HuntersSent += hunters.Count;
                hunted.Add(scout.Entity);
                hunts++;
            }
        }

        /// <summary>바로 한 번 판단한다.</summary>
        public void Think()
        {
            Thinks++;
            ManageEconomy();   // 경제가 있는 팀만: 건설·훈련 (TeamAiEconomy.cs)
            UpdateKnownBuildings();
            FindSkippedForts();   // 공성 병기가 없으면 적 성은 노리지 않는다 (TeamAiFort.cs)
            RetreatBrokenSquads();   // 13-16 (TeamAiRetreat.cs)
            ReleaseBeatenHolds(_world.Units());   // 어려움: 맞기만 하는 지키기 풀기 (TeamAiHold.cs)
            int gather = ManageRally();   // 가. 집결 부대 (TeamAiRally.cs)
            int cols = Cols;
            int CellOf(float2 p)
            {
                var c = ClusterOf(p);
                return c.y * cols + c.x;
            }

            Sightings?.Refresh();
            var enemyCells = new Dictionary<int, (float2 Sum, int Count)>();
            var enemyScoutCells = new Dictionary<int, (float2 Sum, int Count)>();
            _enemyGround.Clear();
            _groundHeld = false;
            var units = _world.Units();
            int army = 0, explorers = 0;
            foreach (var u in units)
            {
                if (u.Team != Team) continue;
                if (!u.Stats.IsScout && !IsWorker(u)) army++;
                if (u.Strategy.AutoExplore || _forwardScouts.ContainsKey(u.Entity)) explorers++;   // 앞 정찰(13-17)도 정찰 수에 든다
            }
            bool hasArmy = army >= RecallArmySize;
            if (!hasArmy) _forwardScouts.Clear();   // 본대가 거의 없으면 앞 정찰도 싸우러 간다
            var idle = new List<UnitView>();
            var scoutRoster = _world.ScoutsOf(Team);

            foreach (var unit in units)
            {
                if (unit.Team != Team)
                {
                    if (!Knows(unit) || InSkippedFort(unit.Position)) continue;   // 안개 모드: 못 본 적은 모른다. 닫힌 성 안의 적은 노리지 않는다
                    // 본대는 적 본대를 노린다 (빠른 정찰대 쫓기는 HuntScouts 몫). 적이 정찰대만 남으면 그때 노린다.
                    var cells = unit.Stats.IsScout ? enemyScoutCells : enemyCells;
                    int cell = EnemyKey(CellOf(unit.Position), unit.Team);   // 팀마다 따로 (TeamAiFfa.cs)
                    cells.TryGetValue(cell, out var e);
                    cells[cell] = (e.Sum + unit.Position, e.Count + 1);
                    if (!unit.Stats.IsScout) NoteEnemyGround(cell, unit.Position);   // 어려움: 적이 선 땅 (TeamAiGround.cs)
                }
                else if (_forwardScouts.ContainsKey(unit.Entity))
                {
                    // 앞 정찰 (13-17): ManageForwardScouts 가 따로 움직인다
                }
                else if (scoutRoster.TeamOf(unit.Entity) is ScoutTeam scoutTeam)
                {
                    // 정찰대 편성 (2026-12-17): 정찰대는 팀째로 자동 탐색한다. 본대가 없어도 (본 게임 시작) 정찰은 한다
                    if (!unit.Strategy.AutoExplore && IsIdle(unit))
                    {
                        foreach (var m in scoutTeam.Units)
                            if (_world.IsAlive(m) && !_forwardScouts.ContainsKey(m)) _world.SetAutoExplore(m, true);
                        ScoutsSent++;
                    }
                }
                else if (unit.Strategy.AutoExplore && !hasArmy)
                {
                    // 본대가 거의 없으면 정찰을 그만두고 정찰대도 싸우러 간다
                    _world.SetAutoExplore(unit.Entity, false);
                    _world.Stop(new[] { unit.Entity });
                }
                else if (IsIdle(unit) && ScoutExplorer.CanExplore(unit.Stats) && hasArmy && explorers < MaxExplorers)
                {
                    explorers++;
                    _world.SetAutoExplore(unit.Entity, true);   // 정찰대는 싸우러 보내지 않고 맵을 돌게 한다
                    ScoutsSent++;
                }
                else if (IsIdle(unit))
                {
                    idle.Add(unit);
                }
            }

            KeepWholeSquads(idle, units);

            // 안개 모드: 지금은 안 보이지만 마지막으로 본 적 무리도 노린다
            if (Sightings is EnemySightings sightings)
                foreach (var s in sightings.All)
                {
                    if (!sightings.IsStale(s) || InSkippedFort(s.Position)) continue;
                    int cell = EnemyKey(CellOf(s.Position), s.Team);
                    enemyCells.TryGetValue(cell, out var e);
                    enemyCells[cell] = (e.Sum + s.Position * s.Count, e.Count + s.Count);
                }
            if (Finishing(army, units))   // 마무리 공격: 넉넉히 이기고 있으면 본 적 있는 적 건물로 (TeamAiFinish.cs)
            {
                var buildings = new Dictionary<int, (float2 Sum, int Count)>();
                AddKnownBuildingTargets(buildings, CellOf);
                if (buildings.Count > 0) { enemyCells = buildings; FinishTargets++; }
            }
            if (enemyCells.Count == 0)
                foreach (var kv in enemyScoutCells) enemyCells[kv.Key] = kv.Value;
            if (enemyCells.Count == 0) AddKnownBuildingTargets(enemyCells, CellOf);   // 아는 적 유닛이 없으면 본 적 있는 적 건물
            KnownEnemyGroups = enemyCells.Count;

            // 본진 파수: 조용할 때 네 자리를 채운다 (TeamAiSentry.cs)
            UpdateHomes();
            WatchHomeSeen(units);
            ManageSentries(idle, units, army);

            // 본진 방어: 사령부 근처에 적이 오면 주둔보다 먼저 막는다 (TeamAiDefense.cs)
            DefendHome(idle, units);
            StrikeFromHill();
            if (gather >= 0) idle.RemoveAll(u => _world.SquadsOf(Team).SquadOf(u.Entity) == gather);   // 모이는 중인 부대는 본진 방어에만 쓴다

            // 산성: 자기 산성 지키기·성문 열린 적 산성 점령 (요충지보다 먼저, TeamAiEconomy.cs)
            ManageFortresses(idle, units);

            var homeGuard = TakeHomeGuard(idle);   // 본진 몫 한 부대는 주둔에 쓰지 않는다 (TeamAiHomeGuard.cs)

            // 실제 게임 모드: 요충지를 먼저 확보하고, 그 자리 병력은 남겨 둔다
            // 단계 전진(13-17): 바깥 전선 저장소에도 수비대를 남긴다 (요충지 주둔과 같은 표시)
            var garrison = new Dictionary<Entity, float2>();
            UpdateGarrisonRelease(army, units);   // 넉넉히 이기면 수비대 절반 (TeamAiFinish.cs, 기본 켬)
            if (SeizeStrategicPoints && _world.Strategic != null && hasArmy)
                AssignGarrisons(_world.Strategic, idle, units, garrison, GarrisonPosts(army));
            if (Advances && hasArmy)
                GuardFrontStorehouses(idle, units, garrison, GuardPosts(army, garrison.Count));
            foreach (var s in _sentries) garrison[s.Key] = _world.PositionOf(s.Key);   // 주둔 표시: 시야 밖까지 쫓아가지 않는다
            if (SeizeStrategicPoints || Advances || SentriesSent > 0)
                foreach (var u in units)   // 본대가 줄면 주둔을 풀어 남은 적을 끝까지 찾게 한다
                {
                    if (u.Team != Team) continue;
                    float2? want = garrison.TryGetValue(u.Entity, out var point) ? point : (float2?)null;
                    // 바뀐 유닛만 (순간 멈춤 줄이기): 이 판단에서 주둔을 바꾸는 곳은 여기뿐이라 사본의 값이 지금 값과 같다
                    if (Battlefield.SimShortcuts && u.Strategy.HasGarrison == want.HasValue && (!want.HasValue || math.all(u.Strategy.GarrisonPoint == want.Value))) continue;
                    _world.SetGarrison(u.Entity, want);
                }
            ReturnHomeGuard(homeGuard, idle, garrison);

            var roster = _world.SquadsOf(Team);
            var idleCells = new Dictionary<int, List<UnitView>>();   // 부대 밖 유닛은 칸별, 부대는 부대별 (키 -1 - 부대 번호)
            foreach (var unit in idle)
            {
                int cell = roster.SquadOf(unit.Entity) is int squad ? -1 - squad : CellOf(unit.Position);
                if (!idleCells.TryGetValue(cell, out var list)) idleCells[cell] = list = new List<UnitView>();
                list.Add(unit);
            }
            bool defending = Outnumbered(army, units);   // 어려움: 병력이 모자라면 본진 근처 적만 막는다 (TeamAiDifficulty.cs)
            if (defending) KeepOnlyNearHome(enemyCells);
            if (enemyCells.Count == 0 || HoldsArmy(army))   // 경제가 있으면 본대가 모일 때까지 집에서 기다린다
            {
                EndAdvance(false);
                EndGroundWait();
                if (hasArmy) ManageForwardScouts(units);
                return;
            }

            // 단계 전진 (13-17, TeamAiAdvance.cs): 보급망에서 먼 적에게는 보급망 끝까지만 나간다
            var sources = _world.SupplySourcesOf(Team);
            bool advancing = !defending && AdvanceAllowed(sources);
            bool held = false;

            var ordersByTarget = new Dictionary<int, List<Entity>>();
            var sentSquads = new HashSet<int>();   // 이번 판단에 나가거나 자리를 지킨 부대: 공성 병기 호위로 센다 (TeamAiSiege.cs)
            var squadsByTarget = new Dictionary<int, int>();   // 어려움: 같은 적을 치는 부대 순서 (TeamAiFlank.cs)
            // 칸 번호 순으로 처리해 결과가 항상 같게
            foreach (int cell in idleCells.Keys.OrderBy(k => k))
            {
                var group = idleCells[cell];
                var center = float2.zero;
                foreach (var u in group) center += u.Position;
                center /= group.Count;

                int bestCell = -1;
                float best = float.MaxValue;
                foreach (var kv in enemyCells)
                {
                    float d = math.distancesq(center, kv.Value.Sum / kv.Value.Count);
                    if (d < best || (d == best && kv.Key < bestCell))
                    {
                        best = d;
                        bestCell = kv.Key;
                    }
                }
                var targetAt = enemyCells[bestCell].Sum / enemyCells[bestCell].Count;
                if (WaitingHillFor(targetAt) is float2 hill)   // 어려움: 본진 언덕에서 기다리는 동안에는 남는 부대도 적에게 가지 않고 언덕에 모인다 (TeamAiGround.cs)
                {
                    if (cell < 0) AttackInFormation(roster.Squads[-1 - cell], group, hill);
                    else _world.IssueAttackMove(group.Select(u => u.Entity).ToList(), hill);
                    SentToHill(group);
                    OrdersIssued++;
                    UnitsOrdered += group.Count;
                    continue;
                }
                if (cell < 0)   // 부대는 부대마다 한 번 명령한다
                {
                    var enemyAt = targetAt;
                    var ground = defending ? AttackGround.Even : GroundTo(center, enemyAt, bestCell);   // 어려움: 적이 높은 곳·물 건너·물속인지 (TeamAiGround.cs)
                    var supply = defending || ground == AttackGround.Wet ? null : SupplyTarget(center, math.sqrt(best));
                    // 나. 첫 공격 비교: 모자라면 단계 전진과 같은 자리(보급망 끝)에서 다음 부대를 기다린다 (TeamAiRally.cs)
                    if (!defending && supply == null && HoldsFirstAttack(center, enemyAt, idle, enemyCells, bestCell, ground))
                    {
                        if (FirstAttackHoldSpot(sources, enemyAt) is float2 hold && HoldSpot(hold, out bool high) is var spot   // 어려움: 높은 칸 (TeamAiHighGround.cs)
                            && WaitsClear(ground, spot, enemyAt) && math.distancesq(center, spot) > FirstAttackGatherRadius * FirstAttackGatherRadius * 0.25f)
                        {
                            AttackInFormation(roster.Squads[-1 - cell], group, spot);
                            sentSquads.Add(-1 - cell);
                            if (high) HighHolds++;
                            OrdersIssued++;
                            UnitsOrdered += group.Count;
                        }
                        else { HoldHere(group, center); sentSquads.Add(-1 - cell); }   // 첫 공격 자리에서 기다리는 부대도 호위. 어려움: 높은 자리에 닿은 원거리 부대는 지킨다 (TeamAiHold.cs)
                        continue;
                    }
                    if (Economy != null && !defending) HasAttacked = true;
                    if (ground == AttackGround.Wet) WetStrikes++;
                    var goal = supply ?? enemyAt;
                    bool stepped = false;
                    if (advancing && ground != AttackGround.Wet)
                    {
                        var step = AdvanceGoal(sources, goal, center);
                        stepped = math.any(step != goal);
                        held |= stepped;
                        goal = step;
                    }
                    // 어려움: 단계 전진 자리(높은 칸)에 닿은 부대는 지키기를 켜고, 지키는 부대에는 같은 자리로 다시 명령하지 않는다 (TeamAiHold.cs)
                    if (stepped && math.distancesq(center, goal) <= AdvanceHoldRadius * AdvanceHoldRadius && HoldHere(group, center)) { sentSquads.Add(-1 - cell); continue; }
                    // 어려움: 적이 높은 곳이나 물 건너에 있고 병력이 모자라면 보급망 끝에서 더 모은다. 이미 가까우면 등을 돌리지 않고 그 자리에서 (TeamAiGround.cs)
                    if (!defending && supply == null && !stepped && HoldsBadGround(ground, center, enemyAt, idle, enemyCells, bestCell))
                    {
                        if (math.distancesq(center, enemyAt) > FirstAttackRadius * FirstAttackRadius
                            && FirstAttackHoldSpot(sources, enemyAt) is float2 back && HoldSpot(back, out bool backHigh) is var backSpot
                            && WaitsClear(ground, backSpot, enemyAt) && math.distancesq(center, backSpot) > FirstAttackGatherRadius * FirstAttackGatherRadius * 0.25f)
                        {
                            AttackInFormation(roster.Squads[-1 - cell], group, backSpot);
                            sentSquads.Add(-1 - cell);
                            if (backHigh) HighHolds++;
                            OrdersIssued++;
                            UnitsOrdered += group.Count;
                        }
                        else { HoldHere(group, center); sentSquads.Add(-1 - cell); }
                        continue;
                    }
                    if (HardLike && !defending && supply == null && !stepped)
                    {
                        squadsByTarget.TryGetValue(bestCell, out int order);
                        squadsByTarget[bestCell] = order + 1;
                        if (FlankPoint(_world.Terrain, center, enemyAt, FlankSide(order)) is float2 side)
                        {
                            goal = side;
                            FlanksIssued++;
                        }
                    }
                    AttackInFormation(roster.Squads[-1 - cell], group, goal);   // 구성에 맞는 진형으로 (TeamAiFormation.cs)
                    sentSquads.Add(-1 - cell);
                    OrdersIssued++;
                    UnitsOrdered += group.Count;
                    continue;
                }
                if (Economy != null && !defending) HasAttacked = true;
                if (!ordersByTarget.TryGetValue(bestCell, out var ids)) ordersByTarget[bestCell] = ids = new List<Entity>();
                foreach (var u in group) ids.Add(u.Entity);
            }

            foreach (int target in ordersByTarget.Keys.OrderBy(k => k))
            {
                var ids = ordersByTarget[target];
                var e = enemyCells[target];
                var at = e.Sum / e.Count;
                if (advancing)
                {
                    var from = float2.zero;
                    foreach (var id in ids) from += _world.PositionOf(id) / ids.Count;
                    var step = AdvanceGoal(sources, at, from);
                    held |= math.any(step != at);
                    at = step;
                }
                _world.IssueAttackMove(ids, at);
                OrdersIssued++;
                UnitsOrdered += ids.Count;
            }
            if (idleCells.Count > 0) EndGroundWait();
            if (!defending) SendSiege(units, roster, sentSquads);   // 본대 명령 뒤: 이번에 나간 부대도 호위로 센다 (TeamAiSiege.cs)
            if (idleCells.Count > 0) EndAdvance(held);   // 대기 부대가 없던 판단(모두 가는 중)은 기다림 시계를 그대로 둔다
            if (hasArmy) ManageForwardScouts(units);
        }

        /// <summary>
        /// 이번에 지킬 요충지 수: 경제가 있으면 공격에 쓸 병력(<see cref="ArmyToAttack"/>)을 먼저 남기고 <see cref="GarrisonSize"/> 기마다 한 곳
        /// (2026-12-25, 전에는 병력 20기가 되는 순간 모두 한 곳에 묶였다).
        /// </summary>
        int GarrisonPosts(int army) => Economy == null ? MaxGarrisons : math.clamp((army - ArmyToAttack) / GarrisonSize, 0, MaxGarrisons);

        /// <summary>
        /// 주둔 표시를 이어 갈 유닛 (사용자 결정 2026-12-26 "싸운 부대가 온 맵으로 쫓아감 → 28m 제한 + 제자리로 돌아오기"):
        /// 이 자리(point)의 주둔 표시가 이미 있고, 자리에서 <see cref="SquadRules.ReturnDistance"/>(40m) 안이거나 원래 자리로 돌아오는 중이면
        /// 자리 반경(요충지 16m·저장소 보급 반경) 밖으로 싸우러 나가 있어도 주둔 병력으로 센다 — 다음 판단에서 표시가 풀려 병력을 또 보내지 않게.
        /// </summary>
        public static bool KeepsGarrison(in UnitStrategy strategy, in UnitOrder order, float2 position, float2 point)
            => strategy.HasGarrison && math.distancesq(strategy.GarrisonPoint, point) < 0.01f
               && (order.Returning || math.distancesq(position, point) <= SquadRules.ReturnDistance * SquadRules.ReturnDistance);

        /// <summary>
        /// 아는 요충지 중 확보할 곳을 고르고(자기 본대 중심에서 가까운 순, 고지는 단계만큼 우대), 모자란 주둔 병력을
        /// 가까운 대기 유닛으로 채운다. 이미 그 자리에 있는 대기 유닛은 주둔 병력으로 남기고 idle 에서 뺀다.
        /// </summary>
        void AssignGarrisons(StrategicPoints strategic, List<UnitView> idle, IReadOnlyList<UnitView> units, Dictionary<Entity, float2> garrison, int posts)
        {
            var own = units.Where(u => u.Team == Team).ToList();
            var armyUnits = own.Where(u => !u.Stats.IsScout).ToList();
            if (armyUnits.Count == 0) return;
            var center = float2.zero;
            foreach (var u in armyUnits) center += u.Position;
            center /= armyUnits.Count;

            var known = strategic.Points
                .Where(p => Vision == null || StrategicPoints.IsDiscovered(Vision, p))
                .OrderBy(p => math.distance(center, p.Position) - (p.Kind == StrategicKind.HighGround ? p.Value * 20f : 40f))
                .ThenBy(p => p.Index)
                .Take(posts)
                .ToList();
            float r2 = StrategicPoints.HoldRadius * StrategicPoints.HoldRadius;
            var idleSet = new HashSet<Entity>(idle.Select(u => u.Entity));
            // garrison: 이번에 고른 요충지 병력만 넣는다 (표시는 Think 에서 한 번에)

            foreach (var p in known)
            {
                // 이미 있는 병력과 가는 중인 병력
                // 자리 반경 안 + 싸우러 나갔어도 40m 안이거나 돌아오는 중인 주둔 병력 (KeepsGarrison)
                var here = own.Where(u => !u.Stats.IsScout && !u.Order.Joining && !_defending.Contains(u.Entity)
                                          && (math.distancesq(u.Position, p.Position) <= r2 || KeepsGarrison(u.Strategy, u.Order, u.Position, p.Position)))
                              .OrderBy(u => math.distancesq(u.Position, p.Position)).ThenBy(u => u.Id).Take(GarrisonSizeNow).ToList();
                foreach (var u in here)
                {
                    garrison[u.Entity] = p.Position;
                    idleSet.Remove(u.Entity);   // 자리 밖에서 쉬는 주둔 병력을 공격에 끌어 쓰지 않게 (돌아오기는 유닛 규칙이)
                }
                int present = here.Count;
                if (!_garrisonOrders.TryGetValue(p.Index, out var sent)) _garrisonOrders[p.Index] = sent = new List<Entity>();
                sent.RemoveAll(id => !_world.IsAlive(id)
                                     || (_world.OrderOf(id).Kind == OrderKind.None && _world.TargetOf(id) == Entity.Null)
                                     || math.distancesq(_world.PositionOf(id), p.Position) <= r2);
                foreach (var id in sent)
                {
                    garrison[id] = p.Position;
                    idleSet.Remove(id);   // 떼어 보낸 병력은 본대가 대기여도 가던 길을 간다
                }

                // 그 자리에 있는 대기 유닛은 주둔 병력으로 남긴다
                int kept = 0;
                foreach (var u in idle.Where(u => idleSet.Contains(u.Entity) && math.distancesq(u.Position, p.Position) <= r2).ToList())
                {
                    if (kept >= GarrisonSizeNow) break;
                    idleSet.Remove(u.Entity);
                    kept++;
                }

                int need = GarrisonSizeNow - present - sent.Count;
                if (need <= 0) continue;
                var go = TakeWholeSquads(idle.Where(u => !u.Stats.IsScout && !u.Strategy.HasGarrison).OrderBy(u => math.distancesq(u.Position, p.Position)).ThenBy(u => u.Id),
                    need, idleSet, idle, split: true);   // 큰 부대에서는 필요한 수만 떼어 보낸다. 다른 자리를 지키는 병력은 빼 오지 않는다
                if (go.Count == 0) continue;
                foreach (var u in go)
                {
                    idleSet.Remove(u.Entity);
                    garrison[u.Entity] = p.Position;
                }
                _world.IssueAttackMove(go.Select(u => u.Entity).ToList(), p.Position);
                sent.AddRange(go.Select(u => u.Entity));
                GarrisonUnitsSent += go.Count;
                OrdersIssued++;
            }
            idle.RemoveAll(u => !idleSet.Contains(u.Entity));
        }

        /// <summary>
        /// 부대 단위 운용: 대기 목록을 부대째로 맞춘다. 부대원 절반 이상이 대기인 부대는 (자동 탐색·정찰대 사냥 중이 아닌) 부대원 모두를 넣고,
        /// 아니면 부대원 모두를 뺀다. 사령부 근처에서 편입을 기다리는 미지정 병력도 뺀다.
        /// </summary>
        void KeepWholeSquads(List<UnitView> idle, IReadOnlyList<UnitView> units)
        {
            var roster = _world.SquadsOf(Team);
            var idleSet = new HashSet<Entity>(idle.Select(u => u.Entity));
            var mine = new Dictionary<Entity, int>();   // units 안 번호
            for (int i = 0; i < units.Count; i++)
                if (units[i].Team == Team) mine[units[i].Entity] = i;
            var result = new List<UnitView>();
            var seen = new HashSet<int>();
            foreach (var u in idle)
            {
                if (roster.SquadOf(u.Entity) is int s)
                {
                    if (!seen.Add(s) || IsResting(roster.Squads[s])) continue;   // 후퇴한 부대는 잠시 쉰다
                    var members = roster.Squads[s].Units.Where(mine.ContainsKey).Select(e => units[mine[e]]).Where(m => !m.Order.Joining && !_sentries.ContainsKey(m.Entity)).ToList();   // 부대로 가는 중인 병력은 닿은 뒤에
                    var main = members.Where(m => !m.Strategy.HasGarrison).ToList();   // 떼어 보낸 주둔 병력은 빼고 본대로 정한다
                    if (main.Count == 0) main = members;
                    if (main.Count(m => idleSet.Contains(m.Entity)) * 2 < main.Count) continue;   // 부대 대부분이 싸우거나 가는 중
                    result.AddRange(members.Where(m => !IsWorker(m) && !m.Strategy.AutoExplore && !_huntTargetOf.ContainsKey(m.Entity)));
                }
                else if (!_sentries.ContainsKey(u.Entity) && !_world.NearHome(Team, u.Position)) result.Add(u);
            }
            idle.Clear();
            idle.AddRange(result);
        }

        /// <summary>
        /// 가까운 순 후보에서 need 기 이상이 될 때까지 부대째로 뽑는다 (부대 밖 유닛은 한 기씩). 뽑은 유닛은 idleSet 에서 뺀다.
        /// split (지키기, 사용자 결정 2026-12-26): 필요한 수를 떼고도 <see cref="ArmyToAttack"/> 기 이상 남는 부대에서는 가까운 순으로 필요한 수만 뽑는다
        /// (100기 부대가 8기 자리에 통째로 묶이지 않게). 떼어 낸 병력도 원래 부대에 그대로 들어 있어, 주둔이 풀리면 본대와 다시 움직인다.
        /// </summary>
        List<UnitView> TakeWholeSquads(IEnumerable<UnitView> ordered, int need, HashSet<Entity> idleSet, List<UnitView> idle, bool split = false)
        {
            var splitting = new HashSet<int>();
            var roster = _world.SquadsOf(Team);
            var picked = new List<UnitView>();
            foreach (var u in ordered)
            {
                if (picked.Count >= need) break;
                if (!idleSet.Contains(u.Entity)) continue;
                if (roster.SquadOf(u.Entity) is int s && !splitting.Contains(s))
                {
                    var mates = idle.Where(m => idleSet.Contains(m.Entity) && roster.SquadOf(m.Entity) == s
                                                && (!split || m.Strategy.HasGarrison == u.Strategy.HasGarrison)).ToList();
                    if (split && mates.Count - (need - picked.Count) >= ArmyToAttack)
                    {
                        splitting.Add(s);
                        mates = new List<UnitView> { u };
                    }
                    foreach (var m in mates)
                    {
                        picked.Add(m);
                        idleSet.Remove(m.Entity);
                    }
                }
                else
                {
                    picked.Add(u);
                    idleSet.Remove(u.Entity);
                }
            }
            return picked;
        }
    }
}
