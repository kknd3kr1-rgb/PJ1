using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>안내가 함께 쓰는 판정: 첫 게임 안내(<see cref="FirstGameGuide"/>)와 연습 미션(<see cref="MissionRunner"/>).</summary>
    public static class GuideChecks
    {
        /// <summary>일꾼·정찰대·보급 수레·공성 병기가 아닌 전투 병력인지.</summary>
        public static bool IsSoldier(Battlefield field, Entity unit)
            => field.TypeOf(unit)?.Id != UnitCatalog.Worker.Id && !field.IsScoutUnit(unit) && !field.IsSupplyCart(unit) && !field.IsSiege(unit);

        /// <summary>플레이어가 내린 공격 이동을 받은 병사가 있는지 (순찰·합류·출격·제자리로는 빼고).</summary>
        public static bool AnyAttackMove(Battlefield field, byte team)
        {
            foreach (var u in field.UnitsOf(team))
            {
                var o = field.OrderOf(u);
                if (o.Kind == OrderKind.AttackMove && !o.Patrolling && !o.Joining && !o.Sally && !o.Returning && IsSoldier(field, u)) return true;
            }
            return false;
        }

        /// <summary>
        /// 함께 행군하던(속도 제한이 있던) 유닛이 같은 명령 그대로 제한만 풀렸으면 뛰기다 (<see cref="Battlefield.Sprint"/>).
        /// marching 은 부르는 쪽이 들고 있는 지난 행군 상태 (매 틱 불러야 한다).
        /// </summary>
        public static bool AnySprint(Battlefield field, byte team, Dictionary<Entity, UnitOrder> marching)
        {
            foreach (var u in field.UnitsOf(team))
            {
                var order = field.OrderOf(u);
                bool moving = order.Kind == OrderKind.Move || order.Kind == OrderKind.AttackMove;
                if (moving && order.GroupSpeed > 0f) { marching[u] = order; continue; }
                if (!marching.TryGetValue(u, out var before)) continue;
                if (moving && !order.Retreating && order.Kind == before.Kind && math.all(order.Slot == before.Slot)) return true;
                marching.Remove(u);
            }
            return false;
        }
    }
}
