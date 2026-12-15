using System;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>실제 고도 자료(SRTM .hgt) → 단계 지형 변환 (core RealTerrainImportTests). 실제 자료 대신 만든 고도 격자를 쓴다.</summary>
    public class RealTerrainImportTests
    {
        static byte[] Hgt(params short[] values)
        {
            var bytes = new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                bytes[2 * i] = (byte)(values[i] >> 8);
                bytes[2 * i + 1] = (byte)values[i];
            }
            return bytes;
        }

        /// <summary>가운데가 솟은 원뿔 산 (가장자리 100m, 봉우리 100+peak m).</summary>
        static float[] Cone(int n, float peak)
        {
            var heights = new float[n * n];
            float c = (n - 1) / 2f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    heights[y * n + x] = 100f + peak * MathF.Max(0f, 1f - d);
                }
            return heights;
        }

        static int LevelOf(TerrainMap map, int x, int y)
            => map[x, y] == TerrainType.Mountain ? map.MountainLevelAt(x, y) : map[x, y] == TerrainType.Valley ? -1 : 0;

        static void AssertSmoothSteps(TerrainMap map)
        {
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (map.InBounds(x + dx, y + dy) && Math.Abs(LevelOf(map, x, y) - LevelOf(map, x + dx, y + dy)) > 1)
                                Assert.Fail($"({x},{y}) 와 ({x + dx},{y + dy}) 가 두 단계 이상 차이");
        }

        static int Count(TerrainMap m, TerrainType t)
        {
            int c = 0;
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++)
                    if (m[x, y] == t) c++;
            return c;
        }

        [Test]
        public void hgt_는_빅엔디안_정사각형으로_읽고_빈_값은_이웃으로_채운다()
        {
            var heights = RealTerrainImport.ReadHgt(Hgt(
                10, 20, 30,
                40, RealTerrainImport.HgtVoid, 60,
                70, 80, 300), out int size);

            Assert.That(size, Is.EqualTo(3));
            Assert.That(heights[1], Is.EqualTo(20f));
            Assert.That(heights[8], Is.EqualTo(300f));
            Assert.That(heights[4], Is.EqualTo((20f + 40f + 60f + 80f) / 4f));
        }

        [Test]
        public void 정사각형이_아닌_hgt_는_거부한다()
        {
            Assert.Throws<FormatException>(() => RealTerrainImport.ReadHgt(Hgt(1, 2, 3), out _));
        }

        [Test]
        public void 원뿔_산은_가장자리_평지에서_봉우리_5단계까지_한_단계씩_오른다()
        {
            var map = RealTerrainImport.FromHeights(Cone(101, 400f), 101, 101,
                new RealTerrainOptions { Width = 64, Height = 64, ValleyFraction = 0f, CliffSlope = 0f });

            Assert.That(map[0, 0], Is.EqualTo(TerrainType.Field));
            Assert.That(map.MountainLevelAt(32, 32), Is.EqualTo(TerrainMap.MaxMountainLevel));
            AssertSmoothSteps(map);
        }

        [Test]
        public void 가장_낮은_곳은_계곡이_된다()
        {
            int n = 50;
            var heights = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    heights[y * n + x] = x * 2f;

            var map = RealTerrainImport.FromHeights(heights, n, n,
                new RealTerrainOptions { Width = 50, Height = 50, ValleyFraction = 0.1f, CliffSlope = 0f });

            Assert.That(map[0, 25], Is.EqualTo(TerrainType.Valley));
            Assert.That(map[15, 25], Is.EqualTo(TerrainType.Field));
            Assert.That(map[49, 25], Is.EqualTo(TerrainType.Mountain));
        }

        [Test]
        public void 가파른_봉우리는_절벽이_되지만_맵을_끊지는_않는다()
        {
            int n = 101;
            var heights = Cone(n, 200f);
            for (int y = 48; y <= 52; y++)
                for (int x = 48; x <= 52; x++)
                    heights[y * n + x] += 3000f;

            var map = RealTerrainImport.FromHeights(heights, n, n,
                new RealTerrainOptions { Width = 101, Height = 101, ValleyFraction = 0f });

            Assert.That(map[50, 50], Is.EqualTo(TerrainType.Cliff));
            MapGenerator.LabelRegions(map, out int regions, out _);
            Assert.That(regions, Is.EqualTo(1));
        }

        [Test]
        public void 맵을_가르는_절벽은_만들지_않는다()
        {
            int n = 60;
            var heights = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 28; x <= 31; x++)
                    heights[y * n + x] = 5000f;

            var map = RealTerrainImport.FromHeights(heights, n, n,
                new RealTerrainOptions { Width = 60, Height = 60, ValleyFraction = 0f, FieldFraction = 0.5f });

            MapGenerator.LabelRegions(map, out int regions, out _);
            Assert.That(regions, Is.EqualTo(1));
            Assert.That(map[29, 30], Is.EqualTo(TerrainType.Mountain));
        }

        [Test]
        public void 완만한_들판은_실제_높이_방식이면_전부_평지_높이_순위_방식이면_산이_생긴다()
        {
            int n = 80;
            var heights = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    heights[y * n + x] = 200f + 10f * MathF.Sin(x * 0.2f) + 10f * MathF.Cos(y * 0.15f);   // 기복 ±20m
            var opts = new RealTerrainOptions { Width = 40, Height = 40, CliffSlope = 0f };

            var rank = RealTerrainImport.FromHeights(heights, n, n, opts);
            var absOpts = opts.Clone();
            absOpts.Mode = RealTerrainLevelMode.Absolute;
            var absolute = RealTerrainImport.FromHeights(heights, n, n, absOpts);

            Assert.That(Count(rank, TerrainType.Mountain), Is.GreaterThan(0));
            Assert.That(Count(absolute, TerrainType.Field), Is.EqualTo(40 * 40));
        }

        [Test]
        public void 실제_높이_방식은_중간_높이에서_단계당_미터로_산을_나누고_깊은_골은_계곡이_된다()
        {
            int n = 101;
            var heights = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = MathF.Sqrt((x - 50f) * (x - 50f) + (y - 50f) * (y - 50f)) / 20f;
                    heights[y * n + x] = 100f + 800f * MathF.Max(0f, 1f - d) - (x < 5 ? 60f : 0f);
                }

            var map = RealTerrainImport.FromHeights(heights, n, n, new RealTerrainOptions
            {
                Width = 101, Height = 101, CliffSlope = 0f,
                Mode = RealTerrainLevelMode.Absolute, MetersPerLevel = 150f, ValleyDepthMeters = 30f,
            });

            Assert.That(map.MountainLevelAt(50, 50), Is.EqualTo(TerrainMap.MaxMountainLevel));   // +800m → 5단계
            Assert.That(map[90, 90], Is.EqualTo(TerrainType.Field));
            Assert.That(map[2, 90], Is.EqualTo(TerrainType.Valley));
            Assert.That(map[10, 90], Is.EqualTo(TerrainType.Field));
        }

        [Test]
        public void 평지_강제_영역은_산_위에서도_평지가_되고_둘레는_한_단계씩_오른다()
        {
            var map = RealTerrainImport.FromHeights(Cone(101, 400f), 101, 101, new RealTerrainOptions
            {
                Width = 64, Height = 64, ValleyFraction = 0f, CliffSlope = 0f,
                FlatZones = new[] { (float2.zero, 10f) },
            });

            Assert.That(map[32, 32], Is.EqualTo(TerrainType.Field));
            Assert.That(map[36, 32], Is.EqualTo(TerrainType.Field));   // 중심에서 약 9m
            AssertSmoothSteps(map);
        }

        [Test]
        public void 시작_지점이_절벽에_갇히면_절벽을_되돌린다()
        {
            int n = 101;
            var heights = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    heights[y * n + x] = Math.Abs(x - 50) <= 8 && Math.Abs(y - 50) <= 8 ? 4000f : 100f + (x + y) * 0.1f;

            var map = RealTerrainImport.FromHeights(heights, n, n, new RealTerrainOptions
            {
                Width = 101, Height = 101, ValleyFraction = 0f, FieldFraction = 0.9f, CellSize = 2f,
                FlatZones = new[] { (float2.zero, 4f) },
            });

            Assert.That(map[50, 50], Is.EqualTo(TerrainType.Field));
            var labels = MapGenerator.LabelRegions(map, out int regions, out _);
            Assert.That(regions, Is.EqualTo(1));
            Assert.That(labels[50, 50], Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void 잘라_쓸_영역만_맵이_된다()
        {
            int n = 101;
            var cone = Cone(n, 400f);
            var heights = new float[n * 2 * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    heights[y * 2 * n + x] = 100f + (x + y) * 0.01f;
                    heights[y * 2 * n + n + x] = cone[y * n + x];
                }

            var opts = new RealTerrainOptions { Width = 40, Height = 40, SourceWidth = n, SourceHeight = n, ValleyFraction = 0f, CliffSlope = 0f };
            var left = RealTerrainImport.FromHeights(heights, 2 * n, n, opts);
            var rightOpts = opts.Clone();
            rightOpts.SourceX = n;
            var right = RealTerrainImport.FromHeights(heights, 2 * n, n, rightOpts);

            Assert.That(right[20, 20], Is.EqualTo(TerrainType.Mountain));
            Assert.That(right.MountainLevelAt(20, 20), Is.EqualTo(TerrainMap.MaxMountainLevel));
            var badOpts = opts.Clone();
            badOpts.SourceX = n + 1;
            Assert.Throws<ArgumentOutOfRangeException>(() => RealTerrainImport.FromHeights(heights, 2 * n, n, badOpts));
            Assert.That(left.Width, Is.EqualTo(40));
        }
    }
}
