using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 본 게임 시작(사령부·일꾼 4·정찰대 2팀, 시작 군대 없음 — 사용자 결정 2026-12-17)의 경제·병력 흐름 측정 (밸런스 조정용).
    /// 평소에는 아무것도 하지 않고, 환경 변수 PJ1_SIMECON=1 일 때만 AI 두 팀(실제 게임처럼 안개)으로 <see cref="Minutes"/> 분을 돌려
    /// 1분마다 팀별 자원·일꾼·전투 병력·정찰·건물 수를 기록하고, 이정표(첫 병영 완성, 병력 12·50·100·200, 첫 전사, 첫 건물 파괴) 시각을 잰다.
    /// 시드 PJ1_SIMECON_SEEDS 개(기본 5) 평균 → docs/tables/econ-timeline.md, 원자료 econ-timeline.csv.
    /// 한 프레임에 너무 많은 틱을 돌리면 Allocator.Temp 가 쌓이므로 <see cref="TicksPerFrame"/> 마다 프레임을 넘긴다 (UnityTest).
    /// 사용 (unity 폴더, PowerShell): $env:PJ1_SIMECON='1'; unity test . --mode EditMode --filter BalanceEconTimeline
    /// </summary>
    public class BalanceEconTimeline
    {
        const int Minutes = 25;
        const int TicksPerFrame = 300;
        static readonly int[] ArmyMarks = { 12, 50, 100, 200 };

        sealed class TeamLog
        {
            public readonly List<float[]> PerMinute = new();   // 열: Columns 순서
            public readonly Dictionary<string, float> Marks = new();
        }

        static readonly string[] Columns = { "식량", "나무", "돌", "식량 생산 누적", "일꾼", "전투 병력", "정찰", "밭", "병영", "저장소", "사령부", "산성·성채", "굶주림" };

        [UnityTest, Timeout(4 * 60 * 60 * 1000)]   // 25분 게임 × 시드 여러 개라 기본 180초를 넘는다
        public IEnumerator 경제_흐름_시뮬레이션()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMECON") != "1") yield break;
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMECON_SEEDS"), out var sv) && sv > 0 ? sv : 5;
            var logs = new List<TeamLog>();
            var csv = new StringBuilder("seed,team,minute," + string.Join(",", Columns) + "\n");
            var watch = Stopwatch.StartNew();

            for (int seed = 0; seed < seeds; seed++)
            {
                var options = new PlaySession.Options { Seed = 1000 + seed, Teams = 2, UnitsPerTeam = 0, PlayerAi = true, RealGame = true, Economy = true };
                using var session = new PlaySession(options);
                var field = session.Battlefield;
                var teamLogs = new[] { new TeamLog(), new TeamLog() };
                int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
                int buildingsBefore = field.AllBuildingEntities().Count;

                for (int tick = 1; tick <= Minutes * ticksPerMinute; tick++)
                {
                    session.Tick();
                    float t = tick * SimTime.TickSeconds;
                    if (field.DeadThisTick.Length > 0)
                        foreach (var l in teamLogs) l.Marks.TryAdd("첫 전사 (어느 팀이든)", t);
                    if (tick % 30 == 0) Milestones(field, teamLogs, t, ref buildingsBefore);
                    if (tick % ticksPerMinute == 0)
                        for (byte team = 0; team < 2; team++)
                        {
                            var row = Snapshot(field, team);
                            teamLogs[team].PerMinute.Add(row);
                            csv.Append($"{seed},{team},{tick / ticksPerMinute}," + string.Join(",", row.Select(v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))) + "\n");
                        }
                    if (tick % TicksPerFrame == 0) yield return null;
                    if (session.TeamsAlive < 2) break;
                }
                // 끝난 판은 마지막 줄로 채워 평균이 비지 않게
                foreach (var l in teamLogs)
                    while (l.PerMinute.Count < Minutes) l.PerMinute.Add(l.PerMinute.Count > 0 ? l.PerMinute[^1] : new float[Columns.Length]);
                logs.AddRange(teamLogs);
                UnityEngine.Debug.Log($"[simecon] 시드 {seed} 끝 ({watch.Elapsed.TotalSeconds:0}초)");
            }

            var md = new StringBuilder();
            md.Append($"# 본 게임 경제 흐름 (AI 대 AI, 사령부·일꾼 4·정찰 2팀 시작, 시드 {seeds}개 × 2팀 평균)\n\n");
            md.Append("수치는 측정 당시 코드 그대로 (시작 식량 200·나무 100·돌 50, 밭 초당 2, 보병 15초 등). 도구 `Tests/EditMode/BalanceEconTimeline.cs`.\n\n");
            md.Append("## 분마다 (팀 평균)\n\n| 분 | " + string.Join(" | ", Columns) + " |\n|" + string.Concat(Enumerable.Repeat("---|", Columns.Length + 1)) + "\n");
            foreach (int m in new[] { 1, 2, 3, 4, 5, 7, 10, 12, 15, 20, 25 })
            {
                if (m > Minutes) continue;
                md.Append($"| {m} | ");
                for (int c = 0; c < Columns.Length; c++)
                    md.Append($"{logs.Average(l => l.PerMinute[m - 1][c]):0.#} | ");
                md.Append("\n");
            }
            md.Append("\n## 이정표 (그 일이 일어난 팀만의 평균 · 일어난 팀 수 / 전체)\n\n| 이정표 | 평균 시각 | 가장 빠름 | 가장 늦음 | 일어난 팀 |\n|---|---|---|---|---|\n");
            var markNames = logs.SelectMany(l => l.Marks.Keys).Distinct().OrderBy(k => logs.Where(l => l.Marks.ContainsKey(k)).Average(l => l.Marks[k]));
            foreach (var k in markNames)
            {
                var v = logs.Where(l => l.Marks.ContainsKey(k)).Select(l => l.Marks[k]).ToList();
                md.Append($"| {k} | {Clock(v.Average())} | {Clock(v.Min())} | {Clock(v.Max())} | {v.Count}/{logs.Count} |\n");
            }
            var dir = BalanceSim100.FindDocs();
            File.WriteAllText(Path.Combine(dir, "tables", "econ-timeline.md"), md.ToString());
            File.WriteAllText(Path.Combine(dir, "tables", "econ-timeline.csv"), csv.ToString());
        }

        static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

        static float[] Snapshot(Battlefield field, byte team)
        {
            var e = field.EconomyOf(team);
            int workers = 0, army = 0, scouts = 0, starving = 0;
            foreach (var u in field.Units())
            {
                if (u.Team != team) continue;
                if (u.Core.TypeId == UnitCatalog.Worker.Id) workers++;
                else if (u.Stats.IsScout) scouts++;
                else army++;
                if (u.Strategy.Starving) starving++;
            }
            var kinds = new int[BuildingCatalog.All.Count];
            foreach (var b in field.BuildingsOf(team))
            {
                var info = field.BuildingOf(b);
                if (info.Complete) kinds[(int)info.Kind]++;
            }
            int forts = Enumerable.Range(0, kinds.Length).Where(k => EconomyRules.IsFort((BuildingKind)k)).Sum(k => kinds[k]);
            return new float[]
            {
                e?.Food ?? 0, e?.Wood ?? 0, e?.Stone ?? 0, e?.Produced ?? 0, workers, army, scouts,
                kinds[(int)BuildingKind.Farm], kinds[(int)BuildingKind.Barracks], kinds[(int)BuildingKind.Storehouse], kinds[(int)BuildingKind.CommandCenter], forts, starving,
            };
        }

        static void Milestones(Battlefield field, TeamLog[] logs, float t, ref int buildingsBefore)
        {
            for (byte team = 0; team < 2; team++)
            {
                var marks = logs[team].Marks;
                int army = 0;
                foreach (var u in field.Units())
                    if (u.Team == team && u.Core.TypeId != UnitCatalog.Worker.Id && !u.Stats.IsScout) army++;
                foreach (int m in ArmyMarks)
                    if (army >= m) marks.TryAdd($"전투 병력 {m}기", t);
                if (field.BuildingsOf(team).Any(b => { var i = field.BuildingOf(b); return i.Kind == BuildingKind.Barracks && i.Complete; }))
                    marks.TryAdd("첫 병영 완성", t);
                if (field.BuildingsOf(team).Any(b => EconomyRules.IsFort(field.BuildingOf(b).Kind)))
                    marks.TryAdd("첫 산성·성채 자리", t);
            }
            int buildings = field.AllBuildingEntities().Count;
            if (buildings < buildingsBefore) { logs[0].Marks.TryAdd("첫 건물 파괴 (어느 팀이든)", t); logs[1].Marks.TryAdd("첫 건물 파괴 (어느 팀이든)", t); }
            buildingsBefore = buildings;
        }
    }
}
