using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>갱신 순서(스폰 순서)가 승패를 좌우하지 않는지 확인한다 (테스트 세션 요청).</summary>
public class FairnessTests
{
    private static readonly Vector2 WestStart = new(-15, 0);
    private static readonly Vector2 EastStart = new(15, 0);

    /// <summary>Main 과 같은 대열: 모든 병종 2기씩, 보병 앞·기병 가운데·궁병 뒤.</summary>
    /// <summary>대열 간격 (m). 기본은 Main 과 같은 1.1m.</summary>
    private static float Spacing = 1.1f;
    private static List<Unit> SpawnArmy(GameWorld world, int team, Vector2 center, Vector2 forward)
    {
        var order = UnitCatalog.All
            .OrderBy(s => s.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
            .SelectMany(s => new[] { s, s })
            .ToList();
        var offsets = Formation.Grid(order.Count, Spacing, forward);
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

    /// <summary>
    /// 스폰 순서를 바꿔도 결과가 똑같고, 대열 간격을 바꿔 가며 싸우면 승자가 한쪽으로 쏠리지 않아야 한다.
    /// (같은 전력의 근접전은 작은 차이로 승패가 갈리므로 "생존 수 차이" 대신 승자 분포를 본다.)
    /// </summary>
    [Fact]
    public void 대칭_전투는_스폰_순서와_관계없고_한쪽으로_쏠리지_않는다()
    {
        int westWins = 0, eastWins = 0;
        foreach (var spacing in new[] { 0.8f, 0.9f, 1.0f, 1.1f, 1.2f, 1.3f, 1.5f, 1.8f, 2.2f })
        {
            Spacing = spacing;
            var westFirst = MirrorBattle(westSpawnsFirst: true);
            var eastFirst = MirrorBattle(westSpawnsFirst: false);
            Assert.True(westFirst == eastFirst, $"간격 {spacing}: 스폰 순서에 따라 결과가 다름 {westFirst} vs {eastFirst}");
            if (westFirst.West > westFirst.East) westWins++;
            else if (westFirst.East > westFirst.West) eastWins++;
        }
        Spacing = 1.1f;
        Assert.True(westWins >= 2 && eastWins >= 2, $"승자가 한쪽으로 쏠림: 서 {westWins}승, 동 {eastWins}승");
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

    /// <summary>
    /// 같은 병종 100 대 100 을 점대칭으로 배치하면 (칸 경계에 걸리지 않는 좌표) 두 팀의 결과가 정확히 같아야 한다.
    /// 좌표 방향(동서·남북)에 따라 이동·전투 계산이 달라지면 여기서 잡힌다.
    /// 참고: 시작점·목표점이 정확히 칸 경계(2m 칸이면 짝수 좌표)에 있으면 칸 번호가 내림으로 정해져
    /// 대칭이 깨진다 — 실제 게임 좌표에서는 거의 생기지 않지만, 대칭 실험을 짤 때는 피해야 한다.
    /// </summary>
    [Theory]
    [InlineData("swordsman")]
    [InlineData("dagger")]
    [InlineData("spearman")]
    [InlineData("hammer")]
    [InlineData("archer")]
    [InlineData("lancer")]
    [InlineData("scout")]
    public void 점대칭_배치의_같은_병종_전투는_정확히_비긴다(string key)
    {
        var stats = UnitCatalog.All.Single(s => s.Key == key);
        foreach (var (a, b) in new[] { (new Vector2(-20.3f, 0.3f), new Vector2(20.3f, -0.3f)), (new Vector2(0.3f, -20.3f), new Vector2(-0.3f, 20.3f)) })
        {
            var world = new GameWorld(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var ua = Formation.Grid(100, 1.1f, b - a).Select(o => world.Spawn(stats, 0, a + o, b - a)).ToList();
            var ub = Formation.Grid(100, 1.1f, a - b).Select(o => world.Spawn(stats, 1, b + o, a - b)).ToList();
            world.IssueAttackMove(ua.Select(u => u.Id), b);
            world.IssueAttackMove(ub.Select(u => u.Id), a);
            for (int i = 0; i < 120 * 60 && world.CountAlive(0) > 0 && world.CountAlive(1) > 0; i++)
            {
                world.Tick(1f / 60f);
                if (i % 30 != 0) continue;
                for (int k = 0; k < ua.Count; k++)
                {
                    Assert.True((ua[k].Position + ub[k].Position).Length() < 1e-3f, $"{key} {i}틱 유닛 {k}: 위치가 점대칭이 아님 {ua[k].Position} / {ub[k].Position}");
                    Assert.Equal(ua[k].Hp, ub[k].Hp);
                }
            }
            Assert.Equal(world.CountAlive(0), world.CountAlive(1));
        }
    }
}
