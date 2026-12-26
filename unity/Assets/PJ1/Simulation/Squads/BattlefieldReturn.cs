using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 제자리로 돌아오기 (사용자 결정 2026-12-26, docs/game-design.md "부대 단위 운용"): 명령 없이 싸우다 원래 자리
    /// (<see cref="UnitOrder.Post"/>)에서 <see cref="SquadRules.ReturnDistance"/> 넘게 벗어난 유닛을, 싸울 적이 없어지면 공격 이동으로 돌려보낸다.
    /// 원래 자리를 적는 일은 <see cref="UnitUpdateSystem"/> 이 한다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>돌려보내기를 보는 주기와 위상 (틱, 다른 주기 일과 겹치지 않게).</summary>
        const int ReturnIntervalTicks = 30, ReturnPhase = 17;

        /// <summary>원래 자리가 이 크기(m)의 같은 구역이면 흐름장 하나를 같이 쓴다.</summary>
        const float ReturnBucket = 32f;

        /// <summary>한 번에 새로 만드는 흐름장 수. 넘치면 다음 차례(0.5초 뒤)에 보낸다.</summary>
        const int ReturnFlowsPerPass = 4;

        void UpdateReturns()
        {
            using var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp);
            bool any = false;
            foreach (var o in orders) any |= o.HasPost && o.Kind == OrderKind.None;
            if (!any) return;

            var em = EntityManager;
            using var entities = _orders.ToEntityArray(Allocator.Temp);
            List<int> strayed = null;
            for (int i = 0; i < orders.Length; i++)
            {
                var o = orders[i];
                if (!o.HasPost || o.Kind != OrderKind.None || o.Joining || o.Sally) continue;
                var unit = entities[i];
                if (math.distance(em.GetComponentData<Position>(unit).Value, o.Post) <= SquadRules.ReturnDistance) continue;
                if (em.GetComponentData<UnitCombat>(unit).Target != Entity.Null || em.GetComponentData<UnitStrategy>(unit).AutoExplore) continue;
                (strayed ??= new List<int>()).Add(i);
            }
            if (strayed == null) return;

            // 먼저 돌아가던 유닛의 흐름장을 함께 쓴다
            var flows = new Dictionary<(int2 Bucket, bool Mounted), int>();
            for (int i = 0; i < orders.Length; i++)
            {
                var o = orders[i];
                if (o.Returning && o.Kind == OrderKind.AttackMove && o.FlowSlot >= 0)
                    flows.TryAdd((BucketOf(o.Slot), em.GetComponentData<UnitCore>(entities[i]).Stats.Mounted), o.FlowSlot);
            }
            int built = 0;
            foreach (int i in strayed)
            {
                var unit = entities[i];
                var core = em.GetComponentData<UnitCore>(unit);
                bool mounted = core.Stats.Mounted;
                var slot = Terrain.NearestPassable(orders[i].Post, mounted);
                var key = (BucketOf(slot), mounted);
                if (!flows.TryGetValue(key, out int flow))
                {
                    if (built >= ReturnFlowsPerPass) continue;
                    built++;
                    flows[key] = flow = RequestFlow(slot, mounted);
                }
                StartMove(unit, core, slot, flow, 0f, OrderKind.AttackMove);
                var back = em.GetComponentData<UnitOrder>(unit);
                back.Returning = true;
                em.SetComponentData(unit, back);
            }
            Changed();
        }

        static int2 BucketOf(float2 p) => (int2)math.floor(p / ReturnBucket);
    }
}
