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

    [Fact]
    public void 막힌_슬롯은_근처에서_진척이_없으면_도착으로_처리한다()
    {
        // 폭 1칸 막다른 통로. 끝 칸에 아군이 서 있어 비킬 곳이 없다.
        var map = new TerrainMap(20, 20, 2f, TerrainType.Cliff);
        map.Fill(2, 10, 15, 10, TerrainType.Field);
        var world = new GameWorld(map);
        var end = map.CenterOf(15, 10);
        world.Spawn(UnitCatalog.Swordsman, 0, end);
        var mover = world.Spawn(UnitCatalog.Swordsman, 0, map.CenterOf(3, 10));
        world.IssueMove(new[] { mover.Id }, end);

        Run(world, 20f);

        Assert.False(mover.IsMoving, "막힌 슬롯 앞에서 멈춰야 함");
        Assert.Null(mover.MoveTarget);
        Assert.True(Vector2.Distance(mover.Position, end) < 3f, $"슬롯 근처까지는 가야 함: {mover.Position}");
    }

    [Fact]
    public void 닿을_수_없는_적은_포기하고_다른_적을_공격한다()
    {
        // 적 A 는 절벽에 완전히 둘러싸인 칸에 있다. 적 B 는 들판에 있다.
        var map = new TerrainMap(40, 40, 2f);
        map.Fill(24, 18, 28, 22, TerrainType.Cliff);
        map[26, 20] = TerrainType.Field;
        var world = new GameWorld(map);
        var rider = world.Spawn(UnitCatalog.SwordCavalry, 0, map.CenterOf(18, 20));
        var trapped = world.Spawn(UnitCatalog.Archer, 1, map.CenterOf(26, 20));
        var reachable = world.Spawn(UnitCatalog.Archer, 1, map.CenterOf(18, 27));

        world.IssueAttack(new[] { rider.Id }, trapped.Id);
        Run(world, 6f, () => rider.AttackTargetId == reachable.Id || reachable.IsDead);

        Assert.True(rider.AttackTargetId == reachable.Id || reachable.IsDead, "닿을 수 없는 적을 포기하고 닿는 적을 노려야 함");
        Assert.False(trapped.IsDead);
    }

    [Fact]
    public void 순찰은_두_지점을_오가고_정지하면_끝난다()
    {
        var world = new GameWorld(new TerrainMap(60, 60, 2f));
        var a = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-20, 0));
        var b = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-20, 2));
        world.IssuePatrol(new[] { a.Id, b.Id }, new Vector2(20, 0));
        Assert.True(a.IsPatrolling);

        // 목표 쪽 끝까지 갔다가
        float maxX = float.MinValue;
        for (int i = 0; i < 20 * 60; i++) { world.Tick(1f / 60f); maxX = MathF.Max(maxX, a.Position.X); }
        Assert.True(maxX > 15f, $"목표 쪽 끝에 닿아야 함 (최대 x {maxX:F1})");

        // 다시 출발점 쪽으로 돌아온다
        float minXAfter = float.MaxValue;
        for (int i = 0; i < 20 * 60; i++) { world.Tick(1f / 60f); minXAfter = MathF.Min(minXAfter, a.Position.X); }
        Assert.True(minXAfter < -15f, $"출발점 쪽으로 돌아와야 함 (최소 x {minXAfter:F1})");
        Assert.True(a.IsPatrolling);

        world.Stop(new[] { a.Id, b.Id });
        Assert.False(a.IsPatrolling);
    }

    [Fact]
    public void 순찰_중_적을_만나면_싸운다()
    {
        var world = new GameWorld(new TerrainMap(60, 60, 2f));
        var guard = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-20, 0));
        var enemy = world.Spawn(UnitCatalog.Dagger, 1, new Vector2(10, 0));
        world.IssuePatrol(new[] { guard.Id }, new Vector2(20, 0));
        for (int i = 0; i < 30 * 60 && !enemy.IsDead; i++) world.Tick(1f / 60f);
        Assert.True(enemy.Hp < UnitCatalog.Dagger.MaxHp, "순찰 경로의 적과 싸워야 함");
    }
}
