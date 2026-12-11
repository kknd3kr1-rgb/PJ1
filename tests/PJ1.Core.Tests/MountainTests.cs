using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>산 높이 단계(1~5)·고도 시야·기병 제한 테스트.</summary>
public class MountainTests
{
    private static void Run(GameWorld world, float seconds, Action? eachTick = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            world.Tick(1f / 60f);
            eachTick?.Invoke();
        }
    }

    /// <summary>가운데 열(x = 14~15)을 높이 level 산으로 막고, 아래쪽 gapRows 줄만 들판으로 남긴 30×30 맵.</summary>
    private static TerrainMap WallMap(int level, int gapRows)
    {
        var map = new TerrainMap(30, 30, 2f);
        for (int y = 0; y < 30 - gapRows; y++)
            for (int x = 14; x <= 15; x++)
            {
                map[x, y] = TerrainType.Mountain;
                map.SetMountainLevel(x, y, level);
            }
        return map;
    }

    [Fact]
    public void 산_단계별_높이와_기병_통행()
    {
        var map = new TerrainMap(10, 10, 2f);
        map[1, 1] = TerrainType.Mountain;   // 단계를 정하지 않으면 1단계
        Assert.Equal(1, map.ElevationAt(1, 1));

        for (int level = 1; level <= 5; level++)
        {
            map.SetMountainLevel(1, 1, level);
            var info = map.InfoAt(1, 1);
            Assert.Equal(level, info.Elevation);
            Assert.True(map.IsPassable(1, 1, mounted: false), "보병은 모든 단계의 산을 오른다");
            Assert.Equal(level <= 3, map.IsPassable(1, 1, mounted: true));
            Assert.Equal(level <= 3 ? 0.5f : 0f, info.CavalrySpeed);
        }

        map.SetMountainLevel(1, 1, 9);
        Assert.Equal(5, map.ElevationAt(1, 1));   // 최대 5단계
        Assert.Equal(0, map.MountainLevelAt(2, 2));   // 산이 아닌 칸은 0
    }

    [Fact]
    public void 시야는_높이_단계당_10퍼센트_늘어난다()
    {
        var archer = UnitCatalog.Archer;
        Assert.Equal(archer.SightRange, CombatRules.EffectiveSight(archer, TerrainInfo.Of(TerrainType.Field)));
        Assert.Equal(archer.SightRange, CombatRules.EffectiveSight(archer, TerrainInfo.Of(TerrainType.Valley)));
        Assert.Equal(archer.SightRange * 1.3f, CombatRules.EffectiveSight(archer, TerrainInfo.Mountain(3)), 3);
        Assert.Equal(archer.SightRange * 1.5f, CombatRules.EffectiveSight(archer, TerrainInfo.Mountain(5)), 3);
    }

    [Fact]
    public void 높은_산의_궁병은_들판보다_멀리_있는_적을_발견한다()
    {
        // 시야 16m 궁병, 적은 20m 앞. 5단계 산 위에서는 시야 24m 라 발견한다.
        foreach (var (level, expectSee) in new[] { (0, false), (5, true) })
        {
            var map = new TerrainMap(40, 40, 2f);
            if (level > 0)
            {
                map.Fill(4, 18, 8, 22, TerrainType.Mountain);
                for (int y = 18; y <= 22; y++)
                    for (int x = 4; x <= 8; x++) map.SetMountainLevel(x, y, level);
            }
            var world = new GameWorld(map);
            var archerPos = map.CenterOf(6, 20);
            var archer = world.Spawn(UnitCatalog.Archer, 0, archerPos);
            world.Spawn(UnitCatalog.Spearman, 1, archerPos + new Vector2(20, 0));
            Run(world, 1f);
            Assert.Equal(expectSee, archer.AttackTargetId is not null);
        }
    }

    [Fact]
    public void 기병_길찾기는_4단계_산을_돌아가고_보병은_넘어간다()
    {
        var map = WallMap(level: 4, gapRows: 3);
        var from = new Vector2(-20, -20);
        var to = new Vector2(20, -20);

        var cavalry = Pathfinder.FindPath(map, from, to, mounted: true);
        Assert.NotEmpty(cavalry);
        var prev = from;
        foreach (var p in cavalry)
        {
            for (int s = 0; s <= 20; s++)
                Assert.True(map.IsPassable(Vector2.Lerp(prev, p, s / 20f), mounted: true), $"기병이 높은 산을 지남: {Vector2.Lerp(prev, p, s / 20f)}");
            prev = p;
        }
        Assert.True(cavalry.Max(p => p.Y) > 20f, "기병은 아래쪽 틈으로 돌아가야 함");

        var infantry = Pathfinder.FindPath(map, from, to, mounted: false);
        Assert.True(infantry.Max(p => p.Y) < 0f, "보병은 산을 넘어 바로 간다");
    }

    [Fact]
    public void 기병은_흐름장을_따라도_높은_산에_들어가지_않는다()
    {
        var map = WallMap(level: 5, gapRows: 3);
        var world = new GameWorld(map);
        var rider = world.Spawn(UnitCatalog.SwordCavalry, 0, new Vector2(-20, -20));
        world.IssueMove(new[] { rider.Id }, new Vector2(20, -20));

        Run(world, 40f, () => Assert.True(map.IsPassable(rider.Position, mounted: true), $"기병이 높은 산 안에 있음: {rider.Position}"));
        Assert.True(Vector2.Distance(rider.Position, new Vector2(20, -20)) < 2f, $"기병이 돌아서 목표에 도착해야 함: {rider.Position}");
    }

    [Fact]
    public void 기병에게_높은_산_위를_명령하면_가장_가까운_오를_수_있는_곳에서_멈춘다()
    {
        var map = WallMap(level: 4, gapRows: 3);
        var world = new GameWorld(map);
        var rider = world.Spawn(UnitCatalog.Lancer, 0, new Vector2(-20, -10));
        world.IssueMove(new[] { rider.Id }, map.CenterOf(14, 10));

        Run(world, 15f, () => Assert.True(map.IsPassable(rider.Position, mounted: true)));
        Assert.False(rider.IsMoving);
        Assert.True(MathF.Abs(rider.Position.X - map.CenterOf(14, 10).X) < 4f, $"산 가장자리에 서야 함: {rider.Position}");
    }

    [Fact]
    public void 랜덤_맵의_산은_1에서_5단계로_나뉜다()
    {
        var seen = new HashSet<int>();
        for (int seed = 1; seed <= 20; seed++)
        {
            var map = MapGenerator.Generate(new MapGenOptions { Seed = seed });
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != TerrainType.Mountain) continue;
                    int level = map.MountainLevelAt(x, y);
                    Assert.InRange(level, 1, 5);
                    seen.Add(level);
                }
        }
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, seen.OrderBy(l => l));
    }
}
