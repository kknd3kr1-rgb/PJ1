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
    public void 모든_지형_종류가_나온다(int seed)
    {
        var map = MapGenerator.Generate(Options(seed));
        var present = new HashSet<TerrainType>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                present.Add(map[x, y]);

        var missing = Enum.GetValues<TerrainType>().Where(t => !present.Contains(t)).ToList();
        Assert.True(missing.Count == 0, $"시드 {seed}: 없는 지형 {string.Join(", ", missing)}");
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
