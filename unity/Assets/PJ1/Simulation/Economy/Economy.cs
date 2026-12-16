using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>건물 종류 (자원·건물 1차, 사용자 결정 2026-12-16).</summary>
    public enum BuildingKind : byte
    {
        /// <summary>사령부: 본진 중심. 일꾼을 만들고, 식량 기본 보유량·보급 출발점.</summary>
        CommandCenter,

        /// <summary>병영: 전투 병종을 만든다.</summary>
        Barracks,

        /// <summary>밭: 지어 두면 일꾼 없이 저절로 식량이 쌓인다.</summary>
        Farm,

        /// <summary>저장소: 식량 최대 보유량을 늘리고 보급 출발점도 겸한다.</summary>
        Storehouse,

        /// <summary>
        /// 산성 (2026-12-16 사용자 구상): 높은 산 꼭대기 둘레를 목책으로 두르고 한가운데 망루를 세운다.
        /// 목책 안 아군은 받는 피해가 줄고, 망루는 시야가 넓고, 보급 출발점도 겸한다. 반경 = 목책 둘레.
        /// </summary>
        Fortress,
    }

    /// <summary>건물 종류 하나의 수치 (임시값, 밸런스 때 조정).</summary>
    public sealed class BuildingType
    {
        public BuildingKind Kind;
        public string Name;

        /// <summary>짓는 비용(식량)과 일꾼 한 기로 짓는 시간(초).</summary>
        public float FoodCost;
        public float BuildSeconds;

        public float MaxHp;

        /// <summary>차지하는 원 반경 (m).</summary>
        public float Radius;

        /// <summary>완성 뒤 초당 식량 생산 (밭).</summary>
        public float FoodPerSecond;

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

        /// <summary>이 건물에서 만들 수 있는 병종인지.</summary>
        public bool CanTrain(UnitType type)
            => Kind == BuildingKind.CommandCenter ? type.Id == UnitCatalog.Worker.Id
             : Kind == BuildingKind.Barracks && type.Id != UnitCatalog.Worker.Id;
    }

    /// <summary>건물 목록과 수치 (임시값 2026-12-16, 밸런스 때 조정).</summary>
    public static class BuildingCatalog
    {
        public static readonly BuildingType CommandCenter = new BuildingType
        {
            Kind = BuildingKind.CommandCenter, Name = "사령부", FoodCost = 400, BuildSeconds = 90, MaxHp = 2000, Radius = 6,
            Capacity = 500, SupplyRadius = 40, Sight = 20,
        };

        public static readonly BuildingType Barracks = new BuildingType
        {
            Kind = BuildingKind.Barracks, Name = "병영", FoodCost = 150, BuildSeconds = 40, MaxHp = 1000, Radius = 5, Sight = 14,
        };

        public static readonly BuildingType Farm = new BuildingType
        {
            Kind = BuildingKind.Farm, Name = "밭", FoodCost = 60, BuildSeconds = 25, MaxHp = 400, Radius = 4, FoodPerSecond = 1f, Sight = 10,
        };

        public static readonly BuildingType Storehouse = new BuildingType
        {
            Kind = BuildingKind.Storehouse, Name = "저장소", FoodCost = 100, BuildSeconds = 30, MaxHp = 600, Radius = 4,
            Capacity = 500, SupplyRadius = 30, Sight = 12,
        };

        /// <summary>산성: 비싸고 오래 걸리는 대신 목책 안 받는 피해 ×0.7, 망루 시야 32m, 보급 25m (임시값).</summary>
        public static readonly BuildingType Fortress = new BuildingType
        {
            Kind = BuildingKind.Fortress, Name = "산성", FoodCost = 800, BuildSeconds = 150, MaxHp = 3000, Radius = 10,
            SupplyRadius = 25, Sight = 32, MinMountainLevel = 3, GarrisonDamageTaken = 0.7f,
        };

        /// <summary>종류 순서 = <see cref="BuildingKind"/> 값.</summary>
        public static readonly IReadOnlyList<BuildingType> All = new[] { CommandCenter, Barracks, Farm, Storehouse, Fortress };

        public static BuildingType Of(BuildingKind kind) => All[(int)kind];
    }

    /// <summary>자원·생산·보급 규칙의 수치 (임시값 2026-12-16, 밸런스 때 조정).</summary>
    public static class EconomyRules
    {
        /// <summary>짓는 중인 건물 자리의 시야 (m).</summary>
        public const float UnfinishedSight = 6f;

        /// <summary>경제를 시작할 때 주는 식량.</summary>
        public const float StartFood = 200f;

        /// <summary>건물 자리에서 일꾼이 짓는 거리: 건물 반경 + 이만큼 (m).</summary>
        public const float BuildReach = 4f;

        /// <summary>일꾼이 여럿이면 한 기 더할 때마다 짓는 속도 +50%, 최대 5기까지 센다.</summary>
        public const float ExtraWorkerSpeed = 0.5f;
        public const int MaxCountedWorkers = 5;

        /// <summary>건물마다 대기열에 넣을 수 있는 병력 수.</summary>
        public const int MaxQueue = 5;

        /// <summary>보급 범위 밖 유닛 한 기가 초당 쓰는 식량.</summary>
        public const float SupplyFoodPerSecond = 0.02f;

        /// <summary>굶주리면 이동 속도·공격력에 곱하는 값.</summary>
        public const float StarvingEfficiency = 0.75f;

        /// <summary>건설·생산·훈련 갱신 간격, 보급 판정 간격 (틱).</summary>
        public const int UpdateIntervalTicks = 6;
        public const int SupplyIntervalTicks = 30;

        /// <summary>병종별 식량 비용과 훈련 시간(초).</summary>
        public static (float Food, float Seconds) UnitCost(UnitType type)
        {
            switch (type.Key)
            {
                case "worker": return (25, 8);
                case "scout": return (35, 10);
                case "dagger": return (45, 15);
                case "spearman": return (50, 15);
                case "swordsman": return (60, 15);
                case "hammer": return (65, 15);
                case "archer": return (55, 18);
                case "longbow": return (70, 18);
                case "crossbow": return (70, 18);
                case "scout_cav": return (70, 22);
                case "sword_cav": return (100, 22);
                case "lancer": return (110, 22);
                case "horse_archer": return (110, 22);
                case "heavy_cav": return (140, 22);
                default: return (50, 15);
            }
        }

        /// <summary>길 한 칸의 비용(식량)과 일꾼 한 기로 짓는 시간(초). 돌길은 흙길 위에 깔아도 같은 값.</summary>
        public static (float Food, float Seconds) RoadCellCost(TerrainType road)
            => road == TerrainType.PavedRoad ? (5f, 6f) : (2f, 3f);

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
        /// 산 위 건물(산성) 자리의 칸: 산이어야 하고, 한가운데 칸은 <paramref name="minLevel"/> 단계 이상,
        /// 나머지 칸은 한 단계 낮은 곳까지 된다 (꼭대기 둘레를 두르는 목책).
        /// </summary>
        public static bool MountainBuildable(int level, int minLevel, bool centerCell)
            => level >= (centerCell ? minLevel : math.max(1, minLevel - 1));

        /// <summary>평지 건물을 세울 수 있는 지형 (들판·길·계곡). 산·숲·절벽·협곡 위는 안 된다 (산성은 <see cref="MountainBuildable"/>).</summary>
        public static bool Buildable(TerrainType type)
            => type == TerrainType.Field || type == TerrainType.DirtRoad || type == TerrainType.PavedRoad || type == TerrainType.Valley;
    }

    /// <summary>건물 엔티티의 상태 (Position·Team·Health 와 함께). 유닛 쿼리(UnitCore)에는 잡히지 않는다.</summary>
    public struct Building : IComponentData
    {
        public BuildingKind Kind;

        /// <summary>건설 진행 0~1. 1 이 되면 완성.</summary>
        public float Progress;
        public bool Complete;
        public float Radius;

        /// <summary>훈련 중인 병종 번호 (-1 = 없음)와 지난 시간 (초).</summary>
        public int Training;
        public float TrainElapsed;

        /// <summary>만든 순서 (같은 결과를 위해 이 순서로 처리한다).</summary>
        public int Id;
    }

    /// <summary>한 팀의 식량 (사령부·저장소가 최대 보유량, 밭이 생산, 보급 범위 밖 유닛이 소비).</summary>
    public sealed class TeamEconomy
    {
        public TeamEconomy(byte team, float food)
        {
            Team = team;
            Food = food;
        }

        public byte Team { get; }
        public float Food { get; internal set; }

        /// <summary>식량 최대 보유량 (완성된 사령부·저장소의 합).</summary>
        public float Capacity { get; internal set; }

        /// <summary>지금까지 생산·소비한 식량 (확인용).</summary>
        public float Produced { get; internal set; }
        public float Consumed { get; internal set; }

        /// <summary>지난 판정 때 보급 범위 밖·굶주린 유닛 수 (확인용).</summary>
        public int OutOfSupplyUnits { get; internal set; }
        public int StarvingUnits { get; internal set; }
    }

    public enum PlaceResult
    {
        Ok,

        /// <summary>이 팀은 경제를 시작하지 않았다 (<see cref="Battlefield.StartEconomy"/>).</summary>
        NoEconomy,

        /// <summary>자리 일부가 이 팀이 아직 탐색하지 않은 곳이다.</summary>
        Unexplored,

        /// <summary>자리 일부가 맵 밖이거나 지을 수 없는 지형(산·숲·절벽·협곡)이다.</summary>
        BadTerrain,

        /// <summary>산성: 한가운데가 산 <see cref="BuildingType.MinMountainLevel"/> 단계보다 낮거나 둘레가 산이 아니다.</summary>
        NotHighEnough,

        /// <summary>다른 건물과 겹친다.</summary>
        Overlap,
        NotEnoughFood,

        /// <summary>길: 고른 칸이 모두 이미 그 길이다 (또는 짓는 중이다).</summary>
        NothingToBuild,

        /// <summary>길: 칸이 <see cref="EconomyRules.MaxRoadCells"/> 보다 많다.</summary>
        TooLong,

        /// <summary>길 종류가 흙길·돌길이 아니다.</summary>
        NotARoad,
    }

    /// <summary>짓는 중인 길 (자리를 정한 칸들). 칸마다 반경 안 일꾼이 있는 동안 저절로 지어지고, 다 지으면 그 칸 지형이 길로 바뀐다.</summary>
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

        /// <summary>이 건물에서 만들 수 없는 병종 (사령부 = 일꾼, 병영 = 전투 병종).</summary>
        WrongBuilding,
        QueueFull,
        NotEnoughFood,
    }
}
