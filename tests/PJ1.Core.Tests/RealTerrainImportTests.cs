using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>실제 고도 자료(SRTM .hgt) → 단계 지형 변환 테스트. 실제 자료 대신 만든 고도 격자를 쓴다.</summary>
public class RealTerrainImportTests
{
    private static byte[] Hgt(params short[] values)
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
    private static float[] Cone(int n, float peak)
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

    private static int LevelOf(TerrainMap map, int x, int y) => map[x, y] switch
    {
        TerrainType.Mountain => map.MountainLevelAt(x, y),
        TerrainType.Valley => -1,
        _ => 0,
    };

    [Fact]
    public void hgt_는_빅엔디안_정사각형으로_읽고_빈_값은_이웃으로_채운다()
    {
        var heights = RealTerrainImport.ReadHgt(Hgt(
            10, 20, 30,
            40, RealTerrainImport.HgtVoid, 60,
            70, 80, 300), out int size);

        Assert.Equal(3, size);
        Assert.Equal(20f, heights[1]);
        Assert.Equal(300f, heights[8]);
        Assert.Equal((20f + 40f + 60f + 80f) / 4f, heights[4]);
    }

    [Fact]
    public void 정사각형이_아닌_hgt_는_거부한다()
    {
        Assert.Throws<FormatException>(() => RealTerrainImport.ReadHgt(Hgt(1, 2, 3), out _));
    }

    [Fact]
    public void 원뿔_산은_가장자리_평지에서_봉우리_5단계까지_한_단계씩_오른다()
    {
        var map = RealTerrainImport.FromHeights(Cone(101, 400f), 101, 101,
            new RealTerrainOptions { Width = 64, Height = 64, ValleyFraction = 0f, CliffSlope = 0f });

        Assert.Equal(TerrainType.Field, map[0, 0]);
        Assert.Equal(TerrainMap.MaxMountainLevel, map.MountainLevelAt(32, 32));
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (map.InBounds(x + dx, y + dy))
                            Assert.True(Math.Abs(LevelOf(map, x, y) - LevelOf(map, x + dx, y + dy)) <= 1,
                                $"({x},{y}) 와 ({x + dx},{y + dy}) 가 두 단계 이상 차이");
    }

    [Fact]
    public void 가장_낮은_곳은_계곡이_된다()
    {
        // 서쪽이 낮고 동쪽으로 갈수록 높아지는 비탈
        int n = 50;
        var heights = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                heights[y * n + x] = x * 2f;

        var map = RealTerrainImport.FromHeights(heights, n, n,
            new RealTerrainOptions { Width = 50, Height = 50, ValleyFraction = 0.1f, CliffSlope = 0f });

        Assert.Equal(TerrainType.Valley, map[0, 25]);
        Assert.Equal(TerrainType.Field, map[15, 25]);
        Assert.Equal(TerrainType.Mountain, map[49, 25]);
    }

    [Fact]
    public void 가파른_봉우리는_절벽이_되지만_맵을_끊지는_않는다()
    {
        // 완만한 원뿔 + 가운데 좁고 아주 가파른 바위 기둥
        int n = 101;
        var heights = Cone(n, 200f);
        for (int y = 48; y <= 52; y++)
            for (int x = 48; x <= 52; x++)
                heights[y * n + x] += 3000f;

        var map = RealTerrainImport.FromHeights(heights, n, n,
            new RealTerrainOptions { Width = 101, Height = 101, ValleyFraction = 0f });

        Assert.Equal(TerrainType.Cliff, map[50, 50]);
        MapGenerator.LabelRegions(map, out int regions, out _);
        Assert.Equal(1, regions);
    }

    [Fact]
    public void 맵을_가르는_절벽은_만들지_않는다()
    {
        // 남북으로 맵을 가로지르는 높은 벽: 절벽으로 만들면 동서가 끊기므로 산으로 남겨야 한다
        int n = 60;
        var heights = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 28; x <= 31; x++)
                heights[y * n + x] = 5000f;

        var map = RealTerrainImport.FromHeights(heights, n, n,
            new RealTerrainOptions { Width = 60, Height = 60, ValleyFraction = 0f, FieldFraction = 0.5f });

