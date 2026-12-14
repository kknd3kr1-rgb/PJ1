using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 플레이어가 아닌 팀의 기본 AI. 일정 주기마다 할 일 없는(대기) 유닛을 가장 가까운 적 무리로 공격 이동시킨다.
/// · 유닛과 적을 큰 칸(<see cref="ClusterSize"/>)으로 묶어, 대기 무리마다 가장 가까운 적 칸(그 칸 적들의 평균 위치)을 고른다.
///   비용은 유닛 수에 비례(O(n))하고, 칸 쌍 비교는 칸 수로만 늘어난다 — 모든 유닛 쌍을 보지 않는다.
/// · 같은 적 무리를 노리는 대기 무리는 한 번의 그룹 명령으로 묶는다: 흩어진 유닛이 대열로 모여 함께 가고,
///   흐름장도 목표마다 한 번만 만든다.
/// · 싸우는 중이거나 명령을 수행 중인 유닛은 건드리지 않는다.
/// · 정찰: 대기 중인 자기 정찰대 중 <see cref="MaxExplorers"/> 기까지 자동 탐색(<see cref="ScoutExplorer"/>)을 켜서 맵을 돌게 한다.
///   본대가 <see cref="RecallArmySize"/> 기 아래로 줄면 탐색을 그만두고 정찰대도 싸우러 간다.
/// · 정찰 차단: <see cref="HuntInterval"/> 마다 자기 군대 근처(<see cref="HuntRadius"/>)에 들어온 적 정찰대를 찾아,
///   가장 빨리 닿을 수 있는 대기 유닛·자기 정찰대 <see cref="HuntersPerScout"/> 기를 붙여 잡는다 (공격 이동 중인 본대는 빼 오지 않음).
///   출발점에서 <see cref="HuntRadius"/>×2 넘게 멀어지면 그만둔다.
/// · 실제 게임 모드 (사용자 결정 2026-12-14, 시뮬레이터와 다르게):
///   - <see cref="UseFog"/>: 맵이 안 보인다. 자기 시야 안의 적과 "적 마지막 목격"(<see cref="EnemySightings"/>)으로만 판단한다.
///   - <see cref="SeizeStrategicPoints"/>: 이기기 위한 수단으로 아는 요충지를 확보한다. 가까운 순(고지 우선)으로 최대 <see cref="MaxGarrisons"/> 곳에
///     <see cref="GarrisonSize"/> 기씩 보내고, 그 자리의 유닛은 공격에 빼 가지 않는다.
/// </summary>
public sealed class TeamAi
{
    /// <summary>판단 주기 (게임 초).</summary>
    public const float DefaultInterval = 5f;

    /// <summary>유닛·적을 묶는 칸 크기 (m).</summary>
    public const float ClusterSize = 64f;

    /// <summary>적 정찰대 사냥 판단 주기 (게임 초).</summary>
    public const float HuntInterval = 1f;

    /// <summary>자기 유닛에서 이 거리 안에 들어온 적 정찰대를 사냥한다 (m).</summary>
    public const float HuntRadius = 40f;

    /// <summary>적 정찰대 하나에 붙일 유닛 수.</summary>
    public const int HuntersPerScout = 2;

    /// <summary>자동 탐색에 보내는 자기 정찰대 최대 수. 나머지 정찰대는 본대와 함께 싸운다.</summary>
    public const int MaxExplorers = 6;

    /// <summary>본대(정찰대 제외)가 이보다 적어지면 탐색 정찰대를 불러들여 함께 싸운다.</summary>
    public const int RecallArmySize = 20;

    /// <summary>요충지 하나에 둘 주둔 병력 (실제 게임 모드).</summary>
    public const int GarrisonSize = 20;

    /// <summary>동시에 확보할 요충지 최대 수 (실제 게임 모드).</summary>
    public const int MaxGarrisons = 3;

    /// <summary>판단 한 번에 사냥할 적 정찰대 최대 수.</summary>
    private const int MaxHuntsPerThink = 6;

