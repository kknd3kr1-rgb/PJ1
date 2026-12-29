using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 본진 방어 (2026-12-25, AI 재측정에서 병력 20기가 요충지에 선 채 사령부를 잃었다).
    /// 사령부 <see cref="HomeDefendRadius"/> 안에 아는 적 전투 유닛이 오면 요충지·저장소 주둔, 부대 편입을 기다리는 병력, 이동 중인 병력까지
    /// 가까운 순으로 부대째 불러 적 수의 <see cref="HomeDefendRatio"/> 배까지 보낸다. 싸우는 중인 유닛과 정찰·일꾼·공성은 부르지 않는다.
    /// 가까운 병력이 적보다 적으면 더 먼 병력(주둔·전선 수비 포함)도 부르고, 본진 가까이에서 본 적은 시야에서 사라져도 <see cref="HomeSeenMemory"/> 초 동안 센다 (2026-12-26).
    /// 시야 밖이라도 본진에서 우리를 때린 적은 <see cref="HomeHitMemory"/> 초 동안 알고, 처음 맞으면 다음 판단을 앞당긴다 (2026-12-26).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>사령부에서 이 거리 안의 적을 본진 위협으로 본다 (2026-12-26 사용자 결정, 80 → 150: 80m 에서는 부르는 사이 사령부가 무너졌다).</summary>
        public const float HomeDefendRadius = 150f;

        /// <summary>이 거리 안의 병력부터 부른다. 그 수가 적보다 적을 때만 더 먼 병력도 부른다.</summary>
        public const float HomeCallRadius = 200f;

        public const int HomeDefendRatio = 2;

        /// <summary>이미 막으러 가는 중으로 보는 거리: 명령 자리·싸우는 자리가 적 한가운데에서 이 안.</summary>
        const float HomeGoingRadius = 40f;

        /// <summary>이번 판단에서 본진을 막는 유닛 (주둔 병력으로 세지 않는다).</summary>
        readonly HashSet<Entity> _defending = new HashSet<Entity>();

        /// <summary>본진을 막으러 보낸 유닛 수 (누적).</summary>
        public int HomeDefendersSent { get; private set; }

        /// <summary>
        /// 본진에서 맞은 기억 (초). 사령부 <see cref="HomeDefendRadius"/> 안에서 우리 건물·유닛을 때린 적은 시야에 없어도 이 시간 동안 안다
        /// (2026-12-26 econ4 진단: 적 24기가 벌목장을 부수는 동안 시야 밖이라 방어를 부르지 않았다).
        /// </summary>
        public const float HomeHitMemory = 5f;

        /// <summary>맞은 기억의 때린 자리에서 이 거리(m) 안의 적을 그 공격자로 본다.</summary>
        const float HomeHitRevealRadius = 8f;

        /// <summary>본진에서 처음 맞으면 다음 판단을 판단 주기의 이 몫 안으로 당긴다 (쉬움 2초·보통 1초·어려움 0.5초).</summary>
        const float HomeHitReactShare = 0.2f;

        /// <summary>본진 가까이에서 본 적을 시야에서 사라진 뒤에도 세는 시간 (초).</summary>
        public const float HomeSeenMemory = 15f;

        /// <summary>본진 <see cref="HomeDefendRadius"/> 안에서 본 적 전투 유닛: 마지막으로 본 시각과 자리.</summary>
        readonly Dictionary<Entity, (float Time, float2 Position)> _homeSeen = new Dictionary<Entity, (float, float2)>();
        readonly List<(float Time, float2 Position)> _homeHits = new List<(float, float2)>();
        readonly List<float2> _homes = new List<float2>();
        float _clock;

        /// <summary>틱마다: 본진에서 우리 건물·유닛을 때린 적 자리를 기억한다. 사령부 자리는 판단 때 갱신한다.</summary>
        void WatchHomeHits(float dt)
        {
            _clock += dt;
            if (_homeHits.Count > 0) _homeHits.RemoveAll(h => _clock - h.Time > HomeHitMemory);
            if (_homes.Count == 0 || Economy == null) return;
            bool wasQuiet = _homeHits.Count == 0;
            var hits = _world.HitsThisTick;
            var em = _world.EntityManager;
            float r2 = HomeDefendRadius * HomeDefendRadius;
            for (int i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                if (hit.AttackerType < 0) continue;
                bool near = false;
                foreach (var h in _homes) near |= math.distancesq(h, hit.AttackerPosition) <= r2;
                if (!near || !em.Exists(hit.Target) || !em.HasComponent<Team>(hit.Target) || em.GetComponentData<Team>(hit.Target).Value != Team) continue;
                _homeHits.Add((_clock, hit.AttackerPosition));
            }
            if (wasQuiet && _homeHits.Count > 0) _timer = math.min(_timer, _interval * HomeHitReactShare);
        }

        /// <summary>본진에서 우리를 때린 적인지 (맞은 기억의 자리 가까이).</summary>
        bool HitUsNearHome(float2 p)
        {
            float r2 = HomeHitRevealRadius * HomeHitRevealRadius;
            foreach (var h in _homeHits)
                if (math.distancesq(h.Position, p) <= r2) return true;
            return false;
        }

        /// <summary>지금 본진 위협으로 세는 적 수.</summary>
        public int HomeThreat => _homeSeen.Count;

        /// <summary>사령부 자리를 갱신한다 (판단마다).</summary>
        void UpdateHomes()
        {
            _homes.Clear();
            if (Economy == null) return;
            _homes.AddRange(_world.BuildingsOf(Team).Where(b => _world.BuildingOf(b).Kind == BuildingKind.CommandCenter).Select(b => _world.PositionOf(b)));
        }

        /// <summary>1초마다·판단마다: 본진 가까이에서 아는 적을 기억한다. 조용하다가 처음 보면 다음 판단을 앞당긴다.</summary>
        void WatchHomeSeen(IReadOnlyList<UnitView> units)
        {
            if (_homes.Count == 0) { _homeSeen.Clear(); return; }
            bool wasQuiet = _homeSeen.Count == 0;
            foreach (var u in units)
            {
                if (u.Team == Team || u.Stats.IsScout || IsWorker(u)) continue;
                bool near = false;
                foreach (var h in _homes) near |= math.distancesq(h, u.Position) <= HomeDefendRadius * HomeDefendRadius;
                if (!near && !_homeSeen.ContainsKey(u.Entity)) continue;
                if (!(Knows(u) || HitUsNearHome(u.Position))) continue;
                if (near) _homeSeen[u.Entity] = (_clock, u.Position);
                else _homeSeen.Remove(u.Entity);   // 물러난 것을 보았다
            }
            if (_homeSeen.Count == 0) return;
            foreach (var e in _homeSeen.Where(s => _clock - s.Value.Time > HomeSeenMemory || !_world.IsAlive(s.Key)).Select(s => s.Key).ToList()) _homeSeen.Remove(e);
            if (wasQuiet && _homeSeen.Count > 0) _timer = math.min(_timer, _interval * HomeHitReactShare);
        }

        void DefendHome(List<UnitView> idle, IReadOnlyList<UnitView> units)
        {
            _defending.Clear();
            _hillWaiting.Clear();
            int threat = _homeSeen.Count;   // WatchHomeSeen 이 이번 판단에서 갱신했다
            if (threat == 0) { EndHill(); return; }
            // 여러 팀이 함께 오면 팀마다 따로, 큰 무리부터 막는다 (전에는 모두의 가운데로 가서 어느 쪽도 못 막았다, TeamAiFfa.cs)
            if (HomeThreatGroups() is List<(int Count, float2 At)> groups)
            {
                foreach (var g in groups) DefendHomeAt(g.Count, g.At, idle, units);
                return;
            }
            var at = float2.zero;
            foreach (var s in _homeSeen.Values) at += s.Position;
            at /= threat;
            DefendHomeAt(threat, at, idle, units);
        }

        /// <summary>at 에 온 적 threat 기를 막는다. 이 판단에서 이미 막으러 간 유닛은 빼고 센다.</summary>
        void DefendHomeAt(int threat, float2 at, List<UnitView> idle, IReadOnlyList<UnitView> units)
        {
            int before = _defending.Count;
            var taken = new HashSet<Entity>(_defending);
            float going2 = HomeGoingRadius * HomeGoingRadius;
            var free = new List<UnitView>();
            var far = new List<UnitView>();
            var hill = HomeHillFor(threat, at);   // 어려움: 언덕에서 기다렸다 받는다 (TeamAiGround.cs)
            foreach (var u in units)
            {
                if (u.Team != Team || u.Stats.IsScout || IsWorker(u) || u.Strategy.AutoExplore || _huntTargetOf.ContainsKey(u.Entity) || _forwardScouts.ContainsKey(u.Entity) || _sentries.ContainsKey(u.Entity)) continue;
                if (taken.Contains(u.Entity)) continue;   // 앞 무리를 막으러 간 유닛
                bool fighting = u.Combat.Target != Entity.Null;
                if (fighting ? math.distancesq(u.Position, at) <= going2 : u.HasMoveOrder && math.distancesq(u.Order.Slot, at) <= going2) _defending.Add(u.Entity);
                else if (hill is float2 on && OnHill(u, on)) _defending.Add(u.Entity);   // 언덕으로 가는 중이거나 거기서 기다림
                else if (!fighting) (math.distancesq(u.Position, at) <= HomeCallRadius * HomeCallRadius ? free : far).Add(u);
            }
            if (_defending.Count - before + free.Count < threat) free.AddRange(far);   // 가까운 병력만으로는 적보다 적다
            if (hill is float2 first && _hillSent.Count == 0 && !ReachesFirst(free, first, at)) hill = null;
            if (hill is float2 wait)
            {
                WaitOnHill(wait);
                HoldHill(units, wait);
            }
            var goal = hill ?? at;
            int need = threat * HomeDefendRatio - (_defending.Count - before);
            if (need > 0 && free.Count > 0)
            {
                var pool = new HashSet<Entity>(free.Select(u => u.Entity));
                var go = TakeWholeSquads(free.OrderBy(u => math.distancesq(u.Position, at)).ThenBy(u => u.Id), need, pool, free);
                var roster = _world.SquadsOf(Team);
                foreach (var group in go.GroupBy(u => roster.SquadOf(u.Entity) ?? -1).OrderBy(g => g.Key))
                {
                    var list = group.ToList();
                    if (group.Key >= 0) AttackInFormation(roster.Squads[group.Key], list, goal);
                    else _world.IssueAttackMove(list.Select(u => u.Entity).ToList(), goal);
                    OrdersIssued++;
                    UnitsOrdered += list.Count;
                }
                foreach (var u in go) _defending.Add(u.Entity);
                HomeDefendersSent += go.Count;
                if (hill != null) SentToHill(go);
            }
            idle.RemoveAll(u => _defending.Contains(u.Entity));
            foreach (var sent in _garrisonOrders.Values) sent.RemoveAll(_defending.Contains);
            foreach (var sent in _guardOrders.Values) sent.RemoveAll(_defending.Contains);
        }
    }
}
