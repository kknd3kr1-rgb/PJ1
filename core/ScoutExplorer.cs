using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 정찰대 자동 탐색 스킬 (한 팀). <see cref="Unit.AutoExplore"/> 가 켜진 정찰대를 맵 곳곳으로 알아서 보낸다.
/// · 맵을 큰 구역(<see cref="RegionSize"/>)으로 나눠, 이 팀 탐색 정찰대가 마지막으로 들른 시각을 기억한다.
/// · 할 일이 없는 탐색 정찰대마다 "오래 안 간 곳일수록, 가까울수록" 좋은 구역을 골라 이동시킨다.
///   다른 탐색 정찰대가 이미 가고 있는 구역은 피해서 여럿이 흩어진다.
/// · 싸우는 중이면 기다리고, 도착했거나 너무 오래 걸리면(막힘) 다음 구역을 고른다.
/// · 적 정찰대가 쫓아오면 돌아서서 맞서 싸운다 (같은 속도끼리 끝없이 쫓고 쫓기지 않게, 정찰대끼리 교전).
/// · 안개 속 미탐색 우선: 팀 시야로 한 번도 못 본 구역을 먼저 간다 (본대가 이미 본 곳은 뒤로).
/// · 적 본대 회피: 보이는 적 본대(정찰대 제외 <see cref="DangerUnits"/> 기 이상)가 있는 구역과 그 이웃은 목표로 고르지 않고,
///   가는 길의 목표가 위험해지면 다른 곳으로 바꾼다.
/// 전장의 안개와 따로 자기 기억으로 판단하므로 시뮬레이터(맵 전체 공개)에서도 같은 방식으로 돌아다닌다.
/// 계산량은 판단마다 (탐색 정찰대 수 × 구역 수) — 1024m 맵에서 구역 1024개.
/// </summary>
public sealed class ScoutExplorer
{
    /// <summary>구역 한 변 (m).</summary>
    public const float RegionSize = 32f;

    /// <summary>판단 주기 (게임 초).</summary>
    public const float ThinkInterval = 0.5f;

    /// <summary>
    /// 판단 한 번에 새로 출발시키는 정찰대 수. 이동 명령마다 흐름장(약 45ms·1MB)을 만들므로 한꺼번에 몰리면 끊긴다.
    /// 나머지는 다음 판단으로 미룬다 (0.5초마다 4기 → 300기도 40초 안에 모두 출발).
    /// </summary>
    public const int MaxDispatchPerThink = 4;

    /// <summary>거리 1m 를 "안 간 시간" 몇 초로 칠지. 클수록 가까운 곳을 먼저 간다.</summary>
    private const float SecondsPerMeter = 0.4f;

    /// <summary>한 번도 안 간 구역의 "안 간 시간". 팀 시야로도 못 본 곳(미탐색)이 가장 크다.</summary>
    private const float NeverVisitedAge = 100000f;
    private const float SeenByTeamAge = 300f;

    /// <summary>구역에 보이는 적 본대가 이만큼 있으면 위험 구역으로 피한다.</summary>
    public const int DangerUnits = 5;

    private readonly GameWorld _world;
    private readonly int _cols, _rows;
    private readonly float[] _lastVisit;
    private readonly Dictionary<int, Job> _jobs = new();
    private float _time, _timer;

    private readonly record struct Job(int Region, Vector2 Target, float Deadline);

