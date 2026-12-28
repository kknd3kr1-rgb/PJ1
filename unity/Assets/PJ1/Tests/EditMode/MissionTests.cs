using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 연습 미션 (docs/tutorial-missions.md "시험"): 차린 직후 병력·건물·자리, 단계 명령을 코드로 내려 끝까지 가면 이김,
    /// 건너뛰기만으로 마지막 단계까지 가서 이김, 우리 병력이 전멸하면(미션 4 는 투석기를 모두 잃어도) 짐.
    /// </summary>
    public class MissionTests
    {
        static PlaySession Start(int mission) => new PlaySession(new PlaySession.Options { Mission = mission });

        static float2 At(float ahead, float left = 0f) => TutorialMaps.At(ahead, left);

        /// <summary>조건이 될 때까지 (최대 seconds 초) 돌린다. 됐으면 true.</summary>
        static bool RunUntil(PlaySession s, Func<bool> done, float seconds)
        {
            for (int i = 0; i < (int)(seconds / SimTime.TickSeconds); i++)
            {
                if (done()) return true;
                s.Tick();
            }
            return done();
        }

        static List<Entity> Squad(PlaySession s, int index) => s.Battlefield.SquadsOf(0).Squads[index].Units.Where(s.Battlefield.IsAlive).ToList();

        static void Kill(Battlefield field, IEnumerable<Entity> units)
        {
            foreach (var u in units.ToList()) field.EntityManager.SetComponentData(u, new Health { Value = 0f });
        }

        static void WaitStep(PlaySession s, int step, float seconds = 120f)
            => Assert.IsTrue(RunUntil(s, () => s.MissionRunner.Step > step || s.Battlefield.GameOver, seconds), $"미션 {s.Mission} 의 {step}단계를 {seconds}초 안에 해내야 한다 (지금 {s.MissionRunner.Step}단계)");

        // ── 차린 직후 ─────────────────────────────────────────

        [TestCase(1, 20, 8, 0)]
        [TestCase(2, 12, 14, 2)]
        [TestCase(3, 20, 0, 4)]
        [TestCase(4, 60, 12, 1)]
        public void 차린_직후_병력과_건물이_맞다(int mission, int mine, int enemies, int buildings)
        {
            using var s = Start(mission);
            var field = s.Battlefield;
            Assert.That(s.Ais.Count + s.Explorers.Count, Is.Zero, "AI·자동 탐색이 없다");
            Assert.That(field.UnitsOf(0).Count(u => GuideChecks.IsSoldier(field, u)), Is.EqualTo(mine));
            Assert.That(field.UnitsOf(1).Count, Is.EqualTo(enemies));
            Assert.That(field.AllBuildingEntities().Count, Is.EqualTo(buildings));
            Assert.IsTrue(field.VisionOf(0).RevealAll, "안개를 걷어 둔다");
            Assert.That(s.MissionRunner.Step, Is.EqualTo(1));
            if (mission == 4) Assert.That(field.UnitsOf(0).Count(field.IsSiege), Is.EqualTo(3));
        }

        [Test]
        public void 미션_3_의_저장소_자리에_지을_수_있다()
        {
            using var s = Start(3);
            foreach (float ahead in new[] { TutorialMissions.M3Store1, TutorialMissions.M3Store2 })
                Assert.That(s.Battlefield.CanPlace(0, BuildingKind.Storehouse, At(ahead)), Is.EqualTo(PlaceResult.Ok), $"앞 {ahead}m");
        }

        // ── 각본대로 끝까지 ───────────────────────────────────

        [Test]
        public void 미션_1_을_각본대로_하면_이긴다()
        {
            using var s = Start(1);
            var field = s.Battlefield;
            var run = s.MissionRunner;
            run.NoteCamera(25f, true, 0f);
            WaitStep(s, 1, 1f);
            run.NoteCamera(0f, false, 40f);
            WaitStep(s, 2, 1f);
            run.NoteSelection(Squad(s, 0));
            WaitStep(s, 3, 1f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(40f));
            WaitStep(s, 4, 60f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(80f));
            s.Tick();
            field.Sprint(Squad(s, 0));
            WaitStep(s, 5, 60f);
            foreach (var (a, l) in new[] { (100f, 30f), (125f, 0f), (100f, -30f) })
                Assert.IsTrue(field.QueueOrder(0, Squad(s, 0), new QueuedOrder { Kind = QueuedOrderKind.Move, At = At(a, l) }));
            WaitStep(s, 6, 120f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(TutorialMissions.M1Enemy), attackMove: true);
            WaitStep(s, 7, 5f);
            WaitStep(s, 8, 180f);
            Assert.IsTrue(run.Won, "적 8기를 모두 잡으면 이긴다");
        }

        [Test]
        public void 미션_2_를_각본대로_하면_이긴다()
        {
            using var s = Start(2);
            var field = s.Battlefield;
            var barracks = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.Barracks);
            field.SetRallyPoint(barracks, TutorialMissions.M2Rally);
            WaitStep(s, 1, 1f);
            field.SetRallySquad(barracks, 1);
            WaitStep(s, 2, 1f);
            for (int i = 0; i < 2; i++) Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            WaitStep(s, 3, 1f);
            for (int i = 0; i < 2; i++) Assert.That(field.Train(barracks, UnitCatalog.Archer), Is.EqualTo(TrainResult.Ok));
            WaitStep(s, 4, 120f);
            field.ApplyFormation(0, Squad(s, 1), FormationKind.Line);
            WaitStep(s, 5, 1f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0).Concat(Squad(s, 1)), At(TutorialMissions.M2Enemy), attackMove: true);
            WaitStep(s, 6, 5f);
            WaitStep(s, 7, 240f);
            Assert.IsTrue(s.MissionRunner.Won, "두 부대가 함께 가면 이긴다");
        }

        [Test]
        public void 미션_3_을_각본대로_하면_이긴다()
        {
            using var s = Start(3);
            var field = s.Battlefield;
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(TutorialMissions.M3Goal));
            WaitStep(s, 1, 90f);
            WaitStep(s, 2, 120f);   // 수레가 식량을 내린다
            Assert.That(field.PlaceBuilding(0, BuildingKind.Storehouse, At(TutorialMissions.M3Store1), out _), Is.EqualTo(PlaceResult.Ok));
            WaitStep(s, 3, 120f);
            Assert.That(field.PlaceBuilding(0, BuildingKind.Storehouse, At(TutorialMissions.M3Store2), out _), Is.EqualTo(PlaceResult.Ok));
            WaitStep(s, 4, 120f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(TutorialMissions.M3Store2 + 15f), attackMove: true);
            WaitStep(s, 5, 180f);
            Assert.IsTrue(s.MissionRunner.Won, "습격대를 막으면 이긴다");
        }

        [Test]
        public void 미션_4_를_각본대로_하면_이긴다()
        {
            using var s = Start(4);
            var field = s.Battlefield;
            var fort = field.AllBuildingEntities().First(b => field.BuildingOf(b).Kind == BuildingKind.Fortress);
            var catapults = field.UnitsOf(0).Where(field.IsSiege).ToList();
            var escort = s.MissionRunner.Marks[0].At;
            field.IssueMoveKeepingFormation(0, Squad(s, 0).Concat(Squad(s, 1)), escort);
            WaitStep(s, 1, 150f);
            s.MissionRunner.NoteSelection(catapults);
            WaitStep(s, 2, 1f);
            field.IssueAttack(catapults, fort);
            WaitStep(s, 3, 5f);
            field.IssueMoveKeepingFormation(0, Squad(s, 0).Concat(Squad(s, 1)), field.PositionOf(fort), attackMove: true);
            WaitStep(s, 5, 300f);
            Assert.IsTrue(s.MissionRunner.Won, "투석기로 산성을 깨면 이긴다");
        }

        // ── 건너뛰기 ─────────────────────────────────────────

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void 건너뛰기만_눌러도_마지막_단계까지_가서_이길_수_있다(int mission)
        {
            using var s = Start(mission);
            var run = s.MissionRunner;
            while (run.Step < run.StepCount) run.Skip();
            Assert.That(run.Step, Is.EqualTo(run.StepCount));
            Assert.IsFalse(s.Battlefield.GameOver);
            // 마지막 단계: 모든 병력으로 적에게 (미션 4 는 투석기가 산성을 친다)
            var field = s.Battlefield;
            float2 target = mission switch
            {
                1 => At(TutorialMissions.M1Enemy),
                2 => At(TutorialMissions.M2Enemy),
                3 => At(TutorialMissions.M3Store2 + 15f),
                _ => field.PositionOf(field.AllBuildingEntities().First(b => field.BuildingOf(b).Kind == BuildingKind.Fortress)),
            };
            if (mission == 4)
                field.IssueAttack(field.UnitsOf(0).Where(field.IsSiege).ToList(), field.AllBuildingEntities().First(b => field.BuildingOf(b).Kind == BuildingKind.Fortress));
            field.IssueMoveKeepingFormation(0, field.UnitsOf(0).Where(u => GuideChecks.IsSoldier(field, u)).ToList(), target, attackMove: true);
            Assert.IsTrue(RunUntil(s, () => field.GameOver, 400f), "끝난다");
            Assert.IsTrue(run.Won, $"이긴다 (진 까닭: {run.LossReason})");
        }

        // ── 각본에서 벗어나도 막히지 않는다 (세션 6 검토 2026-12-27) ──

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void 마지막_단계는_건너뛸_수_없다(int mission)
        {
            using var s = Start(mission);
            var run = s.MissionRunner;
            for (int i = 0; i < run.StepCount + 3; i++) run.Skip();
            Assert.That(run.Step, Is.EqualTo(run.StepCount));
            Assert.IsFalse(run.CanSkip);
            Assert.IsFalse(s.Battlefield.GameOver);
        }

        [Test]
        public void 미션_1_의_명령_예약은_첫_곳을_Shift_없이_눌러도_된다()
        {
            using var s = Start(1);
            var field = s.Battlefield;
            while (s.MissionRunner.Step < 6) s.MissionRunner.Skip();
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(100f, 30f));
            foreach (var (a, l) in new[] { (125f, 0f), (100f, -30f) })
                Assert.IsTrue(field.QueueOrder(0, Squad(s, 0), new QueuedOrder { Kind = QueuedOrderKind.Move, At = At(a, l) }));
            WaitStep(s, 6, 180f);
        }

        [Test]
        public void 미션_2_는_창병을_먼저_뽑아도_2번_부대가_찬다()
        {
            using var s = Start(2);
            var field = s.Battlefield;
            var barracks = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.Barracks);
            for (int i = 0; i < 2; i++) Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            Assert.IsTrue(RunUntil(s, () => Squad(s, 0).Count >= 20, 90f), "편입 부대를 바꾸기 전에는 1번 부대로 간다");
            field.SetRallyPoint(barracks, TutorialMissions.M2Rally);
            WaitStep(s, 1, 1f);
            field.SetRallySquad(barracks, 1);
            WaitStep(s, 2, 1f);
            WaitStep(s, 3, 1f);
            Assert.IsTrue(RunUntil(s, () => Squad(s, 1).Count >= 8, 1f), "먼저 뽑은 창병이 2번 부대로 옮겨진다");
            Assert.That(Squad(s, 0).Count, Is.EqualTo(12));
            for (int i = 0; i < 2; i++) Assert.That(field.Train(barracks, UnitCatalog.Archer), Is.EqualTo(TrainResult.Ok));
            WaitStep(s, 4, 120f);
        }

        [Test]
        public void 미션_2_는_자원을_다_써도_막히지_않는다()
        {
            using var s = Start(2);
            var field = s.Battlefield;
            var barracks = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.Barracks);
            while (s.MissionRunner.Step < 4) s.MissionRunner.Skip();
            field.StartEconomy(0, 0f, wood: 0f, stone: 0f);   // 다른 데 다 썼다
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(RunUntil(s, () => field.EconomyOf(0).CanAfford(EconomyRules.BatchPrice(UnitCatalog.Archer)), 1f), "한 묶음 값을 채워 준다");
                Assert.That(field.Train(barracks, UnitCatalog.Archer), Is.EqualTo(TrainResult.Ok));
            }
            RunUntil(s, () => false, 1f);
            Assert.IsFalse(field.EconomyOf(0).CanAfford(EconomyRules.BatchPrice(UnitCatalog.Archer)), "시킬 만큼 시켰으면 더 주지 않는다");
            WaitStep(s, 4, 120f);
        }

        [Test]
        public void 미션_2_의_자원_채우기는_끝이_있다()
        {
            using var s = Start(2);
            var field = s.Battlefield;
            while (s.MissionRunner.Step < 3) s.MissionRunner.Skip();
            int filled = 0;
            for (int i = 0; i < 12; i++)
            {
                field.StartEconomy(0, 0f, wood: 0f, stone: 0f);   // 받는 대로 다른 데 쓴다
                RunUntil(s, () => false, 0.2f);
                if (field.EconomyOf(0).CanAfford(EconomyRules.BatchPrice(UnitCatalog.Spearman))) filled++;
            }
            Assert.That(filled, Is.InRange(1, 4), "네 묶음 값까지만 채워 준다");
            s.MissionRunner.Skip();
            Assert.That(s.MissionRunner.Step, Is.EqualTo(4), "다 써도 건너뛰면 넘어간다");
        }

        [Test]
        public void 미션_3_은_늦게_떠나도_수레가_식량을_내린다()
        {
            using var s = Start(3);
            var field = s.Battlefield;
            RunUntil(s, () => false, 10f);
            var squad = field.SquadsOf(0).Squads[0];
            Assert.That(squad.Food, Is.GreaterThan(squad.FoodCapacity * 0.9f), "범위 안에서는 가득 차 있다");
            field.IssueMoveKeepingFormation(0, Squad(s, 0), At(TutorialMissions.M3Goal));
            WaitStep(s, 1, 90f);
            WaitStep(s, 2, 90f);
        }

        [Test]
        public void 미션_3_은_짓는_중에_건너뛰면_그_저장소가_완성된다()
        {
            using var s = Start(3);
            var field = s.Battlefield;
            while (s.MissionRunner.Step < 3) s.MissionRunner.Skip();
            foreach (var (ahead, step) in new[] { (TutorialMissions.M3Store1 + 5f, 3), (TutorialMissions.M3Store2, 4) })
            {
                Assert.That(field.PlaceBuilding(0, BuildingKind.Storehouse, At(ahead), out _), Is.EqualTo(PlaceResult.Ok));
                s.Tick();
                s.MissionRunner.Skip();
                Assert.That(s.MissionRunner.Step, Is.EqualTo(step + 1));
                Assert.That(field.CountBuildings(0, BuildingKind.Storehouse), Is.EqualTo(step - 2), "겹쳐 놓지 않는다");
                Assert.That(field.CountBuildings(0, BuildingKind.Storehouse, completeOnly: true), Is.EqualTo(step - 2), "짓던 것이 완성된다");
            }
        }

        [Test]
        public void 미션_4_는_첫_단계에서_산성을_부숴도_이긴다()
        {
            using var s = Start(4);
            var field = s.Battlefield;
            var fort = field.AllBuildingEntities().First(b => field.BuildingOf(b).Kind == BuildingKind.Fortress);
            Kill(field, new[] { fort });
            Assert.IsTrue(RunUntil(s, () => field.GameOver, 2f));
            Assert.IsTrue(s.MissionRunner.Won);
        }

        // ── 패배 ─────────────────────────────────────────────

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void 우리_병력이_전멸하면_진다(int mission)
        {
            using var s = Start(mission);
            var field = s.Battlefield;
            Kill(field, field.UnitsOf(0).Where(u => GuideChecks.IsSoldier(field, u)));
            Assert.IsTrue(RunUntil(s, () => field.GameOver, 2f));
            Assert.IsFalse(s.MissionRunner.Won);
            Assert.That(s.MissionRunner.LossReason, Is.Not.Null);
        }

        [Test]
        public void 미션_4_는_투석기를_모두_잃어도_진다()
        {
            using var s = Start(4);
            var field = s.Battlefield;
            Kill(field, field.UnitsOf(0).Where(field.IsSiege));
            Assert.IsTrue(RunUntil(s, () => field.GameOver, 2f));
            Assert.IsFalse(s.MissionRunner.Won);
        }
    }
}
