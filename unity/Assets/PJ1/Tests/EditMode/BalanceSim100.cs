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
    ///
    /// 전투력 추정 (란체스터 제곱 법칙): 같은 수로 싸워 이긴 쪽이 r 비율로 살아남으면 전투력 비 P_이긴쪽/P_진쪽 = 1/(1 − r²).
    /// 모든 쌍의 ln(전투력 비)를 평균해 병종별 전투력을 정하고, 같은 비용으로 비기는 값(√전투력)을 "가치"로 쓴다.
    /// 가치는 EconomyRules.UnitPrice 를 정하는 근거다 (docs/game-design.md 2장).
    /// </summary>
    public class BalanceSim100
    {
        const int Count = 100;
        const float MaxSeconds = 240f;
        static readonly float Dt = SimTime.TickSeconds;

        [Test]
        public void 백대백_시뮬레이션()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIM100") != "1") return;

            var types = UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id).ToList();
            int n = types.Count;
            // alive[i,j] = i 가 j 와 싸워 남은 수 (두 번 합)
            var alive = new int[n, n];
            var seconds = new float[n, n];
            var csv = new StringBuilder("a,b,side,a_alive,b_alive,seconds\n");
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            for (int side = 0; side < 2; side++)
            {
                var (x, y, s) = side == 0 ? Fight(types[i], types[j]) : Swap(Fight(types[j], types[i]));
                alive[i, j] += x;
                alive[j, i] += y;
                seconds[i, j] += s / 2f;
                seconds[j, i] += s / 2f;
                csv.Append($"{types[i].Key},{types[j].Key},{side},{x},{y},{s:0.0}\n");
            }
            UnityEngine.Debug.Log($"[sim100] {n * (n - 1)}판 {watch.Elapsed.TotalSeconds:0}초");

            // 전투력 추정
            var logPower = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    double ri = math.min(alive[i, j] / (2.0 * Count), 0.97), rj = math.min(alive[j, i] / (2.0 * Count), 0.97);
                    sum += -Math.Log(1 - ri * ri) + Math.Log(1 - rj * rj);
                }
                logPower[i] = sum / (n - 1);
            }
            var value = logPower.Select(l => Math.Exp(l / 2)).ToArray();   // 같은 비용 비기는 값 = √전투력
            double norm = value[types.FindIndex(t => t.Id == UnitCatalog.Swordsman.Id)];

            var md = new StringBuilder();
            md.Append("# 100 대 100 시뮬레이션 (들판 정면, 좌우 바꿔 2판 합 — 200기 중 남은 수)\n\n");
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
                    int d = alive[i, j] > 0 ? alive[i, j] : -alive[j, i];
                    avg += alive[i, j] - alive[j, i];
                    md.Append($"{d:+0;-0;0} ({seconds[i, j]:0}) | ");
                }
                md.Append($"{avg / (n - 1) / 2:+0.0;-0.0} | {value[i] / norm:0.00} |\n");
            }

            var dir = FindDocs();
            Directory.CreateDirectory(Path.Combine(dir, "tables"));
            File.WriteAllText(Path.Combine(dir, "tables", "sim100.csv"), csv.ToString());
            File.WriteAllText(Path.Combine(dir, "tables", "sim100.md"), md.ToString());
        }

        static (int, int, float) Swap((int a, int b, float s) r) => (r.b, r.a, r.s);

        static (int, int, float) Fight(UnitType a, UnitType b)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var A = Formation.Grid(Count, 1.1f, east).Select(o => field.Spawn(a, 0, new float2(-30, 0) + o, east)).ToList();
            var B = Formation.Grid(Count, 1.1f, -east).Select(o => field.Spawn(b, 1, new float2(30, 0) + o, -east)).ToList();
            field.IssueAttackMove(A, new float2(30, 0));
            field.IssueAttackMove(B, new float2(-30, 0));
            int ticks = 0;
            for (; ticks < MaxSeconds / Dt && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; ticks++) field.Tick();
            return (field.CountAlive(0), field.CountAlive(1), ticks * Dt);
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