    private readonly GameWorld _world;
    private readonly float _interval;
    private float _timer, _huntTimer;
    private readonly Dictionary<int, (int Target, Vector2 Start)> _huntTargetOf = new();   // 사냥꾼 id → (적 정찰대 id, 출발 위치)
    private readonly Dictionary<int, (Vector2 Sum, int Count)> _enemyScoutCells = new();
    private readonly Dictionary<int, List<Unit>> _ownCells = new();
    private readonly Dictionary<int, List<int>> _garrisonOrders = new();   // 요충지 번호 → 그리로 보낸 유닛 id
    private VisionMap? _vision;
    private EnemySightings? _sightings;

    // 재사용 버퍼 (판단마다 새로 만들지 않음)
    private readonly Dictionary<int, (Vector2 Sum, int Count)> _enemyCells = new();
    private readonly Dictionary<int, List<Unit>> _idleCells = new();
    private readonly Dictionary<int, List<int>> _ordersByTarget = new();

    public TeamAi(GameWorld world, int team, float interval = DefaultInterval)
    {
        _world = world;
        Team = team;
        _interval = interval;
        // 팀마다 판단 시점을 조금씩 어긋나게 (여러 팀이 한 틱에 몰리지 않게)
        _timer = 0.5f + team * 0.37f;
    }

    public int Team { get; }

    /// <summary>실제 게임 모드: 맵이 안 보이고 자기 시야·마지막 목격으로만 판단한다.</summary>
    public bool UseFog { get; init; }

    /// <summary>실제 게임 모드: 아는 요충지를 확보·유지한다 (<see cref="GameWorld.Strategic"/> 이 있어야 함).</summary>
    public bool SeizeStrategicPoints { get; init; }

    /// <summary>이 AI 가 쓰는 적 마지막 목격 기록 (<see cref="UseFog"/> 일 때만).</summary>
    public EnemySightings? Sightings => UseFog ? _sightings ??= new EnemySightings(_world, Vision!) : null;

    private VisionMap? Vision => UseFog ? _vision ??= _world.VisionOf(Team) : null;

    /// <summary>이 AI 가 이 적 유닛을 지금 아는지: 숲에 숨지 않았고, 안개 모드면 자기 시야 안.</summary>
    public bool Knows(Unit enemy) => !enemy.IsHiddenFrom(Team) && (Vision is not { } v || v.IsVisible(enemy.Position));

    /// <summary>요충지 확보에 보낸 유닛 수 합계 (확인용).</summary>
    public int GarrisonUnitsSent { get; private set; }

    /// <summary>지난 판단 때 알던 적 무리 수 (확인용).</summary>
    public int KnownEnemyGroups { get; private set; }

    /// <summary>지금까지 내린 그룹 명령 수 (확인용).</summary>
    public int OrdersIssued { get; private set; }

    /// <summary>지금까지 명령한 유닛 수 합계 (확인용).</summary>
    public int UnitsOrdered { get; private set; }

    /// <summary>판단 횟수 (확인용).</summary>
    public int Thinks { get; private set; }

    /// <summary>적 정찰대에 붙인 사냥꾼 수 합계 (확인용).</summary>
    public int HuntersSent { get; private set; }

    /// <summary>자동 탐색을 켠 자기 정찰대 수 합계 (확인용).</summary>
    public int ScoutsSent { get; private set; }

    /// <summary>대기 유닛: 공격 대상도, 이동·공격 이동·순찰 명령도 없음. 자동 탐색 중인 정찰대는 <see cref="ScoutExplorer"/> 몫이라 제외.</summary>
    public static bool IsIdle(Unit u)
        => !u.IsDead && !u.AutoExplore && u.AttackTargetId is null && u.MoveTarget is null && u.AttackMoveTarget is null && !u.IsPatrolling;

    /// <summary>게임 시간 dt 만큼 진행. 주기가 되면 판단한다.</summary>
    public void Update(float dt)
    {
        Sightings?.Update(dt);
        _huntTimer -= dt;
        if (_huntTimer <= 0f)
        {
            _huntTimer += HuntInterval;
            HuntScouts();
        }
        _timer -= dt;
        if (_timer > 0f) return;
        _timer += _interval;
        Think();
    }

