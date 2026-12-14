using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 게임 규칙 전체 상태. 엔진은 매 프레임 <see cref="Tick"/> 을 호출하고
/// 결과를 읽어 화면에 그리기만 한다.
///
/// 수천 유닛 대응:
///  · 근처 유닛 질의는 공간 격자(<see cref="SpatialGrid"/>)로 한다 (모든 쌍 비교 없음)
///  · 이동 명령은 흐름장(<see cref="FlowField"/>) 하나를 그룹이 공유한다
///  · 추격 A* 는 틱당 횟수를 제한하고, 직선으로 갈 수 있으면 쓰지 않는다
///
/// 갱신 순서가 승패에 영향을 주지 않도록:
///  · 다른 유닛의 위치는 틱 시작 시점 값(TickStartPosition)으로만 본다
///  · 피해는 모았다가 ResolveDamage 에서 한꺼번에 적용한다
///  · 동점 판정은 팀 안 순번(TeamIndex)으로 한다
/// </summary>
public sealed class GameWorld
{
    private const float RepathInterval = 0.5f;
    private const float RetargetInterval = 0.5f;
    private const float SearchInterval = 0.5f;
    private const float OrderCheckInterval = 0.5f;
    private const float AllyAlertRadius = 10f;

    /// <summary>슬롯 근처(반경×2 + 1.5m)에서 이 시간 동안 더 가까워지지 못하면 도착으로 본다 (아군·지형에 막힘).</summary>
    private const float NearStallTime = 1f;

    /// <summary>슬롯과 멀어도 이 시간 동안 전혀 가까워지지 못하면 그 자리에서 멈춘다.</summary>
    private const float FarStallTime = 8f;
    private const float GridCellSize = 8f;
    private const float MaxUnitRadius = 1f;

    /// <summary>추격 흐름장 구역 크기 (칸). 같은 구역의 대상을 쫓는 유닛은 흐름장 하나를 같이 쓴다.</summary>
    private const int ChaseBucketCells = 8;

    /// <summary>추격 흐름장 유효 시간 (틱). 지나면 다시 만든다.</summary>
    private const int ChaseFieldLifetimeTicks = 240;

    /// <summary>틱당 새로 만드는 추격 흐름장 수. 넘치면 다음 틱으로 미룬다 (한 틱에 몰려 끊기지 않게).</summary>
    private const int ChaseFieldBuildsPerTick = 1;

    /// <summary>보관하는 추격 흐름장 최대 수.</summary>
    private const int MaxChaseFields = 48;

    /// <summary>추격 중 이 시간 동안 대상에 더 가까워지지 못하면 그 적을 포기하고 다른 적을 고른다.</summary>
    private const float ChaseGiveUpTime = 5f;
    /// <summary>넓힌 추격 흐름장을 다시 만들 수 있는 최소 간격 (틱).</summary>
    private const int WidenIntervalTicks = 6;

    /// <summary>포기한 적을 다시 고르지 않는 시간 (초).</summary>
    private const float IgnoreDuration = 10f;

    /// <summary>밀어내기 격자 칸 크기 (m). 유닛 지름 최대값 이상이면 3×3 칸만 보면 된다.</summary>
    private const float SeparationCellSize = 1f;   // 가장 큰 유닛 지름(0.9m) 이상이면 3×3 칸만 보면 된다

    /// <summary>슬롯까지 이보다 멀면 직선 확인 없이 흐름장을 따른다 (긴 직선 검사 비용 절약).</summary>
    private const float OrderDirectCheckRange = 40f;

    private readonly List<Unit> _units = new();
    private readonly Dictionary<int, Unit> _byId = new();
    private readonly List<Projectile> _projectiles = new();
    private readonly List<(Unit Target, float Damage, int AttackerId)> _pendingDamage = new();
    private readonly Dictionary<int, int> _teamCounts = new();
    private readonly Dictionary<int, int> _aliveByTeam = new();
    private readonly SpatialGrid _grid;
    private readonly List<Unit> _queryBuffer = new();
    private int _nextId = 1;
    private int _chaseBuildBudget;
    private int _tickNumber;
    private readonly Dictionary<(int X, int Y, bool Mounted), (FlowField Field, int BuiltTick)> _chaseFields = new();

    /// <summary>
    /// 이동 명령의 흐름장은 큰 맵에서 한 개 40ms 이상 걸려 화면이 멈추므로 다른 스레드에서 만든다.
    /// 결과는 스레드 속도와 상관없이 항상 명령 후 이 틱 수가 지난 틱에 붙인다 (재현성 유지, 덜 끝났으면 그때 기다림).
    /// 그동안 유닛은 슬롯을 향해 직선으로 간다.
    /// 느린 프레임에서는 한 프레임에 여러 틱(최대 4)을 몰아 진행하므로, 틱 수를 넉넉히 둬야 계산이 덜 끝나 기다리는 일이 없다
    /// (60틱/초 기준 약 0.33초, 큰 맵 흐름장 한 개 약 45ms).
    /// </summary>
    public const int FlowApplyDelayTicks = 20;
    private readonly List<FlowRequest> _flowRequests = new();

    // 밀어내기용 촘촘한 격자 (칸별 연결 목록: 머리 → 다음)
    private readonly int _sepCols, _sepRows;
    private readonly int[] _sepHead;
    private int[] _sepNext = Array.Empty<int>();
    private readonly List<int> _sepUsed = new();
    private long _nextWidenTick;
    private Vector2[] _pushes = Array.Empty<Vector2>();
    private List<(long Key, Vector2 Push)>[] _chunkContributions = Array.Empty<List<(long Key, Vector2 Push)>>();
    private Vector2[] _sepPos = Array.Empty<Vector2>();
    private float[] _sepRadius = Array.Empty<float>();
    private int[] _sepTeam = Array.Empty<int>();
    private int[] _sepTeamIndex = Array.Empty<int>();
    private bool[] _sepMoving = Array.Empty<bool>();
    private bool[] _sepAlive = Array.Empty<bool>();

    /// <summary>밀어내기를 스레드에 나눌 때 한 묶음의 유닛 수, 그리고 나누기 시작하는 유닛 수.</summary>
    private const int SeparationChunk = 256, SeparationParallelMin = 1500;
    private static readonly Comparison<(long Key, Vector2 Push)> ByKey = (x, y) => x.Key.CompareTo(y.Key);

