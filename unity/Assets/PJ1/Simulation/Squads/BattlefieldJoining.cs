using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 편입된 병력의 합류 (사용자 결정 2026-12-26, docs/game-design.md "부대 단위 운용"): 부대가 어디에 있든 편입되고,
    /// 먼저 있던 부대원들의 평균 자리로 뛰어간다 (<see cref="UnitOrder.Joining"/>). 가는 길에는 사거리 안의 적 유닛하고만 싸우고 쫓지 않는다.
    /// 부대 중심 <see cref="SquadRules.JoinRadius"/> 안에 닿으면 부대의 지금 명령을 따른다.
    /// 합류 중인 병력은 부대 중심·부대 명령·AI 의 대기 판단에 넣지 않는다 (멀리 있는 새 병력이 앞 부대를 끌어당기지 않게).
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>편입된 뒤 아직 부대에 닿지 않았는지.</summary>
        public bool IsJoining(Entity unit) => IsAlive(unit) && EntityManager.GetComponentData<UnitOrder>(unit).Joining;

        /// <summary>합류 중 표시만 바꾼다 (걷기는 다음 <see cref="UpdateJoining"/> 이 시작한다).</summary>
        internal void SetJoining(Entity unit, bool joining)
        {
            if (!IsAlive(unit)) return;
            var order = EntityManager.GetComponentData<UnitOrder>(unit);
            if (order.Joining == joining) return;
            order.Joining = joining;
            EntityManager.SetComponentData(unit, order);
        }

        /// <summary>
        /// 방금 squad 에 든 유닛을 합류 중으로 표시한다 (먼저 있던 부대원이 있을 때). 이미 가까이 있으면 다음 확인 때 바로 풀린다.
        /// 합류는 <see cref="UpdateSquads"/> 가 이끌므로 경제가 없는 판에서는 표시하지 않는다.
        /// </summary>
        internal void StartJoining(Entity unit, Squad squad)
        {
            if (squad.Count > 1 && _economies.Count > 0) SetJoining(unit, true);
        }

        /// <summary>합류 중인 유닛 모두 (없으면 null). 유닛마다 EntityManager 를 부르지 않게 배열로 한 번에 본다.</summary>
        HashSet<Entity> JoiningUnits()
        {
            using var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp);
            List<int> found = null;
            for (int i = 0; i < orders.Length; i++)
                if (orders[i].Joining) (found ??= new List<int>()).Add(i);
            if (found == null) return null;
            using var entities = _orders.ToEntityArray(Allocator.Temp);
            var set = new HashSet<Entity>();
            foreach (int i in found) set.Add(entities[i]);
            return set;
        }

        /// <summary>
        /// 먼저 있던 부대원과 함께 골라진 합류 중 병력을 뺀다: 부대 명령은 모여 있는 부대원만 받고, 합류 중인 병력은 닿은 뒤에 따른다.
        /// 합류 중인 병력만 골라진 부대는 그대로 둔다 (본진 방어처럼 따로 부를 수 있게).
        /// </summary>
        List<Entity> WithoutJoiners(List<Entity> units)
        {
            var em = EntityManager;
            if (!units.Any(u => em.GetComponentData<UnitOrder>(u).Joining)) return units;
            Squad SquadOfUnit(Entity u)
            {
                var roster = SquadsOf(em.GetComponentData<Team>(u).Value);
                return roster.SquadOf(u) is int s ? roster.Squads[s] : null;
            }
            var present = new HashSet<Squad>();
            foreach (var u in units)
                if (!em.GetComponentData<UnitOrder>(u).Joining && SquadOfUnit(u) is Squad squad) present.Add(squad);
            return units.Where(u => !em.GetComponentData<UnitOrder>(u).Joining || !(SquadOfUnit(u) is Squad s) || !present.Contains(s)).ToList();
        }

        /// <summary>합류 중인 병력을 부대로 보내고, 닿은 병력은 부대 명령을 따르게 한다 (<see cref="UpdateSquads"/> 와 같은 0.5초 주기).</summary>
        void UpdateJoining()
        {
            var joining = JoiningUnits();
            if (joining == null) return;
            if (_viaPoints.Count > 0) joining.ExceptWith(_viaPoints.Keys);   // 집결 지점으로 가는 중: 닿은 뒤에 부대로
            if (joining.Count == 0) return;
            var waiting = new HashSet<Squad>();
            foreach (var u in joining)
                if (_rosters.TryGetValue(EntityManager.GetComponentData<Team>(u).Value, out var r) && r.SquadOf(u) is int s) waiting.Add(r.Squads[s]);

            int flowsLeft = SquadRules.JoinFlowsPerUpdate;
            foreach (var roster in _rosters.Values)
                foreach (var squad in roster.Squads)
                {
                    if (!waiting.Contains(squad)) continue;
                    var walkers = new List<Entity>();
                    var present = new List<Entity>();
                    foreach (var u in squad.Units)
                        if (IsAlive(u)) (joining.Contains(u) ? walkers : present).Add(u);
                    if (present.Count == 0)   // 가는 사이 부대가 전멸함: 그 자리에 서서 새 부대가 된다
                    {
                        StopCore(walkers);
                        foreach (var u in walkers) SetFrontOfMember(u, squad.Front, squad.Formation, (byte)squad.Veterancy);
                        continue;
                    }
                    var center = Center(present);   // 부대마다 한 번만 계산한다
                    JoinSquad(squad, present, walkers, center, false, ref flowsLeft);
                    JoinSquad(squad, present, walkers, center, true, ref flowsLeft);
                }
            Changed();
        }

        /// <summary>한 부대로 가는 보병(또는 기병): 닿은 병력은 부대 명령을 따르고, 나머지는 흐름장 하나를 함께 따라 부대 중심으로 간다.</summary>
        void JoinSquad(Squad squad, List<Entity> present, List<Entity> walkers, float2 center, bool mounted, ref int flowsLeft)
        {
            var em = EntityManager;
            var goal = Terrain.NearestPassable(center, mounted);   // 중심이 물·바위 위여도 닿을 수 있게
            var far = new List<Entity>();
            var arrived = new List<Entity>();
            float nearest = float.MaxValue;
            foreach (var u in walkers)
            {
                if (em.GetComponentData<UnitCore>(u).Stats.Mounted != mounted) continue;
                var at = PositionOf(u);
                float d = math.min(math.distance(at, center), math.distance(at, goal));
                if (d <= SquadRules.JoinRadius) { arrived.Add(u); continue; }
                far.Add(u);
                nearest = math.min(nearest, d);
            }
            if (arrived.Count > 0) TakeSquadOrder(squad, present, arrived, mounted);
            if (far.Count == 0) return;

            // 앞서 가던 병력의 목적지가 부대에서 아직 가까우면 그 흐름장을 함께 쓴다 (멀수록 넉넉하게)
            float tolerance = math.max(SquadRules.JoinRadius, nearest * SquadRules.JoinRefreshShare);
            var slot = goal;
            int flow = -1;
            foreach (var u in far)
            {
                var o = em.GetComponentData<UnitOrder>(u);
                if (o.Kind == OrderKind.None || o.FlowSlot < 0 || math.distance(o.Slot, goal) > tolerance) continue;
                slot = o.Slot;
                flow = o.FlowSlot;
                break;
            }
            if (flow < 0)
            {
                if (flowsLeft <= 0) return;   // 한 틱에 몰아 만들지 않는다: 하던 대로 가다가 다음 차례에
                flowsLeft--;
                flow = RequestFlow(goal, mounted);
            }
            foreach (var u in far)
            {
                var o = em.GetComponentData<UnitOrder>(u);
                if (o.Kind != OrderKind.None && o.FlowSlot == flow && math.all(o.Slot == slot)) continue;
                bool walking = o.Kind != OrderKind.None;
                var combat = em.GetComponentData<UnitCombat>(u);
                StartMove(u, em.GetComponentData<UnitCore>(u), slot, flow, 0f, OrderKind.AttackMove);
                if (walking) em.SetComponentData(u, combat);   // 길만 바뀜: 맞붙은 적은 그대로
                SetJoining(u, true);
                // 혼자 가는 동안의 앞 = 가는 방향 (부대 앞을 물려받으면 엉뚱하게 후방 공격을 맞는다)
                SetFrontOfMember(u, math.normalizesafe(goal - PositionOf(u), new float2(0f, 1f)), squad.Formation, (byte)squad.Veterancy);
            }
        }

        /// <summary>
        /// 부대에 닿은 병력에게 부대의 지금 명령을 준다: 부대원 절반 이상이 이동·공격 이동·순찰·후퇴 중이면 같은 명령을,
        /// 아니면 플레이어가 찍은 공격 대상을, 그것도 없으면 그 자리에 선다.
        /// </summary>
        void TakeSquadOrder(Squad squad, List<Entity> present, List<Entity> arrived, bool mounted)
        {
            var em = EntityManager;
            int moving = 0, holding = 0;
            Entity guide = Entity.Null, target = Entity.Null;
            bool sameKind = false;
            foreach (var u in present)
            {
                var po = em.GetComponentData<UnitOrder>(u);
                if (po.Hold || po.HoldOnArrival) holding++;
                if (po.Kind != OrderKind.None)
                {
                    moving++;
                    bool same = em.GetComponentData<UnitCore>(u).Stats.Mounted == mounted;
                    if (guide == Entity.Null || (same && !sameKind)) { guide = u; sameKind = same; }
                    continue;
                }
                var c = em.GetComponentData<UnitCombat>(u);
                if (target == Entity.Null && c.TargetIsManual && (IsAlive(c.Target) || IsBuilding(c.Target))) target = c.Target;
            }
            bool follow = moving * 2 >= present.Count && guide != Entity.Null;
            var lead = follow ? em.GetComponentData<UnitOrder>(guide) : default;
            var leadAt = follow ? PositionOf(guide) : default;
            if (follow && !sameKind)   // 보병·기병은 흐름장이 다르다
            {
                lead.FlowSlot = RequestFlow(lead.Slot, mounted);
                if (lead.Patrolling) lead.PatrolFlow = RequestFlow(lead.PatrolSlot, mounted);
            }
            foreach (var u in arrived)
            {
                if (follow)
                {
                    var offset = PositionOf(u) - leadAt;   // 지금 선 자리 그대로 나란히 간다
                    StartMove(u, em.GetComponentData<UnitCore>(u), Terrain.NearestPassable(lead.Slot + offset, mounted), lead.FlowSlot, lead.GroupSpeed, lead.Kind);
                    var order = em.GetComponentData<UnitOrder>(u);
                    order.Retreating = lead.Retreating;
                    order.CommandLockTick = lead.CommandLockTick;
                    order.HoldOnArrival = lead.HoldOnArrival;   // 지키러 가는 부대면 닿은 뒤 함께 지킨다
                    if (lead.Patrolling)
                    {
                        order.Patrolling = true;
                        order.PatrolSlot = Terrain.NearestPassable(lead.PatrolSlot + offset, mounted);
                        order.PatrolFlow = lead.PatrolFlow;
                    }
                    em.SetComponentData(u, order);
                }
                else
                {
                    var order = em.GetComponentData<UnitOrder>(u);
                    var combat = em.GetComponentData<UnitCombat>(u);
                    UnitCombatRules.ClearOrders(ref order, ref combat);
                    if (target != Entity.Null)
                    {
                        combat.Target = target;
                        combat.TargetIsManual = true;
                        combat.RepathTimer = 0f;
                    }
                    else if (holding * 2 >= present.Count && holding > 0) order.Hold = true;   // 지키는 부대에 닿으면 함께 지킨다

                    em.SetComponentData(u, order);
                    em.SetComponentData(u, combat);
                }
                SetFrontOfMember(u, squad.Front, squad.Formation, (byte)squad.Veterancy);
            }
        }
    }
}
