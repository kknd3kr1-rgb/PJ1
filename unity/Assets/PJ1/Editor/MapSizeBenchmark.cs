using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PJ1.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 맵 크기별 계산 시간 (설계 13-13 "크게 640칸은 8,000기 성능 확인 뒤"). 화면 그리기는 ScenePerfProbe -cells 으로 따로 잰다.
    /// 4팀 × 2,000기, 자원·건물·AI·시야를 모두 켠 실제 한 판에서 모든 군대를 맵 가운데로 공격 이동시키고 틱마다 시간을 잰다.
    /// 컴퓨터 상태가 바뀌어도 비교되게 크기를 번갈아(512 → 640 → 640 → 512) 잰다.
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.MapSizeBenchmark.Run -logFile 로그 -- [-sizes 512,640] [-units 2000] [-seconds 120] [-fortrule] [-spikes]
    /// -fortrule: 첫 크기만 쓰고 성 공격 규칙(UnitUpdateSystem.FortRuleOff)을 켬 → 끔 → 끔 → 켬으로 두 번 돌며 비교한다.
    /// -spikes: 크기마다 한 판씩, 틱마다 에디터 한 프레임씩 돌리며(-quit 붙이지 않음) 느린 틱이 어느 단계에서 오래 걸리는지 적는다 (결과 unity/Logs/tick-spikes.md, 단계마다 잡을 기다려 전체는 조금 느림).
    /// 결과: unity/Logs/map-size.md, 로그의 "[MapSize]" 줄.
    /// </summary>
    public static class MapSizeBenchmark
    {
        sealed class Result
        {
            public int Cells, Left;
            public string Rule = "켬";
            public double StartMs, Avg, P99, Max, Over, CaptureMs, SaveMb, MemoryMb;
        }

        public static void Run()
        {
            IEnumerator steps;
            try { steps = Measure(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            if (steps == null) { EditorApplication.Exit(0); return; }
            // -spikes: 틱마다 에디터 한 프레임씩 돌린다. 게임처럼 프레임이 끝날 때마다 Allocator.Temp 가 비워져야
            // 한 프레임 안에 120초를 다 돌릴 때 생기던 Temp 쌓임(네이티브 수 GB)·운영체제 메모리 늘림 멈춤이 재기에 섞이지 않는다
            // (2026-12-29 확인, unity/Logs/tick-spikes-cause.md). 그래서 이 경우엔 -quit 을 붙이지 않는다 (끝나면 스스로 Exit).
            EditorApplication.CallbackFunction step = null;
            step = () =>
            {
                bool more;
                try { more = steps.MoveNext(); }
                catch (Exception e) { Debug.LogException(e); EditorApplication.update -= step; EditorApplication.Exit(1); return; }
                if (!more) { EditorApplication.update -= step; EditorApplication.Exit(0); }
            };
            EditorApplication.update += step;
        }

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        /// <summary>-spikes 면 틱마다 한 걸음씩 나아가는 단계를 돌려주고, 아니면 다 재고 null.</summary>
        static IEnumerator Measure()
        {
            BurstCompiler.Options.EnableBurstSafetyChecks = false;
            JobsUtility.JobDebuggerEnabled = false;
            NativeLeakDetection.Mode = NativeLeakDetectionMode.Disabled;
            var sizes = Arg("-sizes", "512,640").Split(',').Select(int.Parse).ToList();
            int units = int.Parse(Arg("-units", "2000")), seconds = int.Parse(Arg("-seconds", "120"));

            One(sizes[0], 200, 5);   // Burst 컴파일·첫 할당을 미리
            if (Environment.GetCommandLineArgs().Contains("-spikes")) return Spikes(sizes, units, seconds);
            var results = new List<Result>();
            bool compareRule = Environment.GetCommandLineArgs().Contains("-fortrule");
            var runs = compareRule
                ? new[] { false, true, true, false, false, true, true, false }.Select(off => (cells: sizes[0], off)).ToList()
                : sizes.Concat(Enumerable.Reverse(sizes)).Select(c => (cells: c, off: false)).ToList();
            foreach (var (cells, off) in runs)
            {
                Result r;
                UnitUpdateSystem.FortRuleOff = off;
                try { r = One(cells, units, seconds); }
                finally { UnitUpdateSystem.FortRuleOff = false; }
                r.Rule = off ? "끔" : "켬";
                results.Add(r);
                Debug.Log($"[MapSize] {cells}칸 성 규칙 {r.Rule} 4팀×{units}기 {seconds}초: 시작 {r.StartMs:0}ms, 틱 평균 {r.Avg:0.00}ms, 99% {r.P99:0.0}ms, 최대 {r.Max:0.0}ms, {SimTime.TickSeconds * 1000f:0.0}ms 넘은 틱 {r.Over:0.0}%, 저장 모으기 {r.CaptureMs:0}ms ({r.SaveMb:0.0}MB), 메모리 +{r.MemoryMb:0}MB, 남은 유닛 {r.Left}");
            }

            string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
            var md = new StringBuilder($"# 맵 크기별 계산 시간 (4팀 × {units}기, 자원·AI·시야 켬, 게임 시간 {seconds}초, 에디터)\n\n");
            md.Append($"모든 군대가 맵 가운데로 공격 이동. 한 틱은 {SimTime.TickSeconds * 1000f:0.0}ms 안에 끝나야 한다. 줄 순서 = 잰 순서.\n\n");
            md.Append($"| 맵 (칸) | 성 규칙 | 판 시작 ms | 틱 평균 ms | 99% ms | 최대 ms | {SimTime.TickSeconds * 1000f:0.0}ms 넘은 틱 % | 저장 모으기 ms | 저장 MB | 메모리 +MB | 남은 유닛 |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var r in results)
                md.Append($"| {r.Cells} | {r.Rule} | {F(r.StartMs, "0")} | {F(r.Avg, "0.00")} | {F(r.P99, "0.0")} | {F(r.Max, "0.0")} | {F(r.Over, "0.00")} | {F(r.CaptureMs, "0")} | {F(r.SaveMb, "0.0")} | {F(r.MemoryMb, "0")} | {r.Left} |\n");
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "map-size.md"));
            File.WriteAllText(path, md.ToString());
            Debug.Log($"[MapSize] → {path}");
            return null;
        }

        /// <summary>느린 틱을 단계별로 나눠 적는다. "AI·정찰" 은 Battlefield.Tick 밖(팀 AI 판단·자동 탐색)에 든 시간이다.</summary>
        static IEnumerator Spikes(List<int> sizes, int units, int seconds)
        {
            var names = Battlefield.ProfileNames.Append("AI·정찰").ToArray();
            int n = names.Length;
            string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
            var md = new StringBuilder($"# 느린 틱 나누기 (4팀 × {units}기, 게임 시간 {seconds}초, 에디터)\n");
            foreach (int cells in sizes)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = 12345, Teams = 4, UnitsPerTeam = units, MapCells = cells, PlayerAi = true });
                var field = session.Battlefield;
                for (byte t = 0; t < 4; t++)
                    field.IssueAttackMove(field.SquadsOf(t).Squads.SelectMany(s => s.Units).ToList(), float2.zero);
                var ticks = new List<(int Tick, double Total, int Gc, double[] Ms)>();
                // AI·정찰 쪽: 팀마다 걸린 시간과 그 틱에 한 일 (PlaySession.Tick 과 같은 순서로 부른다)
                var outside = new List<(int Tick, double Ms, string Parts, string Did)>();
                var part = new Stopwatch();
                var counters = typeof(TeamAi).GetProperties().Where(x => x.PropertyType == typeof(int)).OrderBy(x => x.Name).ToArray();
                var headers = typeof(Battlefield).GetField("_flowHeaders", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                int Slots() => ((Unity.Collections.NativeArray<FlowFieldHeader>)headers.GetValue(field)).Length;
                var watch = new Stopwatch();
                for (int i = 0; i < (int)(seconds / SimTime.TickSeconds); i++)
                {
                    field.Profile = new TickPhaseProfile(Battlefield.ProfileNames.Length);
                    int gc = GC.CollectionCount(0);
                    watch.Restart();
                    int builds = field.FlowBuilds, slots = Slots();
                    var before = session.Ais.Select(a => counters.Select(c => (int)c.GetValue(a)).ToArray()).ToArray();
                    var each = new List<(string Name, double Ms)>();
                    watch.Restart();
                    foreach (var ai in session.Ais) { part.Restart(); ai.Update(SimTime.TickSeconds); each.Add(($"AI {ai.Team}", part.Elapsed.TotalMilliseconds)); }
                    foreach (var e in session.Explorers) { part.Restart(); e.Update(SimTime.TickSeconds); each.Add(($"탐색 {e.Team}", part.Elapsed.TotalMilliseconds)); }
                    double aiMs = watch.Elapsed.TotalMilliseconds;
                    int aiBuilds = field.FlowBuilds - builds, aiSlots = Slots();
                    field.Tick();
                    double total = watch.Elapsed.TotalMilliseconds;
                    if (aiMs > 20)
                        outside.Add((field.TickNumber, aiMs, string.Join(", ", each.OrderByDescending(x => x.Ms).Take(3).Select(x => $"{x.Name} {F(x.Ms)}")),
                            $"흐름장 +{aiBuilds}" + (aiSlots != slots ? $", 흐름장 칸 {slots}→{aiSlots}" : "") + string.Concat(session.Ais.SelectMany((a, k) => counters
                                .Select((c, j) => (c.Name, D: (int)c.GetValue(a) - before[k][j])).Where(x => x.D != 0).Select(x => $", {a.Team}:{x.Name} {x.D:+0;-0}")))));
                    ticks.Add((field.TickNumber, total, GC.CollectionCount(0) - gc, field.Profile.Ms.Append(math.max(0.0, total - field.Profile.Ms.Sum())).ToArray()));
                    yield return null;   // 다음 틱은 다음 에디터 프레임에서 (Temp 비움)
                }
                md.Append($"\n## {cells}칸: 틱 평균 {F(ticks.Average(x => x.Total))}ms, 최대 {F(ticks.Max(x => x.Total))}ms\n\n| 단계 | 틱 평균 ms | 최대 ms | 50ms 넘은 틱에서 가장 큰 단계였던 횟수 |\n|---|---|---|---|\n");
                int Worst(double[] ms) => Array.IndexOf(ms, ms.Max());
                var slow = ticks.Where(x => x.Total > 50).ToList();
                foreach (int k in Enumerable.Range(0, n).OrderByDescending(k => ticks.Average(x => x.Ms[k])))
                    md.Append($"| {names[k]} | {ticks.Average(x => x.Ms[k]).ToString("0.000", CultureInfo.InvariantCulture)} | {F(ticks.Max(x => x.Ms[k]))} | {slow.Count(x => Worst(x.Ms) == k)} |\n");
                md.Append("\n가장 느린 틱 15개:\n\n| 틱 | 게임 시간 (초) | 전체 ms | 쓰레기 모으기 | 오래 걸린 단계 |\n|---|---|---|---|---|\n");
                foreach (var x in ticks.OrderByDescending(x => x.Total).Take(15))
                    md.Append($"| {x.Tick} | {F(x.Tick * SimTime.TickSeconds)} | {F(x.Total)} | {x.Gc} | {string.Join(", ", Enumerable.Range(0, n).OrderByDescending(k => x.Ms[k]).Take(3).Select(k => $"{names[k]} {F(x.Ms[k])}"))} |\n");
                md.Append($"\nAI·정찰이 20ms 넘은 틱 {outside.Count}개 중 느린 20개 (끝날 때 흐름장 칸 {Slots()}개):\n\n| 틱 | ms | 오래 걸린 팀 | 그 틱에 한 일 |\n|---|---|---|---|\n");
                foreach (var x in outside.OrderByDescending(x => x.Ms).Take(20)) md.Append($"| {x.Tick} | {F(x.Ms)} | {x.Parts} | {x.Did} |\n");
                Debug.Log($"[MapSize] 느린 틱 나누기 {cells}칸 끝");
            }
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "tick-spikes.md"));
            File.WriteAllText(path, md.ToString());
            Debug.Log($"[MapSize] → {path}");
        }

        static Result One(int cells, int units, int seconds)
        {
            GC.Collect();
            long before = Profiler.GetTotalAllocatedMemoryLong();
            var watch = Stopwatch.StartNew();
            using var session = new PlaySession(new PlaySession.Options { Seed = 12345, Teams = 4, UnitsPerTeam = units, MapCells = cells, PlayerAi = true });
            var r = new Result { Cells = cells, StartMs = watch.Elapsed.TotalMilliseconds };
            var field = session.Battlefield;
            for (byte t = 0; t < 4; t++)
                field.IssueAttackMove(field.SquadsOf(t).Squads.SelectMany(s => s.Units).ToList(), float2.zero);

            var ms = new double[(int)(seconds / SimTime.TickSeconds)];
            for (int i = 0; i < ms.Length; i++)
            {
                watch.Restart();
                session.Tick();
                ms[i] = watch.Elapsed.TotalMilliseconds;
            }
            r.MemoryMb = (Profiler.GetTotalAllocatedMemoryLong() - before) / 1048576.0;
            r.Left = Enumerable.Range(0, 4).Sum(t => field.CountAlive((byte)t));
            watch.Restart();
            r.SaveMb = SaveGame.Capture(session).Length / 1048576.0;
            r.CaptureMs = watch.Elapsed.TotalMilliseconds;
            r.Avg = ms.Average();
            r.Over = ms.Count(v => v > SimTime.TickSeconds * 1000f) * 100.0 / ms.Length;
            Array.Sort(ms);
            r.P99 = ms[(int)(ms.Length * 0.99)];
            r.Max = ms[ms.Length - 1];
            return r;
        }
    }
}
