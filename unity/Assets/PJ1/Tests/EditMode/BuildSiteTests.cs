using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>건물 자리 (사용자 결정 2026-12-18): 풀밭·흙바닥에만 짓고, 지형지물(돌길·계곡·숲·산·절벽·협곡)이나 다른 건물과 겹치면 못 짓는다.</summary>
    public class BuildSiteTests
    {
        // 100×100칸 (2m), 가운데 (0,0) = 칸 (50,50). 칸 x → 위치 x = x×2 - 100
        static Battlefield Make()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(0, 45, 99, 45, TerrainType.DirtRoad);    // y -10~-8m 흙길
            map.Fill(0, 56, 99, 56, TerrainType.PavedRoad);   // y 12~14m 돌길
            map.Fill(40, 48, 44, 52, TerrainType.Valley);     // x -20~-10m 계곡
            map.Fill(56, 48, 58, 52, TerrainType.Forest);     // x 12~18m 숲
            map.Fill(50, 64, 54, 68, TerrainType.Canyon);     // y 28~38m 협곡
            var field = new Battlefield(map);
            foreach (var p in new[] { float2.zero, new float2(0, -9), new float2(0, 13), new float2(-15, 0), new float2(15, 0), new float2(4, 33) })
                field.Spawn(UnitCatalog.Worker, 0, p);   // 자리마다 일꾼 (탐색한 곳)
            field.StartEconomy(0, food: 5000, wood: 5000, stone: 5000);
            return field;
        }

        [Test]
        public void 풀밭과_흙바닥에는_지을_수_있다()
        {
            using var field = Make();
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, 0)), Is.EqualTo(PlaceResult.Ok), "풀밭");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(30, -9)), Is.EqualTo(PlaceResult.Ok).Or.EqualTo(PlaceResult.Unexplored), "흙바닥 (탐색 전이면 탐색 안 됨)");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, -9)), Is.EqualTo(PlaceResult.Ok), "흙길 위");
        }

        [Test]
        public void 돌길_계곡_숲_협곡에_걸치면_못_짓는다()
        {
            using var field = Make();
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, 13)), Is.EqualTo(PlaceResult.BadTerrain), "돌길");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, 9)), Is.EqualTo(PlaceResult.BadTerrain), "돌길에 반쯤 걸침");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(-15, 0)), Is.EqualTo(PlaceResult.BadTerrain), "계곡");
            Assert.That(field.CanPlace(0, BuildingKind.Barracks, new float2(15, 0)), Is.EqualTo(PlaceResult.BadTerrain), "숲");
            Assert.That(field.CanPlace(0, BuildingKind.Storehouse, new float2(4, 33)), Is.EqualTo(PlaceResult.BadTerrain), "협곡");
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(-15, 0)), Is.EqualTo(PlaceResult.BadTerrain), "평야 성채 한가운데가 계곡");
        }

        [Test]
        public void 다른_건물과_겹치면_못_짓는다()
        {
            using var field = Make();
            Assert.That(field.PlaceBuilding(0, BuildingKind.Barracks, new float2(0, 0), out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(6, 0)), Is.EqualTo(PlaceResult.Overlap), "병영(반경 5)과 겹침");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, -9)), Is.EqualTo(PlaceResult.Overlap), "1m 안으로 붙음 (5 + 4 + 1 > 9)");
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(-1, -10.5f)), Is.EqualTo(PlaceResult.Ok), "떨어지면 됨");
        }

        [Test]
        public void 지을_수_있는_지형은_풀밭과_흙길뿐이다()
        {
            foreach (TerrainType t in System.Enum.GetValues(typeof(TerrainType)))
                Assert.That(EconomyRules.Buildable(t), Is.EqualTo(t == TerrainType.Field || t == TerrainType.DirtRoad), t.ToString());
        }
    }
}