        MapGenerator.LabelRegions(map, out int regions, out _);
        Assert.Equal(1, regions);
        Assert.Equal(TerrainType.Mountain, map[29, 30]);
    }

    /// <summary>기복이 ±20m 뿐인 완만한 들판 (계곡 기준 30m 보다 얕음).</summary>
    private static float[] GentlePlain(int n)
    {
        var heights = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                heights[y * n + x] = 200f + 10f * MathF.Sin(x * 0.2f) + 10f * MathF.Cos(y * 0.15f);
        return heights;
    }

    [Fact]
    public void 완만한_들판은_실제_높이_방식이면_전부_평지_높이_순위_방식이면_산이_생긴다()
    {
        int n = 80;
        var heights = GentlePlain(n);
        var opts = new RealTerrainOptions { Width = 40, Height = 40, CliffSlope = 0f };

        var rank = RealTerrainImport.FromHeights(heights, n, n, opts);
        var absolute = RealTerrainImport.FromHeights(heights, n, n, opts with { Mode = RealTerrainLevelMode.Absolute });

        int Count(TerrainMap m, TerrainType t)
        {
            int c = 0;
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++)
                    if (m[x, y] == t) c++;
            return c;
        }
        Assert.True(Count(rank, TerrainType.Mountain) > 0);
        Assert.Equal(40 * 40, Count(absolute, TerrainType.Field));
    }

    [Fact]
    public void 실제_높이_방식은_중간_높이에서_단계당_미터로_산을_나누고_깊은_골은_계곡이_된다()
    {
        // 평지(100m) 가운데 좁은 원뿔 산(+800m), 왼쪽 가장자리를 따라 60m 깊이 골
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

        Assert.Equal(TerrainMap.MaxMountainLevel, map.MountainLevelAt(50, 50));   // +800m → 5단계
        Assert.Equal(TerrainType.Field, map[90, 90]);
        Assert.Equal(TerrainType.Valley, map[2, 90]);
        Assert.Equal(TerrainType.Field, map[10, 90]);
    }

    [Fact]
    public void 평지_강제_영역은_산_위에서도_평지가_되고_둘레는_한_단계씩_오른다()
    {
        // 원뿔 산 봉우리 한가운데에 시작 지점 (맵 64칸 × 2m, 중심 0,0 반경 10m)
        var map = RealTerrainImport.FromHeights(Cone(101, 400f), 101, 101, new RealTerrainOptions
        {
            Width = 64, Height = 64, ValleyFraction = 0f, CliffSlope = 0f,
            FlatZones = new[] { (System.Numerics.Vector2.Zero, 10f) },
        });

        Assert.Equal(TerrainType.Field, map[32, 32]);
        Assert.Equal(TerrainType.Field, map[36, 32]);   // 중심에서 약 9m
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (map.InBounds(x + dx, y + dy))
                            Assert.True(Math.Abs(LevelOf(map, x, y) - LevelOf(map, x + dx, y + dy)) <= 1);
    }

    [Fact]
    public void 시작_지점이_절벽에_갇히면_절벽을_되돌린다()
    {
        // 평지 가운데 높은 고원(가장자리가 아주 가파름) 위에 시작 지점
        int n = 101;
        var heights = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                heights[y * n + x] = Math.Abs(x - 50) <= 8 && Math.Abs(y - 50) <= 8 ? 4000f : 100f + (x + y) * 0.1f;

        var map = RealTerrainImport.FromHeights(heights, n, n, new RealTerrainOptions
        {
            Width = 101, Height = 101, ValleyFraction = 0f, FieldFraction = 0.9f, CellSize = 2f,
            FlatZones = new[] { (System.Numerics.Vector2.Zero, 4f) },
        });

        Assert.Equal(TerrainType.Field, map[50, 50]);
        var labels = MapGenerator.LabelRegions(map, out int regions, out _);
        Assert.Equal(1, regions);
        Assert.True(labels[50, 50] >= 0);
    }

    [Fact]
    public void 잘라_쓸_영역만_맵이_된다()
    {
        // 왼쪽 절반은 평평, 오른쪽 절반에 원뿔 산 → 왼쪽만 잘라 쓰면 산이 없어야 한다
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
        var right = RealTerrainImport.FromHeights(heights, 2 * n, n, opts with { SourceX = n });

        Assert.Equal(TerrainType.Mountain, right[20, 20]);
        Assert.Equal(TerrainMap.MaxMountainLevel, right.MountainLevelAt(20, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RealTerrainImport.FromHeights(heights, 2 * n, n, opts with { SourceX = n + 1 }));
        Assert.Equal(40, left.Width);
    }
}
