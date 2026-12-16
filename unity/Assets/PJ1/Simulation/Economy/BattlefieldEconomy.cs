using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 자원·건물 1차 (사용자 결정 2026-12-16, docs/game-design.md 10장):
    /// · 식량만. 팀마다 <see cref="TeamEconomy"/> (경제를 시작한 팀만 — 시작하지 않은 팀은 보급 영향도 없다).
    /// · 건물은 탐색한 곳 어디든 자리를 정하면(비용 선불) 그 자리 반경 안에 같은 팀 일꾼이 있는 동안 저절로 지어진다.
    /// · 밭은 지어 두면 저절로 식량이 쌓이고, 사령부·저장소가 최대 보유량을 정한다.
    /// · 사령부는 일꾼, 병영은 전투 병종을 식량을 내고 만든다.
    /// · 보급: 사령부·저장소 반경 밖이고 주둔한 요충지도 아닌 유닛은 식량을 쓴다. 팀 식량이 모자라면 그 유닛들은 굶주려
    ///   이동 속도·공격력이 줄어든다.
    /// · 건물은 공격받는다: 근처에 적 유닛이 없으면 유닛이 적 건물을 노린다 (중장갑, 둔기에 약함). 체력이 0 이 되면 부서진다
    ///   — 대기열은 돌려받지 못하고, 최대 보유량이 줄어 넘치는 식량은 잃는다.
    /// 아직 없는 것: 건물이 길을 막기, 건물 시야, AI 의 건설.
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, TeamEconomy> _economies = new Dictionary<byte, TeamEconomy>();
        readonly Dictionary<Entity, Queue<int>> _trainQueues = new Dictionary<Entity, Queue<int>>();
        EntityQuery _buildingQuery, _supplyQuery, _workerQuery;
        bool _economyQueries;
        int _nextBuildingId;

        void EnsureEconomyQueries()
        {
            if (_economyQueries) return;
            var em = EntityManager;
            _buildingQuery = em.CreateEntityQuery(typeof(Building), typeof(Position), typeof(Team), typeof(Health));
            _supplyQuery = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitStrategy), typeof(UnitCore));
            _workerQuery = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore));
            _economyQueries = true;
        }

        /// <summary>팀의 경제를 시작한다 (식량을 주고, 보급 규칙이 적용되기 시작한다).</summary>
        public TeamEconomy StartEconomy(byte team, float food = EconomyRules.StartFood)
        {
            EnsureEconomyQueries();
            var economy = new TeamEconomy(team, food);
            _economies[team] = economy;
            RecomputeCapacity();
            return economy;
        }

        /// <summary>팀의 식량 (경제를 시작하지 않았으면 null).</summary>
        public TeamEconomy EconomyOf(byte team) => _economies.TryGetValue(team, out var e) ? e : null;

        // ── 건물 ──────────────────────────────────────────────

        /// <summary>건물을 바로 만든다 (판 시작 배치용, 비용·자리 확인 없음).</summary>
        public Entity SpawnBuilding(BuildingKind kind, byte team, float2 position, bool complete = true)
        {
            EnsureEconomyQueries();
            var type = BuildingCatalog.Of(kind);
            var em = EntityManager;
            var entity = em.CreateEntity(typeof(Building), typeof(Position), typeof(TickStart), typeof(Team), typeof(Health), typeof(IncomingDamage));
            em.SetComponentData(entity, new Building
            {
                Kind = kind, Progress = complete ? 1f : 0f, Complete = complete, Radius = type.Radius, Training = -1, Id = _nextBuildingId++,
            });
            em.SetComponentData(entity, new Position { Value = position });
            em.SetComponentData(entity, new TickStart { Value = position });   // 건물은 움직이지 않으니 한 번만
            em.SetComponentData(entity, new Team { Value = team });
            em.SetComponentData(entity, new Health { Value = type.MaxHp });
            RecomputeCapacity();
            return entity;
        }

        /// <summary>이 자리에 이 건물을 세울 수 있는지 (비용은 내지 않음).</summary>
        public PlaceResult CanPlace(byte team, BuildingKind kind, float2 position)
        {
            var economy = EconomyOf(team);
            if (economy == null) return PlaceResult.NoEconomy;
            var type = BuildingCatalog.Of(kind);

            // 자리(원)가 덮는 칸이 모두 맵 안·지을 수 있는 지형·탐색한 곳이어야 한다
            var vision = VisionOf(team);
            var c0 = Terrain.CellOf(position - type.Radius);
            var c1 = Terrain.CellOf(position + type.Radius);
            bool unexplored = false;
            var centerCell = Terrain.CellOf(position);
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                {
                    var center = Terrain.CenterOf(x, y);
                    var nearest = math.clamp(position, center - Terrain.CellSize / 2f, center + Terrain.CellSize / 2f);
                    if (math.distance(nearest, position) > type.Radius) continue;   // 원에 닿지 않는 칸
                    if (!Terrain.InBounds(x, y)) return PlaceResult.BadTerrain;
                    if (type.MinMountainLevel > 0)
                    {
                        bool isCenter = x == centerCell.x && y == centerCell.y;
                        if (!EconomyRules.MountainBuildable(Terrain.MountainLevelAt(x, y), type.MinMountainLevel, isCenter))
                            return isCenter || Terrain[x, y] == TerrainType.Mountain ? PlaceResult.NotHighEnough : PlaceResult.BadTerrain;
                    }
                    else if (!EconomyRules.Buildable(Terrain[x, y])) return PlaceResult.BadTerrain;
                    if (vision.At(x, y) == Visibility.Unexplored) unexplored = true;
                }
            if (unexplored) return PlaceResult.Unexplored;

            foreach (var b in AllBuildings())
                if (math.distance(b.Position, position) < b.Building.Radius + type.Radius + 1f) return PlaceResult.Overlap;

            if (economy.Food < type.FoodCost) return PlaceResult.NotEnoughFood;
            return PlaceResult.Ok;
        }

        /// <summary>건물 자리를 정한다: 비용을 내고 짓기 시작 전 상태의 건물을 놓는다. 일꾼이 반경 안에 있어야 지어진다.</summary>
        public PlaceResult PlaceBuilding(byte team, BuildingKind kind, float2 position, out Entity building)
        {
            building = Entity.Null;
            var result = CanPlace(team, kind, position);
            if (result != PlaceResult.Ok) return result;
            EconomyOf(team).Food -= BuildingCatalog.Of(kind).FoodCost;
            building = SpawnBuilding(kind, team, position, complete: false);
            return PlaceResult.Ok;
        }

        public bool IsBuilding(Entity entity) => EntityManager.Exists(entity) && EntityManager.HasComponent<Building>(entity);

        /// <summary>지금까지 부서진 건물 수 (확인용).</summary>
        public int BuildingsDestroyed { get; private set; }

        /// <summary>체력이 0 이하인 건물을 없앤다 (틱마다, 건물이 있을 때만).</summary>
        void RemoveDestroyedBuildings()
        {
            if (_buildingQuery.IsEmpty) return;
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            using var healths = _buildingQuery.ToComponentDataArray<Health>(Allocator.Temp);
            using var buildings = _buildingQuery.ToComponentDataArray<Building>(Allocator.Temp);
            using var teams = _buildingQuery.ToComponentDataArray<Team>(Allocator.Temp);
            bool removed = false;
            var lostCapacity = new HashSet<byte>();
            for (int i = 0; i < entities.Length; i++)
            {
                if (healths[i].Value > 0f) continue;
                if (buildings[i].Complete && BuildingCatalog.Of(buildings[i].Kind).Capacity > 0f) lostCapacity.Add(teams[i].Value);
                _trainQueues.Remove(entities[i]);   // 대기열 비용은 돌려주지 않는다
                EntityManager.DestroyEntity(entities[i]);
                BuildingsDestroyed++;
                removed = true;
            }
            if (!removed) return;
            RecomputeCapacity();
            foreach (var e in _economies.Values)
                if (lostCapacity.Contains(e.Team) && e.Food > e.Capacity) e.Food = e.Capacity;   // 사령부·저장소가 부서지면 넘치는 식량을 잃는다
            Changed();
        }

        public Building BuildingOf(Entity building) => EntityManager.GetComponentData<Building>(building);

        /// <summary>모든 팀의 건물 (만든 순서).</summary>
        public List<Entity> AllBuildingEntities() => AllBuildings().Select(b => b.Entity).ToList();

        /// <summary>유닛·건물의 팀.</summary>
        public byte TeamOf(Entity entity) => EntityManager.GetComponentData<Team>(entity).Value;

        /// <summary>팀의 건물 (만든 순서).</summary>
        public List<Entity> BuildingsOf(byte team) => AllBuildings().Where(b => b.Team == team).Select(b => b.Entity).ToList();

        /// <summary>건물의 훈련 대기열 길이 (훈련 중인 것 포함).</summary>
        public int QueueLength(Entity building)
        {
            if (!IsBuilding(building)) return 0;
            int queued = _trainQueues.TryGetValue(building, out var q) ? q.Count : 0;
            return queued + (BuildingOf(building).Training >= 0 ? 1 : 0);
        }

        /// <summary>건물에서 병력을 만든다 (비용 선불, 대기열 순서대로 훈련).</summary>
        public TrainResult Train(Entity building, UnitType type)
        {
            if (!IsBuilding(building)) return TrainResult.NotABuilding;
            var b = BuildingOf(building);
            if (!b.Complete) return TrainResult.NotComplete;
            if (!BuildingCatalog.Of(b.Kind).CanTrain(type)) return TrainResult.WrongBuilding;
            if (QueueLength(building) >= EconomyRules.MaxQueue) return TrainResult.QueueFull;
            var economy = EconomyOf(EntityManager.GetComponentData<Team>(building).Value);
            float cost = EconomyRules.UnitCost(type).Food;
            if (economy == null || economy.Food < cost) return TrainResult.NotEnoughFood;
            economy.Food -= cost;
            if (!_trainQueues.TryGetValue(building, out var queue)) _trainQueues[building] = queue = new Queue<int>();
            queue.Enqueue(type.Id);
            return TrainResult.Ok;
        }

        struct BuildingInfo
        {
            public Entity Entity;
            public Building Building;
            public float2 Position;
            public byte Team;
        }

        List<BuildingInfo> AllBuildings()
        {
            EnsureEconomyQueries();
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            using var buildings = _buildingQuery.ToComponentDataArray<Building>(Allocator.Temp);
            using var positions = _buildingQuery.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _buildingQuery.ToComponentDataArray<Team>(Allocator.Temp);
            var list = new List<BuildingInfo>(entities.Length);
            for (int i = 0; i < entities.Length; i++)
                list.Add(new BuildingInfo { Entity = entities[i], Building = buildings[i], Position = positions[i].Value, Team = teams[i].Value });
            list.Sort((a, b) => a.Building.Id.CompareTo(b.Building.Id));
            return list;
        }

        /// <summary>건물 시야 출처 (팀 시야 계산용, 건물이 없으면 빈 배열).</summary>
        NativeArray<SightSource> BuildingSightSources()
        {
            if (!_economyQueries || _buildingQuery.IsEmpty) return new NativeArray<SightSource>(0, Allocator.TempJob);
            var list = AllBuildings();
            var sources = new NativeArray<SightSource>(list.Count, Allocator.TempJob);
            for (int i = 0; i < list.Count; i++)
                sources[i] = new SightSource
                {
                    Position = list[i].Position, Team = list[i].Team,
                    Sight = list[i].Building.Complete ? BuildingCatalog.Of(list[i].Building.Kind).Sight : EconomyRules.UnfinishedSight,
                };
            return sources;
        }

        /// <summary>완성된 산성처럼 반경 안 같은 팀 유닛의 받는 피해를 줄이는 건물 (목책 안).</summary>
        internal struct GarrisonInfo
        {
            public float2 Position;
            public float Radius;
            public byte Team;
            public float DamageTaken;
        }

        internal List<GarrisonInfo> GarrisonBuildings()
        {
            var list = new List<GarrisonInfo>();
            if (!_economyQueries || _buildingQuery.IsEmpty) return list;
            foreach (var b in AllBuildings())
            {
                var type = BuildingCatalog.Of(b.Building.Kind);
                if (b.Building.Complete && type.GarrisonDamageTaken < 1f)
                    list.Add(new GarrisonInfo { Position = b.Position, Radius = b.Building.Radius, Team = b.Team, DamageTaken = type.GarrisonDamageTaken });
            }
            return list;
        }

        bool HasGarrisonBuilding() => GarrisonBuildings().Count > 0;

        void RecomputeCapacity()
        {
            foreach (var e in _economies.Values) e.Capacity = 0f;
            foreach (var b in AllBuildings())
                if (b.Building.Complete && _economies.TryGetValue(b.Team, out var e))
                    e.Capacity += BuildingCatalog.Of(b.Building.Kind).Capacity;
        }

        // ── 진행 ──────────────────────────────────────────────

        /// <summary>틱마다 부른다: 건설·생산·훈련은 <see cref="EconomyRules.UpdateIntervalTicks"/>, 보급은 <see cref="EconomyRules.SupplyIntervalTicks"/> 마다.</summary>
        void UpdateEconomy()
        {
            if (!_economyQueries) return;   // 경제도 건물도 없는 판
            RemoveDestroyedBuildings();
            if (TickNumber % EconomyRules.UpdateIntervalTicks == 0)
            {
                UpdateBuildings(SimTime.TickSeconds * EconomyRules.UpdateIntervalTicks);
                UpdateRoads(SimTime.TickSeconds * EconomyRules.UpdateIntervalTicks);
            }
            if (_economies.Count > 0 && TickNumber % EconomyRules.SupplyIntervalTicks == 3)
                UpdateSupply(SimTime.TickSeconds * EconomyRules.SupplyIntervalTicks);
        }

        void UpdateBuildings(float elapsed)
        {
            var buildings = AllBuildings();
            if (buildings.Count == 0) return;
            var em = EntityManager;

            // 짓는 중인 건물이 있을 때만 일꾼 위치를 모은다
            var workers = buildings.Any(b => !b.Building.Complete) ? Workers() : null;

            bool completed = false;
            foreach (var info in buildings)
            {
                var b = info.Building;
                var type = BuildingCatalog.Of(b.Kind);
                var economy = EconomyOf(info.Team);
                if (!b.Complete)
                {
                    // 반경 안 같은 팀 일꾼 수만큼 빨라진다 (최대 5기)
                    float reach = b.Radius + EconomyRules.BuildReach;
                    int n = 0;
                    foreach (var w in workers)
                        if (w.Team == info.Team && math.distance(w.Position, info.Position) <= reach) n++;
                    if (n == 0) continue;
                    float speed = 1f + EconomyRules.ExtraWorkerSpeed * (math.min(n, EconomyRules.MaxCountedWorkers) - 1);
                    b.Progress = math.min(1f, b.Progress + elapsed / type.BuildSeconds * speed);
                    if (b.Progress >= 1f)
                    {
                        b.Complete = true;
                        completed = true;
                    }
                }
                else if (economy != null)
                {
                    if (type.FoodPerSecond > 0f)
                    {
                        float add = math.min(type.FoodPerSecond * elapsed, math.max(0f, economy.Capacity - economy.Food));
                        economy.Food += add;
                        economy.Produced += add;
                    }
                    Train(info, ref b, elapsed);
                }
                em.SetComponentData(info.Entity, b);
            }
            if (completed) RecomputeCapacity();
            Changed();
        }

        /// <summary>살아 있는 일꾼의 위치와 팀.</summary>
        List<(float2 Position, byte Team)> Workers()
        {
            var workers = new List<(float2, byte)>();
            using var positions = _workerQuery.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _workerQuery.ToComponentDataArray<Team>(Allocator.Temp);
            using var cores = _workerQuery.ToComponentDataArray<UnitCore>(Allocator.Temp);
            for (int i = 0; i < cores.Length; i++)
                if (cores[i].TypeId == UnitCatalog.Worker.Id) workers.Add((positions[i].Value, teams[i].Value));
            return workers;
        }

        /// <summary>대기열 맨 앞 병력을 훈련하고, 시간이 차면 건물 앞에 만든다.</summary>
        void Train(in BuildingInfo info, ref Building b, float elapsed)
        {
            if (b.Training < 0)
            {
                if (!_trainQueues.TryGetValue(info.Entity, out var queue) || queue.Count == 0) return;
                b.Training = queue.Dequeue();
                b.TrainElapsed = 0f;
            }
            var type = UnitCatalog.All[b.Training];
            b.TrainElapsed += elapsed;
            if (b.TrainElapsed < EconomyRules.UnitCost(type).Seconds) return;
            Spawn(type, info.Team, info.Position + new float2(0f, -(b.Radius + 2f)), new float2(0f, -1f));
            b.Training = -1;
            b.TrainElapsed = 0f;
        }

        /// <summary>
        /// 보급 판정: 경제를 시작한 팀의 유닛 중 사령부·저장소 보급 반경 밖이고 주둔한 요충지도 아닌 유닛이 식량을 쓴다.
        /// 팀 식량이 모자라면 그 유닛들은 굶주린다. 비용은 유닛 수 × 보급 출발점 수 (출발점은 많아야 수십 개).
        /// </summary>
        void UpdateSupply(float elapsed)
        {
            var sources = new Dictionary<byte, List<(float2 Position, float Radius)>>();
            foreach (var b in AllBuildings())
            {
                float radius = BuildingCatalog.Of(b.Building.Kind).SupplyRadius;
                if (!b.Building.Complete || radius <= 0f) continue;
                if (!sources.TryGetValue(b.Team, out var list)) sources[b.Team] = list = new List<(float2, float)>();
                list.Add((b.Position, radius));
            }

            using var positions = _supplyQuery.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _supplyQuery.ToComponentDataArray<Team>(Allocator.Temp);
            var strategies = _supplyQuery.ToComponentDataArray<UnitStrategy>(Allocator.Temp);
            var outCount = new Dictionary<byte, int>();
            var isOut = new bool[strategies.Length];
            for (int i = 0; i < strategies.Length; i++)
            {
                byte team = teams[i].Value;
                if (!_economies.ContainsKey(team)) continue;
                bool supplied = strategies[i].HeldPoint >= 0;
                if (!supplied && sources.TryGetValue(team, out var list))
                    foreach (var s in list)
                        if (math.distancesq(positions[i].Value, s.Position) <= s.Radius * s.Radius)
                        {
                            supplied = true;
                            break;
                        }
                if (supplied) continue;
                isOut[i] = true;
                outCount.TryGetValue(team, out int n);
                outCount[team] = n + 1;
            }

            var starving = new HashSet<byte>();
            foreach (var economy in _economies.Values)
            {
                outCount.TryGetValue(economy.Team, out int n);
                float need = n * EconomyRules.SupplyFoodPerSecond * elapsed;
                float paid = math.min(need, economy.Food);
                economy.Food -= paid;
                economy.Consumed += paid;
                if (n > 0 && paid < need) starving.Add(economy.Team);
                economy.OutOfSupplyUnits = n;
                economy.StarvingUnits = starving.Contains(economy.Team) ? n : 0;
            }

            for (int i = 0; i < strategies.Length; i++)
            {
                var s = strategies[i];
                s.OutOfSupply = isOut[i];
                s.Starving = isOut[i] && starving.Contains(teams[i].Value);
                strategies[i] = s;
            }
            _supplyQuery.CopyFromComponentDataArray(strategies);
            strategies.Dispose();
            Changed();
        }
    }
}
