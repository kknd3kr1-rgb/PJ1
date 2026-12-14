using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>정찰대 자동 탐색 스킬.</summary>
public class ScoutExplorerTests
{
    // 120m × 120m 열린 맵 → 32m 구역 4×4 = 16개
    private static GameWorld OpenWorld() => new(new TerrainMap(60, 60, 2f));

    private static void Run(GameWorld world, ScoutExplorer explorer, float seconds, TeamAi? ai = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            explorer.Update(1f / 60f);
            ai?.Update(1f / 60f);
            world.Tick(1f / 60f);
        }
    }

    [Fact]
    public void 자동_탐색_정찰병은_시간이_지나면_맵의_모든_구역을_들른다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50, -50));
        scout.AutoExplore = true;

        Run(world, explorer, 150);

        Assert.Equal(explorer.RegionCount, explorer.VisitedRegions);
        Assert.True(explorer.Trips >= 3, $"탐색 이동 {explorer.Trips}회");
        Assert.True(scout.DistanceTravelled > 150f, $"이동 거리 {scout.DistanceTravelled:F0}m");
    }

    [Fact]
    public void 정찰대가_아니거나_스킬이_꺼져_있으면_움직이지_않는다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var sword = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        sword.AutoExplore = true;   // 정찰대가 아니므로 무시
        var idleScout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(10, 0));

        Run(world, explorer, 5);

        Assert.Equal(0, explorer.Trips);
        Assert.Equal(0f, sword.DistanceTravelled, 0.5f);
        Assert.Equal(0f, idleScout.DistanceTravelled, 0.5f);
    }

    [Fact]
    public void 여러_정찰대는_서로_다른_구역으로_흩어진다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var scouts = Enumerable.Range(0, 3).Select(i => world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(i * 1.5f, 0))).ToList();
        foreach (var s in scouts) s.AutoExplore = true;

        Run(world, explorer, 1);

        var targets = scouts.Select(s => explorer.TargetOf(s.Id)).ToList();
        Assert.All(targets, t => Assert.NotNull(t));
        Assert.Equal(3, targets.Distinct().Count());
    }

    [Fact]
    public void 한꺼번에_많이_켜도_판단마다_몇_기씩만_출발한다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var scouts = Enumerable.Range(0, 10).Select(i => world.Spawn(UnitCatalog.Scout, 0, new Vector2(i * 1.2f - 6, 0))).ToList();
        foreach (var s in scouts) s.AutoExplore = true;

        explorer.Update(0.01f);   // 첫 판단
        Assert.Equal(ScoutExplorer.MaxDispatchPerThink, explorer.Trips);

        Run(world, explorer, 2);   // 판단 4번 더 → 모두 출발
        Assert.Equal(10, scouts.Count(s => explorer.TargetOf(s.Id) is not null));
    }

    [Fact]
    public void 스킬을_끄면_새_탐색_이동을_받지_않는다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50, -50));
        scout.AutoExplore = true;
        Run(world, explorer, 1);
        Assert.Equal(1, explorer.Trips);

        scout.AutoExplore = false;
        world.Stop(new[] { scout.Id });
        Run(world, explorer, 20);

        Assert.Equal(1, explorer.Trips);
        Assert.Null(explorer.TargetOf(scout.Id));
    }

    [Fact]
    public void 적_정찰대가_쫓아오면_돌아서서_맞서_싸운다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(-50, -50));
        scout.AutoExplore = true;
        Run(world, explorer, 1);   // 탐색 출발
        var chaser = world.Spawn(UnitCatalog.ScoutCavalry, 1, scout.Position - new Vector2(6, 0));
        world.IssueAttack(new[] { chaser.Id }, scout.Id);

        Run(world, explorer, 1);

        Assert.Equal(chaser.Id, scout.AttackTargetId);
        Assert.Equal(1, explorer.Duels);
    }

    [Fact]
    public void 팀_AI_는_자동_탐색_정찰대에게_공격_명령을_내리지_않는다()
    {
        var world = OpenWorld();
        var explorer = new ScoutExplorer(world, 0);
        var ai = new TeamAi(world, 0);
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50, -50));
        scout.AutoExplore = true;
        for (int i = 0; i < TeamAi.RecallArmySize; i++)   // 본대가 있어야 AI 가 정찰을 계속시킨다
            world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-55 + i % 5 * 1.5f, -45 + i / 5 * 1.5f));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(55, 55));

        Run(world, explorer, 12, ai);

        Assert.True(scout.AutoExplore);
        Assert.False(TeamAi.IsIdle(scout));
        Assert.Equal(TeamAi.RecallArmySize, ai.UnitsOrdered);   // 본대만
    }
}
