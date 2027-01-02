using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>나무·돌 비용 (2026-12-16): 건물·산성 증설·돌길·나무 쓰는 병종 (docs/game-design.md 10장).</summary>
    public class ResourceCostTests
    {
        static Battlefield Open() => new Battlefield(new TerrainMap(100, 100, 2f));

        [Test]
        public void 건물은_나무_돌을_내고_모자라면_그_자원이_모자란다고_알린다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 5000f, wood: 100f, stone: 50f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            foreach (var p in new[] { new float2(0, -16), new float2(16, 0) }) field.Spawn(UnitCatalog.Worker, 0, p);   // 유닛 시야로 자리를 탐색
            Assert.That(field.PlaceBuilding(0, BuildingKind.Barracks, new float2(0, -16), out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(economy.Wood, Is.EqualTo(100f - BuildingCatalog.Barracks.WoodCost));
            Assert.That(field.CanPlace(0, BuildingKind.Barracks, new float2(16, 0)), Is.EqualTo(PlaceResult.NotEnoughWood));

            var rich = field.StartEconomy(1, food: 5000f, wood: 1000f, stone: 50f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(60, 60));
            foreach (var p in new[] { new float2(60, 30), new float2(60, 40) }) field.Spawn(UnitCatalog.Worker, 1, p);
            Assert.That(field.CanPlace(1, BuildingKind.CommandCenter, new float2(60, 30)), Is.EqualTo(PlaceResult.NotEnoughStone));
            Assert.That(field.CanPlace(1, BuildingKind.Farm, new float2(60, 40)), Is.EqualTo(PlaceResult.Ok), "밭은 돌이 필요 없음");
            Assert.That(rich.Food, Is.EqualTo(5000f), "자리 확인만으로는 내지 않음");
        }

        [Test]
        public void 돌길은_칸당_돌을_내고_흙길은_식량만_낸다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 1000f, wood: 0f, stone: 10f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            field.Spawn(UnitCatalog.Worker, 0, new float2(0, -14));
            Assert.That(field.CanPlaceRoad(0, TerrainType.PavedRoad, new float2(-8, -19), new float2(8, -19), out var cells), Is.EqualTo(PlaceResult.NotEnoughStone));
            Assert.That(cells.Count * EconomyRules.RoadCellPrice(TerrainType.PavedRoad).Stone, Is.GreaterThan(10f));
            Assert.That(field.PlaceRoad(0, TerrainType.DirtRoad, new float2(-8, -19), new float2(8, -19), out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(economy.Stone, Is.EqualTo(10f));
            Assert.That(field.PlaceRoad(0, TerrainType.PavedRoad, new float2(-4, -12), new float2(4, -12), out var site), Is.EqualTo(PlaceResult.Ok));
            Assert.That(economy.Stone, Is.EqualTo(10f - site.Cells.Count * 2f));
        }

        [Test]
        public void 궁병은_나무가_들고_상위_병종_검병은_돌이_들고_단검병은_식량만_든다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 1000f, wood: 45f, stone: 0f);   // 궁병 묶음(4기) = 나무 40
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, float2.zero);
            Assert.That(field.Train(barracks, UnitCatalog.Archer), Is.EqualTo(TrainResult.Ok));
            Assert.That(economy.Wood, Is.EqualTo(5f));
            Assert.That(field.Train(barracks, UnitCatalog.Archer), Is.EqualTo(TrainResult.NotEnoughWood));
            Assert.That(field.Train(barracks, UnitCatalog.Swordsman), Is.EqualTo(TrainResult.NotEnoughStone));
            Assert.That(field.Train(barracks, UnitCatalog.Dagger), Is.EqualTo(TrainResult.Ok));
            Assert.That(economy.Wood, Is.EqualTo(5f));
            Assert.That(EconomyRules.UnitPrice(UnitCatalog.Archer).ToString(), Is.EqualTo("식량 55 · 나무 20"));
            Assert.That(EconomyRules.UnitPrice(UnitCatalog.Swordsman).ToString(), Is.EqualTo("식량 90 · 돌 10"));   // 돌 반 (사용자 결정 2027-01-01)
            Assert.That(EconomyRules.UnitPrice(UnitCatalog.Spearman).ToString(), Is.EqualTo("식량 55 · 나무 25 · 돌 10"));
        }

        [Test]
        public void 시뮬레이션에서_많이_살아남는_병종일수록_비용이_크다()
        {
            float Points(UnitType t) { var c = EconomyRules.UnitPrice(t); return c.Food + c.Wood + c.Stone; }
            var combat = UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id).ToList();
            foreach (var a in combat)
            foreach (var b in combat)
                if (EconomyRules.UnitValue(a) > EconomyRules.UnitValue(b) + 0.05f)
                    Assert.That(Points(a), Is.GreaterThanOrEqualTo(Points(b)), $"{a.Key} > {b.Key}");
            Assert.That(Points(UnitCatalog.SwordCavalry), Is.EqualTo(EconomyRules.PointsPerValue * EconomyRules.UnitValue(UnitCatalog.SwordCavalry)).Within(2.5f));
            foreach (var t in combat) Assert.That(Points(t), Is.GreaterThanOrEqualTo(EconomyRules.MinUnitPoints), t.Key);
        }

        [Test]
        public void 상위_병종만_돌이_들고_나무_무기만_나무가_든다()
        {
            foreach (var t in UnitCatalog.All)
            {
                var c = EconomyRules.UnitPrice(t);
                Assert.That(c.Stone > 0f, Is.EqualTo(EconomyRules.IsUpperTier(t)), t.Key);
                Assert.That(c.Wood > 0f, Is.EqualTo(EconomyRules.WoodenWeapon(t)), t.Key);
                Assert.That(c.Food, Is.GreaterThan(0f), t.Key);
                Assert.That(EconomyRules.UnitCost(t).Food, Is.EqualTo(c.Food), t.Key);
            }
            Assert.That(EconomyRules.IsUpperTier(UnitCatalog.SwordCavalry));
            Assert.That(EconomyRules.IsUpperTier(UnitCatalog.HeavyCavalry));
            Assert.That(EconomyRules.IsUpperTier(UnitCatalog.Scout), Is.False);
            Assert.That(EconomyRules.IsUpperTier(UnitCatalog.Worker), Is.False);
        }

        [Test]
        public void 산성_증설은_나무_돌이_든다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(35, 35, 64, 64, TerrainType.Mountain);
            for (int y = 35; y <= 64; y++)
                for (int x = 35; x <= 64; x++)
                    map.SetMountainLevel(x, y, math.length(map.CenterOf(x, y) - new float2(1, 1)) < 4f ? 3 : 2);
            using var field = new Battlefield(map);
            var economy = field.StartEconomy(0, food: 5000f, wood: 1000f, stone: 50f);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            ScoutHelpers.Run(field, 0.2f);
            Assert.That(field.CanUpgrade(fort), Is.EqualTo(PlaceResult.NotEnoughStone));
            var rich = field.StartEconomy(0, food: 5000f, wood: 1000f, stone: 1000f);
            Assert.That(field.Upgrade(fort), Is.EqualTo(PlaceResult.Ok));
            var cost = EconomyRules.Fortress(2).UpgradeCost;
            Assert.That(rich.Wood, Is.EqualTo(1000f - cost.Wood));
            Assert.That(rich.Stone, Is.EqualTo(1000f - cost.Stone));
        }
    }
}
