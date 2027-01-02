using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 의 건설·훈련·건물 공격 (경제를 시작한 팀만, 2026-12-16 1차, 수치는 임시값).
    /// · 밭 → 벌목장 → 밭 → 병영 → 채석장 → 일꾼 숙소 → (식량이 차면) 저장소 → 밭·벌목장 더 → 병영 둘째 → 기마병영 순으로 (<see cref="NextBuilding"/>),
    ///   동시 건설 수만큼까지 짓는다 (일꾼 없음, 13-18). 벌목장·채석장은 본진에서 가까운 숲·산 곁에 짓는다.
    /// · 병영·기마병영마다 대기열이 비면 병종을 돌아가며 훈련한다. 기병(기마병영)이 먼저 산다 (식량 <see cref="ArmyFoodReserve"/> 은 남김).
    /// · 본대가 <see cref="AttackArmySize"/> 기가 될 때까지는 집에서 모은다.
    /// · 공격할 적 유닛을 모르면 본 적 있는 적 건물로 공격 이동한다 (안개 모드면 자기 시야에 들어온 건물만 기억).
    /// · 산성 (2026-12-16): 병영이 있고 식량이 넉넉하면 본진에서 가까운 탐색한 높은 산 꼭대기에 하나 짓고, 남으면 증설한다.
    ///   자기 산성 목책 안에는 <see cref="FortressGarrison"/> 기를 남겨 성문을 닫아 두고,
    ///   성문이 열린(방어 병력이 없는) 적 산성을 보면 <see cref="CaptureSquad"/> 기를 안으로 보내 점령한다.
    /// · 평야 성채 (사용자 결정 2026-12-21 "짓기+지키기+점령"): 완성된 밭이 <see cref="MinPlainFortFarms"/> 개 이상이고 식량이 넉넉하면
    ///   밭을 가장 많이 둘러싸는 탐색한 들판 자리에 하나 짓는다 (산성이 먼저). 증설·주둔·점령은 산성과 같다.
    /// · 길 (2026-12-17): 병영이 있고 짓는 길이 없고 식량이 <see cref="RoadFoodReserve"/> 넘게 남으면, 사령부에서 산성(없으면 맵 가운데) 쪽으로
    ///   탐색한 곳 끝까지 흙길을 하나 정한다 (최대 <see cref="MaxAiRoads"/> 개, 한 번에 <see cref="AiRoadCells"/> 칸까지, 막히면 굽은 길).
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int AttackArmySize = 12;
        public const float ArmyFoodReserve = 40f;
        public const int MaxFarms = 20;      // 8→20 (AI 생산량 늘리기, 사용자 결정 2026-12-30)
        public const int MaxBarracks = 10;   // 2→4 (2026-12-20) → 10 (AI 생산량 늘리기, 사용자 결정 2026-12-30, 모든 난이도)
        /// <summary>기마병영 (사용자 결정 2026-12-24 "AI도 기마병영 짓고 기병 뽑게"): 병영이 이만큼 있으면 하나 짓는다. 병영 상한과 따로 센다.</summary>
        public const int MaxStables = 1;
        public const int BarracksBeforeStable = 2;

        public const int MaxStorehouses = 2;   // 식량이 차서 집에 짓는 저장소. 전선 저장소까지 합친 상한은 MaxAllStorehouses (TeamAiSupply.cs)

        public const int MaxFortresses = 1;
        public const float FortressFoodReserve = 100f;
        public const int FortressGarrison = 10;
        public const int CaptureSquad = 8;

        /// <summary>평야 성채: 최대 개수, 목책 안에 들어와야 하는 완성된 우리 밭 수.</summary>
        public const int MaxPlainForts = 1;
        public const int MinPlainFortFarms = 2;

        /// <summary>벌목장 상한 (나무 부족 줄이기 안 A, 기획 2026-12-28: 4 → 6, AI 생산량 늘리기 사용자 결정 2026-12-30: 6 → 12).</summary>
        public const int MaxLumberCamps = 12;

        /// <summary>지을 벌목장 수의 한도: 병영 수 + 2, 상한 <see cref="MaxLumberCamps"/> (안 A, 기획 2026-12-28. 전에는 병영 수 + 1, 상한 4).</summary>
        public static int LumberCampTarget(int barracks) => math.min(2 + barracks, MaxLumberCamps);

        /// <summary>차례 병종을 못 산 까닭 (측정 칸).</summary>
        public enum TurnMiss { Wood, Stone, Kept, Food }

        /// <summary>
        /// 병종 type 을 지금 못 사는 까닭. 살 수 있으면 null. 차례: 식량(남길 몫 <see cref="ArmyFoodReserve"/> 포함) → 나무 → 돌 → 건물 몫(나무·돌은 있는데 못 지은 건물 몫을 남기면 모자람). 측정에만 쓴다.
        /// </summary>
        public static TurnMiss? MissOf(UnitType type, float food, float wood, float stone, float woodKept, float stoneKept)
        {
            var c = EconomyRules.BatchPrice(type);
            if (food < c.Food + ArmyFoodReserve) return TurnMiss.Food;
            if (wood < c.Wood) return TurnMiss.Wood;
            if (stone < c.Stone) return TurnMiss.Stone;
            if ((c.Wood > 0f && wood - c.Wood < woodKept) || (c.Stone > 0f && stone - c.Stone < stoneKept)) return TurnMiss.Kept;
            return null;
        }

        // 측정 칸 (저장 안 함, 배열이라 저장 시험은 길이만 비교): 병종 번호 × 4 + 까닭. 판단·건물마다 차례 병종을 못 살 때 한 번씩 센다
        readonly int[] _turnMisses = new int[UnitCatalog.All.Count * 4];

        /// <summary>차례 병종 type 을 까닭 why 로 못 산 횟수 (판단·건물마다 센 수, 측정 칸용).</summary>
        public int TurnMissesOf(UnitType type, TurnMiss why) => type.Id >= 0 && type.Id < UnitCatalog.All.Count ? _turnMisses[type.Id * 4 + (int)why] : 0;

        /// <summary>까닭 why 로 차례 병종을 못 산 횟수 (모든 병종).</summary>
        public int TurnMisses(TurnMiss why) { int n = 0; for (int i = (int)why; i < _turnMisses.Length; i += 4) n += _turnMisses[i]; return n; }

        // 병종별 훈련 수 (측정 칸용, 저장 안 함, 번호 = UnitType.Id). 정찰병 포함, 묶음 하나를 1 로 센다
        readonly int[] _trainedByType = new int[UnitCatalog.All.Count];

        /// <summary>이 병종을 훈련 맡긴 수 (묶음 단위, 측정 칸용).</summary>
        public int TrainedOf(UnitType type) => type.Id >= 0 && type.Id < _trainedByType.Length ? _trainedByType[type.Id] : 0;

        void CountTrained(UnitType type) { if (type.Id >= 0 && type.Id < _trainedByType.Length) _trainedByType[type.Id]++; }

        /// <summary>벌목장이 이보다 적으면(부서져서) 초반이 끝난 뒤에도 밭·숙소보다 먼저 다시 짓는다.</summary>
        public const int MinLumberCamps = 3;
        /// <summary>AI 채석장 상한 (사용자 결정 2027-01-01 "돌 부족 풀기" ①: 2→6).</summary>
        public const int MaxQuarries = 6;

        public const int MaxAiRoads = 2;
        public const float RoadFoodReserve = 150f;
        public const int AiRoadCells = 50;
        public int RoadsPlaced { get; private set; }

        /// <summary>길을 정한 목표 (같은 곳에 두 번 깔지 않는다).</summary>
        readonly List<float2> _roadTargets = new List<float2>();
        /// <summary>벌목장·채석장 자리를 본진에서 이 거리(m) 안에서 찾는다.</summary>
        public const float ResourceSiteRadius = 150f;

        /// <summary>아는 적 전투 유닛이 이 거리(m) 안에 있는 자리에는 벌목장·채석장을 짓지 않는다 (짓자마자 부서진다).</summary>
        public const float ResourceSiteEnemyRadius = 40f;

        /// <summary>이번 판단에서 아는 적 전투 유닛 자리 (벌목장·채석장 자리 고르기용).</summary>
        readonly List<float2> _siteThreats = new List<float2>();

        /// <summary>산성 자리 후보: 이만큼 칸을 건너뛰며 고르고, 본진에서 가까운 순으로 최대 이만큼만 자리 확인.</summary>
        const int FortressSiteStride = 3;
        const int MaxFortressSiteChecks = 80;
        /// <summary>평야 성채 자리 후보: 밭 둘레를 이만큼 칸 건너 고른다.</summary>
        const int PlainFortSiteStride = 2;

        static readonly UnitType[] TrainOrder =
        {
            UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Hammerman, UnitCatalog.Spearman, UnitCatalog.Archer,
            UnitCatalog.Dagger,   // 식량만 드는 병종을 둘로: 나무·돌이 모자랄 때 망치병만 쏠리지 않게 (세션 2 규칙 '나', 기획 2027-01-01)
        };

        /// <summary>기마병영에서 돌아가며 뽑는 차례 (정찰 병종은 뽑지 않는다).</summary>
        static readonly UnitType[] StableOrder =
        {
            UnitCatalog.SwordCavalry, UnitCatalog.HorseArcher, UnitCatalog.Lancer, UnitCatalog.HeavyCavalry,
        };

        /// <summary>정찰 병종이 이보다 적으면 기마병영에서 정찰병을 먼저 채운다 (2026-12-25, 정찰을 다 잃으면 적을 못 찾아 병력 400기로도 공격하지 못했다).</summary>
        public const int MinScouts = 2;

        /// <summary>
        /// 처음 짓는 차례 (2026-12-25): 나무가 가장 모자라므로 벌목장 셋을 먼저 지어 병영과 밭을 앞당긴다.
        /// 같은 종류가 n 번째 나오면 그 건물이 n 채보다 적을 때 짓는다. 둘 자리가 없는 벌목장·채석장은 건너뛴다. 숙소 하나는 시작할 때 있다.
        /// </summary>
        static readonly BuildingKind[] Opening =
        {
            BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.LumberCamp, BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Barracks,
            BuildingKind.Farm, BuildingKind.Farm, BuildingKind.Quarry, BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Lodge, BuildingKind.Lodge,
        };

        int _trainIndex, _stableIndex;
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

        /// <summary>건설·훈련 (경제가 있는 팀만).</summary>
        void ManageEconomy()
        {
            var economy = Economy;
            if (economy == null) return;
            var buildings = _world.BuildingsOf(Team).Select(b => (Entity: b, Info: _world.BuildingOf(b))).ToList();
            var center = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter && b.Info.Complete).Select(b => b.Entity).FirstOrDefault();
            float2 home;
            if (center != Entity.Null) home = _world.PositionOf(center);
            else
            {
                // 사령부 재건 (승리·패배 2026-12-22, docs/game-design.md 13-1 B): 사령부가 없으면 60초 안에 새로 짓기 시작해야 진다.
                // 짓는 중인 사령부가 있으면 그 자리를 본진으로 삼고, 없으면 남은 건물(없으면 유닛)들 가운데 근처에 하나 정한다
                var ccSite = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter).Select(b => b.Entity).FirstOrDefault();
                if (ccSite != Entity.Null) home = _world.PositionOf(ccSite);
                else
                {
                    var left = buildings.Count > 0 ? buildings.Select(b => b.Entity).ToList() : _world.UnitsOf(Team).ToList();
                    if (left.Count == 0) return;
                    home = float2.zero;
                    foreach (var e in left) home += _world.PositionOf(e);
                    home /= left.Count;
                    if (!economy.CanAfford(BuildingCatalog.CommandCenter.Cost) || !(FindSpot(BuildingKind.CommandCenter, home) is float2 spotCc)
                        || _world.PlaceBuilding(Team, BuildingKind.CommandCenter, spotCc, out var cc) != PlaceResult.Ok) return;
                    buildings.Add((cc, _world.BuildingOf(cc)));
                    BuildingsPlaced++;
                    CommandCentersRebuilt++;
                }
            }

            _siteThreats.Clear();
            _resourceSites.Clear();
            _knownEnemyMix.Clear();
            foreach (var u in _world.UnitsThisTick())   // 위치·병종·은신만 본다
                if (u.Team != Team && !u.Stats.IsScout && !IsWorker(u) && Knows(u))
                {
                    _siteThreats.Add(u.Position);
                    NoteKnownEnemy(u);   // 상성 생산 (TeamAiCounter.cs)
                }
            CountKnownEnemies();

            // ② 건물: 짓는 중인 것(증설 중인 산성 포함)이 동시 건설 수보다 적을 때만 하나 더. 산성은 병영이 있고 식량이 넉넉할 때 먼저
            var unfinished = buildings.Where(b => !b.Info.Complete || b.Info.Upgrading).Select(b => b.Entity).ToList();
            int slots = _world.BuildSlotsOf(Team);
            int fortresses = buildings.Count(b => b.Info.Kind == BuildingKind.Fortress);
            if (HardLike)   // 어려움 이상: 값을 모아 길목의 산에 짓는다 (TeamAiFort.cs)
            {
                if (ManageHardFortress(buildings, economy, home, unfinished.Count < slots) is Entity hardFort)
                {
                    unfinished.Add(hardFort);
                    BuildingsPlaced++;
                    FortressesPlaced++;
                }
            }
            else if (unfinished.Count < slots && BuildsForts && fortresses < MaxFortresses
                && buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)
                && economy.Food >= BuildingCatalog.Fortress.FoodCost + FortressFoodReserve && economy.CanAfford(BuildingCatalog.Fortress.Cost)
                && FindFortressSite(home) is float2 site && _world.PlaceBuilding(Team, BuildingKind.Fortress, site, out var fort) == PlaceResult.Ok)
            {
                unfinished.Add(fort);
                BuildingsPlaced++;
                FortressesPlaced++;
            }
            var fortKept = FortKept(economy);   // 산성 몫 (모으지 않으면 0)
            bool saving = fortKept.Wood > 0f;
            // 평야 성채: 산성 다음. 병영이 있고 완성된 밭을 둘러쌀 들판 자리가 있으면
            int plainForts = buildings.Count(b => b.Info.Kind == BuildingKind.PlainFort);
            if (unfinished.Count < slots && !saving && BuildsForts && plainForts < MaxPlainForts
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
            if (unfinished.Count < slots)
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
            // 병영이 있는데 벌목장을 모두 잃었으면 나무가 안 들어와 저장소를 기다려도 못 지으므로 벌목장부터 (2026-12-26)
            _resourceSites.Clear();   // 위에서 성을 짓거나 키웠을 수 있다
            bool lostLumber = buildings.Any(b => b.Info.Kind == BuildingKind.Barracks) && !buildings.Any(b => b.Info.Kind == BuildingKind.LumberCamp)
                && FindResourceSite(BuildingKind.LumberCamp, home) != null;
            var frontSpot = unfinished.Count < slots && !lostLumber ? FrontStorehouseSpot(buildings) : null;
            var next = frontSpot != null ? BuildingKind.Storehouse
                : saving && buildings.Count(b => b.Info.Kind == BuildingKind.Quarry) < MaxQuarries && FindSpot(BuildingKind.Quarry, home) != null ? BuildingKind.Quarry   // 돌이 가장 느리게 모인다
                : NextBuilding(buildings, economy, home);
            if (unfinished.Count < slots && next is BuildingKind kind && (!saving || frontSpot != null || FortAllows(kind, economy, fortKept))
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

            if (saving)
            {
                woodKept = math.max(woodKept, fortKept.Wood);
                stoneKept = math.max(stoneKept, fortKept.Stone);
            }

            _resourceSites.Clear();

            // ②-2 길: 짓는 길이 없고 병영이 있고 식량이 넉넉하면 하나
            bool roadInProgress = _world.RoadSites.Any(r => r.Team == Team && !r.Complete);
            if (!roadInProgress && !saving && RoadsPlaced < MaxAiRoads
                && buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)
                && economy.Food >= RoadFoodReserve + EconomyRules.RoadCellPrice(TerrainType.DirtRoad).Food * AiRoadCells)
                TryPlaceRoad(home, buildings);

            // ③-3 병영 연구 (13-6 B, TroopResearch.cs)
            float woodBefore = woodKept, stoneBefore = stoneKept;
            TryResearch(buildings, economy, ref woodKept, ref stoneKept);
            if (saving) { woodKept = woodBefore; stoneKept = stoneBefore; }   // 산성을 모으는 동안은 다음 연구 몫까지 겹쳐 남기지 않는다

            // ③-4 공성 병기 (13-11, TeamAiSiege.cs)
            if (fortKept.Food <= 0f) TrySiege(buildings, economy, woodKept, stoneKept);   // 산성 식량을 모으는 동안은 쉰다

            // ④ 정찰을 잃었으면 정찰병부터 (비싸지 않다). 기마병영·병영마다 대기열이 비면 하나씩 (식량을 조금 남긴다). 기병은 비싸서 뒤에 두면 병영이 식량을 다 쓰므로 먼저 산다.
            // 기마병영이 식량을 모으느라 쉬어도 보병 병영은 따로 판단한다 (세션 4 지적, 기획 2027-01-01)
            TrainScouts(buildings);
            TrainAt(BuildingKind.Stable, StableOrder, ref _stableIndex, buildings, economy, woodKept, stoneKept, fortKept.Food);
            TrainAt(BuildingKind.Barracks, TrainOrder, ref _trainIndex, buildings, economy, woodKept, stoneKept, fortKept.Food);
        }

        /// <summary>정찰 병종이 <see cref="MinScouts"/> 기보다 적으면 (훈련 중인 것 포함) 쉬는 기마병영에 정찰병 하나를 맡긴다.</summary>
        void TrainScouts(List<(Entity Entity, Building Info)> buildings)
        {
            var stable = buildings.Where(b => b.Info.Kind == BuildingKind.Stable && b.Info.Complete && _world.QueueLength(b.Entity) < SideQueueBelow).Select(b => b.Entity).FirstOrDefault();
            if (stable == Entity.Null || _world.UnitsOf(Team).Count(_world.IsScoutUnit) >= MinScouts) return;
            if (_world.Train(stable, UnitCatalog.Scout) == TrainResult.Ok) { UnitsTrained++; CountTrained(UnitCatalog.Scout); }
        }

        /// <summary>
        /// 한 종류 건물마다 대기열에 자리가 있으면 병종을 차례대로 하나씩 훈련한다. 식량이 모자라 기다려야 하면 false (같은 종류 다른 건물도 쓰지 않고 모은다).
        /// 나무·돌이 모자란 병종은 건너뛰고 같은 건물에서 다음 병종을 바로 본다 (기획 2027-01-01, unity/Logs/food-options.md).
        /// </summary>
        bool TrainAt(BuildingKind kind, UnitType[] order, ref int index, List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float woodKept, float stoneKept, float foodKept = 0f)
        {
            foodKept = math.max(foodKept, ArmyFoodReserve);
            foreach (var b in buildings)
            {
                if (b.Info.Kind != kind || !b.Info.Complete || _world.QueueLength(b.Entity) >= QueueDepth) continue;
                // 어려움 이상은 상성·차례 칸이 번갈아 index 가 두 칸에 한 병종씩 가므로 두 배까지 본다
                for (int tries = 0, most = HardLike ? order.Length * 2 : order.Length; tries < most; tries++)
                {
                    // 어려움 이상: 짝수 칸 = 상성, 홀수 칸 = 차례. 차례는 index / 2 로 세어 상성이 늘 차례의 같은 자리(창병·궁병)를 덮지 않게 (세션 6 검토, 기획 2026-12-28)
                    var type = HardLike ? order[index / 2 % order.Length] : order[index % order.Length];
                    // 지금 차례 병종을 못 사는 까닭을 센다 (측정만, 동작은 그대로). 건물마다 첫 차례만 센다: 건너뛴 다음 병종까지 세면 한 판단에 여러 번 세어진다
                    if (tries == 0 && MissOf(type, economy.Food, economy.Wood, economy.Stone, woodKept, stoneKept) is TurnMiss why && type.Id >= 0 && type.Id < UnitCatalog.All.Count)
                        _turnMisses[type.Id * 4 + (int)why]++;
                    bool counterSlot = HardLike && index % 2 == 0;
                    var counter = counterSlot ? CounterPick(order) : null;   // 어려움: 두 번에 한 번은 아는 적에 맞춘 병종 (TeamAiCounter.cs)
                    if (counter != null) type = counter;
                    if (economy.Food < EconomyRules.BatchPrice(type).Food + foodKept) return false;
                    var batch = EconomyRules.BatchPrice(type);
                    if (!economy.CanAfford(batch)   // 나무가 모자라면(건물 몫은 빼고) 이번엔 건너뛰고 다음 병종
                        || (batch.Wood > 0f && economy.Wood - batch.Wood < woodKept) || (batch.Stone > 0f && economy.Stone - batch.Stone < stoneKept))
                    {
                        if (counterSlot && type == counter) { CounterSlots++; CounterSkips++; }   // 돌·나무가 모자라 상성 칸을 잃음: 분모에도 센다 (기획 2026-12-28)
                        index++;
                        continue;   // 같은 건물에서 다음 병종
                    }
                    if (_world.Train(b.Entity, type) == TrainResult.Ok)
                    {
                        index++;
                        UnitsTrained++;
                        CountTrained(type);
                        if (counterSlot) CounterSlots++;
                        if (type == counter) CounterTrains++;
                    }
                    break;   // 건물 하나에 한 판단에 한 묶음
                }
            }
            return true;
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

        /// <summary>다음에 지을 건물 (없으면 null). 벌목장·채석장은 둘 자리가 있을 때만 고른다.</summary>
        BuildingKind? NextBuilding(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float2 home)
        {
            int Count(BuildingKind k) => buildings.Count(b => b.Info.Kind == k);
            int farms = Count(BuildingKind.Farm), barracks = Count(BuildingKind.Barracks), stores = Count(BuildingKind.Storehouse);
            int lumber = Count(BuildingKind.LumberCamp), quarries = Count(BuildingKind.Quarry), lodges = Count(BuildingKind.Lodge);
            // 놓을 자리가 없는 건물은 건너뛰고 다음 건물로 (사용자 결정 2026-12-26, 자리가 없는 건물 하나에 막혀 건설이 멈추던 것).
            // 자리 찾기가 비싸므로 다른 조건이 다 맞을 때만, 한 판단에 종류마다 한 번만 찾는다
            var sites = new Dictionary<BuildingKind, bool>();
            bool Site(BuildingKind k)
            {
                if (!sites.TryGetValue(k, out bool found)) sites[k] = found = FindSpot(k, home) != null;
                return found;
            }
            if (lumber == 0 && barracks > 0 && Site(BuildingKind.LumberCamp)) return BuildingKind.LumberCamp;   // 모두 부서졌으면 무엇보다 먼저
            if (barracks < BarracksBeforeStable)   // 병영이 둘이면 초반은 끝났다
                for (int i = 0; i < Opening.Length; i++)
                {
                    var k = Opening[i];
                    int turn = 1;
                    for (int j = 0; j < i; j++) if (Opening[j] == k) turn++;
                    if (Count(k) < turn && Site(k)) return k;
                }
            if (lumber < MinLumberCamps && Site(BuildingKind.LumberCamp)) return BuildingKind.LumberCamp;   // 부서진 벌목장부터 채운다
            if (lodges < 2 && Site(BuildingKind.Lodge)) return BuildingKind.Lodge;
            // 숙소 셋째(동시 건설 3칸)를 병영 4채 뒤에 짓는다 — 병영 10채 뒤엔 너무 늦어 건설 칸이 병영 늘리기를 막았다 (Logs/econ-multiplier.md, 2027-01-02)
            if (barracks >= 4 && lodges < 3 && lodges < EconomyRules.MaxLodges && Site(BuildingKind.Lodge)) return BuildingKind.Lodge;
            if (economy.Food >= economy.Capacity * 0.9f && stores < MaxStorehouses && Site(BuildingKind.Storehouse)) return BuildingKind.Storehouse;
            if (barracks >= BarracksBeforeStable && Count(BuildingKind.Stable) < MaxStables && Site(BuildingKind.Stable)) return BuildingKind.Stable;
            if (farms < 2 + 3 * barracks && farms < MaxFarms && Site(BuildingKind.Farm)) return BuildingKind.Farm;
            if (lumber < LumberCampTarget(barracks) && Site(BuildingKind.LumberCamp)) return BuildingKind.LumberCamp;
            if (barracks < BarracksLimit && Site(BuildingKind.Barracks)) return BuildingKind.Barracks;
            if (quarries < MaxQuarries && Site(BuildingKind.Quarry)) return BuildingKind.Quarry;
            if (lodges < EconomyRules.MaxLodges && Site(BuildingKind.Lodge)) return BuildingKind.Lodge;
            if (farms < MaxFarms && Site(BuildingKind.Farm)) return BuildingKind.Farm;
            return null;
        }

        /// <summary>벌목장·채석장 자리: 본진에서 가까운 고리부터 숲·산 곁의 지을 수 있는 자리 (비용은 보지 않음). 적이 가까운 자리는 건너뛴다. 없으면 null.</summary>
        float2? FindResourceSite(BuildingKind kind, float2 home)
        {
            if (!_resourceSites.TryGetValue(kind, out var site)) _resourceSites[kind] = site = SearchResourceSite(kind, home);
            return site;
        }

        /// <summary>이번 판단에서 찾은 벌목장·채석장 자리 (한 판단에 여러 번 묻는다). 건물이 바뀔 수 있는 곳마다 비운다.</summary>
        readonly Dictionary<BuildingKind, float2?> _resourceSites = new Dictionary<BuildingKind, float2?>();

        float2? SearchResourceSite(BuildingKind kind, float2 home)
        {
            var type = BuildingCatalog.Of(kind);
            if (type.Needs is not ResourceKind need) return null;
            using var search = _world.BeginSiteSearch();
            for (float r = 12f; r <= ResourceSiteRadius; r += 5f)
            {
                int n = math.max(16, (int)(r * math.PI * 2f / 8f));   // 고리 위 8m 마다
                for (int i = 0; i < n; i++)
                {
                    float a = i * math.PI * 2f / n;
                    var p = home + new float2(math.cos(a), math.sin(a)) * r;
                    if (!_world.ResourceNear(need, p, type.Radius + EconomyRules.ResourceReach)) continue;
                    if (!SiteOk(_world.CanPlace(Team, kind, p)) || ThreatNear(p)) continue;   // 적 확인은 유닛 수만큼 들어 맨 뒤에
                    return p;
                }
            }
            return null;
        }

        bool ThreatNear(float2 p)
        {
            foreach (var t in _siteThreats)
                if (math.distancesq(t, p) < ResourceSiteEnemyRadius * ResourceSiteEnemyRadius) return true;
            return false;
        }

        /// <summary>
        /// 사령부 둘레를 안쪽 고리부터 돌며 처음 지을 수 있는 자리 (식량 확인 전 기준).
        /// 숲·산 곁은 벌목장·채석장 몫으로 비워 두고(밭 둘이 산 곁을 차지해 채석장을 못 짓던 것, 2026-12-26), 다른 자리가 없을 때만 쓴다.
        /// </summary>
        float2? FindSpot(BuildingKind kind, float2 home)
        {
            if (BuildingCatalog.Of(kind).Needs != null) return FindResourceSite(kind, home);
            using var search = _world.BeginSiteSearch();
            float keep = BuildingCatalog.Of(kind).Radius + BuildingCatalog.Quarry.Radius + EconomyRules.ResourceReach;
            float2? beside = null;
            // 병영 10·밭 20 이 들어가게 74m 까지, 고리 둘레 8m 마다 한 점 (가까운 고리는 16점)
            for (float r = 14f; r <= 74f; r += 6f)
            {
                int n = math.max(16, (int)(r * math.PI * 2f / 8f));
                for (int i = 0; i < n; i++)
                {
                    float a = i * math.PI * 2f / n + r * 0.1f;
                    var p = home + new float2(math.cos(a), math.sin(a)) * r;
                    if (!SiteOk(_world.CanPlace(Team, kind, p))) continue;   // 비용은 보지 않는다 (모자라면 부른 쪽이 기다린다)
                    if (!_world.ResourceNear(ResourceKind.Wood, p, keep) && !_world.ResourceNear(ResourceKind.Stone, p, keep)) return p;
                    beside ??= p;
                }
            }
            return beside;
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
            using var search = _world.BeginSiteSearch();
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
            using var search = _world.BeginSiteSearch();
            foreach (var c in candidates.OrderByDescending(c => c.Farms).ThenBy(c => c.Dist).ThenBy(c => c.Pos.x).ThenBy(c => c.Pos.y).Take(MaxFortressSiteChecks))
                if (_world.CanPlace(Team, BuildingKind.PlainFort, c.Pos) == PlaceResult.Ok) return c.Pos;
            return null;
        }

        /// <summary>
        /// 산성·평야 성채 지키기·점령 (판단마다, 대기 유닛에서 뽑아 idle 에서 뺀다):
        /// 자기 완성된 산성 안에는 전투 병력 <see cref="FortressGarrison"/> 기만 한가운데에서 가까운 순으로 남기고(넘는 병력은 공격에 쓴다, 2026-12-25) 모자라면 가까운 대기 유닛을 보낸다.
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
            foreach (var going in _fortressOrders.Values)   // 떼어 보낸 병력은 본대가 대기여도 가던 길을 간다
                foreach (var id in going)
                    if (_world.IsAlive(id) && _world.OrderOf(id).Kind != OrderKind.None) idleSet.Remove(id);

            foreach (var f in forts)
            {
                var pos = _world.PositionOf(f);
                float radius = _world.BuildingOf(f).Radius, r2 = (radius - 1f) * (radius - 1f);
                bool mine = _world.TeamOf(f) == Team;
                int target;
                if (mine) target = FortressGarrison;
                else if ((Vision == null || Vision.IsVisible(pos)) && _world.GateOpen(f)) target = CaptureSquad;
                else continue;

                // 안에 있는 우리 전투 병력: 우리 성이면 target 기까지만 그 자리에 남기고 나머지는 대기 목록에 둔다. 점령 중인 적 성이면 모두 남긴다
                var insiders = units.Where(u => Fighter(u) && math.distancesq(u.Position, pos) <= r2)
                    .OrderBy(u => math.distancesq(u.Position, pos)).ThenBy(u => u.Id).ToList();
                int inside = insiders.Count;
                foreach (var u in mine ? insiders.Take(target) : insiders) idleSet.Remove(u.Entity);
                if (!_fortressOrders.TryGetValue(f, out var sent)) _fortressOrders[f] = sent = new List<Entity>();
                sent.RemoveAll(id => !_world.IsAlive(id) || _world.OrderOf(id).Kind == OrderKind.None
                                     || math.distancesq(_world.PositionOf(id), pos) <= r2);
                int need = target - inside - sent.Count;
                if (need <= 0) continue;
                var go = TakeWholeSquads(idle.Where(u => Fighter(u)).OrderBy(u => mine && u.Strategy.HasGarrison).ThenBy(u => math.distancesq(u.Position, pos)).ThenBy(u => u.Id), need, idleSet, idle, split: mine)
                    .Select(u => u.Entity).ToList();   // 지키기는 큰 부대에서 필요한 수만, 점령은 부대째로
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
            // 공성 병기가 없으면 성은 뺀다 (TeamAiFort.cs). 아는 건물이 성뿐이면 그대로 노린다 (할 일이 없어 멈추지 않게)
            var known = _knownBuildings.Values.Where(p => !InSkippedFort(p)).ToList();
            if (known.Count == 0) known = _knownBuildings.Values.ToList();
            foreach (var p in known.OrderBy(p => p.x).ThenBy(p => p.y))
            {
                int cell = EnemyKey(cellOf(p), MemoryTeam);   // 기억하는 건물은 팀을 묻지 않는다 (부서졌을 수도 있다)
                enemyCells.TryGetValue(cell, out var e);
                enemyCells[cell] = (e.Sum + p, e.Count + 1);
            }
        }
    }
}
