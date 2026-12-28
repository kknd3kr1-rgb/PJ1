using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>시작 자리끼리 저장소로 이을 수 없는 지도에만 숲에 빈터를 낸다 (StartLinks, unity/Logs/supply-stuck-4001.md).</summary>
    public class StartLinksTests
    {
        const int Stuck = 4001, Open = 4000;   // 512칸 2팀: 자리 0 이 숲에 둘러싸인 지도 / 처음부터 이어지는 지도

        static MapGenOptions Options(int seed, bool links)
        {
            const float off = 153.6f;
            var starts = new[] { new float2(-off, off), new float2(off, -off) };
            return new MapGenOptions { Width = 512, Height = 512, Seed = seed, MountainStepCells = 3, EnsureStartLinks = links, FlatZones = starts.Select(s => (s, PlaySession.StartFlatRadius)).ToArray() };
        }

        static readonly (float2 Center, float Radius)[] Sides = { (new float2(-150f, 0f), 30f), (new float2(150f, 0f), 30f) };

        /// <summary>폭 400m 들판 한가운데를 세로로 가르는 띠.</summary>
        static TerrainMap Wall(TerrainType type, int cells)
        {
            var map = new TerrainMap(200, 100, 2f);
            if (cells > 0) map.Fill(100 - cells / 2, 0, 100 - cells / 2 + cells - 1, 99, type);
            return map;
        }

        /// <summary>바뀐 칸 수. 숲 → 들판 말고 다른 것이 바뀌었으면 실패.</summary>
        static int Cleared(TerrainMap before, TerrainMap after)
        {
            int n = 0;
            for (int y = 0; y < before.Height; y++)
                for (int x = 0; x < before.Width; x++)
                {
                    if (before[x, y] == after[x, y] && before.MountainLevelAt(x, y) == after.MountainLevelAt(x, y)) continue;
                    Assert.That((before[x, y], after[x, y]), Is.EqualTo((TerrainType.Forest, TerrainType.Field)), $"({x},{y})");
                    n++;
                }
            return n;
        }

        [Test]
        public void 넓은_숲에_막히면_빈터를_하나_내어_잇는다()
        {
            var map = Wall(TerrainType.Forest, 40);   // 80m: 저장소 간격으로 못 건넌다
            Assert.That(StartLinks.CountUnlinked(map, Sides), Is.EqualTo(1));
            int cleared = StartLinks.Ensure(map, Sides);
            Assert.That(StartLinks.LastClearings, Is.EqualTo(1));
            Assert.That(cleared, Is.InRange(30, 80));
            Assert.That(Cleared(Wall(TerrainType.Forest, 40), map), Is.EqualTo(cleared));
            Assert.That(StartLinks.CountUnlinked(map, Sides), Is.EqualTo(0));
            Assert.That(StartLinks.Ensure(map, Sides), Is.EqualTo(0), "이어진 뒤에는 더 바꾸지 않는다");
        }

        [TestCase(TerrainType.Field, 0, 0)]
        [TestCase(TerrainType.Forest, 15, 0)]     // 30m 숲은 저장소 간격으로 건넌다
        [TestCase(TerrainType.Mountain, 40, 1)]   // 산은 트지 않는다
        public void 이어진_지도와_숲이_아닌_것에_막힌_지도는_그대로다(TerrainType type, int cells, int unlinked)
        {
            var map = Wall(type, cells);
            Assert.That(StartLinks.Ensure(map, Sides), Is.EqualTo(0));
            Assert.That(Cleared(Wall(type, cells), map), Is.EqualTo(0));
            Assert.That(StartLinks.LastUnlinkedZones, Is.EqualTo(unlinked));
        }

        [Test]
        public void 막힌_시드만_늘_같은_자리에_빈터가_나고_이어진_시드는_예전과_같다()
        {
            var zones = Options(Stuck, true).FlatZones;
            var before = MapGenerator.Generate(Options(Stuck, false));
            Assert.That(StartLinks.CountUnlinked(before, zones), Is.EqualTo(1), "시험에 쓴 시드가 막힌 지도여야 한다");
            var after = MapGenerator.Generate(Options(Stuck, true));
            Assert.That(StartLinks.CountUnlinked(after, zones), Is.EqualTo(0));
            Assert.That(Cleared(before, after), Is.GreaterThan(0));
            Assert.That(MapGenerator.EnsureStartForests(after, zones), Is.EqualTo(0), "빈터를 내도 시작 자리 숲 보장은 그대로");
            Assert.That(Cleared(after, MapGenerator.Generate(Options(Stuck, true))), Is.EqualTo(0), "같은 시드면 늘 같은 지도");

            Assert.That(Cleared(MapGenerator.Generate(Options(Open, false)), MapGenerator.Generate(Options(Open, true))), Is.EqualTo(0), "이어진 지도는 한 칸도 바뀌지 않는다");
        }
    }
}
