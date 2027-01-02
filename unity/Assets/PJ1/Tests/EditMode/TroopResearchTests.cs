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
        static (Battlefield Field, Entity Barracks) Setup(float stone = 2000f, float wood = 2000f)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 2000f, wood: wood, stone: stone);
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
        public void 두_단계까지만_정해진_건물에서만_비용이_있어야()
        {
            var (field, barracks) = Setup();
            using (field)
            {
                var stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(30, 25));
                Assert.That(field.ResearchTroops(barracks, FormationRole.Cavalry), Is.EqualTo(TrainResult.WrongBuilding), "기병은 기마병영에서만");
                foreach (var g in new[] { FormationRole.Melee, FormationRole.Ranged })
                    Assert.That(field.ResearchTroops(stable, g), Is.EqualTo(TrainResult.WrongBuilding), "보병·궁병은 병영에서만");
                for (int level = 1; level <= TroopResearch.MaxLevel; level++)
                {
                    Assert.That(field.ResearchTroops(stable, FormationRole.Cavalry), Is.EqualTo(TrainResult.Ok));
                    ScoutHelpers.Run(field, TroopResearch.SecondsOf(level) + 1f);
                }
                Assert.That(field.ResearchLevel(0, FormationRole.Cavalry), Is.EqualTo(2));
                Assert.That(field.ResearchTroops(stable, FormationRole.Cavalry), Is.EqualTo(TrainResult.AlreadyResearched));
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
        public void AI_는_병력이_모이고_자원이_남으면_연구한다([Values(10, 60)] int army)
        {
            var (field, _) = Setup();
            using var f = field;
            for (int i = 0; i < army; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20 + i % 8 * 1.5f, 40 + i / 8 * 1.5f));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.ResearchStarted, Is.EqualTo(army >= TeamAi.ResearchArmySize ? 1 : 0));
        }

        [Test]
        public void AI_는_기마병영이_있어야_기병을_연구하고_없으면_그_몫을_남기지_않는다([Values] bool withStable)
        {
            var (field, _) = Setup();
            using var f = field;
            var stable = withStable ? field.SpawnBuilding(BuildingKind.Stable, 0, new float2(30, 25)) : Entity.Null;
            for (int i = 0; i < TeamAi.ResearchArmySize; i++) field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-20 + i % 8 * 2f, 40 + i / 8 * 2f));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.ResearchStarted, Is.EqualTo(withStable ? 1 : 0));
            Assert.That(field.ResearchPending(0, FormationRole.Cavalry), Is.EqualTo(withStable));
            if (!withStable) Assert.That(ai.ResearchWoodHeld, Is.EqualTo(0f));
        }

        [Test]
        public void AI_는_병력이_차면_다음_연구의_나무를_훈련에_쓰지_않는다([Values(10, 60)] int army)
        {
            var (field, _) = Setup(wood: 120f);   // 밭(나무 30)을 짓고 나면 90: 연구(100)는 못 하고 창병 묶음은 살 수 있다
            using var f = field;
            for (int i = 0; i < army; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(-6 + i % 10 * 1.5f, 18 + i / 10 * 1.5f));   // 보급 범위 안
            var before = BuildingCatalog.All.ToDictionary(b => b.Kind, b => field.CountBuildings(0, b.Kind));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.ResearchStarted, Is.EqualTo(0));
            if (army < TeamAi.ResearchArmySize) { Assert.That(ai.UnitsTrained, Is.GreaterThan(0)); return; }
            // 병력이 차면 나무는 건물에만 쓰이고 훈련에는 쓰이지 않는다 (식량만 드는 병종은 훈련해도 된다, 기획 2027-01-01)
            float builtWood = BuildingCatalog.All.Sum(b => (field.CountBuildings(0, b.Kind) - before[b.Kind]) * b.WoodCost);
            Assert.That(field.EconomyOf(0).Wood, Is.EqualTo(120f - builtWood).Within(0.01f));
        }

        [Test]
        public void AI_는_대기열이_1칸_차_있어도_연구를_시작한다([Values(1, 2)] int queued)
        {
            var (field, barracks) = Setup();
            using var f = field;
            for (int i = 0; i < queued; i++) Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            for (int i = 0; i < TeamAi.ResearchArmySize; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20 + i % 8 * 1.5f, 40 + i / 8 * 1.5f));
            var ai = new TeamAi(field, 0);
            ai.Think();
            // 정찰·연구·공성은 대기열이 SideQueueBelow(2) 칸 미만일 때 들어간다 (기획 2027-01-01)
            Assert.That(ai.ResearchStarted, Is.EqualTo(queued < TeamAi.SideQueueBelow ? 1 : 0));
        }

        [Test]
        public void 기마병영이_식량을_기다려도_보병_병영은_훈련한다()
        {
            // 식량: 창병 묶음 + 남길 몫은 되고, 기마병영 첫 병종 묶음 + 남길 몫은 안 된다
            float infantry = EconomyRules.BatchPrice(UnitCatalog.Spearman).Food + TeamAi.ArmyFoodReserve;
            float cavalry = EconomyRules.BatchPrice(UnitCatalog.SwordCavalry).Food + TeamAi.ArmyFoodReserve;
            Assume.That(infantry, Is.LessThan(cavalry));
            var (field, barracks) = Setup();
            using var f = field;
            // 벌목장이 없으면 AI 는 벌목장(식량 80)부터 짓고 나서 훈련하므로 그 몫을 더한다
            field.StartEconomy(0, food: (infantry + cavalry) / 2f + BuildingCatalog.LumberCamp.FoodCost, wood: 2000f, stone: 2000f);
            var stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(30, 25));
            for (int i = 0; i < TeamAi.MinScouts; i++) field.Spawn(UnitCatalog.Scout, 0, new float2(-6 + i * 1.5f, 18));   // 정찰병 훈련은 건너뛰게
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(field.QueueLength(stable), Is.EqualTo(0));
            Assert.That(field.QueueLength(barracks), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void 나무가_모자란_차례면_같은_병영에서_다른_병종을_훈련한다()
        {
            var (field, barracks) = Setup(stone: 0f, wood: 0f);   // 창병·궁병은 나무, 검병은 돌이 든다 → 망치병(식량만)
            using var f = field;
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.UnitsTrained, Is.EqualTo(1));
            Assert.That(field.QueueLength(barracks), Is.EqualTo(1));
        }

        [Test]
        public void 나무와_돌이_없으면_망치병과_단검병을_번갈아_훈련한다()
        {
            var (field, barracks) = Setup(stone: 0f, wood: 0f);
            using var f = field;
            var second = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(30, 12));
            var ai = new TeamAi(field, 0);
            ai.Think();
            // 첫 병영: 창·검·궁을 건너뛰고 망치병, 둘째 병영: 창·궁을 건너뛰고 차례 끝의 단검병
            Assert.That(ai.UnitsTrained, Is.EqualTo(2));
            Assert.That(ai.TrainedOf(UnitCatalog.Hammerman), Is.EqualTo(1));
            Assert.That(ai.TrainedOf(UnitCatalog.Dagger), Is.EqualTo(1));
            Assert.That(field.QueueLength(barracks) + field.QueueLength(second), Is.EqualTo(2));
        }
    }
}
