using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>승리·패배 (사용자 결정 2026-12-22, docs/game-design.md 13-1 B): 사령부 0 + 60초 유예, 짓는 중 사령부도 있음, AI 재건.</summary>
    public class VictoryTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        [Test]
        public void 유예와_판정_규칙()
        {
            Assert.That(VictoryRules.GraceExpired(59.9f), Is.False);
            Assert.That(VictoryRules.GraceExpired(60f), Is.True);
            Assert.That(VictoryRules.IsOver(2, new byte[] { 0, 1 }, out _), Is.False);
            Assert.That(VictoryRules.IsOver(2, new byte[] { 1 }, out int w), Is.True);
            Assert.That(w, Is.EqualTo(1));
            Assert.That(VictoryRules.IsOver(1, new byte[] { 0 }, out _), Is.False, "혼자 하는 판은 끝나지 않음");
            Assert.That(VictoryRules.IsOver(3, new byte[0], out w), Is.True);
            Assert.That(w, Is.EqualTo(-1), "모두 지면 무승부");
        }

        /// <summary>팀 0 은 사령부, 팀 1 은 병영과 검병 3기만 (짓는 중 사령부를 둘지 고름).</summary>
        static Battlefield Setup(bool rulesOn, bool unfinishedCommand = false)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f)) { VictoryRulesOn = rulesOn };
            field.StartEconomy(0);
            field.StartEconomy(1);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(60, 20));
            if (unfinishedCommand) field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(60, -20), complete: false);
            var units = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, new float2(60 + i * 2f, 0))).ToList();
            field.Stop(units);
            return field;
        }

        [Test]
        public void 사령부_없이_60초가_지나면_지고_남은_팀이_이긴다()
        {
            using var field = Setup(true);
            Run(field, 30f);
            Assert.That(field.DefeatCountdown(1), Is.EqualTo(30f).Within(1f), "남은 시간 경고");
            Assert.That(field.DefeatCountdown(0), Is.Null, "사령부가 있는 팀");
            Assert.That(field.GameOver, Is.False);

            Run(field, 31f);
            Assert.That(field.IsDefeated(1), Is.True);
            Run(field, 0.5f);
            Assert.That(field.UnitsOf(1).Count, Is.EqualTo(0), "진 팀 유닛은 모두 없앰");
            Assert.That(field.BuildingsOf(1).Count, Is.EqualTo(0), "진 팀 건물도");
            Assert.That(field.EconomyOf(1).UnitsLost, Is.EqualTo(3), "잃은 병력");
            Assert.That(field.GameOver, Is.True);
            Assert.That(field.Winner, Is.EqualTo(0));
            Assert.That(field.GameOverTime, Is.GreaterThan(59f).And.LessThan(62f));
            Assert.That(field.IsDefeated(0), Is.False);
        }

        [Test]
        public void 짓는_중인_사령부도_있음으로_친다()
        {
            using var field = Setup(true, unfinishedCommand: true);
            Run(field, 65f);
            Assert.That(field.DefeatCountdown(1), Is.Null);
            Assert.That(field.IsDefeated(1), Is.False);
            Assert.That(field.GameOver, Is.False);
        }

        [Test]
        public void 판정이_꺼져_있으면_지지_않는다()
        {
            using var field = Setup(false);
            Run(field, 65f);
            Assert.That(field.IsDefeated(1), Is.False);
            Assert.That(field.GameOver, Is.False);
            Assert.That(field.UnitsOf(1).Count, Is.EqualTo(3));
        }

        [Test]
        public void 사령부를_잃은_AI_는_일꾼으로_새_사령부를_짓는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-40, 0));   // 둘레 탐색
            field.Stop(new[] { scout });
            for (int i = 0; i < 3; i++) field.Spawn(UnitCatalog.Worker, 0, new float2(-40 + i * 2f, -4));
            Run(field, 0.2f);
            var ai = new TeamAi(field, 0);
            Run(field, 1f);
            ai.Think();
            Assert.That(ai.CommandCentersRebuilt, Is.EqualTo(1));
            var cc = field.BuildingsOf(0).Where(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter).ToList();
            Assert.That(cc.Count, Is.EqualTo(1));
            Assert.That(math.distance(field.PositionOf(cc[0]), new float2(-38, -4)), Is.LessThan(50f), "일꾼들 근처");
            for (int s = 0; s < 200 && !field.BuildingOf(cc[0]).Complete; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.BuildingOf(cc[0]).Complete, Is.True, "일꾼이 가서 다 지음");
        }
    }
}
