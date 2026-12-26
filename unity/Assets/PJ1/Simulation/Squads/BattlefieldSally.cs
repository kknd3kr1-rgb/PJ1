using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 우리 성을 쏘는 투석기를 잡으러 나간 병력 (사용자 결정 2026-12-26, docs/game-design.md 6장 "성 지키기") 돌려보내기.
    /// 나가고 싸우는 판단은 <see cref="UnitUpdateSystem"/> 이 하고, 여기서는 싸울 대상이 없어진 병력을 나온 자리로 공격 이동시킨다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>돌려보내기를 보는 틱 (0.5초마다, 다른 주기 일과 겹치지 않는 위상).</summary>
        const int SallyPhase = 13;

        void UpdateSallies()
        {
            using var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp);
            bool any = false;
            foreach (var o in orders) any |= o.Sally && o.Kind == OrderKind.None;
            if (!any) return;

            var em = EntityManager;
            using var entities = _orders.ToEntityArray(Allocator.Temp);
            var forts = AllBuildings().FindAll(b => b.Building.Complete && EconomyRules.IsFort(b.Building.Kind));
            int FortOf(Entity unit, float2 slot)
            {
                byte team = em.GetComponentData<Team>(unit).Value;
                return forts.FindIndex(f => f.Team == team && math.distance(slot, f.Position) <= f.Building.Radius);
            }

            // 성마다 보병·기병 흐름장 하나씩: 먼저 돌아가던 병력의 것을 함께 쓴다
            var flows = new Dictionary<(int Fort, bool Mounted), int>();
            for (int i = 0; i < orders.Length; i++)
            {
                var o = orders[i];
                if (!o.Sally || o.Kind != OrderKind.AttackMove || o.FlowSlot < 0) continue;
                int fort = FortOf(entities[i], o.Slot);
                if (fort >= 0) flows.TryAdd((fort, em.GetComponentData<UnitCore>(entities[i]).Stats.Mounted), o.FlowSlot);
            }
            for (int i = 0; i < orders.Length; i++)
            {
                var o = orders[i];
                var unit = entities[i];
                if (!o.Sally || o.Kind != OrderKind.None || em.GetComponentData<UnitCombat>(unit).Target != Entity.Null) continue;
                int fort = FortOf(unit, o.Slot);
                if (fort < 0) continue;   // 성이 없어짐: 다음 틱에 표시가 풀린다
                var core = em.GetComponentData<UnitCore>(unit);
                bool mounted = core.Stats.Mounted;
                if (!flows.TryGetValue((fort, mounted), out int flow))
                    flows[(fort, mounted)] = flow = RequestFlow(Terrain.NearestPassable(forts[fort].Position, mounted), mounted);
                StartMove(unit, core, Terrain.NearestPassable(o.Slot, mounted), flow, 0f, OrderKind.AttackMove);
                var back = em.GetComponentData<UnitOrder>(unit);
                back.Sally = true;
                em.SetComponentData(unit, back);
            }
            Changed();
        }
    }
}
