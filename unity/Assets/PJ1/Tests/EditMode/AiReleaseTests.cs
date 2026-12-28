using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>주둔 풀기 (기획 안 (나) 2026-12-27, TeamAiFinish.cs, 2026-12-28 기본 켬): 넉넉히 이기면 요충지·전선 수비대를 절반으로.</summary>
    public class AiReleaseTests
    {
        static readonly float2 Home = new float2(-120, 0);
        static readonly float2 Point = new float2(-60, 30);

        [TearDown]
        public void Restore() => TeamAi.ReleaseGarrisonsWhenWinning = true;

        [Test]
        public void 기본으로_켜져_있다() => Assert.IsTrue(TeamAi.ReleaseGarrisonsWhenWinning, "2026-12-28 기획 결정");

        /// <summary>풀어 둔 상태가 저장·불러오기를 지나도 남는다: 1.3배~2배 사이에서는 앞 상태를 따르므로, 잃으면 불러온 AI 가 수비대를 다시 채운다.</summary>
        [Test]
        public void 풀어_둔_상태는_저장했다_불러와도_남는다()
        {
            var field = typeof(TeamAi).GetField("_garrisonsReleased", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            using var original = new PlaySession(new PlaySession.Options { Seed = 7, Teams = 2, MapCells = 200, UnitsPerTeam = 0 });
            Assert.That(original.Ais.Count, Is.GreaterThan(0));
            field.SetValue(original.Ais[0], true);
            using var loaded = SaveGame.Load(SaveGame.Save(original));
            Assert.IsTrue((bool)field.GetValue(loaded.Ais[0]), "풀어 둔 상태");
            field.SetValue(loaded.Ais[0], false);
            using var again = SaveGame.Load(SaveGame.Save(loaded));
            Assert.IsFalse((bool)field.GetValue(again.Ais[0]), "채운 상태도 그대로");
        }

        [Test]
        public void 두_배면_풀고_1점3배_아래면_다시_채우고_그_사이는_그대로()
        {
            Assert.IsTrue(TeamAi.ReleaseState(false, 20, 10), "20 ≥ 10 × 2");
            Assert.IsFalse(TeamAi.ReleaseState(false, 19, 10), "그 사이: 앞 상태(채움) 그대로");
            Assert.IsTrue(TeamAi.ReleaseState(true, 13, 10), "그 사이: 앞 상태(풂) 그대로");
            Assert.IsFalse(TeamAi.ReleaseState(true, 12, 10), "12 < 10 × 1.3");
        }

        /// <summary>요충지에 20기(수비대), 본진에 12기, 멀리 적 6기와 적 병영. 첫 공격 뒤 다시 판단했을 때 주둔 표시가 붙은 수.</summary>
        static (int Garrisoned, int Releases) GarrisonAfterSecondThink(bool release, AiDifficulty difficulty = AiDifficulty.Normal)
        {
            TeamAi.ReleaseGarrisonsWhenWinning = release;
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(100, 0));
            field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.Pass, Point, 12) });
            var guards = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Point + new float2(i % 5 * 1.5f - 3f, i / 5 * 1.5f - 3f))).ToList();
            foreach (var u in guards) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            var army = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(10 + i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == 1);
            var foes = Enumerable.Range(0, 6).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, new float2(60 + i % 6 * 1.5f, 0))).ToList();
            field.Stop(guards.Concat(army).Concat(foes).ToList());
            var ai = new TeamAi(field, 0) { Difficulty = difficulty, SeizeStrategicPoints = true, AllowFrontStorehouses = false };
            ai.Think();
            Assert.IsTrue(ai.HasAttacked, "첫 공격");
            ai.Think();
            return (guards.Count(u => field.StrategyOf(u).HasGarrison && math.distance(field.StrategyOf(u).GarrisonPoint, Point) < 1f), ai.GarrisonReleases);   // 본진 파수(다른 자리 표시)는 빼고 요충지 수비대만
        }

        [Test]
        public void 켜면_요충지_수비대가_절반이_되고_끄면_그대로()
        {
            var (off, offReleases) = GarrisonAfterSecondThink(false);
            var (on, onReleases) = GarrisonAfterSecondThink(true);
            Assert.That(offReleases, Is.EqualTo(0), "기본 끔: 풀지 않는다");
            Assert.That(off, Is.GreaterThan(TeamAi.GarrisonSize / 2), "끄면 요충지 수비대가 절반보다 많다");
            Assert.That(onReleases, Is.EqualTo(1), "32 ≥ 6 × 2: 풂");
            Assert.That(on, Is.InRange(1, TeamAi.GarrisonSize / 2), "켜면 절반 이하만 남는다");
        }

        [Test]
        public void 쉬움은_켜도_풀지_않는다()
        {
            var off = GarrisonAfterSecondThink(false, AiDifficulty.Easy);   // 쉬움은 공격 기준이 24기라 요충지 수가 다르다: 끈 때와 같은지만 본다
            Assert.That(GarrisonAfterSecondThink(true, AiDifficulty.Easy), Is.EqualTo(off));
        }
    }
}