    /// <summary>
    /// 자기 군대 근처의 적 정찰대를 잡는다. 유닛을 <see cref="ClusterSize"/> 칸으로 묶고,
    /// 적 정찰대마다 자기 칸과 이웃 칸의 유닛만 본다 (모든 쌍을 보지 않음).
    /// 이미 사냥 중인 정찰대에는 다시 붙이지 않는다.
    /// </summary>
    public void HuntScouts()
    {
        float halfW = _world.Terrain.HalfWidth, halfH = _world.Terrain.HalfHeight;
        int cols = Math.Max(1, (int)MathF.Ceiling(2f * halfW / ClusterSize));
        int rows = Math.Max(1, (int)MathF.Ceiling(2f * halfH / ClusterSize));

        foreach (var list in _ownCells.Values) list.Clear();
        List<Unit>? enemyScouts = null;
        foreach (var u in _world.Units)
        {
            if (u.IsDead) continue;
            if (u.Team != Team)
            {
                if (u.Stats.IsScout && Knows(u)) (enemyScouts ??= new List<Unit>()).Add(u);
                continue;
            }
            int cx = Math.Clamp((int)((u.Position.X + halfW) / ClusterSize), 0, cols - 1);
            int cy = Math.Clamp((int)((u.Position.Y + halfH) / ClusterSize), 0, rows - 1);
            int cell = cy * cols + cx;
            if (!_ownCells.TryGetValue(cell, out var own)) _ownCells[cell] = own = new List<Unit>();
            own.Add(u);
        }

        // 끝난 사냥(사냥꾼이 죽었거나 대상이 죽었거나 다른 일을 함)은 지우고,
        // 출발점에서 너무 멀어진 사냥꾼은 멈춘다 (빠른 정찰대를 끝없이 쫓지 않게)
        List<int>? giveUp = null;
        foreach (int hunter in _huntTargetOf.Keys.ToList())
        {
            var (target, start) = _huntTargetOf[hunter];
            if (_world.Find(hunter) is not { IsDead: false } h || h.AttackTargetId != target || _world.Find(target) is not { IsDead: false })
                _huntTargetOf.Remove(hunter);
            else if (Vector2.Distance(h.Position, start) > HuntRadius * 2f)
            {
                (giveUp ??= new List<int>()).Add(hunter);
                _huntTargetOf.Remove(hunter);
            }
        }
        if (giveUp is not null) _world.Stop(giveUp);
        if (enemyScouts is null) return;

        var hunted = new HashSet<int>(_huntTargetOf.Values.Select(v => v.Target));
        int hunts = 0;
        float r2 = HuntRadius * HuntRadius;
        foreach (var scout in enemyScouts.OrderBy(s => s.Id))
        {
            if (hunts >= MaxHuntsPerThink) break;
            if (hunted.Contains(scout.Id)) continue;
            int cx = Math.Clamp((int)((scout.Position.X + halfW) / ClusterSize), 0, cols - 1);
            int cy = Math.Clamp((int)((scout.Position.Y + halfH) / ClusterSize), 0, rows - 1);

            // 근처 자기 유닛 중 "닿는 시간"이 짧은 순. 대기 유닛과 탐색 중인 자기 정찰대만 쓴다
            // (공격 이동 중인 본대를 빼 오면 전투가 흐트러진다)
            var near = new List<(Unit U, float Time)>();
            bool inTerritory = false;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                    if (!_ownCells.TryGetValue(ny * cols + nx, out var own)) continue;
                    foreach (var u in own)
                    {
                        float d2 = Vector2.DistanceSquared(u.Position, scout.Position);
                        if (d2 > r2 * 4f) continue;
                        if (d2 <= r2 && !u.AutoExplore) inTerritory = true;
                        if (!(IsIdle(u) || u.AutoExplore) || u.AttackTargetId is not null || _huntTargetOf.ContainsKey(u.Id)) continue;
                        near.Add((u, MathF.Sqrt(d2) / MathF.Max(u.Stats.MoveSpeed, 0.5f)));
                    }
                }
            }
            if (!inTerritory || near.Count == 0) continue;

