using System.Numerics;
using System.Text;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>
/// 밸런스 표 생성기. 평소에는 아무것도 하지 않고, 환경 변수 PJ1_WRITE_TABLES=1 일 때만
/// docs/tables/ 에 피해 배율표·상성표(마크다운)를 다시 만든다.
/// 사용: PJ1_WRITE_TABLES=1 dotnet test tests/PJ1.Core.Tests -c Release --filter BalanceTables
///       → python tools/damage_matrix_svg.py docs/tables/damage-multipliers.md docs/images/damage-matrix.svg
/// </summary>
public class BalanceTables
{
    [Fact]
    public void 표_다시_만들기()
    {
        if (Environment.GetEnvironmentVariable("PJ1_WRITE_TABLES") != "1") return;

        var dir = FindDocs();
        Directory.CreateDirectory(Path.Combine(dir, "tables"));
        File.WriteAllText(Path.Combine(dir, "tables", "damage-multipliers.md"), DamageTable());
        File.WriteAllText(Path.Combine(dir, "tables", "matchups.md"), MatchupTable());
    }

    private static string DamageTable()
    {
        var all = UnitCatalog.All;
        var field = TerrainInfo.Of(TerrainType.Field);
        var sb = new StringBuilder();
        sb.Append("| 공격 \\ 방어 | " + string.Join(" | ", all.Select(x => x.Name)) + " |\n");
        sb.Append("|" + string.Concat(Enumerable.Repeat("---|", all.Count + 1)) + "\n");
        foreach (var a in all)
        {
            sb.Append($"| **{a.Name}** ({a.Damage:0}) | ");
            sb.Append(string.Join(" | ", all.Select(d =>
                $"{CombatRules.ComputeDamage(a, d, field, field, false) / a.Damage * 100:0}%")));
            sb.Append(" |\n");
        }
        return sb.ToString();
    }

    /// <summary>같은 병종 무리끼리 들판에서 정면 대결 (10·15·20기 세 번 합산, 한쪽 45기).</summary>
    private static string MatchupTable()
    {
        var all = UnitCatalog.All;
        var sb = new StringBuilder();
        sb.Append("| 우리 \\ 상대 | " + string.Join(" | ", all.Select(x => x.Name)) + " |\n");
        sb.Append("|" + string.Concat(Enumerable.Repeat("---|", all.Count + 1)) + "\n");
        foreach (var a in all)
        {
            sb.Append($"| **{a.Name}** | ");
            sb.Append(string.Join(" | ", all.Select(d =>
            {
                if (a == d) return "－";
                int mine = 0, theirs = 0;
                foreach (int n in new[] { 10, 15, 20 })
                {
                    var (x, y) = Fight(a, d, n);
                    mine += x;
                    theirs += y;
                }
                // 45기 중 남은 수: 21 이상 압승, 1~20 승, 상대 1~20 근소 패, 상대 21 이상 완패
                return mine > 20 ? $"◎ {mine}" : mine > 0 ? $"○ {mine}" : theirs > 20 ? $"✕ -{theirs}" : $"△ -{theirs}";
            })));
            sb.Append(" |\n");
        }
        return sb.ToString();
    }

    private static (int, int) Fight(UnitStats a, UnitStats b, int n)
    {
        var world = new GameWorld(new TerrainMap(80, 80, 2f, TerrainType.Field));
        var east = new Vector2(1, 0);
        var A = Formation.Grid(n, 1.1f, east).Select(o => world.Spawn(a, 0, new Vector2(-20, 0) + o, east)).ToList();
        var B = Formation.Grid(n, 1.1f, -east).Select(o => world.Spawn(b, 1, new Vector2(20, 0) + o, -east)).ToList();
        world.IssueAttackMove(A.Select(u => u.Id), new Vector2(20, 0));
        world.IssueAttackMove(B.Select(u => u.Id), new Vector2(-20, 0));
        for (int i = 0; i < 180 * 60 && world.CountAlive(0) > 0 && world.CountAlive(1) > 0; i++) world.Tick(1f / 60f);
        return (world.CountAlive(0), world.CountAlive(1));
    }

    private static string FindDocs()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "docs")) && File.Exists(Path.Combine(d.FullName, "CLAUDE.md")))
                return Path.Combine(d.FullName, "docs");
        throw new DirectoryNotFoundException("PJ1 docs 폴더를 찾지 못함");
    }
}
