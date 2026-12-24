using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 의 건설·훈련·건물 공격 (경제를 시작한 팀만, 2026-12-16 1차, 수치는 임시값).
    /// · 판단마다 한 가지씩: 일꾼을 <see cref="TargetWorkers"/> 기까지 만들고, 밭 → 병영 → (식량이 차면) 저장소 → 밭 더 → 병영 둘째 순으로
    ///   한 번에 하나씩 사령부 둘레 빈자리에 짓는다. 놀고 있는 일꾼은 짓는 중인 건물로 보낸다.
    /// · 병영마다 대기열이 비면 병종을 돌아가며 훈련한다 (식량 <see cref="ArmyFoodReserve"/> 은 남김).
    /// · 본대가 <see cref="AttackArmySize"/> 기가 될 때까지는 집에서 모은다.
    /// · 공격할 적 유닛을 모르면 본 적 있는 적 건물로 공격 이동한다 (안개 모드면 자기 시야에 들어온 건물만 기억).
    /// · 산성 (2026-12-16): 병영이 있고 식량이 넉넉하면 본진에서 가까운 탐색한 높은 산 꼭대기에 하나 짓고, 남으면 증설한다.
    ///   자기 산성 목책 안에는 <see cref="FortressGarrison"/> 기를 남겨 성문을 닫아 두고,
    ///   성문이 열린(방어 병력이 없는) 적 산성을 보면 <see cref="CaptureSquad"/> 기를 안으로 보내 점령한다.
    /// · 평야 성채 (사용자 결정 2026-12-21 "짓기+지키기+점령"): 완성된 밭이 <see cref="MinPlainFortFarms"/> 개 이상이고 식량이 넉넉하면
    ///   밭을 가장 많이 둘러싸는 탐색한 들판 자리에 하나 짓는다 (산성이 먼저). 증설·주둔·점령은 산성과 같다.
    /// · 나무·돌 (2026-12-16): 짓는 중인 건물이 있으면 일꾼 <see cref="BuildersKept"/> 기는 건설에 남기고, 나머지 놀고 있는 일꾼은
    ///   본진에서 <see cref="GatherSearchRadius"/> 안의 숲·산에서 나무 2 : 돌 1 로 캔다. 캐는 일꾼만 남았는데 지을 것이 생기면 한 기를 불러온다.
    /// · 길 (2026-12-17): 병영이 있고 짓는 길이 없고 식량이 <see cref="RoadFoodReserve"/> 넘게 남으면, 사령부에서 산성(없으면 맵 가운데) 쪽으로
    ///   탐색한 곳 끝까지 흙길을 하나 정한다 (최대 <see cref="MaxAiRoads"/> 개, 한 번에 <see cref="AiRoadCells"/> 칸까지, 막히면 굽은 길).
    ///   짓는 건물이 있으면 일꾼 한 기, 없으면 <see cref="BuildersKept"/> 기가 가장 가까운 미완성 길 칸으로 간다.
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int TargetWorkers = 6;
        public const int AttackArmySize = 12;
        public const float ArmyFoodReserve = 40f;
        public const int MaxFarms = 8;
        public const int MaxBarracks = 4;   // 2→4 (사용자 결정 2026-12-20, 나무 모아두기와 함께 — docs/balance-log.md)
        public const int MaxStorehouses = 2;   // 식량이 차서 집에 짓는 저장소. 전선 저장소까지 합친 상한은 MaxAllStorehouses (TeamAiSupply.cs)

        public const int MaxFortresses = 1;
        public const float FortressFoodReserve = 100f;
        public const int FortressGarrison = 10;
        public const int CaptureSquad = 8;

        /// <summary>평야 성채: 최대 개수, 목책 안에 들어와야 하는 완성된 우리 밭 수.</summary>
        public const int MaxPlainForts = 1;
        public const int MinPlainFortFarms = 2;

        public const int BuildersKept = 2;

        public const int MaxAiRoads = 2;
        public const float RoadFoodReserve = 150f;
        public const int AiRoadCells = 50;
        public int RoadsPlaced { get; private set; }

        /// <summary>길을 정한 목표 (같은 곳에 두 번 깔지 않는다).</summary>
        readonly List<float2> _roadTargets = new List<float2>();
        public const float GatherSearchRadius = 150f;   // 70→150 (2026-12-18 기획: 70m 안에 숲이 없으면 돌만 캐서 나무가 40 에 멈춤)
        public int GatherersSent { get; private set; }

        /// <summary>산성 자리 후보: 이만큼 칸을 건너뛰며 고르고, 본진에서 가까운 순으로 최대 이만큼만 자리 확인.</summary>
        const int FortressSiteStride = 3;
        const int MaxFortressSiteChecks = 80;
        /// <summary>평야 성채 자리 후보: 밭 둘레를 이만큼 칸 건너 고른다.</summary>
        const int PlainFortSiteStride = 2;

        static readonly UnitType[] TrainOrder =
        {
            UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Hammerman, UnitCatalog.Spearman, UnitCatalog.Archer,
        };

        int _trainIndex;
        readonly Dictionary<Entity, float2> _knownBuildings = new Dictionary<Entity, float2>();

        public int BuildingsPlaced { get; private set; }
        public int FortressesPlaced { get; private set; }
        public int FortressUpgrades { get; private set; }
        public int PlainFortsPlaced { get; private set; }
        /// <summary>사령부를 잃고 다시 지은 수 (승리·패배 13-1 B).</summary>
        public int CommandCentersRebuilt { get; private set; }
        public int CaptureUnitsSent { get; private set; }

        /// <summary>산성마다 지키러·점령하러 보낸 유닛 (가는 중).</summary>
        readonly Dictionary<Entity, List<Entity>> _fortressOrders = new Dictionary<Entity, List<Entity>>();
        public int UnitsTrained { get; private set; }

        /// <summary>기억하는 적 건물 수 (확인용).</summary>
        public int KnownEnemyBuildings => _knownBuildings.Count;

        TeamEconomy Economy => _world.EconomyOf(Team);

        /// <summary>경제가 있으면 본대가 모일 때까지 공격하지 않는다.</summary>
        bool HoldsArmy(int army) => Economy != null && army < ArmyToAttack;

        /// <summary>건설·일꾼 배치·훈련 (경제가 있는 팀만).</summary>
        void ManageEconomy()
        {
            var economy = Economy;
            if (economy == null) return;
            var buildings = _world.BuildingsOf(Team).Select(b => (Entity: b, Info: _world.BuildingOf(b))).ToList();
            var center = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter && b.Info.Complete).Select(b => b.Entity).FirstOrDefault();
            var workers = _world.UnitsOf(Team).Where(u => _world.TypeOf(u)?.Id == UnitCatalog.Worker.Id).ToList();
            float2 home;
            if (center != Entity.Null) home = _world.PositionOf(center);
            else
            {
                // 사령부 재건 (승리·패배 2026-12-22, docs/game-design.md 13-1 B): 사령부가 없으면 60초 안에 새로 짓기 시작해야 진다.
                // 짓는 중인 사령부가 있으면 그 자리를 본진으로 삼아 일꾼을 보내고, 없으면 일꾼들 가운데 근처에 하나 정한다
                var ccSite = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter).Select(b => b.Entity).FirstOrDefault();
                if (ccSite != Entity.Null) home = _world.PositionOf(ccSite);
                else
                {
                    if (workers.Count == 0) return;   // 일꾼도 없으면 아무것도 못 한다
                    home = float2.zero;
                    foreach (var w in workers) home += _world.PositionOf(w);
                    home /= workers.Count;
                    if (!economy.CanAfford(BuildingCatalog.CommandCenter.Cost) || !(FindSpot(BuildingKind.CommandCenter, home) is float2 spotCc)
                        || _world.PlaceBuilding(Team, BuildingKind.CommandCenter, spotCc, out var cc) != PlaceResult.Ok) return;
                    buildings.Add((cc, _world.BuildingOf(cc)));
                    BuildingsPlaced++;
                    CommandCentersRebuilt++;
                }
            }

            // ① 일꾼
            if (center != Entity.Null && workers.Count + _world.QueueLength(center) < TargetWorkers && _world.QueueLength(center) == 0)
                _world.Train(center, UnitCatalog.Worker);

            // ② 건물: 짓는 중인 것(증설 중인 산성 포함)이 없을 때만 하나 더. 산성은 병영이 있고 식량이 넉넉할 때 먼저
            var unfinished = buildings.Where(b => !b.Info.Complete || b.Info.Upgrading).Select(b => b.Entity).ToList();
            int fortresses = buildings.Count(b => b.Info.Kind == BuildingKind.Fortress);
            if (unfinished.Count == 0 && workers.Count > 0 && BuildsForts && fortresses < MaxFortresses
                && buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)
                && economy.Food >= BuildingCatalog.Fortress.FoodCost + FortressFoodReserve && economy.CanAfford(BuildingCatalog.Fortress.Cost)
                && FindFortressSite(home) is float2 site && _world.PlaceBuilding(Team, BuildingKind.Fortress, site, out var fort) == PlaceResult.Ok)
            {
                unfinished.Add(fort);
                BuildingsPlaced++;
                FortressesPlaced++;
            }
            // 평야 성채: 산성 다음. 병영이 있고 완성된 밭을 둘러쌀 들판 자리가 있으면
            int plainForts = buildings.Count(b => b.Info.Kind == BuildingKind.PlainFort);
            if (unfinished.Count == 0 && workers.Count > 0 && BuildsForts && plainForts < MaxPlainForts
                && buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)
                && economy.Food >= BuildingCatalog.PlainFort.FoodCost + FortressFoodReserve && economy.CanAfford(BuildingCatalog.PlainFort.Cost)
                && FindPlainFortSite(home, buildings) is float2 plainSite
                && _world.PlaceBuilding(Team, BuildingKind.PlainFort, plainSite, out var plainFort) == PlaceResult.Ok)
            {
                unfinished.Add(plainFort);
                BuildingsPlaced++;
                PlainFortsPlaced++;
            }
            // 산성·평야 성채 증설: 짓는 중인 것이 없고 증설 비용 + 여유가 있으면
            if (unfinished.Count == 0 && workers.Count > 0)
                foreach (var b in buildings.Where(b => EconomyRules.IsFort(b.Info.Kind) && b.Info.Complete && b.Info.Level < EconomyRules.MaxFortressLevel))
                    if (economy.Food >= EconomyRules.Fortress(b.Info.Level + 1).UpgradeFood + FortressFoodReserve
                        && economy.CanAfford(EconomyRules.Fortress(b.Info.Level + 1).UpgradeCost) && _world.Upgrade(b.Entity) == PlaceResult.Ok)
                    {
                        unfinished.Add(b.Entity);
                        FortressUpgrades++;
                        break;
                    }
            // 나무 모아두기 (2026-12-19 사용자 결정): 다음 건물을 못 지은 채 남으면 그 나무·돌 값은 ④ 훈련에 쓰지 않는다
            float woodKept = 0f, stoneKept = 0f;
            // 전선 저장소 (13-14, TeamAiSupply.cs): 끊긴 보급망 잇기·주력 쪽으로 넓히기가 다른 건물보다 먼저
            var frontSpot = workers.Count > 0 && unfinished.Count == 0 ? FrontStorehouseSpot(buildings) : null;
            var next = frontSpot != null ? BuildingKind.Storehouse : workers.Count > 0 ? NextBuilding(buildings, economy) : null;
            if (unfinished.Count == 0 && next is BuildingKind kind
                && economy.CanAfford(BuildingCatalog.Of(kind).Cost) && (frontSpot ?? FindSpot(kind, home)) is float2 spot
                && _world.PlaceBuilding(Team, kind, spot, out var placed) == PlaceResult.Ok)
            {
                unfinished.Add(placed);
                BuildingsPlaced++;
                if (frontSpot != null) FrontStorehousesPlaced++;
            }
            else if (next is BuildingKind waiting && !economy.CanAfford(BuildingCatalog.Of(waiting).Cost))   // 값은 있는데 자리가 없어 못 지은 건 모으지 않음
            {
                woodKept = BuildingCatalog.Of(waiting).WoodCost;
                stoneKept = BuildingCatalog.Of(waiting).StoneCost;
            }

            // 보급 밖 부대에 수레 (TeamAiCarts.cs). 값이 모자라 못 만들면 수레 몫도 연구·공성·훈련에 쓰지 않는다
            var (cartWood, cartStone) = ManageCarts(buildings, economy, woodKept, stoneKept);
            woodKept += cartWood;
            stoneKept += cartStone;

            // ②-2 길: 짓는 길이 없고 병영이 있고 식량이 넉넉하면 하나
            bool roadInProgress = _world.RoadSites.Any(r => r.Team == Team && !r.Complete);
            if (!roadInProgress && workers.Count > 0 && RoadsPlaced < MaxAiRoads
                && buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)
                && economy.Food >= RoadFoodReserve + EconomyRules.RoadCellPrice(TerrainType.DirtRoad).Food * AiRoadCells)
                roadInProgress = TryPlaceRoad(home, buildings);

            // ③ 짓는 중인 건물이 있으면 그 건물에 가까운 (캐지 않는) 일꾼 BuildersKept 기를 보낸다. 모두 캐는 중이면 한 기를 불러온다
            var nonGather = workers.Where(w => _world.GatheringOf(w) == null).ToList();
            var builders = new List<Entity>();
            if (unfinished.Count > 0)
            {
                if (nonGather.Count == 0 && workers.Count > 0)
                {
                    var site0 = _world.PositionOf(unfinished[0]);
                    var pulled = workers.OrderBy(w => math.distancesq(_world.PositionOf(w), site0)).First();
                    _world.Stop(new[] { pulled });   // 캐기를 그만두고 건물로 간다
                    nonGather.Add(pulled);
                }
                builders = nonGather.OrderBy(w => unfinished.Min(b => math.distancesq(_world.PositionOf(b), _world.PositionOf(w)))).Take(BuildersKept).ToList();
                foreach (var w in builders)
                {
                    if (_world.OrderOf(w).Kind != OrderKind.None) continue;
                    var pos = _world.PositionOf(w);
                    var target = unfinished.OrderBy(b => math.distancesq(_world.PositionOf(b), pos)).First();
                    var b = _world.BuildingOf(target);
                    if (math.distance(_world.PositionOf(target), pos) <= b.Radius + EconomyRules.BuildReach - 1f) continue;
                    var toward = math.normalizesafe(pos - _world.PositionOf(target), new float2(0f, -1f));
                    _world.IssueMove(new[] { w }, _world.PositionOf(target) + toward * (b.Radius + 1.5f));
                }
            }

            // ③-1 짓는 길이 있으면 일꾼을 가장 가까운 미완성 길 칸으로 (짓는 건물이 있으면 건물 일꾼 말고 한 기, 없으면 BuildersKept 기)
            if (roadInProgress)
            {
                var spare = nonGather.Where(w => !builders.Contains(w)).ToList();
                var cells = _world.RoadSites.Where(r => r.Team == Team && !r.Complete)
                    .SelectMany(r => r.Cells.Where((c, i) => r.Progress[i] < 1f)).Select(c => _world.Terrain.CenterOf(c.x, c.y)).ToList();
                var gathering = workers.Where(w => _world.GatheringOf(w) != null).ToList();
                if (cells.Count > 0 && spare.Count == 0 && gathering.Count > 0)
                {
                    var pulled = gathering.OrderBy(w => cells.Min(c => math.distancesq(c, _world.PositionOf(w)))).First();
                    _world.Stop(new[] { pulled });   // 캐기를 그만두고 길을 지으러 간다
                    nonGather.Add(pulled);
                    spare.Add(pulled);
                }
                if (cells.Count > 0)
                {
                    var roadBuilders = spare.OrderBy(w => cells.Min(c => math.distancesq(c, _world.PositionOf(w)))).Take(unfinished.Count > 0 ? 1 : BuildersKept).ToList();
                    builders.AddRange(roadBuilders);
                    foreach (var w in roadBuilders)
                    {
                        if (_world.OrderOf(w).Kind != OrderKind.None) continue;
                        var pos = _world.PositionOf(w);
                        var cell = cells.OrderBy(c => math.distancesq(c, pos)).ThenBy(c => c.x).ThenBy(c => c.y).First();
                        if (math.distance(cell, pos) <= EconomyRules.BuildReach - 0.5f) continue;   // 이미 닿음 (UpdateRoads 가 짓는다)
                        _world.IssueMove(new[] { w }, cell);
                    }
                }
            }

            // ③-2 나머지 놀고 있는 일꾼은 나무 2 : 돌 1 로 캔다
            foreach (var w in nonGather)
            {
                if (builders.Contains(w) || _world.OrderOf(w).Kind != OrderKind.None) continue;
                var res = _world.GatherersOf(Team, ResourceKind.Wood) <= 2 * _world.GatherersOf(Team, ResourceKind.Stone) ? ResourceKind.Wood : ResourceKind.Stone;
                var at = _world.FindResource(res, home, GatherSearchRadius)
                         ?? _world.FindResource(res == ResourceKind.Wood ? ResourceKind.Stone : ResourceKind.Wood, home, GatherSearchRadius);
                if (at is not float2 p || !_world.Gather(new[] { w }, p)) break;
                GatherersSent++;
            }

            // ③-3 병영 연구 (13-6 B, TroopResearch.cs)
            TryResearch(buildings, economy, woodKept, stoneKept);

            // ③-4 공성 병기 (13-11, TeamAiSiege.cs)
            TrySiege(buildings, economy, woodKept, stoneKept);

            // ④ 병영마다 대기열이 비면 하나씩 (식량을 조금 남긴다)
            foreach (var b in buildings)
            {
                if (b.Info.Kind != BuildingKind.Barracks || !b.Info.Complete || _world.QueueLength(b.Entity) > 0) continue;
                var type = TrainOrder[_trainIndex % TrainOrder.Length];
                if (economy.Food < EconomyRules.BatchPrice(type).Food + ArmyFoodReserve) break;
                var batch = EconomyRules.BatchPrice(type);
                if (!economy.CanAfford(batch)   // 나무가 모자라면(건물 몫은 빼고) 이번엔 건너뛰고 다음 병종
                    || (batch.Wood > 0f && economy.Wood - batch.Wood < woodKept) || (batch.Stone > 0f && economy.Stone - batch.Stone < stoneKept))
                {
                    _trainIndex++;
                    continue;
                }
                if (_world.Train(b.Entity, type) == TrainResult.Ok)
                {
                    _trainIndex++;
                    UnitsTrained++;
                }
            }
        }

        /// <summary>
        /// 사령부에서 목표(완성된 우리 산성, 없으면 맵 가운데) 쪽으로 흙길을 정한다. 목표 쪽 직선에서 탐색한 곳 끝까지,
        /// <see cref="AiRoadCells"/> 칸 길이까지만. 정했으면 true.
        /// </summary>
        bool TryPlaceRoad(float2 home, List<(Entity Entity, Building Info)> buildings)
        {
            var fort = buildings.Where(b => b.Info.Kind == BuildingKind.Fortress && b.Info.Complete).Select(b => (float2?)_world.PositionOf(b.Entity)).FirstOrDefault();
            float2 target = fort ?? float2.zero;
            if (_roadTargets.Any(t => math.distancesq(t, target) < 1f)) target = float2.zero;   // 산성 길은 이미 있으면 가운데로
            if (_roadTargets.Any(t => math.distancesq(t, target) < 1f) || math.distance(home, target) < 20f) return false;

            var map = _world.Terrain;
            var vision = _world.VisionOf(Team);
            var dir = math.normalize(target - home);
            var start = home + dir * (BuildingCatalog.CommandCenter.Radius + 2f);
            float maxLength = math.min(math.distance(start, target), AiRoadCells * map.CellSize * 0.9f);
            // 직선을 따라 탐색한 곳 끝을 찾는다 (뒤에서부터 줄이며 정할 수 있는 끝을 고른다)
            float end = 0f;
            for (float d = 0f; d <= maxLength; d += map.CellSize)
            {
                var c = map.CellOf(start + dir * d);
                if (!map.InBounds(c.x, c.y) || vision.At(c.x, c.y) == Visibility.Unexplored) break;
                end = d;
            }
            for (float d = end; d >= 10f; d -= map.CellSize * 3f)
                if (_world.PlaceRoad(Team, TerrainType.DirtRoad, start, start + dir * d, out _) == PlaceResult.Ok)
                {
                    _roadTargets.Add(target);
                    RoadsPlaced++;
                    return true;
                }
            return false;
        }

        /// <summary>다음에 지을 건물 (없으면 null).</summary>
        BuildingKind? NextBuilding(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy)
        {
            int Count(BuildingKind k) => buildings.Count(b => b.Info.Kind == k);
            int farms = Count(BuildingKind.Farm), barracks = Count(BuildingKind.Barracks), stores = Count(BuildingKind.Storehouse);
            if (farms < 2) return BuildingKind.Farm;
            if (barracks == 0) return BuildingKind.Barracks;
            if (economy.Food >= economy.Capacity * 0.9f && stores < MaxStorehouses) return BuildingKind.Storehouse;
            if (farms < 2 + 3 * barracks && farms < MaxFarms) return BuildingKind.Farm;
            if (barracks < BarracksLimit) return BuildingKind.Barracks;
            if (farms < MaxFarms) return BuildingKind.Farm;
            return null;
        }

        /// <summary>사령부 둘레를 안쪽 고리부터 돌며 처음 지을 수 있는 자리 (식량 확인 전 기준).</summary>
        float2? FindSpot(BuildingKind kind, float2 home)
        {
            for (float r = 14f; r <= 44f; r += 6f)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * math.PI * 2f / 16f + r * 0.1f;
                    var p = home + new float2(math.cos(a), math.sin(a)) * r;
                    if (_world.CanPlace(Team, kind, p) == PlaceResult.Ok) return p;
                }
            return null;
        }

        /// <summary>
        /// 산성 자리: 탐색한 산 3단계 이상 칸을 <see cref="FortressSiteStride"/> 칸 건너 고르고, 본진에서 가까운 순으로 자리 조건을 확인한다.
        /// </summary>
        float2? FindFortressSite(float2 home)
        {
            var map = _world.Terrain;
            var vision = _world.VisionOf(Team);
            int min = BuildingCatalog.Fortress.MinMountainLevel;
            var candidates = new List<(float Dist, float2 Pos)>();
            for (int y = 0; y < map.Height; y += FortressSiteStride)
                for (int x = 0; x < map.Width; x += FortressSiteStride)
                {
                    if (map.MountainLevelAt(x, y) < min || vision.At(x, y) == Visibility.Unexplored) continue;
                    var p = map.CenterOf(x, y);
                    candidates.Add((math.distancesq(p, home), p));
                }
            foreach (var c in candidates.OrderBy(c => c.Dist).ThenBy(c => c.Pos.x).ThenBy(c => c.Pos.y).Take(MaxFortressSiteChecks))
                if (_world.CanPlace(Team, BuildingKind.Fortress, c.Pos) == PlaceResult.Ok) return c.Pos;
            return null;
        }

        /// <summary>
        /// 평야 성채 자리: 완성된 우리 밭 둘레를 <see cref="PlainFortSiteStride"/> 칸 건너 고르고,
        /// 1단계 목책 안에 통째로 들어오는 밭이 많은 순 → 본진에서 가까운 순으로 자리 조건을 확인한다.
        /// 밭이 <see cref="MinPlainFortFarms"/> 개 이상 들어오는 자리만 (식량 기지).
        /// </summary>
        float2? FindPlainFortSite(float2 home, List<(Entity Entity, Building Info)> buildings)
        {
            var farms = buildings.Where(b => b.Info.Kind == BuildingKind.Farm && b.Info.Complete)
                .Select(b => (Pos: _world.PositionOf(b.Entity), b.Info.Radius)).ToList();
            if (farms.Count < MinPlainFortFarms) return null;
            var map = _world.Terrain;
            var vision = _world.VisionOf(Team);
            float radius = EconomyRules.FortRadius(BuildingKind.PlainFort, 1);
            float2 lo = farms[0].Pos, hi = farms[0].Pos;
            foreach (var f in farms) { lo = math.min(lo, f.Pos); hi = math.max(hi, f.Pos); }
            int2 c0 = math.max(map.CellOf(lo - radius), 0), c1 = math.min(map.CellOf(hi + radius), new int2(map.Width - 1, map.Height - 1));
            var candidates = new List<(int Farms, float Dist, float2 Pos)>();
            for (int y = c0.y; y <= c1.y; y += PlainFortSiteStride)
                for (int x = c0.x; x <= c1.x; x += PlainFortSiteStride)
                {
                    if (vision.At(x, y) == Visibility.Unexplored) continue;
                    var p = map.CenterOf(x, y);
                    int inside = 0;
                    foreach (var f in farms)
                        if (math.distance(p, f.Pos) + f.Radius + 1f <= radius) inside++;
                    if (inside >= MinPlainFortFarms) candidates.Add((inside, math.distancesq(p, home), p));
                }
            foreach (var c in candidates.OrderByDescending(c => c.Farms).ThenBy(c => c.Dist).ThenBy(c => c.Pos.x).ThenBy(c => c.Pos.y).Take(MaxFortressSiteChecks))
                if (_world.CanPlace(Team, BuildingKind.PlainFort, c.Pos) == PlaceResult.Ok) return c.Pos;
            return null;
        }

        /// <summary>
        /// 산성·평야 성채 지키기·점령 (판단마다, 대기 유닛에서 뽑아 idle 에서 뺀다):
        /// 자기 완성된 산성 안에는 전투 병력 <see cref="FortressGarrison"/> 기를 남기고 모자라면 가까운 대기 유닛을 보낸다.
        /// 성문이 열린 아는 적 산성에는 <see cref="CaptureSquad"/> 기를 목책 안 한가운데로 이동시켜 점령한다.
        /// </summary>
        void ManageFortresses(List<UnitView> idle, IReadOnlyList<UnitView> units)
        {
            var forts = _world.AllBuildingEntities().Where(b => { var i = _world.BuildingOf(b); return EconomyRules.IsFort(i.Kind) && i.Complete; }).ToList();
            foreach (var key in _fortressOrders.Keys.ToList())
                if (!forts.Contains(key)) _fortressOrders.Remove(key);
            if (forts.Count == 0) return;
            var idleSet = new HashSet<Entity>(idle.Select(u => u.Entity));
            bool Fighter(in UnitView u) => u.Team == Team && !u.Stats.IsScout && !IsWorker(u);

            foreach (var f in forts)
            {
                var pos = _world.PositionOf(f);
                float radius = _world.BuildingOf(f).Radius, r2 = (radius - 1f) * (radius - 1f);
                bool mine = _world.TeamOf(f) == Team;
                int target;
                if (mine) target = FortressGarrison;
                else if ((Vision == null || Vision.IsVisible(pos)) && _world.GateOpen(f)) target = CaptureSquad;
                else continue;

                // 안에 있는 우리 전투 병력 (대기 중이면 그 자리에 남긴다)
                int inside = 0;
                foreach (var u in units)
                {
                    if (!Fighter(u) || math.distancesq(u.Position, pos) > r2) continue;
                    inside++;
                    idleSet.Remove(u.Entity);
                }
                if (!_fortressOrders.TryGetValue(f, out var sent)) _fortressOrders[f] = sent = new List<Entity>();
                sent.RemoveAll(id => !_world.IsAlive(id) || _world.OrderOf(id).Kind == OrderKind.None
                                     || math.distancesq(_world.PositionOf(id), pos) <= r2);
                int need = target - inside - sent.Count;
                if (need <= 0) continue;
                var go = TakeWholeSquads(idle.Where(u => Fighter(u)).OrderBy(u => math.distancesq(u.Position, pos)).ThenBy(u => u.Id), need, idleSet, idle)
                    .Select(u => u.Entity).ToList();   // 부대째로 보낸다 (부대 단위 운용)
                if (go.Count == 0) continue;
                _world.IssueMove(go, pos);   // 이동 명령: 싸우며 밀고 가지 않고 성문으로 들어가 자리를 잡는다
                sent.AddRange(go);
                if (!mine) CaptureUnitsSent += go.Count;
                OrdersIssued++;
            }
            idle.RemoveAll(u => !idleSet.Contains(u.Entity));
        }

        /// <summary>
        /// 적 건물 기억: 보이는 적 건물을 기록하고, 자리가 보이는데 없어졌으면 지운다 (안개 모드가 아니면 모두 안다).
        /// 점령해 우리 것이 된 건물도 지운다.
        /// </summary>
        void UpdateKnownBuildings()
        {
            foreach (var kv in _knownBuildings.ToList())
                if ((!_world.IsBuilding(kv.Key) && (Vision == null || Vision.IsVisible(kv.Value)))
                    || (_world.IsBuilding(kv.Key) && _world.TeamOf(kv.Key) == Team)) _knownBuildings.Remove(kv.Key);
            foreach (var b in _world.AllBuildingEntities())
            {
                if (_world.TeamOf(b) == Team || _world.BuildingOf(b).Kind == BuildingKind.Bridge) continue;   // 다리는 공격 목표로 삼지 않는다
                var p = _world.PositionOf(b);
                if (Vision == null || Vision.IsVisible(p)) _knownBuildings[b] = p;
            }
        }

        /// <summary>노릴 적 유닛이 없으면 기억하는 적 건물을 공격 목표 칸으로 넣는다.</summary>
        void AddKnownBuildingTargets(Dictionary<int, (float2 Sum, int Count)> enemyCells, System.Func<float2, int> cellOf)
        {
            foreach (var p in _knownBuildings.Values.OrderBy(p => p.x).ThenBy(p => p.y))
            {
                int cell = cellOf(p);
                enemyCells.TryGetValue(cell, out var e);
                enemyCells[cell] = (e.Sum + p, e.Count + 1);
            }
        }
    }
}
