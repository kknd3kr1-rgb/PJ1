using System.Collections.Generic;
using System.Linq;
using Unity.Entities;

namespace PJ1.Simulation
{
    /// <summary>
    /// 자리 지키기 명령 (사용자 결정 2026-12-29, unity/Logs/hold-ambush-plan.md 1부). 규칙은 <see cref="UnitOrder.Hold"/> 와 UnitUpdateSystem:
    /// 선 자리에서 지금 닿는 적만 치고 쫓지 않는다. 새 명령을 받으면 풀린다. 예약(Shift+H)은 각자 제자리에 닿았을 때 켠다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>자리 지키기 (H): 그 자리에 멈추고 지킨다. 후퇴 잠금 중이거나 부대로 가는 중인 병력은 받지 않는다. 정찰대는 자동 탐색이 꺼진다.</summary>
        public void HoldPosition(IEnumerable<Entity> units) => HoldCore(Commandable(units), onArrival: false);

        /// <summary>지키는 중이거나 닿으면 지킬 예정인지 (단추·표시용).</summary>
        public bool IsHolding(Entity unit)
        {
            if (!IsAlive(unit)) return false;
            var o = OrderOf(unit);
            return o.Hold || o.HoldOnArrival;
        }

        /// <summary>onArrival: 예약 차례에서 부를 때. 아직 가는 유닛은 닿은 뒤 켜고, 이미 선 유닛은 바로 켠다.</summary>
        void HoldCore(IEnumerable<Entity> units, bool onArrival)
        {
            Changed();
            var em = EntityManager;
            foreach (var unit in units.Where(IsAlive))
            {
                var order = em.GetComponentData<UnitOrder>(unit);
                if (onArrival && order.Kind != OrderKind.None)
                {
                    order.HoldOnArrival = true;
                    em.SetComponentData(unit, order);
                    continue;
                }
                var combat = em.GetComponentData<UnitCombat>(unit);
                UnitCombatRules.ClearOrders(ref order, ref combat);   // 그 자리에 멈춘다 (진형은 다시 짜지 않는다). 닿지 않는 대상은 다음 틱에 놓는다
                order.Hold = true;
                em.SetComponentData(unit, order);
                em.SetComponentData(unit, combat);
                SetAutoExplore(unit, false);
            }
        }
    }
}