    public GameWorld(TerrainMap terrain)
    {
        Terrain = terrain;
        _grid = new SpatialGrid(terrain.HalfWidth, terrain.HalfHeight, GridCellSize);
        _sepCols = Math.Max(1, (int)MathF.Ceiling(terrain.HalfWidth * 2 / SeparationCellSize));
        _sepRows = Math.Max(1, (int)MathF.Ceiling(terrain.HalfHeight * 2 / SeparationCellSize));
        _sepHead = new int[_sepCols * _sepRows];
        Array.Fill(_sepHead, -1);
    }

    public TerrainMap Terrain { get; }

    /// <summary>단계별 소요 시간·작업 횟수 (성능 확인용).</summary>
    public TickProfile Profile { get; } = new();

    /// <summary>살아 있는 유닛.</summary>
    public IReadOnlyList<Unit> Units => _units;

    public IReadOnlyList<Projectile> Projectiles => _projectiles;

    public Unit Spawn(UnitStats stats, int team, Vector2 position, Vector2? facing = null)
    {
        int teamIndex = _teamCounts.GetValueOrDefault(team);
        _teamCounts[team] = teamIndex + 1;
        var unit = new Unit(_nextId++, team, teamIndex, stats, Terrain.NearestPassable(position), facing ?? Vector2.UnitY);
        // 주기 작업 시점을 팀 안 순번으로 흩어 한 틱에 몰리지 않게 한다 (팀 간 대칭 유지)
        unit.OrderCheckTimer = (teamIndex % 30) / 60f;
        _units.Add(unit);
        _byId[unit.Id] = unit;
        _aliveByTeam[team] = _aliveByTeam.GetValueOrDefault(team) + 1;
        return unit;
    }

    /// <summary>살아 있는 유닛을 찾는다. 죽었으면 null.</summary>
    public Unit? Find(int id) => _byId.GetValueOrDefault(id);

    public int CountAlive(int team) => _aliveByTeam.GetValueOrDefault(team);

    /// <summary>요충지 (있으면 주기적으로 주둔 팀·보너스를 갱신). 맵을 만든 쪽이 정해 준다.</summary>
    public StrategicPoints? Strategic { get; set; }

    /// <summary>요충지별 주둔 팀 (-1 = 없음). <see cref="Strategic"/> 이 있을 때 <see cref="HoldIntervalTicks"/> 마다 갱신.</summary>
    public int[] StrategicHolders { get; private set; } = Array.Empty<int>();

    /// <summary>주둔 판정 간격 (틱).</summary>
    public const int HoldIntervalTicks = 30;

    /// <summary>시야를 다시 계산하는 간격 (틱).</summary>
    public const int VisionIntervalTicks = 10;
    private readonly Dictionary<int, VisionMap> _visions = new();

    /// <summary>팀의 시야 격자. 처음 요청할 때 만들고 바로 한 번 계산한다.</summary>
    public VisionMap VisionOf(int team)
    {
        if (!_visions.TryGetValue(team, out var vision))
        {
            _visions[team] = vision = new VisionMap(Terrain, team);
            vision.Update(_units);
        }
        return vision;
    }

    /// <summary>한 번이라도 유닛이 있었던 팀 목록.</summary>
    public IEnumerable<int> Teams => _teamCounts.Keys.OrderBy(t => t);

    // ── 명령 ──────────────────────────────────────────────

    /// <summary>이동 명령. 격자 대열로 가장 느린 유닛 속도에 맞춰 이동하며, 가는 동안 적을 무시한다.</summary>
    public void IssueMove(IEnumerable<int> unitIds, Vector2 target) => OrderGroupMove(unitIds, target, attackMove: false);

    /// <summary>공격 이동 명령. 대열로 이동하다 시야 안에 적이 들어오면 싸우고, 다 잡으면 다시 목표로 간다.</summary>
    public void IssueAttackMove(IEnumerable<int> unitIds, Vector2 target) => OrderGroupMove(unitIds, target, attackMove: true);

    /// <summary>
    /// 순찰 명령. 지금 자리와 목표 사이를 공격 이동으로 오간다 (가는 길에 적을 만나면 싸운다).
    /// 정지·다른 명령으로 끝난다.
    /// </summary>
    public void IssuePatrol(IEnumerable<int> unitIds, Vector2 target)
    {
        var units = unitIds.Select(Find).OfType<Unit>().ToList();
        if (units.Count == 0) return;
        var home = units.Aggregate(Vector2.Zero, (sum, u) => sum + u.Position) / units.Count;
        home = Terrain.NearestPassable(home);
        var starts = units.ToDictionary(u => u.Id, u => u.Position);

        OrderGroupMove(units.Select(u => u.Id), target, attackMove: true);

        // 돌아올 길: 출발 무리의 중심으로 가는 흐름장을 병종(보병·기병)별로 하나씩
        var backFields = new Dictionary<bool, FlowRequest>();
        foreach (var unit in units)
        {
            if (!backFields.TryGetValue(unit.Stats.Mounted, out var back))
                backFields[unit.Stats.Mounted] = back = RequestFlow(home, unit.Stats.Mounted);
            unit.PatrolOther = (Terrain.NearestPassable(starts[unit.Id], unit.Stats.Mounted), back);
        }
    }

    /// <summary>공격 명령. 대상이 죽으면 근처의 다른 적을 자동으로 공격한다.</summary>
    public void IssueAttack(IEnumerable<int> unitIds, int targetId)
    {
        var target = Find(targetId);
        if (target is null) return;

        foreach (var unit in unitIds.Select(Find).OfType<Unit>())
        {
            if (unit.Team == target.Team) continue;
            ClearOrders(unit);
            unit.AttackTargetId = targetId;
            unit.TargetIsManual = true;
            unit.RepathTimer = 0;
        }
    }

    public void Stop(IEnumerable<int> unitIds)
    {
        foreach (var unit in unitIds.Select(Find).OfType<Unit>())
        {
            ClearOrders(unit);
            unit.AttackTargetId = null;
            unit.HasEngaged = false;
        }
    }

