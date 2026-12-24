using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 보급 수레의 수치·규칙 (사용자 결정 2026-12-22, docs/game-design.md 13-2 2단계). 수치는 임시값, 밸런스 때 조정.
    /// 수레는 병종 목록(<see cref="UnitCatalog"/>)에 들지 않는 비전투 유닛이다: 병종 번호가 <see cref="TypeId"/> 이고 상태는 <see cref="UnitStrategy"/> 의 Cart 칸에 있다.
    /// </summary>
    public static class SupplyCartRules
    {
        /// <summary>수레의 병종 번호 (-1 은 능력치로만 만든 시험용 유닛).</summary>
        public const int TypeId = -2;

        /// <summary>훈련 대기열에서 수레를 뜻하는 번호.</summary>
        public const int QueueId = 900;

        public const string Name = "보급 수레";

        /// <summary>싣는 식량.</summary>
        public const float Capacity = 100f;

        /// <summary>보급원에서 싣는 속도 (초당 식량).</summary>
        public const float LoadPerSecond = 25f;

        /// <summary>부대 식량이 이 비율 아래로 떨어지면 채운다.</summary>
        public const float RefillBelow = 0.5f;

        /// <summary>부대 가운데에서 이 거리 안이면 식량을 내린다 (m). 따라갈 때는 이보다 조금 가까이 선다.</summary>
        public const float DeliverRange = 14f, FollowDistance = 9f;

        /// <summary>목적지가 이만큼(m) 바뀌었을 때만 새로 길을 잡는다.</summary>
        public const float RepathDistance = 8f;

        /// <summary>약탈: 수레를 죽인 팀이 실은 식량에서 가져가는 비율.</summary>
        public const float LootShare = 0.5f;

        public const int MaxPerTeam = 10;
        public const float TrainSeconds = 15f;
        public static readonly Cost Price = new Cost(60f, 60f, 0f);

        /// <summary>느리고 약하다. 공격하지 않는다 (<see cref="UnitUpdateSystem"/> 이 대상을 찾지 않게 한다).</summary>
        public static readonly UnitStats Stats = MakeStats();

        static UnitStats MakeStats()
        {
            var s = UnitStats.Base(UnitClass.Infantry, WeaponKind.Dagger, ArmorType.Light, 80, 3.5f, 0f, DamageType.Slash, 1f, 1f);
            s.Radius = 0.6f;
            return s;
        }

        /// <summary>수레가 움직이는 주기 (틱)와 그 안의 위상 (보급·시야·부대 정리와 다른 틱).</summary>
        public const int IntervalTicks = 30, Phase = 27;

        /// <summary>
        /// 자동 지정: 병사가 있는 부대 가운데 수레가 가장 적은 곳, 같으면 식량이 가장 모자란 곳. 없으면 -1.
        /// </summary>
        public static int PickSquad(IReadOnlyList<Squad> squads, int[] carts)
        {
            int best = -1;
            for (int i = 0; i < squads.Count; i++)
            {
                if (squads[i].Count == 0) continue;
                if (best < 0 || carts[i] < carts[best] || (carts[i] == carts[best] && FoodRatio(squads[i]) < FoodRatio(squads[best]))) best = i;
            }
            return best;
        }

        static float FoodRatio(Squad s) => s.FoodCapacity > 0f ? s.Food / s.FoodCapacity : 1f;
    }

    /// <summary>
    /// 보급 수레 (13-2 2단계): 사령부·저장소에서 만든다. 보급망에서 식량을 싣고 지정 부대가 보급 범위를 벗어나면 따라가
    /// 부대 식량이 절반 아래일 때 채운다. 비면 가장 가까운 보급원으로 돌아가 다시 싣는다. 수레를 죽인 팀은 실은 식량의 절반을 빼앗는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        public bool IsSupplyCart(Entity unit) => IsAlive(unit) && EntityManager.GetComponentData<UnitCore>(unit).TypeId == SupplyCartRules.TypeId;

        /// <summary>팀의 수레 (만든 순서).</summary>
        public List<Entity> SupplyCartsOf(byte team) => UnitsOf(team).Where(IsSupplyCart).ToList();

        /// <summary>수레가 실은 식량.</summary>
        public float CartLoad(Entity cart) => EntityManager.GetComponentData<UnitStrategy>(cart).CartLoad;

        /// <summary>수레가 따라가는 부대 번호 (0 부터). 없으면 null.</summary>
        public int? CartSquad(Entity cart)
        {
            int s = EntityManager.GetComponentData<UnitStrategy>(cart).CartSquad;
            return s > 0 ? s - 1 : (int?)null;
        }

        /// <summary>플레이어가 부대를 직접 지정했는지 (아니면 자동).</summary>
        public bool CartAssigned(Entity cart) => EntityManager.GetComponentData<UnitStrategy>(cart).CartManual;

        /// <summary>수레를 부대에 지정한다. null 이면 자동 지정으로 돌린다.</summary>
        public void AssignCart(Entity cart, int? squad)
        {
            if (!IsSupplyCart(cart)) return;
            var s = EntityManager.GetComponentData<UnitStrategy>(cart);
            s.CartManual = squad.HasValue;
            s.CartSquad = (byte)(squad is int i ? i + 1 : 0);
            EntityManager.SetComponentData(cart, s);
            Changed();
        }

        public Entity SpawnSupplyCart(byte team, float2 position, float load = 0f)
        {
            var cart = Spawn(SupplyCartRules.Stats, SupplyCartRules.TypeId, team, position, null);
            var s = EntityManager.GetComponentData<UnitStrategy>(cart);
            s.IsCart = true;
            s.CartLoad = math.clamp(load, 0f, SupplyCartRules.Capacity);
            EntityManager.SetComponentData(cart, s);
            return cart;
        }

        /// <summary>수레를 만들 수 있는 건물인지.</summary>
        public static bool TrainsCarts(BuildingKind kind) => kind == BuildingKind.CommandCenter || kind == BuildingKind.Storehouse;

        /// <summary>사령부·저장소에서 수레를 만든다 (비용 선불, 대기열은 병력과 함께 쓴다).</summary>
        public TrainResult TrainSupplyCart(Entity building)
        {
            if (!IsBuilding(building)) return TrainResult.NotABuilding;
            var b = BuildingOf(building);
            if (!b.Complete) return TrainResult.NotComplete;
            if (!TrainsCarts(b.Kind)) return TrainResult.WrongBuilding;
            byte team = TeamOf(building);
            if (QueueLength(building) >= EconomyRules.MaxQueue || CartsAndQueued(team) >= SupplyCartRules.MaxPerTeam) return TrainResult.QueueFull;
            var economy = EconomyOf(team);
            if (economy == null) return TrainResult.NotEnoughFood;
            switch (economy.Lacks(SupplyCartRules.Price))
            {
                case Shortage.Food: return TrainResult.NotEnoughFood;
                case Shortage.Wood: return TrainResult.NotEnoughWood;
                case Shortage.Stone: return TrainResult.NotEnoughStone;
            }
            economy.Pay(SupplyCartRules.Price);
            if (!_trainQueues.TryGetValue(building, out var queue)) _trainQueues[building] = queue = new Queue<int>();
            queue.Enqueue(SupplyCartRules.QueueId);
            return TrainResult.Ok;
        }

        int CartsAndQueued(byte team)
        {
            int n = SupplyCartsOf(team).Count;
            foreach (var e in BuildingsOf(team)) n += QueuedCarts(e);
            return n;
        }

        /// <summary>건물이 만들고 있거나 대기열에 둔 수레 수.</summary>
        public int QueuedCarts(Entity building)
        {
            int n = BuildingOf(building).Training == SupplyCartRules.QueueId ? 1 : 0;
            if (_trainQueues.TryGetValue(building, out var q)) n += q.Count(id => id == SupplyCartRules.QueueId);
            return n;
        }

        /// <summary>이번 틱에 죽은 수레의 약탈 (죽인 유닛이 다른 팀이고 아직 살아 있을 때).</summary>
        void LootDeadCarts()
        {
            foreach (var d in _deadThisTick)
            {
                if (d.CartLoad <= 0f || d.Killer == Entity.Null || !IsAlive(d.Killer)) continue;
                byte team = TeamOf(d.Killer);
                if (team == d.Team || !_economies.TryGetValue(team, out var economy)) continue;
                economy.Food += math.min(d.CartLoad * SupplyCartRules.LootShare, math.max(0f, economy.Capacity - economy.Food));
            }
        }

        /// <summary>수레마다 싣기·따라가기·내리기·돌아가기를 한 번씩 (<see cref="SupplyCartRules.IntervalTicks"/> 마다).</summary>
        void UpdateSupplyCarts(float elapsed)
        {
            var carts = new List<(Entity Entity, UnitCore Core, byte Team)>();
            using (var entities = _supplyQuery.ToEntityArray(Allocator.Temp))
            using (var cores = _supplyQuery.ToComponentDataArray<UnitCore>(Allocator.Temp))
            using (var teams = _supplyQuery.ToComponentDataArray<Team>(Allocator.Temp))
                for (int i = 0; i < entities.Length; i++)
                    if (cores[i].TypeId == SupplyCartRules.TypeId && _economies.ContainsKey(teams[i].Value)) carts.Add((entities[i], cores[i], teams[i].Value));
            if (carts.Count == 0) return;
            carts.Sort((a, b) => a.Core.Id.CompareTo(b.Core.Id));   // 같은 결과를 위해 만든 순서로

            var sources = SupplySources();
            foreach (var group in carts.GroupBy(c => c.Team).OrderBy(g => g.Key))
            {
                var squads = SquadsOf(group.Key).Squads;
                var economy = _economies[group.Key];
                sources.TryGetValue(group.Key, out var network);
                var counts = new int[squads.Count];
                foreach (var c in group)
                    if (CartSquad(c.Entity) is int s && s < counts.Length) counts[s]++;
                foreach (var c in group) UpdateCart(c.Entity, c.Core, squads, counts, economy, network, elapsed);
            }
            Changed();
        }

        void UpdateCart(Entity cart, in UnitCore core, IReadOnlyList<Squad> squads, int[] counts, TeamEconomy economy,
                        List<(float2 Position, float Radius)> network, float elapsed)
        {
            var em = EntityManager;
            var state = em.GetComponentData<UnitStrategy>(cart);
            var position = PositionOf(cart);

            // 지정 부대가 없어졌으면 다시 고른다. 직접 지정한 부대가 비면 자동으로 돌아간다
            int squadIndex = state.CartSquad - 1;
            if (squadIndex < 0 || squadIndex >= squads.Count || squads[squadIndex].Count == 0)
            {
                if (squadIndex >= 0 && squadIndex < counts.Length) counts[squadIndex]--;
                squadIndex = SupplyCartRules.PickSquad(squads, counts);
                if (squadIndex >= 0) counts[squadIndex]++;
                state.CartManual = false;
                state.CartSquad = (byte)(squadIndex + 1);
            }

            // 싣기: 보급망 안이면 팀 식량에서
            bool inNetwork = InNetwork(network, position);
            if (inNetwork && state.CartLoad < SupplyCartRules.Capacity)
            {
                float take = math.min(math.min(SupplyCartRules.LoadPerSecond * elapsed, SupplyCartRules.Capacity - state.CartLoad), math.max(0f, economy.Food));
                economy.Food -= take;
                state.CartLoad += take;
            }

            var squad = squadIndex >= 0 ? squads[squadIndex] : null;
            var center = squad != null ? SquadCenter(squad) : null;

            // 내리기: 보급 범위 밖 부대의 식량이 절반 아래일 때
            if (center is float2 at && state.CartLoad > 0f && !InNetwork(network, at)
                && math.distance(position, at) <= SupplyCartRules.DeliverRange && squad.Food < squad.FoodCapacity * SupplyCartRules.RefillBelow)
            {
                float give = math.min(state.CartLoad, squad.FoodCapacity - squad.Food);
                squad.Food += give;
                state.CartLoad -= give;
            }

            if (state.CartLoad < 1f) state.CartReturning = true;
            else if (state.CartLoad >= SupplyCartRules.Capacity - 0.5f || (inNetwork && economy.Food <= 0f)) state.CartReturning = false;
            em.SetComponentData(cart, state);

            // 갈 곳: 비었거나 부대가 보급망 안이면 보급망에서 기다리고, 아니면 부대를 따라간다
            if (state.CartReturning || center == null || InNetwork(network, center.Value))
            {
                if (inNetwork && (state.CartReturning || center == null)) { HaltCart(cart); return; }
                if (NearestSource(network, center != null && !state.CartReturning ? center.Value : position) is not { } source) { HaltCart(cart); return; }
                // 부대에 가장 가까운 보급원(보급망 끝)의 중심에서 조금 떨어진 자리
                var away = math.normalizesafe(position - source.Position, new float2(0f, -1f));
                var wait = source.Position + away * math.min(source.Radius * 0.6f, 12f);
                if (math.distance(position, source.Position) <= source.Radius * 0.8f) HaltCart(cart);
                else MoveCart(cart, core, wait, null);
                return;
            }
            if (math.distance(position, center.Value) <= SupplyCartRules.FollowDistance) HaltCart(cart);
            else MoveCart(cart, core, center.Value, squad);
        }

        static bool InNetwork(List<(float2 Position, float Radius)> network, float2 p)
        {
            if (network == null) return false;
            foreach (var s in network)
                if (math.distancesq(p, s.Position) <= s.Radius * s.Radius) return true;
            return false;
        }

        static (float2 Position, float Radius)? NearestSource(List<(float2 Position, float Radius)> network, float2 p)
        {
            if (network == null || network.Count == 0) return null;
            var best = network[0];
            foreach (var s in network)
                if (math.distancesq(p, s.Position) < math.distancesq(p, best.Position)) best = s;
            return best;
        }

        void HaltCart(Entity cart)
        {
            if (OrderOf(cart).Kind != OrderKind.None) Stop(new[] { cart });
        }

        /// <summary>
        /// 수레를 보낸다. 목적지가 거의 그대로면 하던 이동을 잇고, 곧장 갈 수 있으면 흐름장 없이, 막혀 있으면 같은 곳으로 가는
        /// 보병 부대원의 흐름장을 함께 쓴다. 둘 다 안 될 때만 새 흐름장을 만든다.
        /// </summary>
        void MoveCart(Entity cart, in UnitCore core, float2 goal, Squad follow)
        {
            var order = OrderOf(cart);
            goal = Terrain.NearestPassable(goal);
            if (order.Kind == OrderKind.Move && math.distance(order.Slot, goal) < SupplyCartRules.RepathDistance) return;
            if (Pathfinder.IsDirectRouteOk(Terrain, PositionOf(cart), goal, core.Stats.Mounted))
            {
                StartMove(cart, core, goal, -1, 0f, OrderKind.Move);
                return;
            }
            if (follow != null)
                foreach (var u in follow.Units)
                {
                    if (!IsAlive(u) || EntityManager.GetComponentData<UnitCore>(u).Stats.Mounted != core.Stats.Mounted) continue;
                    var lead = OrderOf(u);
                    if ((lead.Kind != OrderKind.Move && lead.Kind != OrderKind.AttackMove) || lead.FlowSlot < 0) continue;
                    if (order.Kind == OrderKind.Move && order.FlowSlot == lead.FlowSlot) return;   // 이미 같은 길
                    StartMove(cart, core, lead.Slot, lead.FlowSlot, 0f, OrderKind.Move);
                    return;
                }
            StartMove(cart, core, goal, RequestFlow(goal, core.Stats.Mounted), 0f, OrderKind.Move);
        }
    }
}
