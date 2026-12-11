using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>갱신 순서(스폰 순서)가 승패를 좌우하지 않는지 확인한다 (테스트 세션 요청).</summary>
public class FairnessTests
{
    private static readonly Vector2 WestStart = new(-15, 0);
    private static readonly Vector2 EastStart = new(15, 0);

    /// <summary>Main 과 같은 대열: 모든 병종 2기씩, 보병 앞·기병 가운데·궁병 뒤.</summary>
    private static List<Unit> SpawnArmy(GameWorld world, int team, Vector2 center, Vector2 forward)
    {
        var order = UnitCatalog.All
            .OrderBy(s => s.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
            .SelectMany(s => new[] { s, s })
            .ToList();
        var offsets = Formation.Grid(order.Count, 2.2f, forward);
        return order.Select((stats, i) => world.Spawn(stats, team, center + offsets[i], forward)).ToList();
    }

    /// <summary>평지에서 양쪽이 서로 공격 이동하는 대칭 전투. (서쪽 팀 생존, 동쪽 팀 생존) 을 돌려준다.</summary>
    private static (int West, int East) MirrorBattle(bool westSpawnsFirst)
    {
        var world = new GameWorld(new TerrainMap(50, 50, 2f, TerrainType.Field));
        List<Unit> west, east;
        if (westSpawnsFirst)
        {
            west = SpawnArmy(world, 0, WestStart, EastStart - WestStart);
            east = SpawnArmy(world, 1, EastStart, WestStart - EastStart);
        }
        else
        {
            east = SpawnArmy(world, 1, EastStart, WestStart - EastStart);
            west = SpawnArmy(world, 0, WestStart, EastStart - WestStart);
        }

        world.IssueAttackMove(west.Select(u => u.Id), EastStart);
        world.IssueAttackMove(east.Select(u => u.Id), WestStart);

        for (int i = 0; i < 120 * 60 && world.CountAlive(0) > 0 && world.CountAlive(1) > 0; i++)
            world.Tick(1f / 60f);

        return (world.CountAlive(0), world.CountAlive(1));
    }

    /// <summary>대칭 전투가 "거의 비김" 으로 인정되는 최대 생존 수 차이.</summary>
    private const int NearDrawMargin = 4;

    [Fact]
    public void 대칭_전투는_스폰_순서와_관계없이_거의_비긴다()
    {
        var westFirst = MirrorBattle(westSpawnsFirst: true);
        var eastFirst = MirrorBattle(westSpawnsFirst: false);

        Assert.True(Math.Abs(westFirst.West - westFirst.East) <= NearDrawMargin,
            $"서쪽 먼저 스폰한 대칭 전투가 한쪽으로 기움: (서, 동) = {westFirst}");
        Assert.True(Math.Abs(eastFirst.West - eastFirst.East) <= NearDrawMargin,
            $"동쪽 먼저 스폰한 대칭 전투가 한쪽으로 기움: (서, 동) = {eastFirst}");
    }

    [Fact]
    public void 같은_틱에_서로_때리면_둘_다_피해를_받는다()
    {
        var world = new GameWorld(new TerrainMap(20, 20, 2f));
        var a = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-0.6f, 0));
        var b = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(0.6f, 0));
        world.IssueAttack(new[] { a.Id }, b.Id);
        world.IssueAttack(new[] { b.Id }, a.Id);

        world.Tick(1f / 60f);

        Assert.Equal(a.Hp, b.Hp, 3);
        Assert.True(a.Hp < UnitCatalog.Swordsman.MaxHp);
    }
}