    private void OrderGroupMove(IEnumerable<int> unitIds, Vector2 target, bool attackMove)
    {
        var units = unitIds.Select(Find).OfType<Unit>().ToList();
        if (units.Count == 0) return;

        target = Terrain.NearestPassable(target);

        // 흐름장은 보병용·기병용 각각 한 번만
        var fields = new Dictionary<bool, FlowRequest>();
        FlowRequest FieldFor(bool mounted)
        {
            if (!fields.TryGetValue(mounted, out var request))
                fields[mounted] = request = RequestFlow(target, mounted);
            return request;
        }

        if (units.Count == 1)
        {
            StartMove(units[0], target, FieldFor(units[0].Stats.Mounted), null, attackMove);
            return;
        }

        float groupSpeed = units.Min(u => u.Stats.MoveSpeed);
        var center = units.Aggregate(Vector2.Zero, (sum, u) => sum + u.Position) / units.Count;
        float spacing = units.Max(u => u.Stats.Radius) * 2.4f;
        var slots = Formation.Grid(units.Count, spacing, target - center);

        // 슬롯 배정: 진행 방향 기준으로 유닛과 슬롯을 같은 순서로 정렬해 짝짓는다 (수천 기에서도 O(n log n))
        var forward = target - center;
        forward = forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
        var right = new Vector2(-forward.Y, forward.X);
        float Rank(Vector2 p) => MathF.Round(Vector2.Dot(p, forward) / spacing) * 100000f + Vector2.Dot(p, right);

        var orderedUnits = units.OrderByDescending(u => Rank(u.Position - center)).ThenBy(u => u.TeamIndex).ToList();
        var orderedSlots = slots.OrderByDescending(s => Rank(s)).ToList();

        for (int i = 0; i < orderedUnits.Count; i++)
        {
            var unit = orderedUnits[i];
            StartMove(unit, Terrain.NearestPassable(target + orderedSlots[i], unit.Stats.Mounted), FieldFor(unit.Stats.Mounted), groupSpeed, attackMove);
        }
    }

    /// <summary>흐름장을 다른 스레드에서 만들기 시작한다 (<see cref="FlowApplyDelayTicks"/> 틱 뒤에 붙음).</summary>
    private FlowRequest RequestFlow(Vector2 goal, bool mounted)
    {
        Terrain.CostGrid(mounted);   // 지연 계산되는 비용표를 이 스레드에서 미리 만든다 (동시 생성 방지)
        var request = new FlowRequest(Task.Run(() => FlowField.Build(Terrain, goal, mounted)), _tickNumber + FlowApplyDelayTicks);
        _flowRequests.Add(request);
        Profile.FlowBuilds++;
        return request;
    }

    private static void StartMove(Unit unit, Vector2 slot, FlowRequest flow, float? groupSpeed, bool attackMove)
    {
        ClearOrders(unit);
        unit.AttackTargetId = null;
        unit.HasEngaged = false;
        unit.FlowOrder = flow;
        if (flow.Applied) unit.Flow = flow.Task.Result;
        else flow.Units.Add(unit);
        unit.MoveTarget = slot;
        unit.GroupSpeed = groupSpeed;
        // 첫 직선 확인 시점을 팀 안 순번으로 흩는다 (수천 기가 한 틱에 몰리지 않게). 그 전까지는 흐름장을 따른다.
        unit.OrderDirect = false;
        unit.OrderCheckTimer = (unit.TeamIndex % 30) / 60f;
        unit.OrderBestDistance = float.MaxValue;
        unit.OrderStallTime = 0f;
        if (attackMove) unit.AttackMoveTarget = slot;
        else unit.ManualMove = true;
    }

    /// <summary>정해진 틱이 된 흐름장을 기다리던 유닛에게 붙인다 (그사이 다른 명령을 받은 유닛은 건너뜀).</summary>
    private void ApplyFlowRequests()
    {
        for (int i = _flowRequests.Count - 1; i >= 0; i--)
        {
            var request = _flowRequests[i];
            if (request.ApplyTick > _tickNumber) continue;
            _flowRequests.RemoveAt(i);
            request.Applied = true;
            long t0 = TickProfile.Now();
            var field = request.Task.Result;
            Profile.FlowMs += TickProfile.Ms(t0, TickProfile.Now());   // 기다린 시간만 (다른 스레드 계산 시간은 빠짐)
            foreach (var unit in request.Units)
            {
                // 순찰 중 반대쪽 끝으로 바꾼 유닛 등, 그사이 다른 명령을 받았으면 건너뜀
                if (!ReferenceEquals(unit.FlowOrder, request)) continue;
                unit.Flow = field;
                // 직선으로 가던 유닛은 그대로 두고, 직선 확인을 팀 안 순번으로 흩어 다시 한다 (한 틱에 몰리지 않게)
                unit.OrderCheckTimer = (unit.TeamIndex % 30) / 60f;
            }
        }
    }

    private static void ClearOrders(Unit unit)
    {
        unit.ManualMove = false;
        unit.MoveTarget = null;
        unit.AttackMoveTarget = null;
        unit.PatrolOther = null;
        unit.Flow = null;
        unit.FlowOrder = null;
        unit.GroupSpeed = null;
        unit.TargetIsManual = false;
        unit.Path.Clear();
        unit.PathIndex = 0;
    }

    // ── 진행 ──────────────────────────────────────────────

    /// <summary>시간을 dt 초만큼 진행한다.</summary>
    public void Tick(float dt)
    {
        if (dt <= 0) return;
        long tStart = TickProfile.Now();
        long aStarExpansionsBefore = Pathfinder.TotalExpansions;
        long nearestBefore = _grid.NearestChecks;

        foreach (var unit in _units)
        {
            unit.IsMoving = false;
            unit.Cooldown -= dt;
            unit.TimeSinceAttack += dt;
            unit.TickStartPosition = unit.Position;
        }

        _grid.Rebuild(_units, u => u.TickStartPosition);
        _chaseBuildBudget = ChaseFieldBuildsPerTick;
        _tickNumber++;
        ApplyFlowRequests();
        long t1 = TickProfile.Now();

        foreach (var unit in _units)
        {
            if (unit.IsDead) continue;
            UpdateUnit(unit, dt);
        }
        long t2 = TickProfile.Now();

        UpdateProjectiles(dt);
        long t3 = TickProfile.Now();
        ResolveDamage();
        long t4 = TickProfile.Now();

        RebuildSeparationGrid();
        long t5 = TickProfile.Now();
        SeparateUnits();
        long t6 = TickProfile.Now();

        // 죽은 유닛 제거 (화면 쪽은 Unit 참조의 IsDead 로 사망 연출)
        foreach (var dead in _units.Where(u => u.IsDead))
        {
            _byId.Remove(dead.Id);
            _aliveByTeam[dead.Team]--;
        }
        _units.RemoveAll(u => u.IsDead);
        long t7 = TickProfile.Now();

        // 팀별 시야는 몇 틱에 한 번만 (사람 눈에는 충분히 자주, 수천 기에서도 싸게)
        if (Strategic is not null && _tickNumber % HoldIntervalTicks == 2)
            StrategicHolders = Strategic.ApplyHolds(_units);
        if (_tickNumber % VisionIntervalTicks == 1)
        {
            UpdateConcealment(dt * VisionIntervalTicks);
            foreach (var vision in _visions.Values) vision.Update(_units);
        }
        long t8 = TickProfile.Now();

        var p = Profile;
        p.Ticks++;
        p.GridMs += TickProfile.Ms(tStart, t1) + TickProfile.Ms(t4, t5);
        p.UnitsMs += TickProfile.Ms(t1, t2);
        p.ProjectilesMs += TickProfile.Ms(t2, t3);
        p.DamageMs += TickProfile.Ms(t3, t4);
        p.SeparationMs += TickProfile.Ms(t5, t6);
        p.CleanupMs += TickProfile.Ms(t6, t7);
        p.VisionMs += TickProfile.Ms(t7, t8);
        double total = TickProfile.Ms(tStart, t8);
        p.TotalMs += total;
        p.MaxTickMs = Math.Max(p.MaxTickMs, total);
        p.AStarExpansions += Pathfinder.TotalExpansions - aStarExpansionsBefore;
        p.NearestChecks += _grid.NearestChecks - nearestBefore;
    }

