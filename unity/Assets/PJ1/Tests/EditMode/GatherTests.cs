using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>일꾼 나무·돌 캐기 1차 (docs/game-design.md 10장).</summary>
    public class GatherTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>200m 들판, 사령부 (0,0), 동쪽 숲 2칸 (60,50)·(61,50), 서쪽 산 (35~39, 48~52).</summary>
        static Battlefield Home(TerrainMap map = null)
        {
            map ??= new TerrainMap(100, 100, 2f);
            map.Fill(60, 50, 61, 50, TerrainType.Forest);
            map.Fill(35, 48, 39, 52, TerrainType.Mountain);
            var field = new Battlefield(map);
            field.StartEconomy(0, 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            return field;
        }

        [Test]
        public void 일꾼은_숲에서_나무를_캐_사령부에_날라_온다()
        {
            using var field = Home();
            var economy = field.EconomyOf(0);
            float wood0 = economy.Wood, stone0 = economy.Stone;
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(10, 0));
            var forest = field.Terrain.CenterOf(60, 50);
            Assert.That(field.ResourceAt(forest), Is.EqualTo(ResourceKind.Wood));
            Assert.That(field.Gather(new[] { worker }, forest), Is.True);
            Assert.That(field.GatheringOf(worker), Is.EqualTo(ResourceKind.Wood));

            Run(field, 70f);
            Assert.That(economy.Wood, Is.GreaterThanOrEqualTo(wood0 + 2 * GatherRules.CarryCapacity - 0.01f), "두 번 이상 날라 옴");
            Assert.That(economy.Stone, Is.EqualTo(stone0));
            Assert.That(field.WoodLeftAt(60, 50), Is.LessThan(GatherRules.WoodPerForestCell));
            Assert.That(field.GatheringOf(worker), Is.EqualTo(ResourceKind.Wood), "계속 캐는 중");
        }

        [Test]
        public void 산에서는_돌을_캔다_전투_병종은_캐지_않는다()
        {
            using var field = Home();
            var economy = field.EconomyOf(0);
            float stone0 = economy.Stone;
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(-10, 0));
            var soldier = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-10, 3));
            var rock = field.Terrain.CenterOf(39, 50);
            Assert.That(field.ResourceAt(rock), Is.EqualTo(ResourceKind.Stone));
            Assert.That(field.Gather(new[] { worker, soldier }, rock), Is.True);
            Assert.That(field.GatheringOf(soldier), Is.Null);
            Assert.That(field.ResourceAt(float2.zero), Is.Null, "들판은 캘 것이 없음");
            Assert.That(field.Gather(new[] { worker }, new float2(0, 30)), Is.False);
            Assert.That(field.GatheringOf(worker), Is.EqualTo(ResourceKind.Stone), "들판을 가리켜도 캐기는 그대로");

            Run(field, 70f);
            Assert.That(economy.Stone, Is.GreaterThanOrEqualTo(stone0 + GatherRules.CarryCapacity - 0.01f));
        }

        [Test]
        public void 다_벤_숲은_들판이_되고_일꾼은_옆_숲으로_옮긴다()
        {
            using var field = Home();
            var workers = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Worker, 0, new float2(10, i * 1.5f))).ToList();
            field.Gather(workers, field.Terrain.CenterOf(60, 50));
            Run(field, 160f);
            Assert.That(field.Terrain[60, 50], Is.EqualTo(TerrainType.Field), "다 벤 칸은 들판");
            Assert.That(field.WoodLeftAt(61, 50), Is.LessThan(GatherRules.WoodPerForestCell), "옆 숲 칸을 벰");
            Assert.That(workers.All(w => field.GatheringOf(w) == ResourceKind.Wood), Is.True);
        }

        [Test]
        public void 다른_명령을_받으면_캐기를_그만둔다()
        {
            using var field = Home();
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(10, 0));
            field.Gather(new[] { worker }, field.Terrain.CenterOf(60, 50));
            Run(field, 5f);
            field.IssueMove(new[] { worker }, new float2(0, 20));
            Assert.That(field.GatheringOf(worker), Is.Null);
            field.Gather(new[] { worker }, field.Terrain.CenterOf(60, 50));
            field.Stop(new[] { worker });
            Assert.That(field.GatheringOf(worker), Is.Null);
        }

        [Test]
        public void AI_는_건설에_일꾼을_남기고_나머지로_나무와_돌을_캔다()
        {
            using var field = Home();
            var workers = Enumerable.Range(0, 5).Select(i => field.Spawn(UnitCatalog.Worker, 0, new float2(0, -10 - i * 1.5f))).ToList();
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.BuildingsPlaced, Is.EqualTo(1), "지을 것이 생김");
            Assert.That(field.GatherersOf(0, ResourceKind.Wood), Is.EqualTo(2));
            Assert.That(field.GatherersOf(0, ResourceKind.Stone), Is.EqualTo(1));
            Assert.That(workers.Count(w => field.GatheringOf(w) == null), Is.EqualTo(TeamAi.BuildersKept), "건설에 남김");

            Run(field, 60f);
            Assert.That(field.EconomyOf(0).Wood, Is.GreaterThan(EconomyRules.StartWood));
        }
    }
}
