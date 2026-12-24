using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>랜덤 맵 생성 (core MapGeneratorTests·MapGeneratorRegressionTests·MountainTests 의 맵 부분).</summary>
    public class MapGeneratorTests
    {
        static readonly float2 StartA = new float2(-36, -18);
        static readonly float2 StartB = new float2(32, 12);
        const float FlatRadius = 14f;

        static MapGenOptions Options(int seed) => new MapGenOptions
        {
            Seed = seed,
            FlatZones = new[] { (StartA, FlatRadius), (StartB, FlatRadius) },
        };

        static MapGenOptions Wide(int seed) => new MapGenOptions { Width = 256, Height = 256, Seed = seed, MountainStepCells = 3 };

        static IEnumerable<int> Seeds => Enumerable.Range(1, 20);

        /// <summary>작은 맵 20장은 여러 테스트가 같이 쓰므로 한 번만 만든다.</summary>
        static readonly Dictionary<int, TerrainMap> SmallMaps = new Dictionary<int, TerrainMap>();

        static TerrainMap Small(int seed)
        {
            if (!SmallMaps.TryGetValue(seed, out var map)) SmallMaps[seed] = map = MapGenerator.Generate(Options(seed));
            return map;
        }

        static string Dump(TerrainMap map)
        {
            var chars = new char[map.Width * map.Height];
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    chars[y * map.Width + x] = (char)('0' + (int)map[x, y]);
            return new string(chars);
        }

        /// <summary>지형 종류·산 높이의 SHA256 앞 16자리 (core 회귀 테스트와 같은 방식).</summary>
        static string Hash(TerrainMap map)
        {
            var bytes = new byte[map.Width * map.Height * 2];
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int i = (y * map.Width + x) * 2;
                    bytes[i] = (byte)map[x, y];
                    bytes[i + 1] = (byte)map.MountainLevelAt(x, y);
                }
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Substring(0, 16);
        }

        // ── core 와 같은 맵 ─────────────────────────────────────

        /// <summary>시드를 준 System.Random 과 같은 수열인지 (core 맵 생성이 쓰던 난수).</summary>
        [TestCase(0)]
        [TestCase(7)]
        [TestCase(12345)]
        [TestCase(-3)]
        public void 난수는_시드를_준_System_Random_과_같다(int seed)
        {
            var a = new LegacyRandom(seed);
            var b = new System.Random(seed);
            for (int i = 0; i < 200; i++)
            {
                Assert.That(a.NextDouble(), Is.EqualTo(b.NextDouble()));
                Assert.That(a.Next(97), Is.EqualTo(b.Next(97)));
                Assert.That(a.Next(-5, 300), Is.EqualTo(b.Next(-5, 300)));
            }
        }

        /// <summary>
        /// 게임과 같은 512칸 큰 맵 (팀 4개 시작 평지). 기대값은 2026-12-16 흙길 1~2개로 바꾼 뒤의 해시다.
        /// 시작 자리 숲 보장(2026-12-24)은 끄고 잰다: 이 해시가 그대로면 숲 보장 말고는 맵 생성이 바뀌지 않은 것이다.
        /// </summary>
        [TestCase(12345, "7C39AA727401A268")]
        [TestCase(19435242, "B7D85862FA5CD29A")]
        [TestCase(7, "7B3D6076328F374F")]
        public void 큰_맵은_같은_시드면_늘_같다(int seed, string expected)
        {
            Assert.That(Hash(MapGenerator.Generate(BigMap(seed, ensureStartForest: false))), Is.EqualTo(expected));
        }

        /// <summary>숲·돌 보장을 켠 큰 맵도 같은 시드면 늘 같다 (기대값: 숲만 R23 8CE982FA7527C5E6 → 돌 보장을 더해 2026-12-24 다시 잰 해시).</summary>
        [TestCase(12345, "961E94BBC2BCEFA7")]
        public void 숲_보장을_켠_큰_맵도_같은_시드면_늘_같다(int seed, string expected)
        {
            Assert.That(Hash(MapGenerator.Generate(BigMap(seed, ensureStartForest: true))), Is.EqualTo(expected));
        }

        static MapGenOptions BigMap(int seed, bool ensureStartForest) => new MapGenOptions
        {
            Width = 512, Height = 512, Seed = seed, MountainStepCells = 3, EnsureStartForest = ensureStartForest, EnsureStartStone = ensureStartForest,
            FlatZones = new[] { (new float2(-300, 0), 60f), (new float2(300, 0), 60f), (new float2(0, -300), 60f), (new float2(0, 300), 60f) },
        };

        [TestCase(1, "B638FAA8AF12CC05")]
        [TestCase(2, "14CF4C306E9DA78B")]
        [TestCase(3, "DC3E77D2AD7EDBA5")]
        [TestCase(4, "9F5BD79646138B51")]
        [TestCase(5, "BC732F56B64AF49D")]
        public void 작은_맵은_같은_시드면_늘_같다(int seed, string expected)
        {
            var o = new MapGenOptions { Seed = seed, FlatZones = new[] { (new float2(-36, -18), 14f), (new float2(32, 12), 14f) } };
            Assert.That(Hash(MapGenerator.Generate(o)), Is.EqualTo(expected));
        }

        // ── 맵 성질 ────────────────────────────────────────────

        [Test]
        public void 같은_시드는_같은_맵_다른_시드는_다른_맵()
        {
            Assert.That(Dump(MapGenerator.Generate(Options(7))), Is.EqualTo(Dump(MapGenerator.Generate(Options(7)))));
            Assert.That(Dump(MapGenerator.Generate(Options(7))), Is.Not.EqualTo(Dump(MapGenerator.Generate(Options(8)))));
        }

        [Test]
        public void 모든_통행_가능_칸이_하나로_이어진다([ValueSource(nameof(Seeds))] int seed)
        {
            MapGenerator.LabelRegions(Small(seed), out int regions, out _);
            Assert.That(regions, Is.EqualTo(1));
        }

        [Test]
        public void 스타팅_지점_주변은_평지나_도로다([ValueSource(nameof(Seeds))] int seed)
        {
            var map = Small(seed);
            foreach (var start in new[] { StartA, StartB })
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        if (math.distance(map.CenterOf(x, y), start) > FlatRadius) continue;
                        { var t = map[x, y]; Assert.That(t == TerrainType.Field || t == TerrainType.DirtRoad || t == TerrainType.PavedRoad, $"시드 {seed} ({x},{y}) {t}"); }
                    }
        }

        [Test]
        public void 맵마다_기본_지형과_협곡이나_강이_있다([ValueSource(nameof(Seeds))] int seed)
        {
            var present = Present(Small(seed));
            // 절벽은 드물어서 작은 맵에서는 없을 수도 있다 (여러 맵 기준 검사는 아래)
            foreach (var t in new[] { TerrainType.Field, TerrainType.Forest, TerrainType.Mountain, TerrainType.DirtRoad })
                Assert.That(present.Contains(t), $"시드 {seed}: {t} 없음");
            Assert.That(present.Contains(TerrainType.Valley) || present.Contains(TerrainType.Canyon), $"시드 {seed}: 강·협곡 없음");
            // 돌길(포장도로)은 플레이어가 짓는다 — 맵에는 흙길만
            Assert.That(present.Contains(TerrainType.PavedRoad), Is.False, $"시드 {seed}: 돌길이 있음");
        }

        [Test]
        public void 여러_맵을_보면_모든_지형_종류가_나온다()
        {
            var present = new HashSet<TerrainType>();
            foreach (int seed in Seeds) present.UnionWith(Present(Small(seed)));
            Assert.That(present.Count, Is.EqualTo(Enum.GetValues(typeof(TerrainType)).Length - 1));   // 돌길만 빼고
        }

        static HashSet<TerrainType> Present(TerrainMap map)
        {
            var present = new HashSet<TerrainType>();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    present.Add(map[x, y]);
            return present;
        }

        [Test]
        public void 랜덤_맵의_산은_1에서_5단계로_나뉜다()
        {
            var seen = new HashSet<int>();
            foreach (int seed in Seeds)
            {
                var map = Small(seed);
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        if (map[x, y] != TerrainType.Mountain) continue;
                        int level = map.MountainLevelAt(x, y);
                        Assert.That(level, Is.InRange(1, 5));
                        seen.Add(level);
                    }
            }
            Assert.That(seen.OrderBy(l => l), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void 넓은_맵의_산은_가장자리에서_봉우리까지_한_단계씩_높아진다()
        {
            var levels = new HashSet<int>();
            for (int seed = 1; seed <= 3; seed++)
            {
                var map = MapGenerator.Generate(Wide(seed));
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        int level = map.MountainLevelAt(x, y);
                        if (level == 0) continue;
                        levels.Add(level);
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (!map.InBounds(x + dx, y + dy)) continue;
                                var t = map[x + dx, y + dy];
                                if (t == TerrainType.Canyon || t == TerrainType.Cliff) continue;   // 협곡·절벽 옆은 가파른 벽
                                int n = map.MountainLevelAt(x + dx, y + dy);                       // 산 밖은 0단계
                                if (level - n > 1) Assert.Fail($"시드 {seed} ({x},{y}) {level}단계 옆 ({x + dx},{y + dy}) {n}단계");
                            }
                    }
            }
            Assert.That(levels.OrderBy(l => l), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void 절벽은_드물고_산에_붙어_있다(int seed)
        {
            var map = MapGenerator.Generate(Wide(seed));
            int cliffs = 0;
            var seen = new bool[map.Width, map.Height];
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != TerrainType.Cliff || seen[x, y]) continue;
                    // 이어진 절벽 덩어리 하나가 산(또는 산을 가른 협곡)에 닿아 있어야 한다
                    bool touchesMountain = false;
                    var stack = new Stack<(int X, int Y)>();
                    stack.Push((x, y));
                    seen[x, y] = true;
                    while (stack.Count > 0)
                    {
                        var (cx, cy) = stack.Pop();
                        cliffs++;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = cx + dx, ny = cy + dy;
                                if (!map.InBounds(nx, ny)) continue;
                                if (map[nx, ny] == TerrainType.Mountain || map[nx, ny] == TerrainType.Canyon) touchesMountain = true;
                                if (map[nx, ny] == TerrainType.Cliff && !seen[nx, ny])
                                {
                                    seen[nx, ny] = true;
                                    stack.Push((nx, ny));
                                }
                            }
                    }
                    Assert.That(touchesMountain, $"시드 {seed}: ({x},{y}) 절벽이 산과 떨어져 있음");
                }
            Assert.That(cliffs, Is.InRange(1, map.Width * map.Height / 200));   // 0.5% 이하
        }

        [Test]
        public void 협곡과_강은_맵당_1개에서_3개다()
        {
            foreach (int seed in Seeds)
            {
                var map = MapGenerator.Generate(Wide(seed));
                // 20칸 이상인 계곡·협곡 줄기 수. 도로가 가로질러 끊긴 조각은 3칸 안이면 같은 줄기로 본다.
                int features = Components(map, TerrainType.Valley, 20) + Components(map, TerrainType.Canyon, 20);
                Assert.That(features, Is.InRange(1, 3), $"시드 {seed}");
            }
        }

        static int Components(TerrainMap map, TerrainType type, int minSize)
        {
            const int Bridge = 3;
            var seen = new bool[map.Width, map.Height];
            int count = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != type || seen[x, y]) continue;
                    int size = 0;
                    var stack = new Stack<(int X, int Y)>();
                    stack.Push((x, y));
                    seen[x, y] = true;
                    while (stack.Count > 0)
                    {
                        var (cx, cy) = stack.Pop();
                        size++;
                        for (int dy = -Bridge; dy <= Bridge; dy++)
                            for (int dx = -Bridge; dx <= Bridge; dx++)
                            {
                                int nx = cx + dx, ny = cy + dy;
                                if (!map.InBounds(nx, ny) || seen[nx, ny] || map[nx, ny] != type) continue;
                                seen[nx, ny] = true;
                                stack.Push((nx, ny));
                            }
                    }
                    if (size >= minSize) count++;
                }
            return count;
        }

        [Test]
        public void 두_스타팅_지점_사이에_길이_있다([ValueSource(nameof(Seeds))] int seed)
        {
            var map = Small(seed);
            Assert.That(Pathfinder.FindPath(map, StartA, StartB, false), Is.Not.Empty);
            Assert.That(Pathfinder.FindPath(map, StartA, StartB, true), Is.Not.Empty);
        }
    }
}