    private void UpdateUnit(Unit unit, float dt)
    {
        if (unit.IgnoreTimer > 0)
        {
            unit.IgnoreTimer -= dt;
            if (unit.IgnoreTimer <= 0) unit.IgnoredTargetId = null;
        }

        if (unit.ManualMove)
        {
            if (FollowOrder(unit, dt)) ClearOrders(unit);
        }
        else
        {
            var target = CurrentTarget(unit, dt);
            if (target is not null)
            {
                UpdateCombat(unit, target, dt);
                // 싸우느라 슬롯에서 멀어졌을 수 있으니 진척 기준을 다시 잡는다
                unit.OrderBestDistance = float.MaxValue;
                unit.OrderStallTime = 0f;
            }
            else if (unit.AttackMoveTarget is not null && FollowOrder(unit, dt))
            {
                if (unit.PatrolOther is { } other)
                {
                    // 순찰: 한쪽 끝에 닿으면 반대쪽 끝으로 공격 이동을 이어 간다
                    var here = (unit.AttackMoveTarget.Value, unit.FlowOrder!);
                    float? speed = unit.GroupSpeed;
                    StartMove(unit, other.Slot, other.Flow, speed, attackMove: true);
                    unit.PatrolOther = here;
                }
                else ClearOrders(unit);
            }
        }

        if (!unit.IsMoving) unit.RunDistance = 0;
    }

    /// <summary>
    /// 명령 목표(슬롯)로 이동. 직선으로 가도 되면 직선, 아니면 흐름장을 따른다.
    /// 도착하면 true.
    /// </summary>
    private bool FollowOrder(Unit unit, float dt)
    {
        if (unit.MoveTarget is not { } slot) return true;

        unit.OrderCheckTimer -= dt;
        if (unit.OrderCheckTimer <= 0)
        {
            unit.OrderCheckTimer = OrderCheckInterval;
            if (unit.Flow is null) unit.OrderDirect = true;
            else if (Vector2.DistanceSquared(unit.Position, slot) > OrderDirectCheckRange * OrderDirectCheckRange) unit.OrderDirect = false;
            else
            {
                Profile.DirectChecks++;
                unit.OrderDirect = Pathfinder.IsDirectRouteOk(Terrain, unit.Position, slot, unit.Stats.Mounted);
            }
        }

        var waypoint = unit.OrderDirect || unit.Flow is null ? slot : unit.Flow.NextWaypoint(unit.Position);
        // 흐름장이 그룹 목표 칸에 닿으면 각자 슬롯으로
        if (unit.Flow is not null && waypoint == unit.Flow.Goal) waypoint = slot;

        MoveToward(unit, waypoint, dt, useGroupSpeed: true);

        float distance = Vector2.Distance(unit.Position, slot);
        if (distance < 1e-3f) return true;

        // 슬롯이 통행 불가 칸 옆이거나 멈춘 아군에 막히면 영원히 못 닿으므로, 진척이 없으면 도착으로 처리한다
        if (distance < unit.OrderBestDistance - 0.1f)
        {
            unit.OrderBestDistance = distance;
            unit.OrderStallTime = 0f;
        }
        else unit.OrderStallTime += dt;

        bool near = distance <= unit.Stats.Radius * 2f + 1.5f;
        return (near && unit.OrderStallTime >= NearStallTime) || unit.OrderStallTime >= FarStallTime;
    }

    /// <summary>공격 대상을 정리하고 돌려준다. 없으면 새로 찾고, 자동 대상이면 더 가까운 적으로 바꾼다.</summary>
    private Unit? CurrentTarget(Unit unit, float dt)
    {
        var target = unit.AttackTargetId is { } id ? Find(id) : null;
        if (target is null || target.IsDead || target.Team == unit.Team || target.IsHiddenFrom(unit.Team))   // 숲에 숨으면 놓친다
        {
            unit.AttackTargetId = null;
            unit.TargetIsManual = false;

            unit.SearchTimer -= dt;
            if (unit.SearchTimer > 0) return null;
            if (unit.Concealed && unit.AttackMoveTarget is null) return null;   // 숲에 숨은 정찰대는 먼저 덤비지 않는다 (맞거나 명령받으면 움직임)

            // 공격 이동 중이면 시야 안만, 이미 싸운 유닛은 남은 적이 어디 있든 찾아간다
            // 요충지 주둔 병력은 시야 안만 (멀리 쫓아가 요충지를 비우지 않게)
            float range = unit.AttackMoveTarget is null && unit.HasEngaged && unit.GarrisonPoint is null ? float.MaxValue : SightOf(unit);
            target = FindNearestEnemy(unit, range);
            if (target is not null) SetAutoTarget(unit, target);
            else unit.SearchTimer = SearchInterval;
            return target;
        }

        if (!unit.TargetIsManual)
        {
            unit.RetargetTimer -= dt;
            if (unit.RetargetTimer <= 0)
            {
                unit.RetargetTimer = RetargetInterval;
                var nearest = FindNearestEnemy(unit, SightOf(unit));
                if (nearest is not null && nearest != target
                    && Vector2.Distance(unit.TickStartPosition, nearest.TickStartPosition)
                       < Vector2.Distance(unit.TickStartPosition, target.TickStartPosition) - 1f)
                {
                    SetAutoTarget(unit, nearest);
                    target = nearest;
                }
            }
        }
        return target;
    }

    private static void SetAutoTarget(Unit unit, Unit target)
    {
        unit.AttackTargetId = target.Id;
        unit.TargetIsManual = false;
        unit.RepathTimer = 0;
        unit.RetargetTimer = RetargetInterval;
        unit.SearchTimer = 0;
    }

