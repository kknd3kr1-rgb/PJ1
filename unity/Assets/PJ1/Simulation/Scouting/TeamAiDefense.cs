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
    /// </summary>
    public sealed partial class TeamAi
    {
        public const float HomeDefendRadius = 80f;

        /// <summary>이 거리 안의 병력만 부른다 (멀리 공격 나간 병력은 그대로 둔다).</summary>
        public const float HomeCallRadius = 200f;

        public const int HomeDefendRatio = 2;

        /// <summary>이미 막으러 가는 중으로 보는 거리: 명령 자리·싸우는 자리가 적 한가운데에서 이 안.</summary>
        const float HomeGoingRadius = 40f;

        /// <summary>이번 판단에서 본진을 막는 유닛 (주둔 병력으로 세지 않는다).</summary>
        readonly HashSet<Entity> _defending = new HashSet<Entity>();

        /// <summary>본진을 막으러 보낸 유닛 수 (누적).</summary>
        public int HomeDefendersSent { get; private set; }

        void DefendHome(List<UnitView> idle, IReadOnlyList<UnitView> units)
        {
            _defending.Clear();
            if (Economy == null) return;
            var homes = _world.BuildingsOf(Team).Where(b => _world.BuildingOf(b).Kind == BuildingKind.CommandCenter).Select(b => _world.PositionOf(b)).ToList();
            if (homes.Count == 0) return;

            var at = float2.zero;
            int threat = 0;
            foreach (var u in units)
            {
                if (u.Team == Team || u.Stats.IsScout || IsWorker(u) || !Knows(u)) continue;
                bool near = false;
                foreach (var h in homes) near |= math.distancesq(h, u.Position) <= HomeDefendRadius * HomeDefendRadius;
                if (!near) continue;
                at += u.Position;
                threat++;
            }
            if (threat == 0) return;
            at /= threat;

            float going2 = HomeGoingRadius * HomeGoingRadius;
            var free = new List<UnitView>();
            foreach (var u in units)
            {
                if (u.Team != Team || u.Stats.IsScout || IsWorker(u) || u.Strategy.AutoExplore || _huntTargetOf.ContainsKey(u.Entity) || _forwardScouts.ContainsKey(u.Entity)) continue;
                bool fighting = u.Combat.Target != Entity.Null;
                if (fighting ? math.distancesq(u.Position, at) <= going2 : u.HasMoveOrder && math.distancesq(u.Order.Slot, at) <= going2) _defending.Add(u.Entity);
                else if (!fighting && math.distancesq(u.Position, at) <= HomeCallRadius * HomeCallRadius) free.Add(u);
            }
            int need = threat * HomeDefendRatio - _defending.Count;
            if (need > 0 && free.Count > 0)
            {
                var pool = new HashSet<Entity>(free.Select(u => u.Entity));
                var go = TakeWholeSquads(free.OrderBy(u => math.distancesq(u.Position, at)).ThenBy(u => u.Id), need, pool, free);
                var roster = _world.SquadsOf(Team);
                foreach (var group in go.GroupBy(u => roster.SquadOf(u.Entity) ?? -1).OrderBy(g => g.Key))
                {
                    var list = group.ToList();
                    if (group.Key >= 0) AttackInFormation(roster.Squads[group.Key], list, at);
                    else _world.IssueAttackMove(list.Select(u => u.Entity).ToList(), at);
                    OrdersIssued++;
                    UnitsOrdered += list.Count;
                }
                foreach (var u in go) _defending.Add(u.Entity);
                HomeDefendersSent += go.Count;
            }
            idle.RemoveAll(u => _defending.Contains(u.Entity));
            foreach (var sent in _garrisonOrders.Values) sent.RemoveAll(_defending.Contains);
            foreach (var sent in _guardOrders.Values) sent.RemoveAll(_defending.Contains);
        }
    }
}
