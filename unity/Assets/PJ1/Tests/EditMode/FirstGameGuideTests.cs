using System;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>첫 게임 안내 (사용자 결정 2026-12-23, docs/game-design.md 13-9 A): 해낸 것을 감지하면 다음 할 일로.</summary>
    public class FirstGameGuideTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        static Battlefield Setup()
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, 0));
            return field;
        }

        static void SkipTo(FirstGameGuide guide, GuideTask task) { while (guide.Step != task) guide.Skip(); }

        [Test]
        public void 밭_벌목장_병영_훈련을_차례로_감지한다()
        {
            using var field = Setup();
            using var guide = new FirstGameGuide(field, 0);
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Farm), "아직 아무것도 안 함");

            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-60, 30), complete: false);
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Farm), "짓는 중은 아직");
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-30, 30));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.LumberCamp));
            field.SpawnBuilding(BuildingKind.LumberCamp, 0, new float2(-60, -30));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Barracks));

            field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(60, 0));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Barracks), "다른 팀 병영은 세지 않음");
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-30, -30));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Train));

            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Worker, 0, new float2(i * 2f, 20));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Train), "일꾼은 병력이 아님");
            for (int i = 0; i < FirstGameGuide.TrainGoal; i++) field.Spawn(UnitCatalog.Spearman, 0, new float2(i * 2f, 0));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Formation));
        }

        [Test]
        public void 진형_공격_이동_뛰기를_감지하고_행군만으로는_넘어가지_않는다()
        {
            using var field = Setup();
            var units = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(i * 2f, 0))).ToList();
            var roster = field.SquadsOf(0);
            foreach (var u in units) roster.EnlistNew(u, s => s.Index == 0);
            using var guide = new FirstGameGuide(field, 0);
            SkipTo(guide, GuideTask.Formation);
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Formation), "바꾸기 전");
            roster.Squads[0].Formation = FormationKind.Wedge;
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.AttackMove));

            field.IssueMove(units, new float2(0, 60));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.AttackMove), "그냥 이동은 공격 이동이 아님");
            field.IssueAttackMove(units, new float2(0, -60));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Sprint));

            field.IssueMove(units, new float2(0, 60));
            Assert.That(field.OrderOf(units[0]).GroupSpeed, Is.GreaterThan(0f), "행군은 속도 제한이 있음");
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Sprint), "행군만으로는 아직");
            field.Sprint(units);
            Run(field, 0.2f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Supply));
        }

        [Test]
        public void 새_명령이나_정지는_뛰기로_치지_않는다()
        {
            using var field = Setup();
            var units = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(i * 2f, 0))).ToList();
            using var guide = new FirstGameGuide(field, 0);
            SkipTo(guide, GuideTask.Sprint);
            field.IssueMove(units, new float2(0, 60));
            Run(field, 0.5f);
            field.Stop(units);
            Run(field, 0.5f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Sprint));
        }

        [Test]
        public void 저장소는_완성되면_넘어간다()
        {
            using var field = Setup();
            using var guide = new FirstGameGuide(field, 0);
            SkipTo(guide, GuideTask.Supply);
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-30, 40), complete: false);
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Supply), "짓는 중은 아직");
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-30, 0));
            Run(field, 1f);
            Assert.That(guide.Step, Is.EqualTo(GuideTask.DestroyCommand));
        }

        [Test]
        public void 시작_자원과_벌목장만으로_병영까지_지을_수_있다()
        {
            Cost farm = BuildingCatalog.Farm.Cost, camp = BuildingCatalog.LumberCamp.Cost;
            Assert.That(farm.Food + camp.Food, Is.LessThanOrEqualTo(EconomyRules.StartFood));
            Assert.That(farm.Wood + camp.Wood, Is.LessThanOrEqualTo(EconomyRules.StartWood));
            foreach (var kind in new[] { BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Barracks, BuildingKind.Storehouse })
                Assert.That(BuildingCatalog.Of(kind).Cost.Food, Is.LessThanOrEqualTo(BuildingCatalog.CommandCenter.Capacity), $"{kind}: 사령부 식량 한도 안");
        }

        [Test]
        public void 끝나면_더_넘어가지_않고_치우면_더_보지_않으며_글이_모두_있다()
        {
            using var field = Setup();
            var guide = new FirstGameGuide(field, 0);
            for (int i = 0; i < FirstGameGuide.StepCount + 3; i++) guide.Skip();
            Assert.That(guide.Step, Is.EqualTo(GuideTask.Done));
            Assert.That(guide.Finished, Is.True);
            guide.Dispose();

            var stopped = new FirstGameGuide(field, 0);
            stopped.Dispose();
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-30, 30));
            Run(field, 1f);
            Assert.That(stopped.Step, Is.EqualTo(GuideTask.Farm));

            foreach (GuideTask t in Enum.GetValues(typeof(GuideTask)))
            {
                var (title, how) = FirstGameGuide.Text(t);
                Assert.That(title, Is.Not.Empty, t.ToString());
                Assert.That(how, Is.Not.Empty, t.ToString());
            }
        }
    }
}
