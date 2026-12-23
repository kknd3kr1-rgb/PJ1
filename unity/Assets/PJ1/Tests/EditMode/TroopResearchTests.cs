using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>병영 연구 (docs/game-design.md 13-6 B).</summary>
    public class TroopResearchTests
    {
        static (Battlefield Field, Entity Barracks) Setup(float stone = 2000f)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 2000f, wood: 2000f, stone: stone);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            for (int i = 0; i < 4; i++) field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-30 + i * 12, -30));
            return (field, field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(30, 0)));
        }

        [Test]
        public void 연구하면_그_무리만_강해지고_새_병력에도_적용된다()
        {
            var (field, barracks) = Setup();
            using var _ = field;
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 20));
            var archer = field.Spawn(UnitCatalog.Archer, 0, new float2(5, 20));
            float before = field.EconomyOf(0).Stone;
            Assert.That(field.ResearchTroops(barracks, FormationRole.Melee), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.EconomyOf(0).Stone, Is.EqualTo(before - TroopResearch.CostOf(1).Stone).Within(1e-3f), "선불");
            Assert.That(field.ResearchTroops(barracks, FormationRole.Melee), Is.EqualTo(TrainResult.AlreadyResearched), "같은 무리는 한 번에 하나");
            ScoutHelpers.Run(field, TroopResearch.SecondsOf(1) + 1f);

            Assert.That(field.ResearchLevel(0, FormationRole.Melee), Is.EqualTo(1));
            Assert.That(field.StrategyOf(sword).Research, Is.EqualTo(1));
            Assert.That(field.StrategyOf(archer).Research, Is.EqualTo(0));
            Assert.That(field.StrategyOf(field.Spawn(UnitCatalog.Spearman, 0, new float2(10, 20))).Research, Is.EqualTo(1), "새 병력");
            Assert.That(field.StrategyOf(field.Spawn(UnitCatalog.Worker, 0, new float2(12, 20))).Research, Is.EqualTo(0), "일꾼 제외");
            Assert.That(field.ScoutsOf(0).TrainingLevel, Is.EqualTo(0), "정찰 훈련과 섞이지 않음");
        }

        [Test]
        public void 두_단계까지만_병영에서만_비용이_있어야()
        {
            var (field, barracks) = Setup();
            using (field)
            {
                for (int level = 1; level <= TroopResearch.MaxLevel; level++)
                {
                    Assert.That(field.ResearchTroops(barracks, FormationRole.Cavalry), Is.EqualTo(TrainResult.Ok));
                    ScoutHelpers.Run(field, TroopResearch.SecondsOf(level) + 1f);
                }
                Assert.That(field.ResearchLevel(0, FormationRole.Cavalry), Is.EqualTo(2));
                Assert.That(field.ResearchTroops(barracks, FormationRole.Cavalry), Is.EqualTo(TrainResult.AlreadyResearched));
                var center = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter);
                Assert.That(field.ResearchTroops(center, FormationRole.Ranged), Is.EqualTo(TrainResult.WrongBuilding));
            }
            var (poor, poorBarracks) = Setup(stone: 0f);
            using (poor) Assert.That(poor.ResearchTroops(poorBarracks, FormationRole.Ranged), Is.EqualTo(TrainResult.NotEnoughStone));
        }

        [Test]
        public void 한_대_피해가_연구_단계만큼_달라진다()
        {
            float Hit(int attack, int armor)
            {
                using var field = new Battlefield(new TerrainMap(50, 50, 2f));
                var a = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
                var d = field.Spawn(UnitCatalog.Worker, 1, new float2(1.2f, 0));
                foreach (var (u, level) in new[] { (a, attack), (d, armor) })
                {
                    var s = field.EntityManager.GetComponentData<UnitStrategy>(u);
                    s.Research = (byte)level;
                    field.EntityManager.SetComponentData(u, s);
                }
                field.EntityManager.SetComponentData(d, new Health { Value = 10000f });
                field.IssueAttack(new[] { a }, d);
                for (int i = 0; i < 300 && field.HealthOf(d) >= 10000f; i++) field.Tick();
                return 10000f - field.HealthOf(d);
            }
            float plain = Hit(0, 0);
            Assert.That(plain, Is.GreaterThan(0f));
            Assert.That(Hit(2, 0) / plain, Is.EqualTo(1.2f).Within(0.01f));
            Assert.That(Hit(0, 2) / plain, Is.EqualTo(0.8f).Within(0.01f));
        }

        [Test]
        public void AI_는_병력이_모이고_자원이_남으면_연구한다([Values(10, 24)] int army)
        {
            var (field, _) = Setup();
            using var f = field;
            for (int i = 0; i < army; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20 + i % 8 * 1.5f, 40 + i / 8 * 1.5f));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.ResearchStarted, Is.EqualTo(army >= TeamAi.ResearchArmySize ? 1 : 0));
        }
    }
}
