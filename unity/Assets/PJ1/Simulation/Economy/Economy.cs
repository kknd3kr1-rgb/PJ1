using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>건물 종류 (자원·건물 1차, 사용자 결정 2026-12-16).</summary>
    public enum BuildingKind : byte
    {
        /// <summary>사령부: 본진 중심. 정찰 훈련을 연구하고, 식량 기본 보유량·보급 출발점.</summary>
        CommandCenter,

        /// <summary>병영: 보병·궁병과 공성 병기를 만든다 (기병·정찰 병종은 <see cref="Stable"/>).</summary>
        Barracks,

        /// <summary>밭: 지어 두면 저절로 식량이 쌓인다.</summary>
        Farm,

        /// <summary>저장소: 식량 최대 보유량을 늘리고 보급 출발점도 겸한다.</summary>
        Storehouse,

        /// <summary>
        /// 산성 (2026-12-16 사용자 구상): 높은 산 꼭대기 둘레를 목책으로 두르고 한가운데 망루를 세운다.
        /// 목책 안 아군은 받는 피해가 줄고, 망루는 시야가 넓고, 보급 출발점도 겸한다. 반경 = 목책 둘레.
        /// </summary>
        Fortress,

        /// <summary>
        /// 평야 성채 (2026-12-17 사용자 결정, docs/game-design.md 6장): 넓은 들판의 밭 둘레에 목책을 두른 식량 기지.
        /// 목책·성문·점령·증설·창고는 산성과 같고, 고지 보정이 없다. 목책 안 밭은 생산 +50%.
        /// </summary>
        PlainFort,

        /// <summary>다리 한 칸 (설계 13-12): 강 계곡 칸에 놓는다 (<see cref="Battlefield.PlaceBridge"/>).</summary>
        Bridge,

        /// <summary>기마병영 (사용자 결정 2026-12-24): 기병 모두와 정찰병·기병 정찰대를 만든다. 저장 파일의 번호가 바뀌지 않게 맨 뒤에 둔다.</summary>
        Stable,

        /// <summary>일꾼 숙소 (사용자 결정 2026-12-24, 설계 13-18): 완성된 수만큼 건물을 동시에 짓는다. 팀당 최대 <see cref="EconomyRules.MaxLodges"/>.</summary>
        Lodge,

        /// <summary>벌목장: 숲 가까이에 지어 두면 저절로 나무가 쌓인다 (13-18).</summary>
        LumberCamp,

        /// <summary>채석장: 산 가까이에 지어 두면 저절로 돌이 쌓인다 (13-18).</summary>
        Quarry,
    }

    /// <summary>건물 종류 하나의 수치 (임시값, 밸런스 때 조정).</summary>
    public sealed class BuildingType
    {
        public BuildingKind Kind;
        public string Name { get => Lang.T(_name); set => _name = value; }
        /// <summary>건설 단추의 이름: 영어에서 긴 이름은 짧은 말로 (사령부 → HQ).</summary>
        public string ButtonName => Lang.T(_name, "button");
        private string _name;

        /// <summary>짓는 비용(식량·나무·돌)과 짓는 시간(초).</summary>
        public float FoodCost;
        public float WoodCost;
        public float StoneCost;
        public float BuildSeconds;

        public Cost Cost => new Cost(FoodCost, WoodCost, StoneCost);

        public float MaxHp;

        /// <summary>차지하는 원 반경 (m).</summary>
        public float Radius;

        /// <summary>완성 뒤 초당 식량 생산 (밭).</summary>
        public float FoodPerSecond;

        /// <summary>완성 뒤 초당 나무(벌목장)·돌(채석장) 생산.</summary>
        public float WoodPerSecond, StonePerSecond;

        /// <summary>이 자원(숲·산)이 자리 가장자리에서 <see cref="EconomyRules.ResourceReach"/> 안에 있어야 지을 수 있다. 없으면 null.</summary>
        public ResourceKind? Needs;

        /// <summary>팀당 최대 수 (짓는 중 포함). 0 이면 제한 없음.</summary>
        public int MaxPerTeam;

        /// <summary>완성 뒤 늘어나는 식량 최대 보유량.</summary>
        public float Capacity;

        /// <summary>완성 뒤 보급 범위 반경 (m). 0 이면 보급 출발점이 아니다.</summary>
        public float SupplyRadius;

        /// <summary>완성 뒤 시야 (m). 짓는 중에는 <see cref="EconomyRules.UnfinishedSight"/>.</summary>
        public float Sight;

        /// <summary>
        /// 0 이면 평지 건물 (<see cref="EconomyRules.Buildable"/>). 1 이상이면 산 위 건물: 한가운데 칸은 이 단계 이상,
        /// 자리가 덮는 나머지 칸은 한 단계 낮은 산까지 된다 (<see cref="EconomyRules.MountainBuildable"/>).
        /// </summary>
        public int MinMountainLevel;

        /// <summary>완성 뒤 반경 안 같은 팀 유닛이 받는 피해 배율 (1 = 보너스 없음, 산성 목책 안).</summary>
        public float GarrisonDamageTaken = 1f;

        /// <summary>완성 뒤 반경 둘레 칸을 목책으로 막고 앞쪽(-y) 성문만 연다 (<see cref="EconomyRules.PalisadeCells"/>).</summary>
        public bool Palisade;

        /// <summary>
        /// 목책 안에 다른 건물(밭 등)이 있어도 된다 (평야 성채). 자리 조건은 한가운데·목책 둘레 칸만 보고,
        /// 다른 건물은 목책 둘레와 겹치지만 않으면 된다 (<see cref="EconomyRules.OverlapsFort"/>).
        /// </summary>
        public bool AllowsInside;

        /// <summary>증설 시간 배율 (산성 단계표 <see cref="EconomyRules.FortressLevels"/> 의 시간에 곱한다).</summary>
        public float UpgradeTimeScale = 1f;

        /// <summary>
        /// 자리를 정한 때부터 건물 바닥(<see cref="EconomyRules.FootprintCells"/>)이 길을 막는다. 사령부·병영·기마병영·저장소.
        /// 밭은 걸어 지나갈 수 있는 땅, 산성은 목책만 막는다.
        /// </summary>
        public bool Solid;

        /// <summary>이 건물에서 만들 수 있는 병종인지.</summary>
        public bool CanTrain(UnitType type)
            => Kind == BuildingKind.Stable ? StableUnit(type)
             : Kind == BuildingKind.Barracks && type.Id != UnitCatalog.Worker.Id && !StableUnit(type);

        /// <summary>기마병영에서만 만드는 병종: 말 탄 병종 모두와 정찰병 (사용자 결정 2026-12-24).</summary>
        static bool StableUnit(UnitType type)
            => type.Stats.Mounted || type.Stats.IsScout;
    }

    /// <summary>건물 목록과 수치 (임시값 2026-12-16, 밸런스 때 조정).</summary>
    public static class BuildingCatalog
    {
        public static readonly BuildingType CommandCenter = new BuildingType
        {
            Kind = BuildingKind.CommandCenter, Name = "사령부", FoodCost = 400, WoodCost = 150, StoneCost = 100, BuildSeconds = 90, MaxHp = 10000, Radius = 6,   // 2026-12-29 사용자 결정: 체력 2000→10000, 받는 피해 ×1/3 (SiegeRules.CommandCenterTaken)
           
            Capacity = 500, SupplyRadius = 40, Sight = 80, Solid = true,   // 2026-12-26 사용자 결정: 시야 20→80 (4배, "사령부 시야가 너무 좁다")
        };

        public static readonly BuildingType Barracks = new BuildingType
        {
            Kind = BuildingKind.Barracks, Name = "병영", FoodCost = 150, WoodCost = 80, BuildSeconds = 40, MaxHp = 1000, Radius = 5, Sight = 14, Solid = true,
        };

        public static readonly BuildingType Farm = new BuildingType
        {
            Kind = BuildingKind.Farm, Name = "밭", FoodCost = 60, WoodCost = 30, BuildSeconds = 25, MaxHp = 400, Radius = 4, FoodPerSecond = 3f, Sight = 10,   // 2026-12-18 사용자 결정: 1→2 (경제 흐름 측정, 승부가 15분에 나서 너무 이름), 2027-01-01 사용자 결정: 2→3 (밭·벌목장 ×1.5)
        };

        public static readonly BuildingType Storehouse = new BuildingType
        {
            Kind = BuildingKind.Storehouse, Name = "저장소", FoodCost = 100, WoodCost = 60, BuildSeconds = 30, MaxHp = 600, Radius = 4,
            Capacity = 500, SupplyRadius = 30, Sight = 12, Solid = true,
        };

        /// <summary>
        /// 산성: 비싸고 오래 걸리는 대신 목책 안 받는 피해 ×0.7, 망루 시야 32m (임시값).
        /// 반경·창고 크기·주둔 수는 단계마다 다르다 (<see cref="EconomyRules.FortressLevels"/>, 여기 Radius 는 1단계).
        /// 팀 보급 출발점이 아니라 자기 창고로 주변 부대 식량을 채운다 (<see cref="SquadRules"/>).
        /// </summary>
        public static readonly BuildingType Fortress = new BuildingType
        {
            Kind = BuildingKind.Fortress, Name = "산성", FoodCost = 800, WoodCost = 300, StoneCost = 150, BuildSeconds = 150, MaxHp = 6000, Radius = 10,
            Sight = 32, MinMountainLevel = 3, GarrisonDamageTaken = 0.7f, Palisade = true,
        };

        /// <summary>
        /// 평야 성채: 비용·주둔·창고는 산성과 같고, 짓는 시간 1.5배, 목책 반경은 한 단계 큼(14/18/22m, <see cref="EconomyRules.FortRadius"/>)
        /// (임시값, 2026-12-17 사용자 결정 "평야는 더 크게").
        /// 들판·길·계곡의 밭 둘레에 목책을 둘러 목책 안 밭 생산 +50% (<see cref="EconomyRules.PlainFortFarmBonus"/>). 고지 보정은 없다.
        /// </summary>
        public static readonly BuildingType PlainFort = new BuildingType
        {
            Kind = BuildingKind.PlainFort, Name = "평야 성채", FoodCost = 800, WoodCost = 300, StoneCost = 150, BuildSeconds = 225, MaxHp = 6000, Radius = 14,
            Sight = 32, GarrisonDamageTaken = 0.7f, Palisade = true, AllowsInside = true, UpgradeTimeScale = 1.5f,
        };

        /// <summary>다리 한 칸 (비용·체력은 칸당, 임시값). 돌길보다 비싸다.</summary>
        public static readonly BuildingType Bridge = new BuildingType
        {
            Kind = BuildingKind.Bridge, Name = "다리", WoodCost = 12, StoneCost = 4, BuildSeconds = 6, MaxHp = 300, Radius = 1, Sight = 6,
        };

        /// <summary>기마병영: 값·시간·체력은 병영과 같다 (임시값).</summary>
        public static readonly BuildingType Stable = new BuildingType
        {
            Kind = BuildingKind.Stable, Name = "기마병영", FoodCost = 150, WoodCost = 80, BuildSeconds = 40, MaxHp = 1000, Radius = 5, Sight = 14, Solid = true,
        };

        /// <summary>일꾼 숙소 (수치 임시값, 13-18).</summary>
        public static readonly BuildingType Lodge = new BuildingType
        {
            Kind = BuildingKind.Lodge, Name = "일꾼 숙소", FoodCost = 150, WoodCost = 80, BuildSeconds = 40, MaxHp = 700, Radius = 4, Sight = 12, Solid = true,
            MaxPerTeam = EconomyRules.MaxLodges,
        };

        /// <summary>벌목장·채석장 (수치 임시값, 13-18). 예전 일꾼 한 기가 쉬지 않고 캐던 양과 같다. 벌목장은 나무 없이 짓는다 (2026-12-26 사용자 결정, 모두 잃어도 다시 지을 수 있게).</summary>
        public static readonly BuildingType LumberCamp = new BuildingType
        {
            Kind = BuildingKind.LumberCamp, Name = "벌목장", FoodCost = 80, BuildSeconds = 25, MaxHp = 400, Radius = 3, Sight = 10, Solid = true,
            WoodPerSecond = 0.75f, Needs = ResourceKind.Wood,
        };

        public static readonly BuildingType Quarry = new BuildingType
        {
            Kind = BuildingKind.Quarry, Name = "채석장", FoodCost = 60, WoodCost = 40, BuildSeconds = 30, MaxHp = 500, Radius = 3, Sight = 10, Solid = true,
            StonePerSecond = 0.35f, Needs = ResourceKind.Stone,
        };

        /// <summary>종류 순서 = <see cref="BuildingKind"/> 값.</summary>
        public static readonly IReadOnlyList<BuildingType> All = new[] { CommandCenter, Barracks, Farm, Storehouse, Fortress, PlainFort, Bridge, Stable, Lodge, LumberCamp, Quarry };

        public static BuildingType Of(BuildingKind kind) => All[(int)kind];
    }

    /// <summary>자원·생산·보급 규칙의 수치 (임시값 2026-12-16, 밸런스 때 조정).</summary>
    public static class EconomyRules
    {
        /// <summary>짓는 중인 건물 자리의 시야 (m).</summary>
        public const float UnfinishedSight = 6f;

        /// <summary>경제를 시작할 때 주는 식량.</summary>
        public const float StartFood = 200f;

        /// <summary>경제를 시작할 때 주는 나무·돌.</summary>
        public const float StartWood = 100f;
        public const float StartStone = 50f;

        /// <summary>일꾼 숙소 최대 수 = 동시에 짓는 건물 수 상한 (사용자 결정 2026-12-24 "최대 3개").</summary>
        public const int MaxLodges = 3;

        /// <summary>동시에 짓는 건물 수: 완성된 숙소 수. 숙소가 없어도 하나는 짓는다 (다 부서져도 막히지 않게).</summary>
        public static int BuildSlots(int lodges) => math.clamp(lodges, 1, MaxLodges);

        /// <summary>벌목장은 숲, 채석장은 산이 건물 가장자리에서 이 거리 안에 있어야 한다 (m).</summary>
        public const float ResourceReach = 8f;

        /// <summary>건물마다 대기열에 넣을 수 있는 병력 수.</summary>
        public const int MaxQueue = 7;

        /// <summary>보급 범위 밖 유닛 한 기가 초당 쓰는 식량.</summary>
        public const float SupplyFoodPerSecond = 0.02f;

        /// <summary>
        /// 굶주림 단계 (사용자 결정 2026-12-18): 식량이 떨어지면 1단계 공격 속도 ×0.9, 그대로 <see cref="StarvingStage2Seconds"/> 초가 지나면 2단계 ×0.8.
        /// 이동 속도·피해는 줄이지 않는다 (보급을 받으러 제때 돌아올 수 있게). 식량을 채우면 바로 풀린다.
        /// </summary>
        public const float StarvingAttackSpeed1 = 0.9f, StarvingAttackSpeed2 = 0.8f;
        public const float StarvingStage2Seconds = 60f;

        /// <summary>굶주림 단계 0(배부름)·1·2. seconds = 굶주림이 이어진 시간.</summary>
        public static byte StarvationStage(bool starving, float seconds) => (byte)(!starving ? 0 : seconds >= StarvingStage2Seconds ? 2 : 1);

        /// <summary>굶주림 단계의 공격 속도 배율 (공격 간격은 이 값으로 나눈다).</summary>
        public static float StarvingAttackSpeed(int stage) => stage >= 2 ? StarvingAttackSpeed2 : stage == 1 ? StarvingAttackSpeed1 : 1f;

        /// <summary>
        /// 부상 회복 (사용자 결정 2026-12-22, docs/game-design.md 13-4 A): 보급 범위 안에서 <see cref="RecoveryRestSeconds"/> 초 동안
        /// 때리지도 맞지도 않은 유닛은 초당 최대 체력 × <see cref="RecoveryPerSecond"/> 를 회복하고, 회복 1 마다 팀 식량 <see cref="RecoveryFoodPerHp"/> 를 쓴다.
        /// </summary>
        public const float RecoveryRestSeconds = 10f, RecoveryPerSecond = 0.01f, RecoveryFoodPerHp = 0.05f;

        /// <summary>회복할 수 있는지: 살아 있고, 다쳤고, 보급 범위 안이고, 쉰 시간이 충분한지.</summary>
        public static bool CanRecover(float hp, float maxHp, bool inSupply, float timeSinceAttack, float timeSinceHit)
            => hp > 0f && hp < maxHp && inSupply && math.min(timeSinceAttack, timeSinceHit) >= RecoveryRestSeconds;

        /// <summary>seconds 동안 회복할 체력 (최대 체력을 넘지 않음, 팀 식량 food 로 살 수 있는 만큼만).</summary>
        public static float RecoveryAmount(float hp, float maxHp, float seconds, float food)
            => math.max(0f, math.min(math.min(maxHp * RecoveryPerSecond * seconds, maxHp - hp), food / RecoveryFoodPerHp));

        /// <summary>건설·생산·훈련 갱신 간격, 보급 판정 간격 (틱).</summary>
        public const int UpdateIntervalTicks = 6;
        public const int SupplyIntervalTicks = 30;
        /// <summary><see cref="SupplyIntervalTicks"/> 주기 안에서 부대 정리·정찰 팀 정리·보급 판정을 하는 틱 (서로 엇갈려 한 틱에 몰리지 않게).</summary>
        public const int SquadPhase = 3, ScoutTeamPhase = 9, SupplyPhase = 15;

        /// <summary>
        /// 병종의 전투 가치 (검병 = 1). 100 대 100 자체 시뮬레이션 결과 (2026-12-17, docs/tables/sim100.md):
        /// 같은 수로 붙었을 때 많이 살아남는 병종일수록 크다. 병종 수치를 바꾸면 PJ1_SIM100=1 로 시뮬레이션을 다시 돌려 고친다.
        /// 예외: 정찰병·기병 정찰대는 2026-12-17 피해를 낮춘 뒤에도 비용을 그대로 두기로 해(사용자 결정) 그 전 값을 쓴다 (시야 값).
        /// </summary>
        public static float UnitValue(UnitType type)
        {
            switch (type.Key)
            {
                case "spearman": return 0.91f;
                case "swordsman": return 1.00f;
                case "dagger": return 0.80f;
                case "hammer": return 0.85f;
                case "scout": return 0.35f;
                // 활 병종: 2026-12-25 같은 비용 측정 효율 1.22~1.30 → 비용 올림 (A안, 효율 1.01/0.98/1.00, docs/balance-log.md)
                case "archer": return 0.75f;
                case "longbow": return 0.80f;
                case "crossbow": return 0.70f;
                case "sword_cav": return 1.15f;
                case "lancer": return 0.91f;
                case "horse_archer": return 0.65f;
                case "heavy_cav": return 0.93f;
                case "scout_cav": return 0.48f;
                default: return 0.5f;
            }
        }

        /// <summary>가치 1(검병)의 비용 점수. 점수 = 식량 + 나무 + 돌.</summary>
        public const float PointsPerValue = 100f;

        /// <summary>병종 비용 점수 하한 (정찰병처럼 싸움은 약해도 시야로 쓰는 병종).</summary>
        public const float MinUnitPoints = 30f;

        /// <summary>나무 무기(창·활·쇠뇌·기병창)를 쓰는 병종은 점수의 이 비율을 나무로 낸다.</summary>
        public const float WoodenWeaponShare = 0.25f;

        /// <summary>가치가 이 이상인 상위 병종은 점수의 <see cref="UpperStoneShare"/> 를 돌로 낸다.</summary>
        public const float UpperValue = 0.9f;
        public const float UpperStoneShare = 0.2f;

        /// <summary>창병·검병은 돌을 점수의 이 비율만 낸다 (돌 반, 사용자 결정 2027-01-01). 줄어든 돌만큼 식량을 더 낸다.</summary>
        public const float BasicInfantryStoneShare = 0.1f;

        static bool IsBasicInfantry(UnitType type) => type.Id == UnitCatalog.Spearman.Id || type.Id == UnitCatalog.Swordsman.Id;

        public static bool WoodenWeapon(UnitType type)
            => type.Stats.Weapon is WeaponKind.Spear or WeaponKind.Bow or WeaponKind.Longbow or WeaponKind.Crossbow;

        /// <summary>상위 병종: 시뮬레이션 가치가 <see cref="UpperValue"/> 이상 (돌이 든다).</summary>
        public static bool IsUpperTier(UnitType type) => type.Id != UnitCatalog.Worker.Id && UnitValue(type) >= UpperValue;

        static float Round5(float x) => math.floor(x / 5f + 0.5f) * 5f;

        /// <summary>
        /// 병종의 훈련 비용 (식량·나무·돌). 점수 = 가치 × 100 (하한 30) 을 5 단위로 반올림하고,
        /// 나무 무기는 25% 를 나무로, 상위 병종은 20% (창병·검병은 10%) 를 돌로, 나머지는 식량으로 낸다. 일꾼은 식량 25.
        /// </summary>
        public static Cost UnitPrice(UnitType type)
        {
            if (type.Id == UnitCatalog.Worker.Id) return new Cost(25f, 0f, 0f);
            float points = math.max(MinUnitPoints, UnitValue(type) * PointsPerValue);
            float total = Round5(points);
            float wood = WoodenWeapon(type) ? Round5(points * WoodenWeaponShare) : 0f;
            float stone = IsUpperTier(type) ? Round5(points * (IsBasicInfantry(type) ? BasicInfantryStoneShare : UpperStoneShare)) : 0f;
            return new Cost(total - wood - stone, wood, stone);
        }

        /// <summary>병영 묶음 생산 (사용자 결정 2026-12-18): 전투 병종은 한 번에 4기, 묶음 값 = 한 기 값 × 2, 훈련 시간은 한 기와 같다.</summary>
        public const int BatchSize = 4;
        public const float BatchPriceMultiplier = 2f;

        /// <summary>한 번 훈련에 나오는 수: 전투 병종 <see cref="BatchSize"/>, 정찰병·기병 정찰대·일꾼은 1.</summary>
        public static int BatchCount(UnitType type) => type.Id == UnitCatalog.Worker.Id || type.Stats.IsScout ? 1 : BatchSize;

        /// <summary>한 번 훈련(묶음)의 값: 묶음이면 한 기 값 × <see cref="BatchPriceMultiplier"/>, 한 기씩이면 한 기 값.</summary>
        public static Cost BatchPrice(UnitType type) => BatchCount(type) > 1 ? UnitPrice(type) * BatchPriceMultiplier : UnitPrice(type);

        /// <summary>병종별 식량 비용과 훈련 시간(초).</summary>
        public static (float Food, float Seconds) UnitCost(UnitType type)
        {
            float seconds = type.Key switch
            {
                "worker" => 8f,
                "scout" => 10f,
                "archer" or "longbow" or "crossbow" => 18f,
                _ => type.Stats.Mounted ? 22f : 15f,
            };
            return (UnitPrice(type).Food, seconds);
        }

        /// <summary>길 한 칸의 비용 (흙길 식량 2, 돌길 식량 5·돌 2). 돌길은 흙길 위에 깔아도 같은 값.</summary>
        public static Cost RoadCellPrice(TerrainType road) => road == TerrainType.PavedRoad ? new Cost(5f, 0f, 2f) : new Cost(2f, 0f, 0f);

        /// <summary>길 한 칸의 비용(식량)과 짓는 시간(초). 돌길은 흙길 위에 깔아도 같은 값.</summary>
        public static (float Food, float Seconds) RoadCellCost(TerrainType road)
            => (RoadCellPrice(road).Food, road == TerrainType.PavedRoad ? 6f : 3f);   // 식량은 RoadCellPrice 하나에서

        /// <summary>한 번에 정할 수 있는 길 칸 수.</summary>
        public const int MaxRoadCells = 200;

        /// <summary>
        /// 이 칸에 이 길을 깔 수 있는지: 들판·숲(나무를 베고)·계곡, 돌길은 흙길 위에도. 산·절벽·협곡은 안 된다.
        /// 이미 같은 길이거나 흙길을 돌길 위에 까는 것은 지을 것이 없다 (<see cref="RoadNeeded"/>).
        /// </summary>
        public static bool RoadBuildable(TerrainType current, TerrainType road)
            => current == TerrainType.Field || current == TerrainType.Forest || current == TerrainType.Valley
            || current == TerrainType.DirtRoad || current == TerrainType.PavedRoad;

        public static bool RoadNeeded(TerrainType current, TerrainType road)
            => current != road && !(road == TerrainType.DirtRoad && current == TerrainType.PavedRoad);

        /// <summary>
        /// 건물이 공격받을 때 쓰는 능력치: 중장갑(화살·베기에 강하고 둔기에 약함), 반경 = 건물 반경.
        /// 둔기(망치병)가 건물을 가장 잘 부순다.
        /// </summary>
        public static UnitStats BuildingTargetStats(float radius)
        {
            var s = UnitStats.Base(UnitClass.Infantry, WeaponKind.Hammer, ArmorType.Heavy, 1, 0f, 0f, DamageType.Blunt, 0f, 1f);
            s.Radius = radius;
            return s;
        }

        /// <summary>
        /// 공격이 닿는지 볼 때의 건물 반경: 완성된 성은 목책 칸의 바깥 끝까지. 성문이 닫혀 목책 앞에서 막힌 근접 병력·충차가
        /// 목책을 칠 수 있게 한다 (목책은 반경보다 바깥까지 길을 막는다).
        /// </summary>
        public static float AttackRadius(in Building b, float cellSize)
            => b.Radius + (b.Complete && IsFort(b.Kind) ? cellSize * (PalisadeHalfThickness + 0.5f) : 0f);

        /// <summary>
        /// 산 위 건물(산성) 자리의 칸: 산이어야 하고, 한가운데 칸은 <paramref name="minLevel"/> 단계 이상,
        /// 나머지 칸은 한 단계 낮은 곳까지 된다 (꼭대기 둘레를 두르는 목책).
        /// </summary>
        public static bool MountainBuildable(int level, int minLevel, bool centerCell)
            => level >= (centerCell ? minLevel : math.max(1, minLevel - 1));

        /// <summary>산성 한 단계의 수치. 증설 비용·시간은 이 단계로 올릴 때 드는 값 (1단계는 처음 짓는 값이 따로 있다).</summary>
        public struct FortressLevel
        {
            public float Radius;
            public float Capacity;
            public int Garrison;
            public float UpgradeFood;
            public float UpgradeWood;
            public float UpgradeStone;
            public float UpgradeSeconds;

            public Cost UpgradeCost => new Cost(UpgradeFood, UpgradeWood, UpgradeStone);
        }

        /// <summary>
        /// 산성 단계 (사용자 구상 2026-12-16: 산 크기에 따라 증설해 키우고, 주둔 수·식량 보유량이 늘어남). 임시값.
        /// 증설하면 목책이 넓어지므로 넓어진 둘레도 산 위여야 한다 = 큰 산일수록 크게 키운다.
        /// </summary>
        public static readonly FortressLevel[] FortressLevels =
        {
            new FortressLevel { Radius = 10, Capacity = 300, Garrison = 60 },
            new FortressLevel { Radius = 14, Capacity = 600, Garrison = 120, UpgradeFood = 500, UpgradeWood = 200, UpgradeStone = 100, UpgradeSeconds = 90 },
            new FortressLevel { Radius = 18, Capacity = 1000, Garrison = 200, UpgradeFood = 700, UpgradeWood = 300, UpgradeStone = 200, UpgradeSeconds = 120 },
        };

        public static int MaxFortressLevel => FortressLevels.Length;

        /// <summary>산성 단계 수치 (1부터).</summary>
        public static FortressLevel Fortress(int level) => FortressLevels[math.clamp(level, 1, MaxFortressLevel) - 1];

        /// <summary>완성된 건물이 늘리는 팀 식량 보유량 (산성은 팀 보유량이 아니라 자기 창고 <see cref="StockCapacityOf"/>).</summary>
        public static float CapacityOf(in Building b) => BuildingCatalog.Of(b.Kind).Capacity;

        /// <summary>목책을 두르고 단계·창고·주둔이 있는 성 (산성·평야 성채).</summary>
        public static bool IsFort(BuildingKind kind) => kind == BuildingKind.Fortress || kind == BuildingKind.PlainFort;

        /// <summary>성 창고 크기 (단계별, 다른 건물은 0).</summary>
        public static float StockCapacityOf(in Building b) => IsFort(b.Kind) ? Fortress(b.Level).Capacity : 0f;

        /// <summary>목책 안 보너스를 받을 수 있는 유닛 수 (성 단계별, 다른 건물은 0).</summary>
        public static int GarrisonOf(in Building b) => IsFort(b.Kind) ? Fortress(b.Level).Garrison : 0;

        /// <summary>평야 성채 목책 반경이 산성보다 큰 만큼 (m): 14/18/22m (사용자 결정 2026-12-17 "평야는 더 크게").</summary>
        public const float PlainFortExtraRadius = 4f;

        /// <summary>성 종류·단계별 목책 반경 (m). 산성 10/14/18, 평야 성채 14/18/22.</summary>
        public static float FortRadius(BuildingKind kind, int level)
            => Fortress(level).Radius + (kind == BuildingKind.PlainFort ? PlainFortExtraRadius : 0f);

        /// <summary>이 성을 이 단계로 올리는 시간(초) (평야 성채는 1.5배).</summary>
        public static float UpgradeSecondsOf(BuildingKind kind, int level) => Fortress(level).UpgradeSeconds * BuildingCatalog.Of(kind).UpgradeTimeScale;

        /// <summary>보급망 (사용자 결정 2026-12-22, docs/game-design.md 13-2 B): 성(산성·평야 성채)의 보급 반경 = 목책 반경 + 이만큼 (m).</summary>
        public const float FortSupplyExtra = 15f;

        /// <summary>건물의 보급 반경 (m): 사령부 40, 저장소 30, 성은 목책 반경 + <see cref="FortSupplyExtra"/> (단계마다 넓어짐), 나머지 0.</summary>
        public static float SupplyRadiusOf(BuildingKind kind, int level)
            => IsFort(kind) ? FortRadius(kind, level) + FortSupplyExtra : BuildingCatalog.Of(kind).SupplyRadius;

        /// <summary>
        /// 보급망: 보급 반경이 서로 겹치는(중심 거리 ≤ 두 반경의 합) 건물끼리 이어지고, 뿌리(사령부)에서 이어진 건물만 보급한다.
        /// 반환값[i] = nodes[i] 가 사령부까지 이어졌는지. 건물 수 n 에 O(n²) (팀당 건물 수십 개).
        /// </summary>
        public static bool[] SupplyNetwork(IReadOnlyList<(float2 Position, float Radius, bool Root)> nodes)
        {
            var linked = new bool[nodes.Count];
            var queue = new Queue<int>();
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i].Root) { linked[i] = true; queue.Enqueue(i); }
            while (queue.Count > 0)
            {
                var a = nodes[queue.Dequeue()];
                for (int j = 0; j < nodes.Count; j++)
                {
                    if (linked[j]) continue;
                    float reach = a.Radius + nodes[j].Radius;
                    if (math.distancesq(a.Position, nodes[j].Position) > reach * reach) continue;
                    linked[j] = true;
                    queue.Enqueue(j);
                }
            }
            return linked;
        }

        /// <summary>완성된 우리 평야 성채 목책 안(밭 중심이 반경 안) 밭의 생산 배율.</summary>
        public const float PlainFortFarmBonus = 1.5f;

        /// <summary>
        /// 목책 안에 건물을 둘 수 있는 성(중심 fort, 반경 fortRadius)과 건물(중심 p, 반경 r)이 겹치는지:
        /// 건물이 목책 둘레(두께 포함)에 1m 안으로 닿으면 겹침. 통째로 안이나 밖이면 괜찮다
        /// (1단계 반경 10m 에는 한가운데 밭 하나, 증설하면 더 들어간다).
        /// </summary>
        public static bool OverlapsFort(float2 fort, float fortRadius, float2 p, float r, float cellSize)
        {
            float band = cellSize * PalisadeHalfThickness;
            return math.abs(math.distance(fort, p) - fortRadius) < r + band + 1f;
        }

        /// <summary>목책 둘레 칸 전부 (막는 칸 + 성문 칸).</summary>
        public static List<int2> RingBandCells(TerrainMap map, float2 center, float radius)
        {
            var cells = PalisadeCells(map, center, radius);
            cells.AddRange(GateCells(map, center, radius));
            return cells;
        }

        /// <summary>방어 병력(주인 팀 유닛)이 목책 안에 하나도 없고 적만 있으면, 이 시간(초)이 지나 적이 산성을 차지한다.</summary>
        public const float CaptureSeconds = 10f;

        /// <summary>목책 두께: 둘레에서 안팎으로 칸 크기의 이만큼 (0.75 면 두께 1.5칸, 대각선으로도 새지 않는다).</summary>
        public const float PalisadeHalfThickness = 0.75f;

        /// <summary>성문 반폭: 동서남북 네 방향마다 한가운데 축에서 칸 크기 이만큼 안쪽의 목책 칸은 성문 (2~3칸, 4~6m). 사용자 결정 2026-12-16.</summary>
        public const float GateHalfWidth = 1f;

        /// <summary>
        /// 목책이 막는 칸: 칸 중심이 둘레(반경)에서 <see cref="PalisadeHalfThickness"/> 칸 안쪽인 칸 가운데, 동서남북 성문 자리를 뺀 칸.
        /// 성문은 방어 병력이 있으면 주인 팀만, 없으면 누구나 지나간다.
        /// </summary>
        public static List<int2> PalisadeCells(TerrainMap map, float2 center, float radius) => RingCells(map, center, radius, gate: false);

        /// <summary>건물 바닥 가장자리에서 이만큼(m) 안쪽까지만 막는다: 일꾼·공격하는 유닛이 둘레(반경 + 1m)까지 다가설 수 있게.</summary>
        public const float FootprintInset = 1f;

        /// <summary>건물 바닥이 막는 칸: 칸 중심이 건물 중심에서 (반경 − <see cref="FootprintInset"/>) 안인 칸.</summary>
        public static List<int2> FootprintCells(TerrainMap map, float2 center, float radius)
        {
            var cells = new List<int2>();
            float r = math.max(radius - FootprintInset, map.CellSize * 0.5f);
            var c0 = map.CellOf(center - r);
            var c1 = map.CellOf(center + r);
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                    if (map.InBounds(x, y) && math.distance(map.CenterOf(x, y), center) <= r) cells.Add(new int2(x, y));
            return cells;
        }

        /// <summary>성문 칸: 목책 고리 가운데 동서남북 네 성문 자리.</summary>
        public static List<int2> GateCells(TerrainMap map, float2 center, float radius) => RingCells(map, center, radius, gate: true);

        static List<int2> RingCells(TerrainMap map, float2 center, float radius, bool gate)
        {
            var cells = new List<int2>();
            float band = map.CellSize * PalisadeHalfThickness, gateHalf = map.CellSize * GateHalfWidth;
            var c0 = map.CellOf(center - (radius + band));
            var c1 = map.CellOf(center + (radius + band));
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                {
                    if (!map.InBounds(x, y)) continue;
                    var d = map.CenterOf(x, y) - center;
                    if (math.abs(math.length(d) - radius) > band) continue;
                    bool isGate = math.abs(d.x) <= gateHalf || math.abs(d.y) <= gateHalf;   // 남북 성문 (x 축) · 동서 성문 (y 축)
                    if (isGate == gate) cells.Add(new int2(x, y));
                }
            return cells;
        }

        /// <summary>
        /// 평지 건물을 세울 수 있는 지형: 풀밭(들판)과 흙바닥(흙길)만 (사용자 결정 2026-12-18). 돌길·계곡·숲·산·절벽·협곡 위는 안 된다
        /// (산성은 <see cref="MountainBuildable"/>). 다른 건물과의 겹침은 따로 본다.
        /// </summary>
        public static bool Buildable(TerrainType type)
            => type == TerrainType.Field || type == TerrainType.DirtRoad;
    }

    /// <summary>건물 엔티티의 상태 (Position·Team·Health 와 함께). 유닛 쿼리(UnitCore)에는 잡히지 않는다.</summary>
    public struct Building : IComponentData
    {
        public BuildingKind Kind;

        /// <summary>건설 진행 0~1. 1 이 되면 완성.</summary>
        public float Progress;
        public bool Complete;
        public float Radius;

        /// <summary>산성 단계 (1부터, 다른 건물은 1). 증설 중이면 Upgrading 이고 진행은 <see cref="Progress"/> 를 다시 0~1 로 쓴다.</summary>
        public byte Level;
        public bool Upgrading;

        /// <summary>산성 창고의 식량 (팀 식량에서 옮겨 채우고, 주변 부대 식량을 채우는 데 쓴다).</summary>
        public float Stock;

        /// <summary>훈련 중인 병종 번호 (-1 = 없음)와 지난 시간 (초).</summary>
        public int Training;
        public float TrainElapsed;

        /// <summary>만든 순서 (같은 결과를 위해 이 순서로 처리한다).</summary>
        public int Id;

        /// <summary>짓기·증설을 정한 순서. 작은 것부터 동시 건설 수만큼 짓고 나머지는 차례를 기다린다 (13-18).</summary>
        public int BuildOrder;
    }

    /// <summary>비용 묶음 (식량·나무·돌).</summary>
    /// <summary>이번 틱에 부서진 건물 (<see cref="Battlefield.DestroyedBuildingsThisTick"/>). Entity 는 이미 지워졌으니 화면 쪽 기록을 찾는 열쇠로만 쓴다.</summary>
    public struct DestroyedBuilding
    {
        public Entity Entity;
        public int Id;
        public BuildingKind Kind;
        public byte Team;
        public float2 Position;
        public float Radius;
        public bool Complete;
        public byte Level;
    }

    public readonly struct Cost
    {
        public readonly float Food, Wood, Stone;

        public Cost(float food, float wood, float stone)
        {
            Food = food;
            Wood = wood;
            Stone = stone;
        }

        public static Cost operator *(Cost c, float k) => new Cost(c.Food * k, c.Wood * k, c.Stone * k);

        /// <summary>버튼용 짧은 표기 "60 나30 돌10" (식량은 숫자만).</summary>
        public string Short()
        {
            var parts = new List<string>();
            if (Food > 0f) parts.Add($"{Food:0}");
            if (Wood > 0f) parts.Add(Lang.F($"나{Wood:0}"));
            if (Stone > 0f) parts.Add(Lang.F($"돌{Stone:0}"));
            return string.Join(" ", parts);
        }

        /// <summary>"식량 60 · 나무 30" 처럼 0 이 아닌 것만.</summary>
        public override string ToString()
        {
            var parts = new List<string>();
            if (Food > 0f) parts.Add(Lang.F($"식량 {Food:0}"));
            if (Wood > 0f) parts.Add(Lang.F($"나무 {Wood:0}"));
            if (Stone > 0f) parts.Add(Lang.F($"돌 {Stone:0}"));
            return parts.Count > 0 ? string.Join(" · ", parts) : Lang.T("무료");
        }
    }

    /// <summary>비용이 모자랄 때 먼저 모자란 자원.</summary>
    public enum Shortage { None, Food, Wood, Stone }

    /// <summary>한 팀의 식량 (사령부·저장소가 최대 보유량, 밭이 생산, 보급 범위 밖 유닛이 소비).</summary>
    public sealed partial class TeamEconomy
    {
        public TeamEconomy(byte team, float food)
        {
            Team = team;
            Food = food;
            Wood = EconomyRules.StartWood;
            Stone = EconomyRules.StartStone;
        }

        public byte Team { get; }
        public float Food { get; internal set; }

        /// <summary>이 비용에서 모자란 자원 (식량 → 나무 → 돌 순으로 먼저 걸린 것).</summary>
        public Shortage Lacks(Cost cost)
            => Food < cost.Food ? Shortage.Food : Wood < cost.Wood ? Shortage.Wood : Stone < cost.Stone ? Shortage.Stone : Shortage.None;

        public bool CanAfford(Cost cost) => Lacks(cost) == Shortage.None;

        internal void Pay(Cost cost)
        {
            Food -= cost.Food;
            Wood -= cost.Wood;
            Stone -= cost.Stone;
        }

        /// <summary>나무·돌: 벌목장·채석장에서 저절로 쌓이고 (13-18), 건물·증설·돌길·일부 병종 비용으로 쓴다. 보유 한도는 없다.</summary>
        public float Wood { get; internal set; }
        public float Stone { get; internal set; }

        /// <summary>식량 최대 보유량 (완성된 사령부·저장소의 합).</summary>
        public float Capacity { get; internal set; }

        /// <summary>지금까지 생산·소비한 식량 (확인용).</summary>
        public float Produced { get; internal set; }
        public float Consumed { get; internal set; }

        /// <summary>훈련으로 만든 병력 수, 죽은 유닛 수 (결과 화면, 승리·패배 13-1 B).</summary>
        public int UnitsTrained { get; internal set; }
        public int UnitsLost { get; internal set; }

        /// <summary>지난 판정 때 보급 범위 밖·굶주린 유닛 수 (확인용).</summary>
        public int OutOfSupplyUnits { get; internal set; }
        public int StarvingUnits { get; internal set; }

        /// <summary>부대 밖 유닛(일꾼·대기)의 굶주림이 이어진 시간·단계 (팀 식량 기준, <see cref="EconomyRules.StarvationStage"/>).</summary>
        public float StarvingSeconds { get; internal set; }
        public byte StarvationStage { get; internal set; }
    }

    public enum PlaceResult
    {
        Ok,

        /// <summary>이 팀은 경제를 시작하지 않았다 (<see cref="Battlefield.StartEconomy"/>).</summary>
        NoEconomy,

        /// <summary>자리 일부가 이 팀이 아직 탐색하지 않은 곳이다.</summary>
        Unexplored,

        /// <summary>자리 일부가 맵 밖이거나 지을 수 없는 지형(풀밭·흙바닥이 아닌 곳: 돌길·계곡·숲·산·절벽·협곡)이다.</summary>
        BadTerrain,

        /// <summary>산성: 한가운데가 산 <see cref="BuildingType.MinMountainLevel"/> 단계보다 낮거나 둘레가 산이 아니다.</summary>
        NotHighEnough,

        /// <summary>다른 건물과 겹친다.</summary>
        Overlap,
        NotEnoughFood,
        NotEnoughWood,
        NotEnoughStone,

        /// <summary>길: 고른 칸이 모두 이미 그 길이다 (또는 짓는 중이다).</summary>
        NothingToBuild,

        /// <summary>길: 칸이 <see cref="EconomyRules.MaxRoadCells"/> 보다 많다.</summary>
        TooLong,

        /// <summary>길 종류가 흙길·돌길이 아니다.</summary>
        NotARoad,

        /// <summary>벌목장 둘레에 숲이, 채석장 둘레에 산이 없다.</summary>
        NoResourceNear,

        /// <summary>팀당 최대 수만큼 이미 있다 (일꾼 숙소).</summary>
        TooMany,
    }

    /// <summary>짓는 중인 길 (자리를 정한 칸들). 팀마다 먼저 정한 길부터 한 칸씩 저절로 지어지고, 다 지으면 그 칸 지형이 길로 바뀐다.</summary>
    public sealed class RoadSite
    {
        internal RoadSite(byte team, TerrainType road, List<int2> cells)
        {
            Team = team;
            Road = road;
            Cells = cells;
            Progress = new float[cells.Count];
        }

        public byte Team { get; }
        public TerrainType Road { get; }

        /// <summary>지을 칸 (시작점에서 끝점 순서).</summary>
        public IReadOnlyList<int2> Cells { get; }

        /// <summary>칸별 진행 0~1.</summary>
        public float[] Progress { get; }
        public int BuiltCells { get; internal set; }
        public bool Complete => BuiltCells == Cells.Count;
    }

    public enum TrainResult
    {
        Ok,
        NotABuilding,
        NotComplete,

        /// <summary>이 건물에서 만들 수 없는 병종 (병영·기마병영 = 전투 병종).</summary>
        WrongBuilding,
        QueueFull,

        /// <summary>특수 병종(정찰·공성)이 들어갈 작은 부대 자리가 없음.</summary>
        SpecialFull,
        NotEnoughFood,
        NotEnoughWood,
        NotEnoughStone,

        /// <summary>연구가 이미 최고 단계이거나 대기열에 들어 있다.</summary>
        AlreadyResearched,
    }
}