    private void UpdateCombat(Unit unit, Unit target, float dt)
    {
        if (InRange(unit, target))
        {
            unit.Path.Clear();
            unit.PathIndex = 0;
            FaceTowards(unit, target.TickStartPosition);
            if (unit.Cooldown <= 0)
                PerformAttack(unit, target, Terrain.InfoAt(unit.TickStartPosition), Terrain.InfoAt(target.TickStartPosition));
            return;
        }

        // 대상이 바뀌면 추격 기록을 새로 시작
        if (unit.ChaseTargetId != target.Id)
        {
            unit.ChaseTargetId = target.Id;
            unit.ChaseBestDistance = float.MaxValue;
            unit.ChaseStallTime = 0f;
            unit.ChaseField = null;
            unit.ChaseDirect = true;
            unit.RepathTimer = 0;
        }

        // 오래 다가가지 못하면(막힘·높은 산 위 등) 그 적을 포기하고 다른 적을 고른다.
        // 흐름장을 따라 돌아가는 중이면 직선 거리 대신 흐름장의 남은 비용으로 진척을 본다
        // (능선을 돌아갈 때는 직선 거리가 한동안 늘어난다).
        float distance = Vector2.Distance(unit.TickStartPosition, target.TickStartPosition);
        float progress = distance;
        if (!unit.ChaseDirect && unit.ChaseField is { } following)
        {
            float remaining = following.CostAt(unit.TickStartPosition);
            if (!float.IsPositiveInfinity(remaining)) progress = remaining;
        }
        if (progress < unit.ChaseBestDistance - 0.2f)
        {
            unit.ChaseBestDistance = progress;
            unit.ChaseStallTime = 0f;
        }
        else
        {
            unit.ChaseStallTime += dt;
            if (unit.ChaseStallTime >= ChaseGiveUpTime)
            {
                GiveUpTarget(unit, target);
                return;
            }
        }

        // 추격 (자기 속도로): 통행만 되면 직선, 아니면 대상 구역의 공유 흐름장을 따른다
        unit.RepathTimer -= dt;
        if (unit.RepathTimer <= 0)
        {
            unit.RepathTimer = RepathInterval;
            Profile.DirectChecks++;
            bool wasDirect = unit.ChaseDirect;
            unit.ChaseDirect = Pathfinder.IsLinePassable(Terrain, unit.Position, target.TickStartPosition, unit.Stats.Mounted);
            // 직선 ↔ 흐름장으로 바뀌면 진척을 재는 잣대(직선 거리 ↔ 남은 비용)가 바뀌므로 기준값만 다시 잡는다 (멈춘 시간은 이어서)
            if (unit.ChaseDirect && !wasDirect) unit.ChaseBestDistance = distance;
            if (!unit.ChaseDirect)
            {
                var field = ChaseFieldFor(target.TickStartPosition, unit.Stats.Mounted, unit.Position, distance);
                if (field is null) unit.RepathTimer = 0;   // 이번 틱 생성 예산이 없으면 다음 틱에
                else if (field.Reachable(unit.Position))
                {
                    // 따르는 흐름장이 바뀌면 비용 기준도 바뀌므로 기준값만 새 흐름장으로 다시 잡는다.
                    // 멈춘 시간은 이어서 센다: 흐름장은 몇 초마다 새로 만들어지므로(ChaseFieldLifetimeTicks)
                    // 여기서 0 으로 돌리면 ChaseGiveUpTime 에 영영 닿지 않아 끝없이 쫓는다.
                    if (!ReferenceEquals(unit.ChaseField, field) || wasDirect)
                    {
                        float remaining = field.CostAt(unit.Position);
                        unit.ChaseBestDistance = float.IsPositiveInfinity(remaining) ? float.MaxValue : remaining;
                    }
                    unit.ChaseField = field;
                }
                else if (field.Complete)
                {
                    GiveUpTarget(unit, target);   // 끝까지 계산했는데 닿지 않음 = 갈 수 없는 대상
                    return;
                }
                else
                {
                    unit.ChaseField = null;      // 이번 틱 예산이 없어 넓히지 못함: 다음 틱에 다시 요청
                    unit.RepathTimer = 0;
                }
            }
        }

        var waypoint = target.TickStartPosition;
        if (!unit.ChaseDirect && unit.ChaseField is { } chase)
        {
            var next = chase.NextWaypoint(unit.Position);
            if (next != chase.Goal) waypoint = next;
        }
        MoveToward(unit, waypoint, dt, useGroupSpeed: false);
    }

    /// <summary>닿을 수 없는 적을 포기하고 잠시 무시한다. 다음 틱에 다른 적을 찾는다.</summary>
    private static void GiveUpTarget(Unit unit, Unit target)
    {
        unit.IgnoredTargetId = target.Id;
        unit.IgnoreTimer = IgnoreDuration;
        unit.AttackTargetId = null;
        unit.TargetIsManual = false;
        unit.ChaseTargetId = null;
        unit.ChaseField = null;
        unit.SearchTimer = 0;
    }

    /// <summary>
    /// 대상 위치가 속한 구역의 추격 흐름장. 없거나 오래됐으면 만든다 (틱당 생성 수 제한, 넘치면 null).
    /// </summary>
    private FlowField? ChaseFieldFor(Vector2 targetPosition, bool mounted, Vector2 requester, float requesterDistance)
    {
        var (cx, cy) = Terrain.CellOf(targetPosition);
        var key = (cx / ChaseBucketCells, cy / ChaseBucketCells, mounted);
        bool cached = _chaseFields.TryGetValue(key, out var entry) && _tickNumber - entry.BuiltTick < ChaseFieldLifetimeTicks;
        bool widen = false;
        if (cached)
        {
            // 가까운 유닛 기준으로 좁게 만든 흐름장이 이 유닛까지 안 닿으면, 예산이 있을 때 넓혀서 다시 만든다
            bool covers = entry.Field.Complete || entry.Field.Reachable(requester);
            if (covers || _chaseBuildBudget <= 0 || _tickNumber < _nextWidenTick) return entry.Field;
            widen = true;
            _nextWidenTick = _tickNumber + WidenIntervalTicks;
        }
        if (_chaseBuildBudget <= 0) return null;
        _chaseBuildBudget--;

        if (!cached && _chaseFields.Count >= MaxChaseFields)
        {
            // 가장 오래된 것을 지운다
            var oldest = _chaseFields.MinBy(kv => kv.Value.BuiltTick).Key;
            _chaseFields.Remove(oldest);
        }

        long t0 = TickProfile.Now();
        // 처음에는 요청한 유닛까지 돌아갈 만큼만 계산한다 (가까운 추격은 아주 싸다).
        // 그래도 닿지 않는 유닛이 있으면(능선을 크게 돌아가야 함) 끝까지 계산해 다시 만든다.
        // (넓힌 계산은 비싸므로 WidenIntervalTicks 틱에 한 번만)
        float maxCost = widen ? requesterDistance * 4f + 200f : requesterDistance * 1.5f + 40f;
        var field = FlowField.Build(Terrain, targetPosition, mounted, maxCost);
        Profile.FlowBuilds++;
        Profile.FlowMs += TickProfile.Ms(t0, TickProfile.Now());
        _chaseFields[key] = (field, _tickNumber);
        return field;
    }

