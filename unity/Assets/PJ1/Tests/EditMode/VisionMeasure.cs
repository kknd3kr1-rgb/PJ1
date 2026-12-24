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
    /// 시야 갱신 틱 튐 측정 (평소에는 건너뜀): 4팀 × 2,000기(열에 하나는 숲에 선 정찰병), 팀 시야 4개.
    /// 켜기: PJ1_SIMVISION=1. 결과: unity/Logs/vision-perf.md
    /// </summary>
    public class VisionMeasure
    {
        [Test]
        public void 쉬는_유닛은_적을_찾는_틱이_고르게_흩어진다()
        {
            for (int i = 0; i < 30; i++)
                for (int tick = 0; tick < 90; tick++)
                {
                    float wait = UnitCombatRules.NextSearchDelay(tick, i);
                    Assert.That(wait, Is.GreaterThan(0f).And.LessThanOrEqualTo(UnitCombatRules.SearchInterval));
                }
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Enumerable.Range(0, 300).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(i % 20 - 10, i / 20 - 8) * 3f)).ToList();
            var searches = new int[30];
            for (int tick = 0; tick < 95; tick++)
            {
                var before = units.Select(u => field.CombatOf(u).SearchTimer).ToList();
                field.Tick();
                if (tick < 60) continue;
                for (int i = 0; i < units.Count; i++)
                    if (tick < 90 && field.CombatOf(units[i]).SearchTimer > before[i]) searches[tick - 60]++;
            }
            Assert.That(searches.Sum(), Is.EqualTo(units.Count), "0.5초에 한 번씩");
            Assert.That(searches.Max(), Is.EqualTo(10), "틱마다 똑같이 나뉨");
        }

        [Test]
        public void 성능_8000기_시야_갱신()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMVISION") != "1") return;
            var map = new TerrainMap(400, 400, 2f);
            for (int y = 0; y < 400; y += 8) map.Fill(0, y, 399, y + 2, TerrainType.Forest);
            using var field = new Battlefield(map);
            var quad = new[] { new float2(-200, -200), new float2(200, -200), new float2(-200, 200), new float2(200, 200) };
            for (byte t = 0; t < 4; t++)
            {
                for (int i = 0; i < 2000; i++)
                    field.Spawn(i % 10 == 0 ? UnitCatalog.Scout : UnitCatalog.Swordsman, t, quad[t] + new float2(i % 45 - 22, i / 45 - 22) * 2.5f, new float2(0, 1));
                field.VisionOf(t);
            }
            for (int i = 0; i < 120; i++) field.Tick();   // 준비 (숲에 선 정찰병이 숨을 때까지)

            const int Interval = 30, Rounds = 40;   // 30틱마다 오는 일도 보이게 (시야는 그중 1·11·21)
            var phase = Enumerable.Range(0, Interval).Select(_ => new List<double>()).ToArray();
            var watch = new Stopwatch();
            for (int i = 0; i < Interval * Rounds; i++)
            {
                watch.Restart();
                field.Tick();
                phase[field.TickNumber % Interval].Add(watch.Elapsed.TotalMilliseconds);
            }
            double Median(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }
            double vision = Median(phase[11]), other = Median(phase.Where((_, k) => k % 10 != 1).SelectMany(v => v));
            string all = string.Join(" · ", phase.Select((v, k) => $"{k}: {Median(v):F2}"));

            field.Profile = new TickPhaseProfile(Battlefield.ProfileNames.Length);
            for (int i = 0; i < Interval * Rounds; i++) field.Tick();
            double Part(string name) => field.Profile.Ms[Array.IndexOf(Battlefield.ProfileNames, name)] / (Rounds * Interval / Battlefield.VisionIntervalTicks);

            var report = new StringBuilder("# 시야 갱신 틱 측정 (4팀 × 2,000기, 정찰병 800기, 팀 시야 4개)\n\n");
            report.Append("| 시야 갱신 틱 중앙값 ms | 다른 틱 중앙값 ms | 차이 ms | 숲 은신 1회 평균 ms | 팀 시야 1회 평균 ms |\n|---|---|---|---|---|\n");
            report.Append($"| {vision:F2} | {other:F2} | {vision - other:F2} | {Part("숲 은신"):F3} | {Part("팀 시야"):F3} |\n");
            report.Append($"\n위상(30틱)별 중앙값 ms: {all}\n");
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "vision-perf.md"));
            File.WriteAllText(path, report.ToString());
            UnityEngine.Debug.Log($"[vision] → {path}\n{report}");
        }
    }
}
