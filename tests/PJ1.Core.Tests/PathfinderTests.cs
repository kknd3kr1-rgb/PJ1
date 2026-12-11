using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

public class PathfinderTests
{
    private static void AssertPathPassable(TerrainMap map, Vector2 from, List<Vector2> path)
    {
        var prev = from;
        foreach (var p in path)
        {
            for (int s = 0; s <= 20; s++)
                Assert.True(map.IsPassable(Vector2.Lerp(prev, p, s / 20f)), $"통행 불가 지점을 지남: {Vector2.Lerp(prev, p, s / 20f)}");
            prev = p;
        }
    }

    private static float PathLength(Vector2 from, List<Vector2> path)
    {
        float length = 0;
        var prev = from;
        foreach (var p in path)
        {
            length += Vector2.Distance(prev, p);
            prev = p;
        }
        return length;
    }

    [Fact]
    public void 막힘이_없으면_직선_한_구간()
    {
        var map = new TerrainMap(20, 20, 2f);
        var path = Pathfinder.FindPath(map, new Vector2(-10, -10), new Vector2(10, 8), mounted: false);
        Assert.Single(path);
        Assert.Equal(new Vector2(10, 8), path[0]);
    }

    [Fact]
    public void 절벽_능선은_협곡이나_우회로로_지나간다()
    {
        var map = TestMaps.Skirmish();
        var from = map.CenterOf(18, 30);
        var to = map.CenterOf(30, 44);

        var path = Pathfinder.FindPath(map, from, to, mounted: false);

        Assert.NotEmpty(path);
        AssertPathPassable(map, from, path);
        Assert.True(PathLength(from, path) > Vector2.Distance(from, to));
        Assert.Equal(to, path[^1]);
    }

    [Fact]
    public void 기병은_숲을_돌아간다()
    {
        // 가운데 두꺼운 숲 덩어리, 위아래로 돌아갈 수 있음
        var map = new TerrainMap(30, 30, 2f);
        map.Fill(10, 10, 19, 19, TerrainType.Forest);
        var from = map.CenterOf(5, 15);
        var to = map.CenterOf(24, 15);

        var cavalryPath = Pathfinder.FindPath(map, from, to, mounted: true);

        var prev = from;
        foreach (var p in cavalryPath)
        {
            for (int s = 0; s <= 20; s++)
                Assert.NotEqual(TerrainType.Forest, map.TypeAt(Vector2.Lerp(prev, p, s / 20f)));
            prev = p;
        }
    }

    [Fact]
    public void 목표가_절벽이면_가장_가까운_통행_가능_지점으로_간다()
    {
        var map = TestMaps.Skirmish();
        var cliff = map.CenterOf(20, 36);
        Assert.False(map.IsPassable(cliff));

        var path = Pathfinder.FindPath(map, map.CenterOf(20, 28), cliff, mounted: false);

        Assert.NotEmpty(path);
        Assert.True(map.IsPassable(path[^1]));
    }

    [Fact]
    public void 탐색_한도에_걸리면_목표에_가장_가까운_곳까지의_경로를_준다()
    {
        // 큰 맵에서 갈 수 없는 목표(절벽으로 둘러싸인 칸)를 한도 200칸으로 찾는다
        var map = new TerrainMap(120, 120, 2f);
        map.Fill(100, 100, 110, 110, TerrainType.Cliff);
        map.Fill(103, 103, 107, 107, TerrainType.Field);
        var from = map.CenterOf(5, 5);
        var to = map.CenterOf(105, 105);

        var path = Pathfinder.FindPath(map, from, to, mounted: false, maxExpansions: 200);

        Assert.NotEmpty(path);
        Assert.True(Vector2.Distance(path[^1], to) < Vector2.Distance(from, to), "목표 쪽으로 다가가는 경로여야 함");
        AssertPathPassable(map, from, path);
    }
}
