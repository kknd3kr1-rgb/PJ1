using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 자동 보급 수레의 수치·규칙 (사용자 결정 2026-12-24, docs/game-design.md 13-18). 수치는 임시값, 밸런스 때 조정.
    /// 수레는 병종 목록(<see cref="UnitCatalog"/>)에 들지 않는 비전투 유닛이다: 병종 번호가 <see cref="TypeId"/> 이고 상태는 <see cref="UnitStrategy"/> 의 Cart 칸에 있다.
    /// </summary>
    public static class SupplyCartRules
    {
        /// <summary>수레의 병종 번호 (-1 은 능력치로만 만든 시험용 유닛).</summary>
        public const int TypeId = -2;

        public static string Name => Lang.T("보급 수레");

        /// <summary>싣는 식량.</summary>
        public const float Capacity = 100f;

        /// <summary>본진 몫: 팀 식량을 이만큼은 남기고 싣는다 (수레가 식량을 다 가져가 본진이 굶고 건물을 못 짓지 않게). 이만큼도 못 실으면 출발하지 않는다.</summary>
        public const float KeepFood = 100f, MinLoad = 20f;

        /// <summary>팀 식량에서 지금 실을 수 있는 양.</summary>
        public static float Loadable(float teamFood) => math.max(0f, teamFood - KeepFood);

        /// <summary>보급원에서 싣는 속도 (초당 식량).</summary>
        public const float LoadPerSecond = 25f;

        /// <summary>부대 식량이 이 비율 아래로 떨어지면 채운다.</summary>
        public const float RefillBelow = 0.5f;

        /// <summary>부대 가운데에서 이 거리 안이면 식량을 내린다 (m). 따라갈 때는 이보다 조금 가까이 선다.</summary>
        public const float DeliverRange = 14f, FollowDistance = 9f;

        /// <summary>부대 하나의 수레 수: 병력 <see cref="UnitsPerCart"/> 기마다 한 대, 최대 <see cref="MaxPerSquad"/> 대 (측정 2026-12-24: 120m 밖 200기는 2대라야 거의 굶지 않음).</summary>
        public const int UnitsPerCart = 100, MaxPerSquad = 2;

        /// <summary>수레를 잃으면 이만큼 지나야 새 수레가 생긴다 (초). 보급로를 끊는 공격이 뜻을 갖게.</summary>
        public const float ReplaceSeconds = 30f;

        /// <summary>약탈: 수레를 죽인 팀이 실은 식량에서 가져가는 비율.</summary>
        public const float LootShare = 0.5f;

        /// <summary>길이 아닌 땅의 길찾기 비용 배율. 클수록 멀리 돌아도 길(흙길·돌길)로 간다. 길이 없으면 들판으로 간다.</summary>
        public const float OffRoadCost = 3f;

        /// <summary>부대가 이만큼(m) 옮기면 경로를 다시 찾는다. 지형(새 길 등)이 바뀐 것은 <see cref="RerouteSeconds"/> 초에 한 번만 본다.</summary>
        public const float RerouteDistance = 24f, RerouteSeconds = 10f;

        /// <summary>경유점에 이만큼(m) 다가가면 다음 점으로 간다.</summary>
        public const float WaypointReach = 3f;

        /// <summary>플레이어가 부대마다 찍을 수 있는 경유지 수.</summary>
        public const int MaxWaypoints = 5;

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

        /// <summary>이 병력의 부대에 붙는 수레 수.</summary>
        public static int CartsFor(int units) => units <= 0 ? 0 : math.min(MaxPerSquad, 1 + (units - 1) / UnitsPerCart);

        /// <summary>
        /// 꺾은선 path 를 따라갈 때 position 에서 다음에 향할 점의 번호: 가장 가까운 선분의 끝점, 그 끝점에 거의 닿았으면 그다음 점.
        /// back 이면 거꾸로 (시작점 쪽으로).
        /// </summary>
        public static int NextPoint(IReadOnlyList<float2> path, float2 position, bool back)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                var ab = path[i + 1] - path[i];
                float t = math.saturate(math.dot(position - path[i], ab) / math.max(math.lengthsq(ab), 1e-6f));
                float d = math.distancesq(position, path[i] + ab * t);
                if (d < bestD - 1e-4f)
                {
                    bestD = d;
                    best = i;
                }
            }
            int next = back ? best : math.min(best + 1, path.Count - 1);
            while (math.distance(position, path[next]) <= WaypointReach && (back ? next > 0 : next < path.Count - 1)) next += back ? -1 : 1;
            return next;
        }
    }

    /// <summary>한 부대의 보급 경로: 보급원에서 부대까지의 꺾은선 (점 사이는 곧장 갈 수 있음).</summary>
    public sealed class SupplyRoute
    {
        public List<float2> Path = new List<float2>();

        /// <summary>경로를 찾을 때의 보급원 자리·부대 자리·지형 번호·틱 (다시 찾을지 판단).</summary>
        public float2 Source, Goal;
        public int Terrain, Tick;
    }

    /// <summary>
    /// 자동 보급 수레 (13-18): 부대가 보급 범위를 벗어나면 가까운 보급원에서 수레가 저절로 생겨, 길을 우선으로 부대까지 식량을 나른다.
    /// 비면 돌아가 다시 싣고, 부대가 보급 범위로 돌아오면 보급원으로 가서 사라진다. 수레를 죽인 팀은 실은 식량의 절반을 빼앗는다 (13-2).
    /// 플레이어는 부대마다 경유지를 정해 경로를 고칠 수 있다 (<see cref="SetSupplyWaypoints"/>).
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<(byte Team, int Squad), SupplyRoute> _supplyRoutes = new Dictionary<(byte, int), SupplyRoute>();
        float[] _cartCost;
        RouteSearch _routeSearch;

        /// <summary>찾는 중인 경로 하나. 큰 맵에서 10ms 넘게 걸려 뒤에서 찾고, 늘 다음 수레 갱신에서 받는다 (빠르기와 상관없이 같은 결과).</summary>
        sealed class RouteSearch
        {
            public (byte Team, int Squad) Key;
            public SupplyRoute Route;
            public Task<List<float2>> Path;
        }
        int _cartCostVersion = -1;

        public bool IsSupplyCart(Entity unit) => IsAlive(unit) && EntityManager.GetComponentData<UnitCore>(unit).TypeId == SupplyCartRules.TypeId;

        /// <summary>팀의 수레 (만든 순서).</summary>
        public List<Entity> SupplyCartsOf(byte team) => UnitsOf(team).Where(IsSupplyCart).ToList();

        /// <summary>수레가 실은 식량.</summary>
        public float CartLoad(Entity cart) => EntityManager.GetComponentData<UnitStrategy>(cart).CartLoad;

        /// <summary>수레가 맡은 부대 번호 (0 부터). 없으면 null.</summary>
        public int? CartSquad(Entity cart)
        {
            int s = EntityManager.GetComponentData<UnitStrategy>(cart).CartSquad;
            return s > 0 ? s - 1 : (int?)null;
        }

        /// <summary>부대의 지금 보급 경로 (보급원 → 부대). 없으면 null. 화면 표시용.</summary>
        public SupplyRoute SupplyRouteOf(byte team, int squad) => _supplyRoutes.TryGetValue((team, squad), out var r) ? r : null;

        /// <summary>
        /// 플레이어가 부대의 보급 경로가 지날 자리를 정한다 (순서대로, 최대 <see cref="SupplyCartRules.MaxWaypoints"/>). 비우면 자동 경로로 돌아간다.
        /// 지나갈 수 없는 자리는 가장 가까운 지나갈 수 있는 자리로 바꾼다.
        /// </summary>
        public void SetSupplyWaypoints(byte team, int squad, IEnumerable<float2> points)
        {
            var s = SquadsOf(team).Squads[squad];
            s.SupplyWaypoints.Clear();
            if (points != null)
                foreach (var p in points.Take(SupplyCartRules.MaxWaypoints)) s.SupplyWaypoints.Add(Terrain.NearestPassable(p));
            _supplyRoutes.Remove((team, squad));   // 다음 갱신에서 새로 찾는다
            if (_routeSearch != null && _routeSearch.Key == (team, squad)) _routeSearch = null;
        }

        /// <summary>수레를 만든다 (squad 를 맡음).</summary>
        public Entity SpawnSupplyCart(byte team, float2 position, float load = 0f, int squad = -1)
        {
            var cart = Spawn(SupplyCartRules.Stats, SupplyCartRules.TypeId, team, position, null);
            var s = EntityManager.GetComponentData<UnitStrategy>(cart);
            s.IsCart = true;
            s.CartSquad = (byte)(squad + 1);
            s.CartLoad = math.clamp(load, 0f, SupplyCartRules.Capacity);
            EntityManager.SetComponentData(cart, s);
            return cart;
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

        /// <summary>부대마다 수레를 채우고, 수레마다 싣기·가기·내리기·돌아가기를 한 번씩 (<see cref="SupplyCartRules.IntervalTicks"/> 마다).</summary>
        void UpdateSupplyCarts(float elapsed)
        {
            // 맡은 부대 번호는 여기서 한 번만 읽는다: 앞 부대의 수레가 이번 갱신에서 사라져도 뒤 부대가 그 엔티티를 다시 읽지 않게
            var carts = new List<(Entity Entity, UnitCore Core, byte Team, byte Squad)>();
            using (var entities = _supplyQuery.ToEntityArray(Allocator.Temp))
            using (var cores = _supplyQuery.ToComponentDataArray<UnitCore>(Allocator.Temp))
            using (var teams = _supplyQuery.ToComponentDataArray<Team>(Allocator.Temp))
                for (int i = 0; i < entities.Length; i++)
                    if (cores[i].TypeId == SupplyCartRules.TypeId && _economies.ContainsKey(teams[i].Value)) carts.Add((entities[i], cores[i], teams[i].Value, EntityManager.GetComponentData<UnitStrategy>(entities[i]).CartSquad));
            carts.Sort((a, b) => a.Core.Id.CompareTo(b.Core.Id));   // 같은 결과를 위해 만든 순서로

            var sources = SupplySources();
            if (_routeSearch != null)
            {
                _routeSearch.Route.Path = _routeSearch.Path.Result;
                _supplyRoutes[_routeSearch.Key] = _routeSearch.Route;
                _routeSearch = null;
            }
            // 경로 찾기는 한 번에 한 부대만: 경로가 없거나 가장 오래된 부대부터
            (int Tick, (byte, int) Key, Squad Squad, List<(float2, float)> Network, float2 Center)? stale = null;
            foreach (byte team in _economies.Keys.OrderBy(t => t))
            {
                if (!_rosters.TryGetValue(team, out var roster)) continue;
                var economy = _economies[team];
                sources.TryGetValue(team, out var network);
                foreach (var squad in roster.Squads)
                {
                    var mine = carts.Where(c => c.Team == team && c.Squad == squad.Index + 1).ToList();
                    if (mine.Count < squad.CartsOut) squad.CartReadyTick = TickNumber + (int)(SupplyCartRules.ReplaceSeconds / SimTime.TickSeconds);   // 잃음
                    var center = SquadCenter(squad);
                    bool beyond = center is float2 at && squad.BeyondSupply && !InNetwork(network, at);
                    var key = (team, squad.Index);
                    _supplyRoutes.TryGetValue(key, out var route);
                    if (beyond && NeedsRoute(key, network, center.Value) && (stale == null || (route?.Tick ?? -1) < stale.Value.Tick))
                        stale = (route?.Tick ?? -1, key, squad, network, center.Value);

                    // 새 수레: 보급원에서 식량을 싣고 나온다
                    if (beyond && route != null && mine.Count < SupplyCartRules.CartsFor(squad.Count) && TickNumber >= squad.CartReadyTick
                        && math.min(SupplyCartRules.Loadable(economy.Food), SupplyCartRules.Capacity) is float load && load >= SupplyCartRules.MinLoad)
                    {
                        economy.Food -= load;
                        var cart = SpawnSupplyCart(team, route.Path[0], load, squad.Index);
                        mine.Add((cart, EntityManager.GetComponentData<UnitCore>(cart), team, (byte)(squad.Index + 1)));
                    }
                    int left = mine.Count;
                    foreach (var c in mine)
                        if (!UpdateCart(c.Entity, c.Core, squad, center, beyond, route, economy, network, elapsed)) left--;
                    squad.CartsOut = left;
                    if (left == 0 && !beyond) _supplyRoutes.Remove(key);
                }
            }
            if (stale is { } s) FindSupplyRoute(s.Key, s.Squad, s.Network, s.Center);
            if (carts.Count > 0) Changed();
        }

        /// <summary>수레 하나를 움직인다. 할 일이 끝나 보급원에서 사라졌으면 false.</summary>
        bool UpdateCart(Entity cart, in UnitCore core, Squad squad, float2? center, bool beyond, SupplyRoute route, TeamEconomy economy,
                        List<(float2 Position, float Radius)> network, float elapsed)
        {
            var em = EntityManager;
            var state = em.GetComponentData<UnitStrategy>(cart);
            var position = PositionOf(cart);
            bool inNetwork = InNetwork(network, position);

            if (!beyond)
            {
                // 부대가 보급 범위로 돌아왔거나 없어짐: 보급망에 들어오면 남은 식량을 돌려주고 사라진다
                if (inNetwork)
                {
                    economy.Food += math.min(state.CartLoad, math.max(0f, economy.Capacity - economy.Food));
                    em.DestroyEntity(cart);
                    Changed();
                    return false;
                }
                state.CartReturning = true;
                em.SetComponentData(cart, state);
                FollowRoute(cart, core, route, position, center, back: true, network);
                return true;
            }

            // 내리기: 부대 식량이 절반 아래일 때
            float toSquad = math.distance(position, center.Value);
            if (state.CartLoad > 0f && toSquad <= SupplyCartRules.DeliverRange && squad.Food < squad.FoodCapacity * SupplyCartRules.RefillBelow)
            {
                float give = math.min(state.CartLoad, squad.FoodCapacity - squad.Food);
                squad.Food += give;
                state.CartLoad -= give;
            }

            // 싣기: 비어서 돌아왔으면 보급망 안에서 다시 싣는다
            if (state.CartLoad < 1f) state.CartReturning = true;
            if (state.CartReturning && inNetwork)
            {
                float take = math.min(math.min(SupplyCartRules.LoadPerSecond * elapsed, SupplyCartRules.Capacity - state.CartLoad), SupplyCartRules.Loadable(economy.Food));
                economy.Food -= take;
                state.CartLoad += take;
                if (state.CartLoad >= SupplyCartRules.Capacity - 0.5f || (SupplyCartRules.Loadable(economy.Food) <= 0f && state.CartLoad >= SupplyCartRules.MinLoad)) state.CartReturning = false;
            }
            em.SetComponentData(cart, state);

            if (state.CartReturning && inNetwork) HaltCart(cart);
            else if (!state.CartReturning && toSquad <= SupplyCartRules.FollowDistance) HaltCart(cart);
            else FollowRoute(cart, core, route, position, center, state.CartReturning, network);
            return true;
        }

        /// <summary>경로의 다음 점으로 간다. 점까지 곧장 갈 수 없으면(밀려났거나 경로가 바뀜) 흐름장으로 돌아간다.</summary>
        void FollowRoute(Entity cart, in UnitCore core, SupplyRoute route, float2 position, float2? center, bool back, List<(float2 Position, float Radius)> network)
        {
            float2 goal;
            if (route != null && route.Path.Count > 0)
            {
                int next = SupplyCartRules.NextPoint(route.Path, position, back);
                goal = !back && next == route.Path.Count - 1 && center is float2 at ? Terrain.NearestPassable(at) : route.Path[next];   // 끝에서는 지금 부대 자리로
            }
            else if (NearestSource(network, position) is { } source) goal = Terrain.NearestPassable(source.Position);
            else { HaltCart(cart); return; }
            var order = OrderOf(cart);
            if (order.Kind == OrderKind.Move && math.distance(order.Slot, goal) < 1f) return;   // 이미 가는 중
            bool straight = Pathfinder.IsLinePassable(Terrain, position, goal, core.Stats.Mounted);
            StartMove(cart, core, goal, straight ? -1 : RequestFlow(goal, core.Stats.Mounted), 0f, OrderKind.Move);
        }

        bool NeedsRoute((byte Team, int Squad) key, List<(float2 Position, float Radius)> network, float2 center)
        {
            if (network == null || network.Count == 0) return false;
            if (!_supplyRoutes.TryGetValue(key, out var r)) return true;
            if (math.distance(r.Goal, center) > SupplyCartRules.RerouteDistance) return true;
            if (!network.Any(s => math.all(s.Position == r.Source))) return true;   // 보급원이 부서지거나 끊김
            return r.Terrain != Terrain.ContentVersion && TickNumber - r.Tick >= SupplyCartRules.RerouteSeconds / SimTime.TickSeconds;
        }

        /// <summary>보급원 → (플레이어가 정한 경유지) → 부대의 경로를 길 우선 비용으로 찾기 시작한다 (<see cref="RouteSearch"/>).</summary>
        void FindSupplyRoute((byte Team, int Squad) key, Squad squad, List<(float2 Position, float Radius)> network, float2 center)
        {
            var points = new List<float2>(squad.SupplyWaypoints) { Terrain.NearestPassable(center) };
            if (NearestSource(network, points[0]) is not { } source) return;
            // 건물 바닥은 막혀 있으니 첫 목적지 쪽 가장자리에서 출발한다
            var start = Terrain.NearestPassable(source.Position + math.normalizesafe(points[0] - source.Position, new float2(0f, -1f)) * 8f);
            var cost = CartCosts();
            var map = Terrain;   // 뒤에서는 맵의 크기와 위 비용표만 읽는다 (비용표는 다음 갱신이 결과를 받은 뒤에만 바뀐다)
            _routeSearch = new RouteSearch
            {
                Key = key,
                Route = new SupplyRoute { Source = source.Position, Goal = center, Terrain = Terrain.ContentVersion, Tick = TickNumber },
                Path = Task.Run(() =>
                {
                    var path = new List<float2> { start };
                    foreach (var p in points)
                    {
                        var leg = Pathfinder.FindPath(map, path[path.Count - 1], p, cost, 1f / TerrainTable.MaxInfantrySpeed, strict: true);
                        if (leg.Count == 0) continue;   // 이 경유지로는 갈 수 없다: 건너뛴다
                        path.AddRange(leg);
                    }
                    if (path.Count < 2) path.Add(points[points.Count - 1]);
                    return path;
                }),
            };
        }

        /// <summary>수레 길찾기용 칸별 비용: 길은 그대로, 길이 아닌 땅은 <see cref="SupplyCartRules.OffRoadCost"/> 배. 지형이 바뀔 때만 다시 만든다.</summary>
        float[] CartCosts()
        {
            if (_cartCost != null && _cartCostVersion == Terrain.ContentVersion) return _cartCost;
            var walk = Terrain.CostGrid(false);
            if (_cartCost == null || _cartCost.Length != walk.Length) _cartCost = new float[walk.Length];
            for (int y = 0; y < Terrain.Height; y++)
                for (int x = 0; x < Terrain.Width; x++)
                {
                    int i = y * Terrain.Width + x;
                    bool road = Terrain[x, y] is TerrainType.DirtRoad or TerrainType.PavedRoad;
                    _cartCost[i] = road ? walk[i] : walk[i] * SupplyCartRules.OffRoadCost;
                }
            _cartCostVersion = Terrain.ContentVersion;
            return _cartCost;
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
    }
}
