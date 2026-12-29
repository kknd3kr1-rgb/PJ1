using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>게임 안 글이 규칙과 맞는지 (대조 2026-12-29, unity/Logs/text-rules-check-2.md).</summary>
    public class GameTextRulesTests
    {
        [SetUp]
        public void 한국어로() => Lang.Use(Language.Korean);

        [Test]
        public void 첫_안내의_훈련은_두_번_뽑으면_끝나고_적힌_병종은_돌이_들지_않는다()
        {
            Assert.That(EconomyRules.BatchSize, Is.LessThan(FirstGameGuide.TrainGoal));
            Assert.That(2 * EconomyRules.BatchSize, Is.GreaterThanOrEqualTo(FirstGameGuide.TrainGoal));
            string how = FirstGameGuide.Text(GuideTask.Train).How;
            foreach (var u in new[] { UnitCatalog.Archer, UnitCatalog.Dagger, UnitCatalog.Hammerman })
            {
                Assert.That(how, Does.Contain(u.Name));
                Assert.That(EconomyRules.BatchPrice(u).Stone, Is.Zero, u.Name);
            }
        }

        [Test]
        public void 성_툴팁에_보급_범위와_목책_효과가_나온다()
        {
            string fort = HudTip.ForBuilding(BuildingCatalog.Fortress, "G").ToString(), plain = HudTip.ForBuilding(BuildingCatalog.PlainFort, "H").ToString();
            Assert.That(fort, Does.Contain("보급 범위 25m").And.Contain("받는 피해 ×0.7 (60기까지)").And.Not.Contain("밭 생산"));
            Assert.That(plain, Does.Contain("보급 범위 29m").And.Contain("밭 생산 ×1.5"));
            Assert.That(HudTip.ForBuilding(BuildingCatalog.Storehouse, "V").ToString(), Does.Contain("보급 범위 30m").And.Not.Contain("목책"));
            Assert.That(HudTip.ForBuilding(BuildingCatalog.Barracks, "B").ToString(), Does.Not.Contain("보급 범위"));
        }

        [Test]
        public void 사령부_툴팁에만_병사에게서_받는_피해가_나온다()
        {
            Assert.That(HudTip.ForBuilding(BuildingCatalog.CommandCenter, "C").ToString(), Does.Contain("병사에게서 받는 피해 ×0.33"));
            foreach (var b in BuildingCatalog.All.Where(b => b.Kind != BuildingKind.CommandCenter))
                Assert.That(HudTip.ForBuilding(b, "X").ToString(), Does.Not.Contain("병사에게서"), b.Name);
        }

        [Test]
        public void 연구가_끝나면_연구_완료라고_알린다()
        {
            using var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, 1000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-30f, 0f));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(30f, 0f));
            using var alerts = new TeamAlerts(field, 0);
            var texts = new List<string>();
            alerts.Raised += a => { if (a.Kind == AlertKind.TrainingDone) texts.Add(a.Text); };
            Assert.That(field.ResearchTroops(barracks, FormationRole.Melee), Is.EqualTo(TrainResult.Ok));
            ScoutHelpers.Run(field, TroopResearch.SecondsOf(1) + 2f);
            Assert.That(texts, Is.EqualTo(new[] { "병영: 연구 완료" }));
            ScoutHelpers.Run(field, 16f);   // 같은 곳 알림은 15초에 한 번
            Assert.That(field.Train(barracks, UnitCatalog.Dagger), Is.EqualTo(TrainResult.Ok));
            ScoutHelpers.Run(field, EconomyRules.UnitCost(UnitCatalog.Dagger).Seconds + 2f);
            Assert.That(texts.Last(), Is.EqualTo("병영: 훈련 완료"));
        }
    }
}