    /// <summary>틱 시작 시점 위치 기준으로 사거리 안인지.</summary>
    private bool InRange(Unit unit, Unit target)
    {
        var a = unit.TickStartPosition;
        var b = target.TickStartPosition;
        float gap = Vector2.Distance(a, b) - unit.Stats.Radius - target.Stats.Radius;
        float range = CombatRules.EffectiveRange(unit.Stats, Terrain.InfoAt(a), Terrain.InfoAt(b));
        return gap <= range;
    }

    private void PerformAttack(Unit unit, Unit target, TerrainInfo myTerrain, TerrainInfo targetTerrain)
    {
        unit.Cooldown = unit.Stats.AttackCooldown;
        unit.TimeSinceAttack = 0;
        unit.HasEngaged = true;
        unit.Concealed = false;   // 공격하면 바로 숨은 상태가 풀린다
        unit.StillInForest = 0f;

        if (unit.Stats.IsRanged)
        {
            // 날아가는 화살만으로 이미 죽을 대상이면 사거리 안의 다른 적을 쏜다 (낭비되는 화살 줄이기)
            if (target.IncomingDamage >= target.Hp && FindUnreservedTargetInRange(unit) is { } other)
            {
                target = other;
                targetTerrain = Terrain.InfoAt(other.TickStartPosition);
                if (!unit.TargetIsManual) SetAutoTarget(unit, other);
            }
            float damage = CombatRules.ComputeDamage(unit.Stats, target.Stats, myTerrain, targetTerrain, charging: false) * HoldDamageMultiplier(target);
            _projectiles.Add(new Projectile(unit.Id, target.Id, unit.Position, target.TickStartPosition, unit.Stats.ProjectileSpeed, damage));
            target.IncomingDamage += damage;
        }
        else
        {
            bool charging = unit.RunDistance >= CombatRules.ChargeDistance;
            float damage = CombatRules.ComputeDamage(unit.Stats, target.Stats, myTerrain, targetTerrain, charging) * HoldDamageMultiplier(target);
            _pendingDamage.Add((target, damage, unit.Id));
        }

        unit.RunDistance = 0;
    }

    /// <summary>
    /// 이번 틱에 모인 피해를 한꺼번에 적용한다: ① 체력 차감 ② 사망 판정 ③ 살아남은 유닛의 반격·아군 반응.
    /// 같은 틱에 서로 때린 두 유닛은 둘 다 피해를 받는다.
    /// </summary>
    private void ResolveDamage()
    {
        if (_pendingDamage.Count == 0) return;

        foreach (var (target, damage, _) in _pendingDamage)
        {
            if (target.IsDead) continue;
            target.Hp -= damage;   // 협로·협곡 주둔 보너스는 공격할 때 피해에 이미 곱함 (화살 예약 피해와 맞추려고)
            target.Concealed = false;   // 맞으면 바로 숨은 상태가 풀린다
            target.StillInForest = 0f;
            target.HasEngaged = true;
        }

        foreach (var (target, _, _) in _pendingDamage)
        {
            if (!target.IsDead && target.Hp <= 0)
            {
                target.Hp = 0;
                target.IsDead = true;
            }
        }

        // 맞은 유닛마다 반응할 공격자 하나를 순서와 무관하게 고른다:
        // 사거리 안의 공격자 우선 → 가까운 순 → 팀 안 순번
        var reactions = new Dictionary<Unit, Unit>();
        foreach (var (target, _, attackerId) in _pendingDamage)
        {
            if (target.IsDead) continue;
            var attacker = Find(attackerId);
            if (attacker is null || attacker.IsDead) continue;
            if (!reactions.TryGetValue(target, out var chosen) || PreferAttacker(target, attacker, chosen))
                reactions[target] = attacker;
        }

        foreach (var (target, attacker) in reactions)
            React(target, attacker);

        // 근처에서 쉬고 있는 아군은 가장 가까이에서 맞은 아군의 공격자에게 반응한다
        var alerts = new Dictionary<Unit, (Unit Victim, float Distance)>();
        foreach (var victim in reactions.Keys)
        {
            _grid.Query(victim.Position, AllyAlertRadius + 2f, _queryBuffer);
            foreach (var ally in _queryBuffer)
            {
                if (ally == victim || ally.Team != victim.Team || ally.IsDead) continue;
                if (ally.ManualMove || ally.AttackTargetId is not null) continue;
                if (ally.IgnoredTargetId is { } ignored && reactions[victim].Id == ignored) continue;
                float d = Vector2.Distance(ally.Position, victim.Position);
                if (d > AllyAlertRadius) continue;
                if (alerts.TryGetValue(ally, out var current)
                    && (d > current.Distance || (d == current.Distance && victim.TeamIndex >= current.Victim.TeamIndex)))
                    continue;
                alerts[ally] = (victim, d);
            }
        }
        foreach (var (ally, (victim, _)) in alerts)
        {
            ally.HasEngaged = true;
            SetAutoTarget(ally, reactions[victim]);
        }

        _pendingDamage.Clear();
    }

    /// <summary>맞은 유닛이 반응할 공격자로 candidate 가 current 보다 나은지.</summary>
    private bool PreferAttacker(Unit victim, Unit candidate, Unit current)
    {
        bool candidateInRange = InRange(victim, candidate);
        bool currentInRange = InRange(victim, current);
        if (candidateInRange != currentInRange) return candidateInRange;

        float dc = Vector2.Distance(victim.TickStartPosition, candidate.TickStartPosition);
        float du = Vector2.Distance(victim.TickStartPosition, current.TickStartPosition);
        if (dc != du) return dc < du;
        return candidate.TeamIndex < current.TeamIndex;
    }

