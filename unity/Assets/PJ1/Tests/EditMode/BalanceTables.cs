using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 밸런스 표 생성기 (core BalanceTables 를 옮김). 평소에는 아무것도 하지 않고, 환경 변수 PJ1_WRITE_TABLES=1 일 때만
    /// docs/tables/ 에 피해 배율표·상성표(마크다운)를 다시 만든다.
    /// 사용 (unity 폴더에서, PowerShell): $env:PJ1_WRITE_TABLES='1'; unity test . --mode EditMode --filter BalanceTables
    ///       → python tools/damage_matrix_svg.py docs/tables/damage-multipliers.md docs/images/damage-matrix.svg
    /// </summary>
    public class BalanceTables
    {
        [Test]
        public void 표_다시_만들기()
        {
            if (Environment.GetEnvironmentVariable("PJ1_WRITE_TABLES") != "1") return;

            var dir = FindDocs();
            Directory.CreateDirectory(Path.Combine(dir, "tables"));
            File.WriteAllText(Path.Combine(dir, "tables", "damage-multipliers.md"), DamageTable());
            File.WriteAllText(Path.Combine(dir, "tables", "matchups.md"), MatchupTable());
        }

        static string DamageTable()
        {
            var all = UnitCatalog.All;
            var field = TerrainTable.Of(TerrainType.Field);
            var sb = new StringBuilder();
            sb.Append("| 공격 \\ 방어 | " + string.Join(" | ", all.Select(x => x.Name)) + " |\n");
            sb.Append("|" + string.Concat(Enumerable.Repeat("---|", all.Count + 1)) + "\n");
            foreach (var a in all)
            {
                sb.Append($"| **{a.Name}** ({a.Stats.Damage:0}) | ");
                sb.Append(string.Join(" | ", all.Select(d =>
                    $"{CombatRules.ComputeDamage(a.Stats, d.Stats, field, field, false) / a.Stats.Damage * 100:0}%")));
                sb.Append(" |\n");
            }
            return sb.ToString();
        }

        /// <summary>같은 병종 무리끼리 들판에서 정면 대결 (10·15·20기 세 번 합산, 한쪽 45기).</summary>
        static string MatchupTable()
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
                    if (a.Id == d.Id) return "－";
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

        static (int, int) Fight(UnitType a, UnitType b, int n)
        {
            using var field = new Battlefield(new TerrainMap(80, 80, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var A = Formation.Grid(n, 1.1f, east).Select(o => field.Spawn(a, 0, new float2(-20, 0) + o, east)).ToList();
            var B = Formation.Grid(n, 1.1f, -east).Select(o => field.Spawn(b, 1, new float2(20, 0) + o, -east)).ToList();
            field.IssueAttackMove(A, new float2(20, 0));
            field.IssueAttackMove(B, new float2(-20, 0));
            for (int i = 0; i < 180 * 60 && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; i++) field.Tick();
            return (field.CountAlive(0), field.CountAlive(1));
        }

        static string FindDocs()
        {
            for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "docs")) && File.Exists(Path.Combine(d.FullName, "CLAUDE.md")))
                    return Path.Combine(d.FullName, "docs");
            throw new DirectoryNotFoundException("PJ1 docs 폴더를 찾지 못함");
        }
    }
}
