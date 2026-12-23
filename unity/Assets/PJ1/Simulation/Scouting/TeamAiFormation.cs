using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>AI 진형 사용: 공격할 때 부대 구성에 맞는 진형으로 간다 (docs/game-design.md 13-3 의 진형 효과를 쓰도록).</summary>
    public sealed partial class TeamAi
    {
        /// <summary>
        /// 부대 구성에 맞는 공격 진형: 기병이 절반 이상이면 추행진(돌격 첫 타), 원거리가 절반 이상이면 횡진(모두 쏨), 나머지는 어린진(앞 피해 감소).
        /// </summary>
        public static FormationKind AttackFormation(int total, int cavalry, int ranged)
            => cavalry * 2 >= total ? FormationKind.Wedge : ranged * 2 >= total ? FormationKind.Line : FormationKind.FishScale;

        /// <summary>부대 하나를 구성에 맞는 진형으로 공격 이동시킨다.</summary>
        void AttackInFormation(Squad squad, List<UnitView> group, float2 goal)
        {
            int cavalry = 0, ranged = 0;
            foreach (var u in group)
            {
                var role = Formation.RoleOf(u.Stats, u.Core.TypeId);
                if (role == FormationRole.Cavalry) cavalry++;
                else if (role == FormationRole.Ranged) ranged++;
            }
            squad.Formation = AttackFormation(group.Count, cavalry, ranged);
            var units = (IReadOnlyList<Entity>)group.Select(u => u.Entity).ToList();
            _world.IssueFormationMove(new[] { units }, new[] { squad.Formation }, squad.Formation, goal, attackMove: true);
        }
    }
}