            var hunters = near.OrderBy(n => n.Time).ThenBy(n => n.U.Id).Take(HuntersPerScout).Select(n => n.U).ToList();
            foreach (var h in hunters)
            {
                h.AutoExplore = false;
                _huntTargetOf[h.Id] = (scout.Id, h.Position);
            }
            _world.IssueAttack(hunters.Select(h => h.Id).ToList(), scout.Id);
            HuntersSent += hunters.Count;
            hunted.Add(scout.Id);
            hunts++;
        }
    }

    /// <summary>바로 한 번 판단한다.</summary>
    public void Think()
    {
        Thinks++;
        float halfW = _world.Terrain.HalfWidth, halfH = _world.Terrain.HalfHeight;
        int cols = Math.Max(1, (int)MathF.Ceiling(2f * halfW / ClusterSize));
        int rows = Math.Max(1, (int)MathF.Ceiling(2f * halfH / ClusterSize));
        int CellOf(Vector2 p)
        {
            int cx = Math.Clamp((int)((p.X + halfW) / ClusterSize), 0, cols - 1);
            int cy = Math.Clamp((int)((p.Y + halfH) / ClusterSize), 0, rows - 1);
            return cy * cols + cx;
        }

        Sightings?.Refresh();
        _enemyCells.Clear();
        _enemyScoutCells.Clear();
        foreach (var list in _idleCells.Values) list.Clear();
        int army = 0, explorers = 0;
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.Team != Team) continue;
            if (!unit.Stats.IsScout) army++;
            if (unit.AutoExplore) explorers++;
        }
        bool hasArmy = army >= RecallArmySize;
        var idle = new List<Unit>();

        foreach (var unit in _world.Units)
        {
            if (unit.IsDead) continue;
            int cell = CellOf(unit.Position);
            if (unit.Team != Team)
            {
                if (!Knows(unit)) continue;   // 안개 모드: 못 본 적은 모른다
                // 본대는 적 본대를 노린다 (빠른 정찰대 쫓기는 HuntScouts 몫). 적이 정찰대만 남으면 그때 노린다.
                var cells = unit.Stats.IsScout ? _enemyScoutCells : _enemyCells;
                var e = cells.GetValueOrDefault(cell);
                cells[cell] = (e.Sum + unit.Position, e.Count + 1);
            }
            else if (unit.AutoExplore && !hasArmy)
            {
                // 본대가 거의 없으면 정찰을 그만두고 정찰대도 싸우러 간다 (끝없이 숨어 다니지 않게)
                unit.AutoExplore = false;
                _world.Stop(new[] { unit.Id });
            }
            else if (IsIdle(unit) && ScoutExplorer.CanExplore(unit) && hasArmy && explorers < MaxExplorers)
            {
                explorers++;
                unit.AutoExplore = true;   // 정찰대는 싸우러 보내지 않고 맵을 돌게 한다
                ScoutsSent++;
            }
            else if (IsIdle(unit))
            {
                idle.Add(unit);
            }
        }

        // 안개 모드: 지금은 안 보이지만 마지막으로 본 적 무리도 노린다
        if (Sightings is { } sightings)
            foreach (var s in sightings.All)
            {
                if (!sightings.IsStale(s)) continue;
                int cell = CellOf(s.Position);
                var e = _enemyCells.GetValueOrDefault(cell);
                _enemyCells[cell] = (e.Sum + s.Position * s.Count, e.Count + s.Count);
            }
        if (_enemyCells.Count == 0)
            foreach (var (cell, e) in _enemyScoutCells) _enemyCells[cell] = e;
        KnownEnemyGroups = _enemyCells.Count;

        // 실제 게임 모드: 요충지를 먼저 확보하고, 그 자리 병력은 남겨 둔다
        if (SeizeStrategicPoints && _world.Strategic is { } strategic && hasArmy)
            AssignGarrisons(strategic, idle);
        else if (SeizeStrategicPoints)
            foreach (var u in _world.Units)   // 본대가 줄면 주둔을 풀어 남은 적을 끝까지 찾게 한다
                if (u.Team == Team) u.GarrisonPoint = null;

        foreach (var unit in idle)
        {
            int cell = CellOf(unit.Position);
            if (!_idleCells.TryGetValue(cell, out var list)) _idleCells[cell] = list = new List<Unit>();
            list.Add(unit);
        }
        if (_enemyCells.Count == 0) return;

        foreach (var list in _ordersByTarget.Values) list.Clear();
        // 칸 번호 순으로 처리해 결과가 항상 같게 (사전 순서에 기대지 않음)
        foreach (int cell in _idleCells.Keys.Order())
        {
            var units = _idleCells[cell];
            if (units.Count == 0) continue;
            var center = Vector2.Zero;
            foreach (var u in units) center += u.Position;
            center /= units.Count;

            int bestCell = -1;
            float best = float.MaxValue;
            foreach (var (enemyCell, e) in _enemyCells)
            {
                float d = Vector2.DistanceSquared(center, e.Sum / e.Count);
                if (d < best || (d == best && enemyCell < bestCell))
                {
                    best = d;
                    bestCell = enemyCell;
                }
            }

            if (!_ordersByTarget.TryGetValue(bestCell, out var ids)) _ordersByTarget[bestCell] = ids = new List<int>();
            foreach (var u in units) ids.Add(u.Id);
        }

        foreach (int target in _ordersByTarget.Keys.Order())
        {
            var ids = _ordersByTarget[target];
            if (ids.Count == 0) continue;
            var e = _enemyCells[target];
            _world.IssueAttackMove(ids.ToList(), e.Sum / e.Count);
            OrdersIssued++;
            UnitsOrdered += ids.Count;
        }
    }

    /// <summary>
    /// 아는 요충지 중 확보할 곳을 고르고(자기 본대 중심에서 가까운 순, 고지는 단계만큼 우대), 모자란 주둔 병력을
    /// 가까운 대기 유닛으로 채운다. 이미 그 자리에 있는 대기 유닛은 주둔 병력으로 남기고 <paramref name="idle"/> 에서 뺀다.
    /// </summary>
    private void AssignGarrisons(StrategicPoints strategic, List<Unit> idle)
    {
        var own = _world.Units.Where(u => !u.IsDead && u.Team == Team).ToList();
        var armyUnits = own.Where(u => !u.Stats.IsScout).ToList();
        if (armyUnits.Count == 0) return;
        var center = armyUnits.Aggregate(Vector2.Zero, (sum, u) => sum + u.Position) / armyUnits.Count;

        var known = strategic.Points
            .Where(p => Vision is not { } v || StrategicPoints.IsDiscovered(v, p))
            .OrderBy(p => Vector2.Distance(center, p.Position) - (p.Kind == StrategicKind.HighGround ? p.Value * 20f : 40f))
            .ThenBy(p => p.Index)
            .Take(MaxGarrisons)
            .ToList();
        float r2 = StrategicPoints.HoldRadius * StrategicPoints.HoldRadius;
        var idleSet = new HashSet<Unit>(idle);
        foreach (var u in own) u.GarrisonPoint = null;   // 이번에 고른 요충지 병력만 다시 표시한다

        foreach (var p in known)
        {
            // 이미 있는 병력과 가는 중인 병력
            var here = own.Where(u => !u.Stats.IsScout && Vector2.DistanceSquared(u.Position, p.Position) <= r2).Take(GarrisonSize).ToList();
            foreach (var u in here) u.GarrisonPoint = p.Position;
            int present = here.Count;
            var sent = _garrisonOrders.TryGetValue(p.Index, out var list) ? list : _garrisonOrders[p.Index] = new List<int>();
            sent.RemoveAll(id => _world.Find(id) is not { IsDead: false } u
                || (u.AttackMoveTarget is null && u.MoveTarget is null && u.AttackTargetId is null)
                || Vector2.DistanceSquared(u.Position, p.Position) <= r2);
            foreach (int id in sent) _world.Find(id)!.GarrisonPoint = p.Position;

            // 그 자리에 있는 대기 유닛은 주둔 병력으로 남긴다
            int kept = 0;
            foreach (var u in idle.Where(u => idleSet.Contains(u) && Vector2.DistanceSquared(u.Position, p.Position) <= r2).ToList())
            {
                if (kept >= GarrisonSize) break;
                idleSet.Remove(u);
                kept++;
            }

            int need = GarrisonSize - present - sent.Count;
            if (need <= 0) continue;
            var go = idle.Where(u => idleSet.Contains(u) && !u.Stats.IsScout)
                .OrderBy(u => Vector2.DistanceSquared(u.Position, p.Position)).ThenBy(u => u.Id)
                .Take(need).ToList();
            if (go.Count == 0) continue;
            foreach (var u in go)
            {
                idleSet.Remove(u);
                u.GarrisonPoint = p.Position;
            }
            _world.IssueAttackMove(go.Select(u => u.Id).ToList(), p.Position);
            sent.AddRange(go.Select(u => u.Id));
            GarrisonUnitsSent += go.Count;
            OrdersIssued++;
        }
        idle.RemoveAll(u => !idleSet.Contains(u));
    }
}
