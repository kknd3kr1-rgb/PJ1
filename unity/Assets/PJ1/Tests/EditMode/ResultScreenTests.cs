using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>게임 끝 결과 화면 (사용자 결정 2026-12-26, docs/game-design.md 13-19): 통계가 맞게 쌓이는지, 30초 기록, 결과 화면 상태.</summary>
    public class ResultScreenTests
    {
        static Battlefield TwoTeams(out Unity.Entities.Entity stable)
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f)) { VictoryRulesOn = true };
            field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            field.StartEconomy(1);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-150, -150));
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(150, 150));
            stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(-120, -150));
            return field;
        }

        [Test]
        public void 훈련_2_사망_1_이면_만든_2_잃은_1_죽인_1()
        {
            using var field = TwoTeams(out var stable);
            Assert.That(field.Train(stable, UnitCatalog.ScoutCavalry), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.Train(stable, UnitCatalog.ScoutCavalry), Is.EqualTo(TrainResult.Ok));
            ScoutHelpers.Run(field, EconomyRules.UnitCost(UnitCatalog.ScoutCavalry).Seconds * 2f + 2f);
            Assert.That(field.EconomyOf(0).UnitsTrained, Is.EqualTo(2), "기병 정찰대는 한 기씩");

            var victim = field.UnitsOf(0).First(field.IsScoutUnit);
            var killer = field.Spawn(UnitCatalog.Swordsman, 1, field.PositionOf(victim) + new float2(1f, 0f));
            field.AddDamage(killer, victim, 100000f);
            ScoutHelpers.Run(field, 0.5f);
            Assert.That(field.EconomyOf(0).UnitsLost, Is.EqualTo(1));
            Assert.That(field.StatsOf(1).Kills, Is.EqualTo(1));
            Assert.That(field.StatsOf(0).Kills, Is.EqualTo(0));
        }

        [Test]
        public void 전투_병력을_30초마다_기록하고_정찰병은_세지_않는다()
        {
            using var field = TwoTeams(out _);
            for (int i = 0; i < 5; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(-140 + i * 1.5f, -120));
            field.Spawn(UnitCatalog.Scout, 0, new float2(-140, -110));
            ScoutHelpers.Run(field, 95f);
            var s = field.StatsOf(0);
            Assert.That(s.ArmyPoints.Count, Is.EqualTo(3), "30·60·90초");
            Assert.That(s.ArmyPoints, Is.All.EqualTo(5));
            Assert.That(s.PeakArmy, Is.EqualTo(5));
            Assert.That(field.StatsOf(1).ArmyPoints, Is.All.EqualTo(0));
        }

        [Test]
        public void 점이_120개를_넘으면_두_개씩_묶는다()
        {
            var points = new List<int> { 1, 3, 5, 7, 9 };
            GameStatsRules.MergePairs(points);
            Assert.That(points, Is.EqualTo(new[] { 2, 6, 9 }));

            var s = new TeamStats();
            for (int i = 0; i <= GameStatsRules.MaxPoints; i++) s.AddSample(i);
            Assert.That(s.ArmyPoints.Count, Is.EqualTo((GameStatsRules.MaxPoints + 2) / 2));
            Assert.That(s.PointSeconds, Is.EqualTo(GameStatsRules.SampleSeconds * 2));
            Assert.That(s.PeakArmy, Is.EqualTo(GameStatsRules.MaxPoints));
            for (int i = 0; i < 200; i++) s.AddSample(1);
            Assert.That(s.ArmyPoints.Count, Is.LessThanOrEqualTo(GameStatsRules.MaxPoints));
        }

        [Test]
        public void 승패가_나면_결과_창_계속_보기면_둘러보기()
        {
            using var field = TwoTeams(out _);
            var screen = new ResultScreen();
            Assert.That(screen.ViewFor(field.GameOver), Is.EqualTo(ResultScreen.View.None));
            foreach (var b in field.BuildingsOf(1)) field.EntityManager.SetComponentData(b, new Health { Value = 0f });   // 팀 1 사령부를 잃음
            ScoutHelpers.Run(field, VictoryRules.CommandGraceSeconds + 3f);
            Assert.IsTrue(field.GameOver);
            Assert.That(field.Winner, Is.EqualTo(0));
            Assert.That(field.StatsOf(0).ArmyPoints.Count, Is.GreaterThan(0), "끝날 때 마지막 점");
            Assert.That(screen.ViewFor(true), Is.EqualTo(ResultScreen.View.Open));
            Assert.IsTrue(ResultScreen.ShouldFreeze(field, field.GameOverTime + ResultScreen.FreezeDelaySeconds));
            Assert.IsFalse(ResultScreen.ShouldFreeze(field, field.GameOverTime));
            screen.Dismiss();
            Assert.That(screen.ViewFor(true), Is.EqualTo(ResultScreen.View.Watching));
            screen.Reopen();
            Assert.That(screen.ViewFor(true), Is.EqualTo(ResultScreen.View.Open));
        }
    }
}
