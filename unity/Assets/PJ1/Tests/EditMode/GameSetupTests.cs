using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>게임 설정 넓히기 (13-13)와 요충지 점령 승리 (13-1 C).</summary>
    public class GameSetupTests
    {
        static float Share(TerrainMap map, TerrainType type)
        {
            int n = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map[x, y] == type) n++;
            return n / (float)(map.Width * map.Height);
        }

        static TerrainMap Map(TerrainStyle style, int seed)
            => MapGenerator.Generate(GameSetup.Apply(style, new MapGenOptions { Width = 200, Height = 200, Seed = seed, MountainStepCells = 3 }));

        [Test]
        public void 지형_성격대로_산과_숲이_달라진다([Values(1, 7, 42)] int seed)
        {
            var balanced = Map(TerrainStyle.Balanced, seed);
            var mountains = Map(TerrainStyle.Mountains, seed);
            var plains = Map(TerrainStyle.Plains, seed);
            Assert.That(Share(mountains, TerrainType.Mountain), Is.GreaterThan(Share(balanced, TerrainType.Mountain)));
            Assert.That(Share(plains, TerrainType.Mountain), Is.LessThan(Share(balanced, TerrainType.Mountain)));
            Assert.That(Share(plains, TerrainType.Forest), Is.GreaterThan(Share(balanced, TerrainType.Forest)));
        }

        [Test]
        public void 팀_색은_겹치지_않는다()
        {
            Assert.That(GameSetup.DistinctColors(null, 4, 8), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(GameSetup.DistinctColors(new[] { 5, 5, -1, 99 }, 4, 8), Is.EqualTo(new[] { 5, 0, 1, 2 }));
        }

        [Test]
        public void 시작_자원과_요충지_승리가_판에_들어간다()
        {
            using var rich = new PlaySession(new PlaySession.Options { MapCells = 200, Resources = StartResources.High, PointVictory = true });
            Assert.That(rich.Battlefield.EconomyOf(0).Food, Is.EqualTo(EconomyRules.StartFood * 2f));
            Assert.That(rich.Battlefield.EconomyOf(1).Wood, Is.EqualTo(EconomyRules.StartWood * 2f));
            Assert.IsTrue(rich.Battlefield.PointVictoryOn);
            using var plain = new PlaySession(new PlaySession.Options { MapCells = 200 });
            Assert.That(plain.Battlefield.EconomyOf(0).Stone, Is.EqualTo(EconomyRules.StartStone));
            Assert.IsFalse(plain.Battlefield.PointVictoryOn);
        }

        [Test]
        public void 절반_넘게_지키는_팀만_앞선다()
        {
            Assert.That(PointVictoryRules.Leader(new[] { 0, 0, 1 }), Is.EqualTo(0));
            Assert.That(PointVictoryRules.Leader(new[] { 0, 0, 1, 1 }), Is.EqualTo(-1), "딱 절반은 아님");
            Assert.That(PointVictoryRules.Leader(new[] { 1, 1, -1, 1, -1 }), Is.EqualTo(1));
            Assert.That(PointVictoryRules.Leader(new[] { -1, -1, -1 }), Is.EqualTo(-1));
            Assert.That(PointVictoryRules.Leader(new[] { 0, 0 }), Is.EqualTo(-1), "요충지가 너무 적은 맵");
        }

        /// <summary>요충지 3곳 중 2곳에 팀 0 의 부대가 하나씩 서 있는 판 (부대 밖 병력은 먼 부대로 합류하러 떠난다).</summary>
        static Battlefield Held(bool on)
        {
            var points = new[] { -60f, 0f, 60f }.Select((x, i) => new StrategicPoint(i, StrategicKind.Pass, new float2(x, 40), 1)).ToList();
            var field = new Battlefield(new TerrainMap(200, 200, 2f)) { Strategic = new StrategicPoints(points), VictoryRulesOn = true, PointVictoryOn = on };
            for (byte t = 0; t < 2; t++)
            {
                field.StartEconomy(t);
                field.SpawnBuilding(BuildingKind.CommandCenter, t, new float2(t == 0 ? -150 : 150, -150));
            }
            foreach (var (x, squad) in new[] { (-60f, 0), (0f, 1) })
                for (int i = 0; i < StrategicPoints.HoldMinUnits; i++)
                    field.SquadsOf(0).EnlistNew(field.Spawn(UnitCatalog.Swordsman, 0, new float2(x + i * 1.5f, 40)), s => s.Index == squad);
            return field;
        }

        [Test]
        public void 다섯_분을_이어서_지키면_이기고_놓치면_처음부터()
        {
            using var field = Held(on: true);
            ScoutHelpers.Run(field, 20f);
            Assert.That(field.PointLeader, Is.EqualTo(0));
            Assert.That(field.PointHeldSeconds, Is.InRange(17f, 20f));

            var guards = field.UnitsOf(0).Where(u => field.PositionOf(u).x > -20f).ToList();
            field.IssueMove(guards, new float2(0, -60));
            ScoutHelpers.Run(field, 15f);
            Assert.That(field.PointLeader, Is.EqualTo(-1));
            field.IssueMove(guards, new float2(0, 40));
            ScoutHelpers.Run(field, 45f);
            Assert.That(field.PointHeldSeconds, Is.InRange(1f, 45f), "다시 0 부터");
            Assert.IsFalse(field.GameOver);
            ScoutHelpers.Run(field, PointVictoryRules.HoldSeconds);
            Assert.IsTrue(field.GameOver);
            Assert.That(field.Winner, Is.EqualTo(0));
        }

        [Test]
        public void 끄면_요충지로_이기지_않는다()
        {
            using var field = Held(on: false);
            ScoutHelpers.Run(field, 10f);
            Assert.That(field.PointLeader, Is.EqualTo(-1));
            Assert.That(field.PointHeldSeconds, Is.EqualTo(0f));
        }
    }
}
