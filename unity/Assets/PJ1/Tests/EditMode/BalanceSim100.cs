using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 100 대 100 자체 시뮬레이션 (밸런스 조정용, 2026-12-17). 평소에는 아무것도 하지 않고, 환경 변수 PJ1_SIM100=1 일 때만
    /// 일꾼을 뺀 모든 병종 쌍을 들판에서 100기씩 정면으로 붙인다 (좌우를 바꿔 두 번). 결과는 docs/tables/sim100.csv·sim100.md.
    /// 사용 (unity 폴더에서, PowerShell): $env:PJ1_SIM100='1'; unity test . --mode EditMode --filter BalanceSim100
    /// 여러 시드 (2026-12-17): $env:PJ1_SIM100_SEED='3' → 시드 3 한 벌(156판)만 돌려 docs/tables/sim100-runs/seed-3.csv 에 쓰고,
    /// 그 폴더의 모든 seed-*.csv 를 모아 sim100-seeds.md 를 다시 만든다 (쌍마다 승률·흔들림 포함). 시드 0 = 정확한 격자,
    /// 그 밖에는 병사마다 시작 자리를 ±0.4m 흔듦. 한 유니티 실행에서 전장을 1,000번 넘게 만들면 메모리가 모자라 꺼지므로
    /// (2026-12-17 42GB 에서 멈춤) 시드마다 유니티를 따로 띄운다.
    ///
    /// 전투력 추정 (란체스터 제곱 법칙): 같은 수로 싸워 이긴 쪽이 r 비율로 살아남으면 전투력 비 P_이긴쪽/P_진쪽 = 1/(1 − r²).
    /// 모든 쌍의 ln(전투력 비)를 평균해 병종별 전투력을 정하고, 같은 비용으로 비기는 값(√전투력)을 "가치"로 쓴다.
    /// 가치는 EconomyRules.UnitPrice 를 정하는 근거다 (docs/game-design.md 2장).
    /// </summary>
    public class BalanceSim100
    {
        const int Count = 100;
        const float MaxSeconds = 240f;
        const float Jitter = 0.4f;
        static readonly float Dt = SimTime.TickSeconds;

        [Test]
        public void 백대백_시뮬레이션()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIM100") != "1") return;

            var types = SimTypes();
            int n = types.Count;
            var dir = FindDocs();
            Directory.CreateDirectory(Path.Combine(dir, "tables"));
            bool multi = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIM100_SEED"), out int runSeed);
            const string header = "seed,a,b,side,a_alive,b_alive,seconds\n";

            var csv = new StringBuilder(header);
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            for (int side = 0; side < 2; side++)
            {
                var (x, y, s) = side == 0 ? Fight(types[i], types[j], runSeed) : Swap(Fight(types[j], types[i], runSeed));
                csv.Append($"{runSeed},{types[i].Key},{types[j].Key},{side},{x},{y},{s:0.0}\n");
            }
            UnityEngine.Debug.Log($"[sim100] 시드 {runSeed} {n * (n - 1)}판 {watch.Elapsed.TotalSeconds:0}초");

            // 모을 판: 한 시드면 이번 판만, 여러 시드면 sim100-runs 폴더의 모든 시드
            var rows = new List<string>();
            if (multi)
            {
                var runs = Path.Combine(dir, "tables", "sim100-runs" + Tag());
                Directory.CreateDirectory(runs);
                File.WriteAllText(Path.Combine(runs, $"seed-{runSeed}.csv"), csv.ToString());
                foreach (var f in Directory.GetFiles(runs, "seed-*.csv").OrderBy(f => f))
                    rows.AddRange(File.ReadAllLines(f).Skip(1).Where(l => l.Length > 0));
            }
            else rows.AddRange(csv.ToString().Split('\n').Skip(1).Where(l => l.Length > 0));

            int Index(string key) => types.FindIndex(t => t.Key == key);
            var seedSet = new HashSet<string>();
            // alive[i,j] = i 가 j 와 싸워 남은 수 (시드마다 두 판 합의 평균 = 200기 중)
            var alive = new double[n, n];
            var seconds = new float[n, n];
            // net[i,j] = 판마다 (i 남은 수 − j 남은 수), wins[i,j] = i 가 이긴 판 수
            var net = new List<int>[n, n];
            var wins = new int[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) net[i, j] = new List<int>();
            foreach (var line in rows)
            {
                var c = line.Split(',');
                seedSet.Add(c[0]);
                int i = Index(c[1]), j = Index(c[2]), x = int.Parse(c[4]), y = int.Parse(c[5]);
                float sec = float.Parse(c[6], System.Globalization.CultureInfo.InvariantCulture);
                alive[i, j] += x; alive[j, i] += y;
                seconds[i, j] += sec; seconds[j, i] += sec;
                net[i, j].Add(x - y); net[j, i].Add(y - x);
                if (x > y) wins[i, j]++; else if (y > x) wins[j, i]++;
            }
            int seeds = seedSet.Count;
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                if (i == j) continue;
                alive[i, j] /= seeds;
                seconds[i, j] /= 2f * seeds;
            }

            // 전투력 추정
            var logPower = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    double ri = Math.Min(alive[i, j] / (2.0 * Count), 0.97), rj = Math.Min(alive[j, i] / (2.0 * Count), 0.97);
                    sum += -Math.Log(1 - ri * ri) + Math.Log(1 - rj * rj);
                }
                logPower[i] = sum / (n - 1);
            }
            var value = logPower.Select(l => Math.Exp(l / 2)).ToArray();   // 같은 비용 비기는 값 = √전투력
            double norm = value[types.FindIndex(t => t.Id == UnitCatalog.Swordsman.Id)];

            var md = new StringBuilder();
            md.Append(!multi
                ? "# 100 대 100 시뮬레이션 (들판 정면, 좌우 바꿔 2판 합 — 200기 중 남은 수)\n\n"
                : $"# 100 대 100 시뮬레이션, 시드 {seeds}개 평균 (들판 정면, 좌우 바꿔 2판 합 — 200기 중 남은 수)\n\n" +
                  $"시드 0 은 정확한 격자, 나머지는 병사마다 시작 자리를 ±{Jitter}m 흔듦. 쌍마다 {2 * seeds}판.\n\n");
            md.Append("양수 = 우리 쪽이 남음, 음수 = 상대가 남음. 괄호는 평균 전투 시간(초).\n\n");
            md.Append("| 우리 \\ 상대 | " + string.Join(" | ", types.Select(t => t.Name)) + " | 평균 남은 수 | 가치 (검병=1) |\n");
            md.Append("|" + string.Concat(Enumerable.Repeat("---|", n + 3)) + "\n");
            for (int i = 0; i < n; i++)
            {
                md.Append($"| **{types[i].Name}** | ");
                double avg = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) { md.Append("－ | "); continue; }
                    double d = alive[i, j] >= alive[j, i] ? alive[i, j] : -alive[j, i];
                    avg += alive[i, j] - alive[j, i];
                    md.Append($"{d:+0;-0;0} ({seconds[i, j]:0}) | ");
                }
                md.Append($"{avg / (n - 1) / 2:+0.0;-0.0} | {value[i] / norm:0.00} |\n");
            }

            if (multi)
            {
                // 승률·흔들림: 판마다 결과가 갈리는 쌍을 찾는다
                md.Append($"\n## 승률 (우리가 이긴 판 / {2 * seeds}판) · 판당 남은 수 차이의 표준편차\n\n");
                md.Append("| 우리 \\ 상대 | " + string.Join(" | ", types.Select(t => t.Name)) + " |\n");
                md.Append("|" + string.Concat(Enumerable.Repeat("---|", n + 1)) + "\n");
                var unstable = new StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    md.Append($"| **{types[i].Name}** | ");
                    for (int j = 0; j < n; j++)
                    {
                        if (i == j) { md.Append("－ | "); continue; }
                        var list = net[i, j];
                        double mean = list.Average();
                        double sd = Math.Sqrt(list.Sum(v => (v - mean) * (v - mean)) / list.Count);
                        double rate = wins[i, j] / (double)list.Count;
                        md.Append($"{rate * 100:0}% ±{sd:0} | ");
                        if (i < j && rate > 0.2 && rate < 0.8)
                            unstable.Append($"- {types[i].Name} 대 {types[j].Name}: {types[i].Name} 승률 {rate * 100:0}%, 판당 차이 평균 {mean:+0.0;-0.0} ±{sd:0.0}\n");
                    }
                    md.Append("\n");
                }
                md.Append("\n## 판마다 갈리는 쌍 (승률 20~80%)\n\n");
                md.Append(unstable.Length > 0 ? unstable.ToString() : "- 없음\n");
            }

            if (multi) File.WriteAllText(Path.Combine(dir, "tables", "sim100-seeds" + Tag() + ".md"), md.ToString());
            else
            {
                File.WriteAllText(Path.Combine(dir, "tables", "sim100.csv"), csv.ToString());
                File.WriteAllText(Path.Combine(dir, "tables", "sim100.md"), md.ToString());
            }
        }

        /// <summary>
        /// 측정할 병종 목록 (일꾼 제외). 환경 변수 PJ1_SIM_OVERRIDE="scout.Damage=3,scout_cav.Damage=4" 로
        /// 게임 코드는 그대로 두고 측정 안에서만 능력치를 바꿔 본다 (UnitStats 의 public 필드 이름, 숫자만).
        /// </summary>
        internal static List<UnitType> SimTypes()
        {
            var list = UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id).ToList();
            var ov = Environment.GetEnvironmentVariable("PJ1_SIM_OVERRIDE");
            if (string.IsNullOrWhiteSpace(ov)) return list;
            foreach (var part in ov.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                var kf = kv[0].Trim().Split('.');
                int idx = list.FindIndex(t => t.Key == kf[0]);
                var t = list[idx];
                object stats = t.Stats;
                var field = typeof(UnitStats).GetField(kf[1]) ?? throw new ArgumentException($"없는 능력치: {kf[1]}");
                var value = float.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
                field.SetValue(stats, field.FieldType == typeof(int) ? (object)(int)value : value);
                list[idx] = new UnitType(t.Id, t.Key, t.Name, (UnitStats)stats, t.Strength, t.Weakness);
            }
            return list;
        }

        /// <summary>측정 결과 폴더·파일 이름 뒤에 붙는 꼬리표 (PJ1_SIM_TAG, 없으면 빈 문자열).</summary>
        internal static string Tag()
        {
            var tag = Environment.GetEnvironmentVariable("PJ1_SIM_TAG");
            return string.IsNullOrWhiteSpace(tag) ? "" : "-" + tag.Trim();
        }

        internal static (int, int, float) Swap((int a, int b, float s) r) => (r.b, r.a, r.s);

        /// <summary>시드 0 = 정확한 격자. 그 밖에는 병사마다 시작 자리를 ±<see cref="Jitter"/>m 흔든다 (시드·좌우가 같으면 같은 배치).</summary>
        internal static (int, int, float) Fight(UnitType a, UnitType b, int seed = 0, int countA = Count, int countB = Count)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var rng = new Unity.Mathematics.Random((uint)(seed * 7919 + 17));
            float2 J() => seed == 0 ? float2.zero : rng.NextFloat2(-Jitter, Jitter);
            var A = Formation.Grid(countA, 1.1f, east).Select(o => field.Spawn(a, 0, new float2(-30, 0) + o + J(), east)).ToList();
            var B = Formation.Grid(countB, 1.1f, -east).Select(o => field.Spawn(b, 1, new float2(30, 0) + o + J(), -east)).ToList();
            field.IssueAttackMove(A, new float2(30, 0));
            field.IssueAttackMove(B, new float2(-30, 0));
            int ticks = 0;
            for (; ticks < MaxSeconds / Dt && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; ticks++) field.Tick();
            return (field.CountAlive(0), field.CountAlive(1), ticks * Dt);
        }

        internal static string FindDocs()
        {
            for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "docs")) && File.Exists(Path.Combine(d.FullName, "CLAUDE.md")))
                    return Path.Combine(d.FullName, "docs");
            throw new DirectoryNotFoundException("PJ1 docs 폴더를 찾지 못함");
        }
    }
}
