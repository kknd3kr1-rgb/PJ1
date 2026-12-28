using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>전선 저장소 자리 찾기 넓히기 (2026-12-27 TODO "AI 전선 저장소 자리 찾기 넓히기"): 곧은 쪽이 막히면 ±15·30·45도로 비켜 찾는다.</summary>
    public class AiSupplySpotTests
    {
        static readonly float2 Home = new float2(-120, 0);

        /// <summary>AiSupplyTests 와 같은 판 (사령부·밭·병영, x=60 에 주력)에 사령부 앞을 넓게 밝힌다. blockHalf &gt; 0 이면 사령부 앞 x -95~-35, y ±blockHalf 를 숲으로.</summary>
        static Battlefield Setup(float blockHalf, float blockFrom = -95f, float blockTo = -35f)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            if (blockHalf > 0f)
            {
                var map = field.Terrain;
                for (float x = blockFrom; x <= blockTo; x += 1f)
                    for (float y = -blockHalf; y <= blockHalf; y += 1f)
                    {
                        var c = map.CellOf(new float2(x, y));
                        map[c.x, c.y] = TerrainType.Forest;
                    }
                field.RefreshTerrain();
            }
            field.StartEconomy(0, food: 500f, wood: 500f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, 20));
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, -20));
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
            field.SpawnBuilding(BuildingKind.LumberCamp, 0, Home + new float2(-30, 0));   // 벌목장이 없으면 숲 옆에 벌목장부터 짓는다 (lostLumber)
            var squad = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(60f, i * 1.5f - 7f))).ToList();
            foreach (var u in squad) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            for (float x = -160; x <= 180; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));
            for (float x = -110; x <= -20; x += 10f)   // 사령부 앞을 넓게 밝힌다 (비켜 찾을 자리도 탐색한 곳이게)
                for (float y = -60; y <= 60; y += 10f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, y));
            field.Stop(field.UnitsOf(0).ToList());
            ScoutHelpers.Run(field, 0.5f);
            return field;
        }

        static float2? Store(Battlefield field)
            => field.BuildingsOf(0).Where(b => field.BuildingOf(b).Kind == BuildingKind.Storehouse).Select(b => (float2?)field.PositionOf(b)).FirstOrDefault();

        [Test]
        public void 곧은_쪽이_숲에_막히면_비켜서_짓는다()
        {
            using var field = Setup(blockHalf: 32f);
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(1), "전에는 곧은 쪽 좌우 24m 만 봐서 못 지었다");
            var p = Store(field).Value;
            Assert.That(math.abs(p.y), Is.GreaterThan(32f), "숲 밖으로 비켜서");
            Assert.That(p.x, Is.GreaterThan(Home.x + 20f), "그래도 주력 쪽으로");
            Assert.That(math.distance(p, Home), Is.LessThanOrEqualTo(70f), "보급망에 이어짐 (사령부 40 + 저장소 30)");
        }

        [Test]
        public void 곧은_쪽이_열려_있으면_전과_같이_곧은_쪽에_짓는다()
        {
            using var field = Setup(blockHalf: 0f);
            var ai = new TeamAi(field, 0);
            ai.Think();
            var p = Store(field).Value;
            Assert.That(math.abs(p.y), Is.LessThanOrEqualTo(24f), "곧은 쪽 좌우 24m 안");
        }

        [Test]
        public void 사방이_막히면_짓지_않는다()
        {
            using var field = Setup(blockHalf: 90f, blockFrom: -100f, blockTo: -20f);   // 사령부 앞 반원이 모두 숲
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(0));
            Assert.That(TeamAi.MaxSpotChecks, Is.LessThanOrEqualTo(2 * 135), "자리 재기는 곧은 쪽만 볼 때의 두 배까지");
        }
    }
}
