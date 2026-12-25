using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>
    /// 같은 비용 대결 (밸런스 조정용, 2026-12-17). 평소에는 아무것도 하지 않고, 환경 변수 PJ1_SIMCOST=1 일 때만
    /// 일꾼을 뺀 모든 병종 쌍을 같은 비용 점수(<see cref="Budget"/>, 검병 100기 값)만큼 뽑아 들판에서 정면으로 붙인다 (좌우 바꿔 두 번).
    /// 병종 수 = 예산 ÷ 비용 점수(식량+나무+돌, <see cref="EconomyRules.UnitPrice"/>) 반올림.
    /// 사용 (unity 폴더에서, PowerShell): $env:PJ1_SIMCOST='1'; $env:PJ1_SIM100_SEED='0'; unity test . --mode EditMode --filter BalanceSimCost
    /// 시드마다 docs/tables/simcost-runs/seed-k.csv 에 쓰고, 그 폴더의 모든 시드를 모아 docs/tables/simcost.md 를 다시 만든다.
    /// 전장을 1,000번 넘게 만들면 메모리가 모자라므로 시드마다 유니티를 따로 띄운다 (BalanceSim100 참고).
    ///
    /// 비용 대비 효율: 이긴 쪽이 처음 수의 r 비율로 남으면 (수까지 넣은) 전투력 비 = 1/(1 − r²). 모든 쌍의 ln 을 평균해
    /// √ 를 취한 값이 1 이면 비용이 맞고, 1 보다 크면 그 값만큼 비용에 비해 세다 (비용을 올릴 후보).
    /// </summary>
    public class BalanceSimCost
    {
        const float Budget = 10000f;

        /// <summary>
        /// 병종 비용 점수. 환경 변수 PJ1_SIMCOST_POINTS="archer=75,longbow=80" 로 게임 코드는 그대로 두고 측정 안에서만 값을 바꿔 본다.
        /// </summary>
        public static float Points(UnitType t)
        {
            foreach (var part in (Environment.GetEnvironmentVariable("PJ1_SIMCOST_POINTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                if (kv[0].Trim() == t.Key) return float.Parse(kv[1], CultureInfo.InvariantCulture);
            }
            var c = EconomyRules.UnitPrice(t);
            return c.Food + c.Wood + c.Stone;
        }

        public static int CountFor(UnitType t) => (int)Math.Round(Budget / Points(t));

        [Test]
        public void 같은_비용_시뮬레이션()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMCOST") != "1") return;
            int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIM100_SEED"), out int seed);

            var types = BalanceSim100.SimTypes();
            int n = types.Count;
            var dir = BalanceSim100.FindDocs();
            var runs = Path.Combine(dir, "tables", "simcost-runs" + BalanceSim100.Tag());
            Directory.CreateDirectory(runs);

            var csv = new StringBuilder("seed,a,b,side,a_count,b_count,a_alive,b_alive,seconds\n");
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            for (int side = 0; side < 2; side++)
            {
                int na = CountFor(types[i]), nb = CountFor(types[j]);
                var (x, y, s) = side == 0
                    ? BalanceSim100.Fight(types[i], types[j], seed, na, nb)
                    : BalanceSim100.Swap(BalanceSim100.Fight(types[j], types[i], seed, nb, na));
                csv.Append($"{seed},{types[i].Key},{types[j].Key},{side},{na},{nb},{x},{y},{s.ToString("0.0", CultureInfo.InvariantCulture)}\n");
            }
            File.WriteAllText(Path.Combine(runs, $"seed-{seed}.csv"), csv.ToString());
            UnityEngine.Debug.Log($"[simcost] 시드 {seed} {n * (n - 1)}판 {watch.Elapsed.TotalSeconds:0}초");

            // 모든 시드 모으기
            int Index(string key) => types.FindIndex(t => t.Key == key);
            var seeds = new HashSet<string>();
            var frac = new double[n, n];      // i 가 j 와 싸워 남은 비율 (처음 수 대비) 합
            var games = new int[n, n];
            var wins = new int[n, n];
            var seconds = new double[n, n];
            foreach (var f in Directory.GetFiles(runs, "seed-*.csv"))
            foreach (var line in File.ReadAllLines(f).Skip(1).Where(l => l.Length > 0))
            {
                var c = line.Split(',');
                seeds.Add(c[0]);
                int i = Index(c[1]), j = Index(c[2]);
                double na = int.Parse(c[4]), nb = int.Parse(c[5]), x = int.Parse(c[6]), y = int.Parse(c[7]);
                double sec = double.Parse(c[8], CultureInfo.InvariantCulture);
                frac[i, j] += x / na; frac[j, i] += y / nb;
                games[i, j]++; games[j, i]++;
                seconds[i, j] += sec; seconds[j, i] += sec;
                if (x / na > y / nb) wins[i, j]++; else if (y / nb > x / na) wins[j, i]++;
            }

            var eff = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    double ri = Math.Min(frac[i, j] / games[i, j], 0.97), rj = Math.Min(frac[j, i] / games[j, i], 0.97);
                    sum += -Math.Log(1 - ri * ri) + Math.Log(1 - rj * rj);
                }
                eff[i] = Math.Exp(sum / (n - 1) / 2);
            }

            var md = new StringBuilder();
            var ov = Environment.GetEnvironmentVariable("PJ1_SIM_OVERRIDE");
            if (!string.IsNullOrWhiteSpace(ov)) md.Append($"> 측정 안에서만 바꾼 능력치: `{ov}`\n\n");
            var prices = Environment.GetEnvironmentVariable("PJ1_SIMCOST_POINTS");
            if (!string.IsNullOrWhiteSpace(prices)) md.Append($"> 측정 안에서만 바꾼 비용 점수: `{prices}`\n\n");
            md.Append($"# 같은 비용 대결 (들판 정면, 비용 점수 {Budget:0} 씩 = 검병 100기 값, 시드 {seeds.Count}개 × 좌우 2판)\n\n");
            md.Append("칸 = 이긴 쪽이 처음 수의 몇 % 로 남았나 (양수 = 우리 쪽, 음수 = 상대 쪽), 괄호는 우리 승률. 비용이 맞으면 0 에 가깝고 승률은 반반.\n\n");
            md.Append("| 우리 \\ 상대 | " + string.Join(" | ", types.Select(t => t.Name)) + " | 비용 대비 효율 |\n");
            md.Append("|" + string.Concat(Enumerable.Repeat("---|", n + 2)) + "\n");
            for (int i = 0; i < n; i++)
            {
                md.Append($"| **{types[i].Name}** ({CountFor(types[i])}기·{Points(types[i]):0}점) | ");
                for (int j = 0; j < n; j++)
                {
                    if (i == j) { md.Append("－ | "); continue; }
                    double a = frac[i, j] / games[i, j] * 100, b = frac[j, i] / games[j, i] * 100;
                    double d = a >= b ? a : -b;
                    md.Append($"{d:+0;-0;0}% ({wins[i, j] * 100.0 / games[i, j]:0}%) | ");
                }
                md.Append($"{eff[i]:0.00} |\n");
            }
            md.Append("\n## 비용 대비 효율 순 (1 = 비용이 맞음)\n\n| 병종 | 수 | 점수 | 효율 | 평균 전투 시간 |\n|---|---|---|---|---|\n");
            foreach (int i in Enumerable.Range(0, n).OrderByDescending(k => eff[k]))
            {
                double avgSec = Enumerable.Range(0, n).Where(j => j != i).Average(j => seconds[i, j] / games[i, j]);
                md.Append($"| {types[i].Name} | {CountFor(types[i])} | {Points(types[i]):0} | {eff[i]:0.00} | {avgSec:0}초 |\n");
            }
            File.WriteAllText(Path.Combine(dir, "tables", "simcost" + BalanceSim100.Tag() + ".md"), md.ToString());
        }
    }
}