    public ScoutExplorer(GameWorld world, int team)
    {
        _world = world;
        Team = team;
        _cols = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfWidth / RegionSize));
        _rows = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfHeight / RegionSize));
        _lastVisit = new float[_cols * _rows];
        Array.Fill(_lastVisit, float.NegativeInfinity);
    }

    public int Team { get; }

    /// <summary>지금까지 보낸 탐색 이동 수 (확인용).</summary>
    public int Trips { get; private set; }

    /// <summary>쫓아온 적 정찰대에 맞서 싸운 횟수 (확인용).</summary>
    public int Duels { get; private set; }

    /// <summary>한 번이라도 들른 구역 수 (확인용).</summary>
    public int VisitedRegions => _lastVisit.Count(t => !float.IsNegativeInfinity(t));

    public int RegionCount => _lastVisit.Length;

    /// <summary>자동 탐색을 켤 수 있는 유닛 (정찰대).</summary>
    public static bool CanExplore(Unit u) => u.Stats.IsScout;

    /// <summary>탐색 정찰대가 가는 중인 목표 (확인·화면 표시용).</summary>
    public Vector2? TargetOf(int unitId) => _jobs.TryGetValue(unitId, out var job) ? job.Target : null;

    public void Update(float dt)
    {
        _time += dt;
        _timer -= dt;
        if (_timer > 0f) return;
        _timer += ThinkInterval;
        Think();
    }

    private void Think()
    {
        var scouts = _world.Units.Where(u => u.Team == Team && !u.IsDead && u.AutoExplore && CanExplore(u)).ToList();

        // 끝난(꺼졌거나 죽은) 정찰대의 일은 지운다
        if (_jobs.Count > 0)
            foreach (int id in _jobs.Keys.Where(id => _world.Find(id) is not { IsDead: false, AutoExplore: true }).ToList())
                _jobs.Remove(id);

        foreach (var u in scouts) MarkVisited(u);

        // 탐색 정찰대를 쫓는 적 정찰대 (유닛 수에 비례하는 한 번 훑기)
        Dictionary<int, int>? chasedBy = null;
        if (scouts.Count > 0)
        {
            var explorerIds = new HashSet<int>(scouts.Select(u => u.Id));
            foreach (var e in _world.Units)
                if (!e.IsDead && e.Team != Team && e.Stats.IsScout && e.AttackTargetId is int t && explorerIds.Contains(t))
                    (chasedBy ??= new Dictionary<int, int>()).TryAdd(t, e.Id);
        }

        var danger = scouts.Count > 0 ? DangerRegions() : new HashSet<int>();
        foreach (int r in danger) _lastVisit[r] = _time;   // 위험한 곳은 "방금 본 곳"으로 쳐서 한동안 고르지 않는다

        var reserved = new HashSet<int>(_jobs.Values.Select(j => j.Region));
        int dispatched = 0;
        foreach (var u in scouts)
        {
            if (u.AttackTargetId is not null) continue;   // 싸우는 중이면 끝날 때까지 기다린다
            if (chasedBy is not null && chasedBy.TryGetValue(u.Id, out int chaser))
            {
                _world.IssueAttack(new[] { u.Id }, chaser);   // 쫓기면 맞서 싸운다
                Duels++;
                continue;
            }
            if (_jobs.TryGetValue(u.Id, out var job))
            {
                bool arrived = Vector2.Distance(u.Position, job.Target) < RegionSize * 0.4f;
                bool stuck = _time > job.Deadline || (u.MoveTarget is null && !u.IsMoving);
                bool risky = danger.Contains(job.Region);
                if (risky) Evasions++;
                if (!arrived && !stuck && !risky) continue;
                _lastVisit[job.Region] = _time;   // 막혀서 못 간 곳도 들른 것으로 쳐서 같은 곳을 계속 고르지 않게
                _jobs.Remove(u.Id);
                reserved.Remove(job.Region);
            }
            if (dispatched >= MaxDispatchPerThink) continue;   // 나머지는 다음 판단에
            if (SendToNextRegion(u, reserved)) dispatched++;
        }
    }

    /// <summary>정찰대 시야 안에 중심이 든 구역을 "지금 들름" 으로.</summary>
    private void MarkVisited(Unit u)
    {
        float reach = u.Stats.SightRange + RegionSize * 0.5f;
        var (c0, r0) = RegionOf(u.Position - new Vector2(reach));
        var (c1, r1) = RegionOf(u.Position + new Vector2(reach));
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                if (Vector2.Distance(CenterOf(c, r), u.Position) <= u.Stats.SightRange + RegionSize * 0.25f)
                    _lastVisit[r * _cols + c] = _time;
    }

    private bool SendToNextRegion(Unit u, HashSet<int> reserved)
    {
        int best = -1;
        float bestScore = float.NegativeInfinity;
        var vision = _world.VisionOf(Team);
        for (int i = 0; i < _lastVisit.Length; i++)
        {
            if (reserved.Contains(i) || _danger.Contains(i)) continue;
            var center = CenterOf(i % _cols, i / _cols);
            float age = !float.IsNegativeInfinity(_lastVisit[i]) ? _time - _lastVisit[i]
                : vision.At(center) == Visibility.Unexplored ? NeverVisitedAge : SeenByTeamAge;
            float score = age - Vector2.Distance(u.Position, center) * SecondsPerMeter;
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        if (best < 0) return false;

        var target = _world.Terrain.NearestPassable(CenterOf(best % _cols, best / _cols), u.Stats.Mounted);
        float distance = Vector2.Distance(u.Position, target);
        float deadline = _time + distance / MathF.Max(u.Stats.MoveSpeed, 0.5f) * 2f + 10f;
        _jobs[u.Id] = new Job(best, target, deadline);
        reserved.Add(best);
        _world.IssueMove(new[] { u.Id }, target);
        Trips++;
        return true;
    }

    private HashSet<int> _danger = new();

    /// <summary>보이는 적 본대가 <see cref="DangerUnits"/> 기 이상 있는 구역과 그 8방향 이웃 (유닛 수에 비례하는 한 번 훑기).</summary>
    private HashSet<int> DangerRegions()
    {
        var vision = _world.VisionOf(Team);
        var counts = new Dictionary<int, int>();
        foreach (var e in _world.Units)
        {
            if (e.IsDead || e.Team == Team || e.Stats.IsScout || e.IsHiddenFrom(Team) || !vision.IsVisible(e.Position)) continue;
            var (c, r) = RegionOf(e.Position);
            int key = r * _cols + c;
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        var danger = new HashSet<int>();
        foreach (var (key, n) in counts)
        {
            if (n < DangerUnits) continue;
            int c = key % _cols, r = key / _cols;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (c + dx >= 0 && c + dx < _cols && r + dy >= 0 && r + dy < _rows)
                        danger.Add((r + dy) * _cols + c + dx);
        }
        _danger = danger;
        return danger;
    }

    /// <summary>적 본대를 피해 목표를 바꾼 횟수 (확인용).</summary>
    public int Evasions { get; private set; }

    private (int Col, int Row) RegionOf(Vector2 p)
        => (Math.Clamp((int)((p.X + _world.Terrain.HalfWidth) / RegionSize), 0, _cols - 1),
            Math.Clamp((int)((p.Y + _world.Terrain.HalfHeight) / RegionSize), 0, _rows - 1));

    private Vector2 CenterOf(int col, int row)
        => new(MathF.Min((col + 0.5f) * RegionSize, 2f * _world.Terrain.HalfWidth) - _world.Terrain.HalfWidth,
               MathF.Min((row + 0.5f) * RegionSize, 2f * _world.Terrain.HalfHeight) - _world.Terrain.HalfHeight);
}
