using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>그룹 이동: 함께 명령받은 유닛은 가장 느린 유닛 속도에 맞춰 대열로 움직인다.</summary>
public class GroupMoveTests
{
    private static GameWorld OpenWorld() => new(new TerrainMap(60, 60, 2f));

    private static void Run(GameWorld world, float seconds)
    {
        for (int i = 0; i < seconds * 60; i++) world.Tick(1f / 60f);
    }

    [Fact]
    public void 함께_이동하면_빠른_기병도_가장_느린_망치병_속도로_간다()
    {
        var world = OpenWorld();
        var cavalry = world.Spawn(UnitCatalog.SwordCavalry, 0, new Vector2(-40, 0));
        var hammer = world.Spawn(UnitCatalog.Hammerman, 0, new Vector2(-40, 3));
        world.IssueMove(new[] { cavalry.Id, hammer.Id }, new Vector2(40, 1.5f));

        Run(world, 4);

        float slowest = UnitCatalog.Hammerman.MoveSpeed * 4f;
        Assert.True(cavalry.DistanceTravelled <= slowest * 1.05f,
            $"기병 이동 {cavalry.DistanceTravelled:F1}m 가 망치병 속도 상한 {slowest:F1}m 를 넘음");
        Assert.True(hammer.DistanceTravelled >= slowest * 0.8f,
            $"망치병 이동 {hammer.DistanceTravelled:F1}m 가 너무 짧음");
        Assert.InRange(cavalry.DistanceTravelled - hammer.DistanceTravelled, -1.5f, 1.5f);
    }

    [Fact]
    public void 혼자_이동하는_기병은_제_속도로_간다()
    {
        var world = OpenWorld();
        var cavalry = world.Spawn(UnitCatalog.SwordCavalry, 0, new Vector2(-40, 0));
        world.IssueMove(new[] { cavalry.Id }, new Vector2(40, 0));

        Run(world, 4);

        Assert.True(cavalry.DistanceTravelled > UnitCatalog.Hammerman.MoveSpeed * 4f * 1.5f,
            $"혼자인 기병 이동 {cavalry.DistanceTravelled:F1}m 가 느림");
    }

    [Fact]
    public void 다음_명령을_혼자_받으면_그룹_속도_제한이_풀린다()
    {
        var world = OpenWorld();
        var cavalry = world.Spawn(UnitCatalog.SwordCavalry, 0, new Vector2(-40, 0));
        var hammer = world.Spawn(UnitCatalog.Hammerman, 0, new Vector2(-40, 3));
        world.IssueMove(new[] { cavalry.Id, hammer.Id }, new Vector2(40, 1.5f));
        Run(world, 1);

        world.IssueMove(new[] { cavalry.Id }, new Vector2(40, -20));
        float before = cavalry.DistanceTravelled;
        Run(world, 3);

        Assert.True(cavalry.DistanceTravelled - before > UnitCatalog.Hammerman.MoveSpeed * 3f * 1.5f,
            $"혼자 다시 명령받은 기병 이동 {cavalry.DistanceTravelled - before:F1}m 가 느림");
    }
}
