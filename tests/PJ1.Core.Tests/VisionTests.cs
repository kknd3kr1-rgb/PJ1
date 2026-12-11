using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>팀별 시야: 미탐색 → 보임 → 탐색됨.</summary>
public class VisionTests
{
    [Fact]
    public void 처음에는_자기_유닛_시야만_보이고_나머지는_미탐색()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-60, 0));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(60, 0));
        var vision = world.VisionOf(0);

        Assert.Equal(Visibility.Visible, vision.At(new Vector2(-60, 0)));
        Assert.Equal(Visibility.Visible, vision.At(new Vector2(-60 + 13, 0)));          // 시야 14m 안
        Assert.Equal(Visibility.Unexplored, vision.At(new Vector2(-60 + 20, 0)));       // 시야 밖
        Assert.Equal(Visibility.Unexplored, vision.At(new Vector2(60, 0)));             // 적 진영
    }

    [Fact]
    public void 지나간_곳은_탐색됨으로_남는다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(-80, 0));
        var vision = world.VisionOf(0);
        world.IssueMove(new[] { scout.Id }, new Vector2(80, 0));
        for (int i = 0; i < 30 * 60 && scout.IsMoving | i < 2; i++) world.Tick(1f / 60f);

        Assert.Equal(Visibility.Explored, vision.At(new Vector2(-80, 0)));   // 출발점: 지금은 시야 밖
        Assert.Equal(Visibility.Explored, vision.At(new Vector2(0, 0)));     // 지나간 길
        Assert.Equal(Visibility.Visible, vision.At(scout.Position));
        Assert.Equal(Visibility.Unexplored, vision.At(new Vector2(0, 90)));  // 시야(32m)가 닿지 않은 곳
    }

    [Fact]
    public void 높은_산에서는_시야가_더_멀리_닿는다()
    {
        var map = new TerrainMap(100, 100, 2f);
        var (cx, cy) = map.CellOf(Vector2.Zero);
        map[cx, cy] = TerrainType.Mountain;
        map.SetMountainLevel(cx, cy, 5);
        var world = new GameWorld(map);
        world.Spawn(UnitCatalog.Swordsman, 0, map.CenterOf(cx, cy));
        // 시야 14m × 1.5 = 21m
        Assert.Equal(Visibility.Visible, world.VisionOf(0).At(map.CenterOf(cx, cy) + new Vector2(19, 0)));
    }

    [Fact]
    public void 전체_공개면_모두_보인다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        var vision = world.VisionOf(0);
        vision.RevealAll = true;
        Assert.Equal(Visibility.Visible, vision.At(new Vector2(90, 90)));
    }
}
