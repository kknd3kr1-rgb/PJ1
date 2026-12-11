using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>명령·교전 행동 테스트 (테스트 세션 요청 1~3번).</summary>
public class OrderTests
{
    private static GameWorld OpenWorld() => new(new TerrainMap(60, 60, 2f));

    private static void Run(GameWorld world, float seconds, Func<bool>? until = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            if (until?.Invoke() == true) return;
            world.Tick(1f / 60f);
        }
    }

    [Fact]
    public void 싸운_유닛은_시야_밖에_남은_적에게도_다가간다()
    {
        var world = OpenWorld();
        var hero = world.Spawn(UnitCatalog.HeavyCavalry, 0, new Vector2(0, 0));
        var weak = world.Spawn(UnitCatalog.Archer, 1, new Vector2(3, 0));
        var far = world.Spawn(UnitCatalog.Archer, 1, new Vector2(40, 0));   // 시야(14m) 밖
        world.IssueAttack(new[] { hero.Id }, weak.Id);

        Run(world, 30, () => weak.IsDead);
        Assert.True(weak.IsDead);
        Run(world, 1);

        Assert.Equal(far.Id, hero.AttackTargetId);
    }

    [Fact]
    public void 싸운_적_없는_유닛은_시야_밖_적을_쫓지_않는다()
    {
        var world = OpenWorld();
        var idle = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(40, 0));

        Run(world, 1);

        Assert.Null(idle.AttackTargetId);
    }

    [Fact]
    public void 지정_대상을_쫓다가_사거리_안의_적에게_맞으면_그_적부터_반격한다()
    {
        var world = OpenWorld();
        var chaser = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        var farTarget = world.Spawn(UnitCatalog.Archer, 1, new Vector2(30, 0));
        var ambusher = world.Spawn(UnitCatalog.Dagger, 1, new Vector2(1.5f, 0.5f));
        world.IssueAttack(new[] { chaser.Id }, farTarget.Id);
        world.IssueAttack(new[] { ambusher.Id }, chaser.Id);

        Run(world, 2, () => chaser.AttackTargetId == ambusher.Id);

        Assert.Equal(ambusher.Id, chaser.AttackTargetId);
    }

    [Fact]
    public void 맞으면_근처에서_쉬던_아군도_반응한다()
    {
        var world = OpenWorld();
        var victim = world.Spawn(UnitCatalog.Spearman, 0, new Vector2(0, 0));
        var buddy = world.Spawn(UnitCatalog.Spearman, 0, new Vector2(6, 0));
        var archer = world.Spawn(UnitCatalog.Longbowman, 1, new Vector2(-19, 0));   // 창병 시야(14m) 밖에서 사격

        Run(world, 5, () => buddy.AttackTargetId is not null);

        Assert.Equal(archer.Id, buddy.AttackTargetId);
        Assert.Equal(archer.Id, victim.AttackTargetId);
    }

    [Fact]
    public void 공격_이동은_가는_길의_적과_싸운다()
    {
        var world = OpenWorld();
        var unit = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-30, 0));
        var enemy = world.Spawn(UnitCatalog.Archer, 1, new Vector2(0, 4));

        world.IssueAttackMove(new[] { unit.Id }, new Vector2(30, 0));
        Run(world, 15, () => unit.AttackTargetId == enemy.Id);

        Assert.Equal(enemy.Id, unit.AttackTargetId);
    }

    [Fact]
    public void 공격_이동은_적을_잡은_뒤_목표_지점까지_간다()
    {
        var world = OpenWorld();
        var unit = world.Spawn(UnitCatalog.HeavyCavalry, 0, new Vector2(-30, 0));
        var enemy = world.Spawn(UnitCatalog.Archer, 1, new Vector2(0, 4));
        var destination = new Vector2(30, 0);

        world.IssueAttackMove(new[] { unit.Id }, destination);
        Run(world, 40, () => enemy.IsDead && !unit.IsMoving && Vector2.Distance(unit.Position, destination) < 0.5f);

        Assert.True(enemy.IsDead);
        Assert.True(Vector2.Distance(unit.Position, destination) < 0.5f, $"목표에 도착하지 않음: {unit.Position}");
    }

    [Fact]
    public void 일반_이동은_적을_무시하고_지나간다()
    {
        var world = OpenWorld();
        var unit = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-30, 0));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(0, 6));

        world.IssueMove(new[] { unit.Id }, new Vector2(30, 0));
        Run(world, 8);

        Assert.Null(unit.AttackTargetId);
    }

    [Fact]
    public void 그룹_이동은_가장_느린_유닛_속도에_맞춘다()
    {
        var world = OpenWorld();
        var cavalry = world.Spawn(UnitCatalog.Lancer, 0, new Vector2(-30, 0));
        var infantry = world.Spawn(UnitCatalog.Hammerman, 0, new Vector2(-30, 3));
        var cavalryStart = cavalry.Position;

        world.IssueMove(new[] { cavalry.Id, infantry.Id }, new Vector2(30, 0));
        Run(world, 2);

        float moved = Vector2.Distance(cavalryStart, cavalry.Position);
        Assert.True(moved <= UnitCatalog.Hammerman.MoveSpeed * 2f + 0.5f, $"기병이 너무 앞서감: {moved:F1}m");
    }

    [Fact]
    public void 정지_명령은_교전_상태를_초기화한다()
    {
        var world = OpenWorld();
        var unit = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        var enemy = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(2, 0));
        Run(world, 1);
        Assert.Equal(enemy.Id, unit.AttackTargetId);

        world.Stop(new[] { unit.Id });

        Assert.Null(unit.AttackTargetId);
    }
}
