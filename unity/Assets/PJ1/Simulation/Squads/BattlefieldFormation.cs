using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 진형 이동 (사용자 요청 2026-12-17, docs/game-design.md 12장).
    /// 무리(부대) 하나: 그 진형으로 부대원을 역할(근접·기병·궁병)에 맞춰 세운다.
    /// 무리 여럿: 전군 진형으로 무리 덩어리를 놓고, 각 무리는 자기 진형을 유지한다. 모두 가장 느린 유닛 속도로 함께 움직인다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>
        /// groups[i] 를 groupKinds[i] 진형으로, 무리들은 armyKind 진형으로 target 에 세운다.
        /// facing 이 없으면 지금 무리 중심에서 target 쪽을 바라본다 (target 이 중심과 같으면 유닛들이 보던 방향).
        /// </summary>
        public void IssueFormationMove(IReadOnlyList<IReadOnlyList<Entity>> groups, IReadOnlyList<FormationKind> groupKinds, FormationKind armyKind,
            float2 target, float2? facing = null, bool attackMove = false)
        {
            var em = EntityManager;
            var alive = new List<List<Entity>>();
            var kinds = new List<FormationKind>();
            for (int g = 0; g < groups.Count; g++)
            {
                var list = groups[g].Where(IsAlive).Distinct().ToList();
                if (list.Count == 0) continue;
                alive.Add(list);
                kinds.Add(groupKinds[math.min(g, groupKinds.Count - 1)]);
            }
            if (alive.Count == 0) return;
            var all = alive.SelectMany(x => x).ToList();
            CancelGather(all);
            Changed();

            target = Terrain.NearestPassable(target);
            var center = float2.zero;
            foreach (var u in all) center += PositionOf(u);
            center /= all.Count;
            float2 forward = facing ?? (target - center);
            if (math.lengthsq(forward) < 1f)   // 제자리 진형: 유닛들이 보던 방향
            {
                forward = float2.zero;
                foreach (var u in all) forward += em.GetComponentData<Facing>(u).Value;
            }
            forward = math.lengthsq(forward) > 1e-6f ? math.normalize(forward) : new float2(0, 1);

            var cores = all.ToDictionary(u => u, u => em.GetComponentData<UnitCore>(u));
            float groupSpeed = cores.Values.Min(c => c.Stats.MoveSpeed);

            // 무리마다 진형 슬롯과 크기
            var groupSlots = new List<List<float2>>();
            var groupSpacing = new List<float>();
            var extents = new List<float2>();
            for (int g = 0; g < alive.Count; g++)
            {
                float spacing = alive[g].Max(u => cores[u].Stats.Radius) * 2.4f;
                var slots = Formation.Slots(kinds[g], alive[g].Count, spacing, forward);
                groupSlots.Add(slots);
                groupSpacing.Add(spacing);
                extents.Add(Formation.HalfExtent(slots, forward));
            }

            // 무리 덩어리 자리: 하나면 target, 여럿이면 전군 진형 (덩어리 간격 = 가장 큰 덩어리 + 여유)
            var groupCenters = new float2[alive.Count];
            if (alive.Count == 1) groupCenters[0] = target;
            else
            {
                float block = extents.Max(e => math.max(e.x, e.y)) * 2f + 4f;
                var roles = alive.Select(g => MajorityRole(g, cores)).ToList();
                var rel = alive.Select(g => Center(g) - center).ToList();
                var offsets = new float2[alive.Count];
                var ranged = Enumerable.Range(0, alive.Count).Where(g => roles[g] == FormationRole.Ranged).ToList();
                var front = Enumerable.Range(0, alive.Count).Where(g => roles[g] != FormationRole.Ranged).ToList();
                if (armyKind == FormationKind.Line && ranged.Count > 0 && front.Count > 0)
                {
                    // 전군 횡진: 궁병 부대는 앞줄(근접·기병) 뒤에 두 번째 횡진으로 따로 선다 (사용자 요청 2026-12-17)
                    PlaceRow(front, float2.zero);
                    PlaceRow(ranged, -forward * block);
                }
                else PlaceRow(Enumerable.Range(0, alive.Count).ToList(), float2.zero);

                void PlaceRow(List<int> members, float2 shift)
                {
                    var slots = Formation.Slots(armyKind, members.Count, block, forward);
                    var pick = Formation.Assign(armyKind, slots, members.Select(g => roles[g]).ToList(), members.Select(g => rel[g]).ToList(), forward, block);
                    for (int k = 0; k < members.Count; k++) offsets[members[k]] = slots[pick[k]] + shift;
                }

                // 무리 크기가 달라도 전체 무게중심이 target 에 오도록 덩어리 자리를 함께 민다
                var mass = float2.zero;
                for (int g = 0; g < alive.Count; g++) mass += offsets[g] * alive[g].Count;
                mass /= all.Count;
                for (int g = 0; g < alive.Count; g++) groupCenters[g] = target + offsets[g] - mass;
            }

            // 흐름장은 보병용·기병용 각각 한 번만 (모두 같은 목표로 가다가 자기 자리로)
            var fields = new Dictionary<bool, int>();
            int FieldFor(bool mounted)
            {
                if (!fields.TryGetValue(mounted, out int slot)) fields[mounted] = slot = RequestFlow(target, mounted);
                return slot;
            }
            var kind = attackMove ? OrderKind.AttackMove : OrderKind.Move;
            for (int g = 0; g < alive.Count; g++)
            {
                var units = alive[g];
                var c = Center(units);
                var roles = units.Select(u => Formation.RoleOf(cores[u].Stats, cores[u].TypeId)).ToList();
                var rel = units.Select(u => PositionOf(u) - c).ToList();
                var pick = Formation.Assign(kinds[g], groupSlots[g], roles, rel, forward, groupSpacing[g]);
                for (int i = 0; i < units.Count; i++)
                {
                    var core = cores[units[i]];
                    bool mounted = core.Stats.Mounted;
                    var slot = Terrain.NearestPassable(groupCenters[g] + groupSlots[g][pick[i]], mounted);
                    StartMove(units[i], core, slot, FieldFor(mounted), units.Count == 1 && alive.Count == 1 ? 0f : groupSpeed, kind);
                }
            }
            SetSquadFront(all, forward);   // 후방 공격 판정: 부대 앞 = 진형 방향
        }

        /// <summary>
        /// 고른 유닛을 부대 단위로 나눈다: 살아 있는 부대원이 모두 골라진 부대는 그 부대 하나로, 나머지는 한 덩어리로.
        /// </summary>
        public (List<Squad> Squads, List<Entity> Others) SplitBySquad(byte team, IEnumerable<Entity> units)
        {
            var set = new HashSet<Entity>(units.Where(IsAlive));
            var roster = SquadsOf(team);
            var squads = new List<Squad>();
            foreach (var sq in roster.Squads)
            {
                var members = sq.Units.Where(IsAlive).ToList();
                if (members.Count > 0 && members.All(set.Contains)) { squads.Add(sq); foreach (var m in members) set.Remove(m); }
            }
            return (squads, set.OrderBy(u => EntityManager.GetComponentData<UnitCore>(u).Id).ToList());
        }

        /// <summary>
        /// 진형을 지키는 이동: 부대가 통째로 골라졌으면 부대마다 자기 진형으로, 부대가 둘 이상이면 전군 진형으로 놓는다.
        /// 부대 단위가 아니면 지금처럼 격자 대열 이동.
        /// </summary>
        public void IssueMoveKeepingFormation(byte team, IEnumerable<Entity> units, float2 target, bool attackMove = false)
        {
            var list = units.Where(IsAlive).ToList();
            var (squads, rest) = SplitBySquad(team, list);
            if (squads.Count == 0)
            {
                if (attackMove) IssueAttackMove(list, target); else IssueMove(list, target);
                return;
            }
            var groups = squads.Select(s => (IReadOnlyList<Entity>)s.Units.Where(IsAlive).ToList()).ToList();
            var kinds = squads.Select(s => s.Formation).ToList();
            if (rest.Count > 0) { groups.Add(rest); kinds.Add(FormationKind.Box); }
            IssueFormationMove(groups, kinds, SquadsOf(team).ArmyFormation, target, null, attackMove);
        }

        /// <summary>
        /// 고른 유닛에 진형을 정하고 그 자리에서 바로 고쳐 선다 (보던 방향 유지).
        /// 부대 하나면 그 부대 진형, 부대 둘 이상이면 전군 진형(부대 덩어리 배치), 부대 단위가 아니면 고른 무리 하나로.
        /// </summary>
        public void ApplyFormation(byte team, IEnumerable<Entity> units, FormationKind kind)
        {
            var list = units.Where(IsAlive).ToList();
            if (list.Count == 0) return;
            var (squads, rest) = SplitBySquad(team, list);
            var center = float2.zero;
            foreach (var u in list) center += PositionOf(u);
            center /= list.Count;
            if (squads.Count + (rest.Count > 0 ? 1 : 0) <= 1)
            {
                if (squads.Count == 1) squads[0].Formation = kind;
                IssueFormationMove(new[] { (IReadOnlyList<Entity>)list }, new[] { kind }, kind, center);
                return;
            }
            SquadsOf(team).ArmyFormation = kind;
            var groups = squads.Select(s => (IReadOnlyList<Entity>)s.Units.Where(IsAlive).ToList()).ToList();
            var kinds = squads.Select(s => s.Formation).ToList();
            if (rest.Count > 0) { groups.Add(rest); kinds.Add(FormationKind.Box); }
            IssueFormationMove(groups, kinds, kind, center);
        }

        float2 Center(List<Entity> units)
        {
            var c = float2.zero;
            foreach (var u in units) c += PositionOf(u);
            return c / units.Count;
        }

        static FormationRole MajorityRole(List<Entity> units, Dictionary<Entity, UnitCore> cores)
            => units.GroupBy(u => Formation.RoleOf(cores[u].Stats, cores[u].TypeId)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
    }
}