    /// <summary>
    /// 맞은 유닛의 반격. 이동 명령 중이면 무시하고, 대상이 없으면 공격자를 노린다.
    /// 지정 대상이 사거리 밖인데 공격자가 사거리 안이면 공격자부터 처리한다.
    /// </summary>
    private void React(Unit unit, Unit attacker)
    {
        if (unit.ManualMove) return;
        if (unit.IgnoredTargetId == attacker.Id) return;   // 닿을 수 없어 포기한 적에게 다시 끌려가지 않는다

        var current = unit.AttackTargetId is { } id ? Find(id) : null;
        if (current is null || current.IsDead)
        {
            SetAutoTarget(unit, attacker);
            return;
        }

        if (current != attacker && !InRange(unit, current) && InRange(unit, attacker))
            SetAutoTarget(unit, attacker);
    }

    /// <summary>사거리 안에서 날아오는 피해로 아직 죽지 않을 가장 가까운 적. 없으면 null.</summary>
    private Unit? FindUnreservedTargetInRange(Unit unit)
    {
        float searchRange = unit.Stats.AttackRange + unit.Stats.HighGroundRangeBonus * CombatRules.MaxRangeBonusLevels + 1f;
        return _grid.FindNearest(unit.TickStartPosition, searchRange,
            u => u.Team != unit.Team && !u.IsDead && !u.IsHiddenFrom(unit.Team) && u.IncomingDamage < u.Hp && InRange(unit, u));
    }

    private void UpdateProjectiles(float dt)
    {
        foreach (var p in _projectiles)
        {
            var target = Find(p.TargetId);
            if (target is null || target.IsDead)
            {
                p.Done = true;   // 대상이 사라지면 빗나간 것으로 처리
                continue;
            }

            p.TargetPosition = target.Position;
            var toTarget = target.Position - p.Position;
            float distance = toTarget.Length();
            float step = p.Speed * dt;
            if (distance <= step)
            {
                p.Position = target.Position;
                _pendingDamage.Add((target, p.Damage, p.OwnerId));
                target.IncomingDamage = MathF.Max(0f, target.IncomingDamage - p.Damage);
                p.Done = true;
            }
            else
            {
                p.Position += toTarget / distance * step;
            }
        }
        _projectiles.RemoveAll(p => p.Done);
    }

    private float StepLength(Unit unit, float dt, bool useGroupSpeed)
    {
        float speed = unit.Stats.MoveSpeed;
        if (useGroupSpeed && unit.GroupSpeed is { } groupSpeed) speed = MathF.Min(speed, groupSpeed);
        // 기병이 밀려서 못 가는 칸(높은 산)에 들어가 있으면 빠져나올 수 있게 산 1단계 속도로 움직인다
        var info = Terrain.InfoAt(unit.Position);
        float terrain = info.Type == TerrainType.Forest && unit.Stats.ForestSpeed is { } forest ? forest : info.SpeedFor(unit.Stats.Mounted);
        if (terrain <= 0f) terrain = TerrainInfo.Mountain(1).SpeedFor(unit.Stats.Mounted);
        return speed * terrain * dt;
    }

    /// <summary>지형 높이를 반영한 시야 (틱 시작 위치 기준).</summary>
    /// <summary>
    /// 숲 은신 갱신 (시야 갱신과 같은 주기). 은신할 수 있는 유닛만 보고, 은신 중인 유닛 주변
    /// <see cref="ForestStealth.RevealRange"/> 안의 적 팀을 "보는 팀"으로 표시한다.
    /// </summary>
    private void UpdateConcealment(float elapsed)
    {
        foreach (var unit in _units)
        {
            if (unit.IsDead || !ForestStealth.CanConceal(unit.Stats)) continue;
            bool still = Vector2.DistanceSquared(unit.Position, unit.StealthCheckPosition) < 0.05f
                         && unit.AttackTargetId is null && unit.TimeSinceAttack >= ForestStealth.ConcealDelay;
            unit.StealthCheckPosition = unit.Position;
            unit.StillInForest = still && Terrain.TypeAt(unit.Position) == TerrainType.Forest ? unit.StillInForest + elapsed : 0f;
            unit.Concealed = unit.StillInForest >= ForestStealth.ConcealDelay;
            unit.RevealedTo = 0;
            if (!unit.Concealed) continue;
            _queryBuffer.Clear();
            _grid.Query(unit.Position, ForestStealth.RevealRange + 1f, _queryBuffer);
            foreach (var other in _queryBuffer)
                if (other.Team != unit.Team && !other.IsDead && Vector2.Distance(other.Position, unit.Position) <= ForestStealth.RevealRange)
                    unit.RevealedTo |= 1 << (other.Team & 31);
        }
    }

    /// <summary>협로·협곡 주둔 보너스: 받는 피해 배율.</summary>
    private static float HoldDamageMultiplier(Unit target) => target.HeldPoint?.DamageTakenMultiplier ?? 1f;

    private float SightOf(Unit unit) => CombatRules.UnitSight(unit, Terrain.InfoAt(unit.TickStartPosition));

    /// <summary>한 지점을 향해 이동. 다음 위치가 통행 불가면 멈춘다.</summary>
    private void MoveToward(Unit unit, Vector2 point, float dt, bool useGroupSpeed)
    {
        var toPoint = point - unit.Position;
        float distance = toPoint.Length();
        if (distance < 1e-6f) return;

        float step = MathF.Min(StepLength(unit, dt, useGroupSpeed), distance);
        var direction = toPoint / distance;
        var next = step >= distance ? point : unit.Position + direction * step;
        unit.Facing = direction;
        if (!Terrain.IsPassable(next, unit.Stats.Mounted)) return;

        unit.Position = next;
        unit.IsMoving = true;
        unit.DistanceTravelled += step;
        unit.RunDistance += step;
    }

    private Unit? FindNearestEnemy(Unit unit, float range)
    {
        // 정찰대는 시야 안에 적 정찰대가 있으면 그쪽을 먼저 노린다 (상대 정찰 차단)
        if (unit.Stats.IsScout)
        {
            int? skip = unit.IgnoredTargetId;
            var scout = _grid.FindNearest(unit.TickStartPosition, range,
                other => other.Team != unit.Team && !other.IsDead && other.Stats.IsScout && other.Id != skip && !other.IsHiddenFrom(unit.Team));
            if (scout is not null) return scout;
        }
        if (unit.IgnoredTargetId is { } ignored)
            return _grid.FindNearest(unit.TickStartPosition, range, other => other.Team != unit.Team && !other.IsDead && other.Id != ignored && !other.IsHiddenFrom(unit.Team));
        return _grid.FindNearestEnemy(unit.TickStartPosition, range, unit.Team);
    }

