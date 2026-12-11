using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

public class MapGeneratorTests
{
    private static readonly Vector2 StartA = new(-36, -18);
    private static readonly Vector2 StartB = new(32, 12);
    private const float FlatRadius = 14f;

    private static MapGenOptions Options(int seed) => new()
    {
        Seed = seed,
        FlatZones = new[] { (StartA, FlatRadius), (StartB, FlatRadius) },
    };

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 20).Select(s => new object[] { s });

    private static string Dump(TerrainMap map)
    {
        var chars = new char[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                chars[y * map.Width + x] = (char)('0' + (int)map[x, y]);
        return new string(chars);
    }

    [Fact]
    public void 같은_시드는_같은_맵_다른_시드는_다른_맵()
    {
        Assert.Equal(Dump(MapGenerator.Generate(Options(7))), Dump(MapGenerator.Generate(Options(7))));
        Assert.NotEqual(Dump(MapGenerator.Generate(Options(7))), Dump(MapGenerator.Generate(Options(8))));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void 모든_통행_가능_칸이_하나로_이어진다(int seed)
    {
        var map = MapGenerator.Generate(Options(seed));
        MapGenerator.LabelRegions(map, out int regions, out _);
        Assert.Equal(1, regions);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void 스타팅_지점_주변은_평지나_도로다(int seed)
    {
        var map = MapGenerator.Generate(Options(seed));
        foreach (var start in new[] { StartA, StartB })
        {
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    if (Vector2.Distance(map.CenterOf(x, y), start) > FlatRadius) continue;
                    Assert.Contains(map[x, y], new[] { TerrainType.Field, TerrainType.DirtRoad, TerrainType.PavedRoad });
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void 맵마다_기본_지형과_협곡이나_강이_있다(int seed)
    {
        var map = MapGenerator.Generate(Options(seed));
        var present = new HashSet<TerrainType>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                present.Add(map[x, y]);

        // 절벽은 드물어서 작은 맵에서는 없을 수도 있다 (여러 맵 기준 검사는 아래)
        foreach (var t in new[] { TerrainType.Field, TerrainType.Forest, TerrainType.Mountain, TerrainType.PavedRoad, TerrainType.DirtRoad })
            Assert.True(present.Contains(t), $"시드 {seed}: {t} 없음");
        Assert.True(present.Contains(TerrainType.Valley) || present.Contains(TerrainType.Canyon), $"시드 {seed}: 강·협곡 없음");
    }

    [Fact]
    public void 여러_맵을_보면_모든_지형_종류가_나온다()
    {
        var present = new HashSet<TerrainType>();
        for (int seed = 1; seed <= 20; seed++)
        {
            var map = MapGenerator.Generate(Options(seed));
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    present.Add(map[x, y]);
        }
        Assert.Equal(Enum.GetValues<TerrainType>().Length, present.Count);
    }

    [Fact]
    public void 넓은_맵의_산은_가장자리에서_봉우리까지_한_단계씩_높아진다()
    {
        var levels = new HashSet<int>();
        for (int seed = 1; seed <= 3; seed++)
        {
            var map = MapGenerator.Generate(new MapGenOptions { Width = 256, Height = 256, Seed = seed, MountainStepCells = 3 });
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
                            if (t is TerrainType.Canyon or TerrainType.Cliff) continue;   // 협곡·절벽 옆은 가파른 벽
                            int n = map.MountainLevelAt(x + dx, y + dy);                  // 산 밖은 0단계
                            Assert.True(level - n <= 1, $"시드 {seed} ({x},{y}) {level}단계 옆 ({x + dx},{y + dy}) {n}단계");
                        }
                }
        }
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, levels.OrderBy(l => l));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void 절벽은_드물고_산에_붙어_있다(int seed)
    {
        var map = MapGenerator.Generate(new MapGenOptions { Width = 256, Height = 256, Seed = seed, MountainStepCells = 3 });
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
                            if (map[nx, ny] is TerrainType.Mountain or TerrainType.Canyon) touchesMountain = true;
                            if (map[nx, ny] == TerrainType.Cliff && !seen[nx, ny])
                            {
                                seen[nx, ny] = true;
                                stack.Push((nx, ny));
                            }
                        }
                }
                Assert.True(touchesMountain, $"시드 {seed}: ({x},{y}) 절벽이 산과 떨어져 있음");
            }
        Assert.InRange(cliffs, 1, map.Width * map.Height / 200);   // 0.5% 이하
    }

    [Fact]
    public void 협곡과_강은_맵당_1개에서_3개다()
    {
        for (int seed = 1; seed <= 20; seed++)
        {
            var map = MapGenerator.Generate(new MapGenOptions { Width = 256, Height = 256, Seed = seed, MountainStepCells = 3 });
            // 20칸 이상인 계곡·협곡 줄기 수. 도로가 가로질러 끊긴 조각은 3칸 안이면 같은 줄기로 본다.
            // (연결 보장 단계가 뚫은 짧은 협곡은 세지 않는다)
            int features = Components(map, TerrainType.Valley, 20) + Components(map, TerrainType.Canyon, 20);
            Assert.InRange(features, 1, 3);
        }
    }

    private static int Components(TerrainMap map, TerrainType type, int minSize)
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

    [Theory]
    [MemberData(nameof(Seeds))]
    public void 두_스타팅_지점_사이에_길이_있다(int seed)
    {
        var map = MapGenerator.Generate(Options(seed));
        Assert.NotEmpty(Pathfinder.FindPath(map, StartA, StartB, mounted: false));
        Assert.NotEmpty(Pathfinder.FindPath(map, StartA, StartB, mounted: true));
    }
}
