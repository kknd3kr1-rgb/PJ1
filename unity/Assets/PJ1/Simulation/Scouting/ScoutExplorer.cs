using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 정찰대 자동 탐색 스킬 (한 팀, core ScoutExplorer 와 같은 규칙). <see cref="UnitStrategy.AutoExplore"/> 가 켜진 정찰대를
    /// 맵 곳곳으로 알아서 보낸다.
    /// · 맵을 큰 구역(<see cref="RegionSize"/>)으로 나눠, 이 팀 탐색 정찰대가 마지막으로 들른 시각을 기억한다.
    /// · 할 일이 없는 탐색 정찰대마다 "오래 안 간 곳일수록, 가까울수록" 좋은 구역을 골라 이동시킨다 (여럿이면 흩어진다).
    /// · 싸우는 중이면 기다리고, 도착했거나 너무 오래 걸리면(막힘) 다음 구역을 고른다.
    /// · 적 정찰대가 쫓아오면 돌아서서 맞서 싸운다.
    /// · 팀 시야로 한 번도 못 본 구역을 먼저 가고, 보이는 적 본대가 있는 구역과 그 이웃은 피한다.
    /// 계산량은 판단마다 (탐색 정찰대 수 × 구역 수).
    /// </summary>
    public sealed partial class ScoutExplorer
    {
        public const float RegionSize = 32f;
        public const float ThinkInterval = 0.5f;

        /// <summary>판단 한 번에 새로 출발시키는 정찰대 수 (이동 명령마다 흐름장을 만들므로 한꺼번에 몰리지 않게).</summary>
        public const int MaxDispatchPerThink = 4;

        const float SecondsPerMeter = 0.4f;
        const float NeverVisitedAge = 100000f;
        const float SeenByTeamAge = 300f;

        /// <summary>구역에 보이는 적 본대가 이만큼 있으면 위험 구역으로 피한다.</summary>
        public const int DangerUnits = 5;

        readonly Battlefield _world;
        readonly int _cols, _rows;
        readonly float[] _lastVisit;
        readonly Dictionary<Entity, Job> _jobs = new Dictionary<Entity, Job>();
        readonly Dictionary<Entity, List<Entity>> _followers = new Dictionary<Entity, List<Entity>>();   // 정찰대 앞 팀원 → 함께 가는 팀원
        HashSet<int> _danger = new HashSet<int>();
        float _time, _timer;

        struct Job
        {
            public int Region;
            public float2 Target;
            public float Deadline;
        }

        public ScoutExplorer(Battlefield world, byte team)
        {
            _world = world;
            Team = team;
            _cols = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfWidth / RegionSize));
            _rows = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfHeight / RegionSize));
            _lastVisit = new float[_cols * _rows];
            Array.Fill(_lastVisit, float.NegativeInfinity);
            _timer = SimPhase.ExplorerOffset(team);   // 팀마다 다른 틱에 (SimPhase.cs)
        }

        public byte Team { get; }

        /// <summary>지금까지 보낸 탐색 이동 수 (확인용).</summary>
        public int Trips { get; private set; }

        /// <summary>쫓아온 적 정찰대에 맞서 싸운 횟수 (확인용).</summary>
        public int Duels { get; private set; }

        /// <summary>적 본대를 피해 목표를 바꾼 횟수 (확인용).</summary>
        public int Evasions { get; private set; }

        /// <summary>한 번이라도 들른 구역 수 (확인용).</summary>
        public int VisitedRegions => _lastVisit.Count(t => !float.IsNegativeInfinity(t));

        public int RegionCount => _lastVisit.Length;

        /// <summary>자동 탐색을 켤 수 있는 유닛 (정찰대).</summary>
        public static bool CanExplore(in UnitStats stats) => stats.IsScout;

        /// <summary>탐색 정찰대가 가는 중인 목표 (확인·화면 표시용).</summary>
        public float2? TargetOf(Entity unit) => _jobs.TryGetValue(unit, out var job) ? job.Target : (float2?)null;

        public void Update(float dt)
        {
            _time += dt;
            _timer -= dt;
            if (_timer > 0f) return;
            _timer += ThinkInterval;
            Think();
        }

        void Think()
        {
            var units = _world.Units();
            var scouts = units.Where(u => u.Team == Team && u.Strategy.AutoExplore && CanExplore(u.Stats)).ToList();

            // 끝난(꺼졌거나 죽은) 정찰대의 일은 지운다
            if (_jobs.Count > 0)
            {
                var active = new HashSet<Entity>(scouts.Select(u => u.Entity));
                foreach (var id in _jobs.Keys.Where(id => !active.Contains(id)).ToList()) _jobs.Remove(id);
            }

            foreach (var u in scouts) MarkVisited(u);

            // 정찰대 편성: 같은 정찰대의 탐색 정찰대는 한 덩어리로 움직인다 (번호 순 첫 팀원이 구역을 고르고 나머지는 따라감)
            var roster = _world.ScoutsOf(Team);
            var exploring = new HashSet<Entity>(scouts.Select(u => u.Entity));
            _followers.Clear();
            var leaders = new List<UnitView>();
            var seenTeams = new HashSet<int>();
            foreach (var u in scouts)
            {
                var team = roster.TeamOf(u.Entity);
                if (team == null) { leaders.Add(u); continue; }
                if (!seenTeams.Add(team.Index)) continue;
                leaders.Add(u);
                var group = new List<Entity>();
                foreach (var m in team.Units)
                    if (m != u.Entity && exploring.Contains(m)) group.Add(m);
                _followers[u.Entity] = group;
            }
            scouts = leaders;

            // 탐색 정찰대를 쫓는 적 정찰대 (유닛 수에 비례하는 한 번 훑기)
            Dictionary<Entity, Entity> chasedBy = null;
            if (scouts.Count > 0)
            {
                var explorerIds = new HashSet<Entity>(scouts.Select(u => u.Entity));
                foreach (var e in units)
                    if (e.Team != Team && e.Stats.IsScout && e.Combat.Target != Entity.Null && explorerIds.Contains(e.Combat.Target))
                    {
                        chasedBy ??= new Dictionary<Entity, Entity>();
                        if (!chasedBy.ContainsKey(e.Combat.Target)) chasedBy[e.Combat.Target] = e.Entity;
                    }
            }

            var danger = scouts.Count > 0 ? DangerRegions(units) : new HashSet<int>();
            foreach (int r in danger) _lastVisit[r] = _time;   // 위험한 곳은 "방금 본 곳"으로 쳐서 한동안 고르지 않는다

            var reserved = new HashSet<int>(_jobs.Values.Select(j => j.Region));
            int dispatched = 0;
            foreach (var u in scouts)
            {
                if (u.Combat.Target != Entity.Null) continue;   // 싸우는 중이면 끝날 때까지 기다린다
                if (chasedBy != null && chasedBy.TryGetValue(u.Entity, out var chaser))
                {
                    _world.IssueAttack(new[] { u.Entity }, chaser);   // 쫓기면 맞서 싸운다
                    Duels++;
                    continue;
                }
                if (_jobs.TryGetValue(u.Entity, out var job))
                {
                    bool arrived = math.distance(u.Position, job.Target) < RegionSize * 0.4f;
                    bool stuck = _time > job.Deadline || (!u.HasMoveOrder && !u.Motion.IsMoving);
                    bool risky = danger.Contains(job.Region);
                    if (risky) Evasions++;
                    if (!arrived && !stuck && !risky) continue;
                    _lastVisit[job.Region] = _time;   // 막혀서 못 간 곳도 들른 것으로 쳐서 같은 곳을 계속 고르지 않게
                    _jobs.Remove(u.Entity);
                    reserved.Remove(job.Region);
                }
                if (dispatched >= MaxDispatchPerThink) continue;   // 나머지는 다음 판단에
                if (SendToNextRegion(u, reserved)) dispatched++;
            }
        }

        /// <summary>정찰대 시야 안에 중심이 든 구역을 "지금 들름" 으로.</summary>
        void MarkVisited(in UnitView u)
        {
            float sight = u.Stats.SightRange;
            float reach = sight + RegionSize * 0.5f;
            var r0 = RegionOf(u.Position - reach);
            var r1 = RegionOf(u.Position + reach);
            for (int r = r0.y; r <= r1.y; r++)
                for (int c = r0.x; c <= r1.x; c++)
                    if (math.distance(CenterOf(c, r), u.Position) <= sight + RegionSize * 0.25f)
                        _lastVisit[r * _cols + c] = _time;
        }

        bool SendToNextRegion(in UnitView u, HashSet<int> reserved)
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
                float score = age - math.distance(u.Position, center) * SecondsPerMeter;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            if (best < 0) return false;

            var target = _world.Terrain.NearestPassable(CenterOf(best % _cols, best / _cols), u.Stats.Mounted);
            float distance = math.distance(u.Position, target);
            float deadline = _time + distance / math.max(u.Stats.MoveSpeed, 0.5f) * 2f + 10f;
            _jobs[u.Entity] = new Job { Region = best, Target = target, Deadline = deadline };
            reserved.Add(best);
            var movers = new List<Entity> { u.Entity };
            if (_followers.TryGetValue(u.Entity, out var group)) movers.AddRange(group);
            _world.IssueMove(movers, target);
            Trips++;
            return true;
        }

        /// <summary>보이는 적 본대가 <see cref="DangerUnits"/> 기 이상 있는 구역과 그 8방향 이웃.</summary>
        HashSet<int> DangerRegions(IReadOnlyList<UnitView> units)
        {
            var vision = _world.VisionOf(Team);
            var counts = new Dictionary<int, int>();
            foreach (var e in units)
            {
                if (e.Team == Team || e.Stats.IsScout || e.IsHiddenFrom(Team) || !vision.IsVisible(e.Position)) continue;
                var rc = RegionOf(e.Position);
                int key = rc.y * _cols + rc.x;
                counts.TryGetValue(key, out int n);
                counts[key] = n + 1;
            }
            var danger = new HashSet<int>();
            foreach (var kv in counts)
            {
                if (kv.Value < DangerUnits) continue;
                int c = kv.Key % _cols, r = kv.Key / _cols;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (c + dx >= 0 && c + dx < _cols && r + dy >= 0 && r + dy < _rows)
                            danger.Add((r + dy) * _cols + c + dx);
            }
            _danger = danger;
            return danger;
        }

        int2 RegionOf(float2 p)
            => new int2(Math.Clamp((int)((p.x + _world.Terrain.HalfWidth) / RegionSize), 0, _cols - 1),
                        Math.Clamp((int)((p.y + _world.Terrain.HalfHeight) / RegionSize), 0, _rows - 1));

        float2 CenterOf(int col, int row)
            => new float2(MathF.Min((col + 0.5f) * RegionSize, 2f * _world.Terrain.HalfWidth) - _world.Terrain.HalfWidth,
                          MathF.Min((row + 0.5f) * RegionSize, 2f * _world.Terrain.HalfHeight) - _world.Terrain.HalfHeight);
    }
}