    private static void FaceTowards(Unit unit, Vector2 point)
    {
        var dir = point - unit.Position;
        if (dir.LengthSquared() > 1e-6f) unit.Facing = Vector2.Normalize(dir);
    }

    /// <summary>
    /// 겹친 유닛끼리 서로 밀어낸다. 밀림량은 유닛마다 따로 계산해 동시에 적용하고,
    /// 더하는 순서도 (같은 팀 먼저, 팀 안 순번) 으로 고정해 소수점 반올림까지 팀 간 대칭이 되게 한다.
    /// 밀린 자리가 통행 불가면 밀지 않는다.
    /// 유닛마다 자기 밀림량만 쓰므로 여러 스레드로 나눠 계산해도 결과는 한 스레드와 똑같다
    /// (후반에 수천 기가 한곳에 뭉치면 이 단계가 가장 비싸다).
    /// </summary>
    private void SeparateUnits()
    {
        int n = _units.Count;
        if (_pushes.Length < n) _pushes = new Vector2[Math.Max(n, _pushes.Length * 2)];
        Array.Clear(_pushes, 0, n);

        int chunks = (n + SeparationChunk - 1) / SeparationChunk;
        if (_chunkContributions.Length < chunks)
        {
            var grown = new List<(long Key, Vector2 Push)>[Math.Max(chunks, _chunkContributions.Length * 2)];
            Array.Copy(_chunkContributions, grown, _chunkContributions.Length);
            for (int c = _chunkContributions.Length; c < grown.Length; c++) grown[c] = new();
            _chunkContributions = grown;
        }

        if (n < SeparationParallelMin)
            for (int c = 0; c < chunks; c++) SeparateChunk(c, n);
        else
            Parallel.For(0, chunks, c => SeparateChunk(c, n));

        for (int i = 0; i < n; i++)
        {
            if (_pushes[i] == Vector2.Zero) continue;
            var moved = _units[i].Position + _pushes[i];
            if (Terrain.IsPassable(moved, _units[i].Stats.Mounted)) _units[i].Position = moved;
        }
    }

    /// <summary>유닛 [c × 묶음 크기, …) 의 밀림량을 계산한다 (읽기는 공유 배열, 쓰기는 자기 칸만).</summary>
    private void SeparateChunk(int chunk, int n)
    {
        var contributions = _chunkContributions[chunk];
        var pos = _sepPos;
        var radius = _sepRadius;
        var team = _sepTeam;
        var moving = _sepMoving;
        int end = Math.Min(n, (chunk + 1) * SeparationChunk);
        for (int i = chunk * SeparationChunk; i < end; i++)
        {
            if (!_sepAlive[i]) continue;
            contributions.Clear();
            var selfPos = pos[i];
            float selfRadius = radius[i];
            int selfTeam = team[i];
            bool selfMoving = moving[i];

            var (cx, cy) = SeparationCellOf(selfPos);
            for (int y = Math.Max(0, cy - 1); y <= Math.Min(_sepRows - 1, cy + 1); y++)
            {
                for (int x = Math.Max(0, cx - 1); x <= Math.Min(_sepCols - 1, cx + 1); x++)
                {
                    for (int j = _sepHead[y * _sepCols + x]; j >= 0; j = _sepNext[j])
                    {
                        if (j == i) continue;
                        var away = selfPos - pos[j];
                        float minDistance = selfRadius + radius[j];
                        float distSq = away.LengthSquared();
                        if (distSq >= minDistance * minDistance) continue;

                        float distance = MathF.Sqrt(distSq);
                        // 완전히 겹치면 자기 진행 방향의 반대로 물러난다 (팀 간 대칭)
                        var normal = distance > 1e-4f ? away / distance : -_units[i].Facing;
                        float overlap = minDistance - distance;

                        long key = (team[j] == selfTeam ? 0L : 1L << 40) + ((long)team[j] << 32) + _sepTeamIndex[j];
                        contributions.Add((key, normal * (overlap * PushShare(selfMoving, moving[j]))));
                    }
                }
            }

            if (contributions.Count == 0) continue;
            if (contributions.Count > 1) contributions.Sort(ByKey);
            var total = Vector2.Zero;
            foreach (var (_, push) in contributions) total += push;
            _pushes[i] = total;
        }
    }

    /// <summary>밀어내기 격자를 현재 위치로 다시 채운다 (칸마다 유닛 번호 연결 목록).
    /// 밀어내기에 쓰는 값(위치·반지름·팀·이동 중)도 배열로 모아 둔다 (유닛 객체를 오가지 않게).</summary>
    private void RebuildSeparationGrid()
    {
        // 지난번에 채운 칸만 비운다 (1m 칸이라 맵 전체를 비우면 칸이 너무 많다)
        foreach (int c in _sepUsed) _sepHead[c] = -1;
        _sepUsed.Clear();
        int n = _units.Count;
        if (_sepNext.Length < n)
        {
            int size = Math.Max(n, _sepNext.Length * 2);
            _sepNext = new int[size];
            _sepPos = new Vector2[size];
            _sepRadius = new float[size];
            _sepTeam = new int[size];
            _sepTeamIndex = new int[size];
            _sepMoving = new bool[size];
            _sepAlive = new bool[size];
        }
        for (int i = 0; i < n; i++)
        {
            var unit = _units[i];
            _sepAlive[i] = !unit.IsDead;
            if (unit.IsDead) continue;
            _sepPos[i] = unit.Position;
            _sepRadius[i] = unit.Stats.Radius;
            _sepTeam[i] = unit.Team;
            _sepTeamIndex[i] = unit.TeamIndex;
            _sepMoving[i] = unit.IsMoving;
            var (cx, cy) = SeparationCellOf(unit.Position);
            int c = cy * _sepCols + cx;
            if (_sepHead[c] < 0) _sepUsed.Add(c);
            _sepNext[i] = _sepHead[c];
            _sepHead[c] = i;
        }
    }

    private (int X, int Y) SeparationCellOf(Vector2 p)
    {
        int x = (int)MathF.Floor((p.X + Terrain.HalfWidth) / SeparationCellSize);
        int y = (int)MathF.Floor((p.Y + Terrain.HalfHeight) / SeparationCellSize);
        return (Math.Clamp(x, 0, _sepCols - 1), Math.Clamp(y, 0, _sepRows - 1));
    }

    /// <summary>겹침 해소에서 self 가 떠안는 몫. 정지한 유닛이 길을 비켜준다.</summary>
    private static float PushShare(bool selfMoving, bool otherMoving)
    {
        if (selfMoving && !otherMoving) return 0.2f;
        if (!selfMoving && otherMoving) return 0.8f;
        return 0.5f;
    }
}
