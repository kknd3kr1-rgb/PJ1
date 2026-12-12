using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>
/// 설계 의도대로 상성이 나오는지 100 대 100 평지 전투로 확인한다 (2026-12-13 보병 밸런싱).
/// 배치는 칸 경계를 피한 점대칭 좌표 (경계에 놓이면 칸 번호 내림 때문에 한쪽으로 기운다).
/// </summary>
public class BalanceIntentTests
{
    private static int SurvivorDiff(string first, string second)
    {
        var s1 = UnitCatalog.All.Single(s => s.Key == first);
        var s2 = UnitCatalog.All.Single(s => s.Key == second);
        Vector2 a = new(-20.3f, 0.3f), b = new(20.3f, -0.3f);
        var world = new GameWorld(new TerrainMap(100, 100, 2f, TerrainType.Field));
        var ua = Formation.Grid(100, 1.1f, b - a).Select(o => world.Spawn(s1, 0, a + o, b - a)).ToList();
        var ub = Formation.Grid(100, 1.1f, a - b).Select(o => world.Spawn(s2, 1, b + o, a - b)).ToList();
        world.IssueAttackMove(ua.Select(u => u.Id), b);
        world.IssueAttackMove(ub.Select(u => u.Id), a);
        for (int i = 0; i < 200 * 60 && world.CountAlive(0) > 0 && world.CountAlive(1) > 0; i++) world.Tick(1f / 60f);
        return world.CountAlive(0) - world.CountAlive(1);
    }

    [Theory]
    [InlineData("swordsman", "spearman")]    // 검병 > 창병
    [InlineData("hammer", "spearman")]       // 망치병 > 창병
    [InlineData("hammer", "swordsman")]      // 망치병 > 검병 (근소)
    [InlineData("spearman", "dagger")]       // 창병 > 단검병 (단검병 약점: 중갑)
    [InlineData("dagger", "hammer")]         // 단검병 > 망치병 (망치병 약점: 경갑)
    [InlineData("swordsman", "dagger")]      // 검병 > 단검병
    [InlineData("spearman", "sword_cav")]    // 창병 > 기병(검)
    [InlineData("spearman", "lancer")]       // 창병 > 창기병
    // 원거리 (2026-12-13): 방패 없는 느린 보병에 강하고, 단검병·방패·기병에 약하다
    [InlineData("archer", "spearman")]
    [InlineData("archer", "hammer")]
    [InlineData("dagger", "archer")]
    [InlineData("swordsman", "archer")]
    [InlineData("sword_cav", "archer")]
    [InlineData("longbow", "hammer")]
    [InlineData("longbow", "horse_archer")]
    [InlineData("dagger", "longbow")]
    [InlineData("crossbow", "heavy_cav")]    // 석궁병 > 중갑기병
    [InlineData("dagger", "crossbow")]
    [InlineData("horse_archer", "hammer")]
    [InlineData("spearman", "horse_archer")]
    // 중갑기병 (2026-12-13): 보병·기병에 강하지만 창병·망치병·석궁병에 진다
    [InlineData("spearman", "heavy_cav")]
    [InlineData("hammer", "heavy_cav")]
    [InlineData("heavy_cav", "swordsman")]
    [InlineData("heavy_cav", "dagger")]
    public void 의도한_쪽이_이긴다(string winner, string loser)
        => Assert.True(SurvivorDiff(winner, loser) > 0, $"{winner} 가 {loser} 를 이겨야 함");
}
