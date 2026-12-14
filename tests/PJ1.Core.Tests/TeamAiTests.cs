using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

public class TeamAiTests
{
    private static GameWorld World() => new(new TerrainMap(200, 200, 2f));

    [Fact]
    public void 흩어진_대기_유닛을_한_명령으로_가장_가까운_적_무리에_보낸다()
    {
        var world = World();
        var a = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-150, -150));
        var b = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-150, 150));
        var e1 = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(120, 0));
        var e2 = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(124, 0));

        var ai = new TeamAi(world, 0);
        ai.Think();

        Assert.Equal(1, ai.OrdersIssued);
        Assert.Equal(2, ai.UnitsOrdered);
        Assert.False(TeamAi.IsIdle(a));
        Assert.False(TeamAi.IsIdle(b));
        // 두 유닛 모두 그 적 무리 쪽 (오른쪽)으로 간다
        Assert.True(a.MoveTarget!.Value.X > 100 && b.MoveTarget!.Value.X > 100);
    }

    [Fact]
    public void 무리마다_더_가까운_적을_노린다()
    {
        var world = World();
        var left = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-150, 0));
        var right = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(150, 0));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(-150, 120));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(150, 120));

        var ai = new TeamAi(world, 0);
        ai.Think();

        Assert.Equal(2, ai.OrdersIssued);
        Assert.True(left.MoveTarget!.Value.X < 0);
        Assert.True(right.MoveTarget!.Value.X > 0);
    }

    [Fact]
    public void 명령을_수행_중인_유닛과_적이_없을_때는_건드리지_않는다()
    {
        var world = World();
        var busy = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-150, 0));
        world.IssueMove(new[] { busy.Id }, new Vector2(-150, -100));
        var ai = new TeamAi(world, 0);
        ai.Think();
        Assert.Equal(0, ai.OrdersIssued);   // 적이 없음

        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(150, 0));
        ai.Think();
        Assert.Equal(0, ai.OrdersIssued);   // 유일한 아군은 이동 중
        Assert.Equal(new Vector2(-150, -100), busy.MoveTarget);
    }

    [Fact]
    public void AI_끼리_싸우면_시간_안에_한_팀이_남는다()
    {
        var world = World();
        for (int i = 0; i < 20; i++)
        {
            world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-150 + (i % 5) * 2, -150 + (i / 5) * 2));
            world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(150 - (i % 5) * 2, 150 - (i / 5) * 2));
        }
        var ais = new[] { new TeamAi(world, 0), new TeamAi(world, 1) };
        for (int tick = 0; tick < 60 * 180 && world.CountAlive(0) > 0 && world.CountAlive(1) > 0; tick++)
        {
            foreach (var ai in ais) ai.Update(1f / 60f);
            world.Tick(1f / 60f);
        }
        Assert.True(world.CountAlive(0) == 0 || world.CountAlive(1) == 0);
        Assert.All(ais, ai => Assert.True(ai.OrdersIssued > 0));
    }

    [Fact]
    public void 주기마다_한_번만_판단한다()
    {
        var world = World();
        world.Spawn(UnitCatalog.Swordsman, 0, Vector2.Zero);
        var ai = new TeamAi(world, 0, interval: 5f);
        for (int i = 0; i < 60 * 11; i++) ai.Update(1f / 60f);   // 처음 0.5초 + 5초마다 → 0.5, 5.5, 10.5
        Assert.Equal(3, ai.Thinks);
    }
}
