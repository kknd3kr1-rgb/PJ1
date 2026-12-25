using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 설계 13-1~13-3(승리·패배, 보급망, 진형 효과) 밸런스 측정 (기획·밸런스 세션 요청, 테스트 세션 2026-12-23).
    /// 평소에는 아무것도 하지 않고 환경 변수 PJ1_SIM13=1 일 때만 돈다. 결과: unity/Logs/balance13.md (+ 로그 "[sim13]").
    /// PJ1_SIM13_SEEDS (기본 3) = 보급망·승리 판 수, 진형은 5판. PJ1_SIM13_ONLY = formation|supply|victory 로 하나만.
    /// 사용 (unity 폴더, bash): PJ1_SIM13=1 unity test . --mode EditMode --filter BalanceMeasure13
    /// </summary>
    public class BalanceMeasure13
    {
        const int TicksPerFrame = 300;
        static readonly StringBuilder Report = new();
        static readonly float2 North = new(0, 1);

        static bool Run(string part)
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIM13") != "1") return false;
            var only = Environment.GetEnvironmentVariable("PJ1_SIM13_ONLY");
            return string.IsNullOrEmpty(only) || only == part;
        }
        static int Seeds => int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIM13_SEEDS"), out var v) && v > 0 ? v : 3;
        static string Clock(double s) => $"{(int)(s / 60)}:{(int)(s % 60):00}";

        static void Write()
        {
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "balance13.md"));
            File.WriteAllText(path, "# 설계 13-1~13-3 밸런스 측정 (테스트 세션)\n" + Report);
            UnityEngine.Debug.Log($"[sim13] → {path}");
        }

        // ── 1) 진형 ─────────────────────────────────────────

        /// <summary>
        /// 검병 100 대 100. 지키는 쪽(팀 0)은 원점에서 북쪽을 보고 defKind 진형, 공격 쪽(팀 1)은 from 방향 45m 에서 atkKind 진형으로 원점에 공격 이동.
        /// 끝 = 한쪽 전멸 또는 240초. 반환: (지킨 쪽 남은 수, 공격 쪽 남은 수, 걸린 초).
        /// </summary>
        static (int Def, int Atk, float Seconds) Fight(FormationKind defKind, FormationKind atkKind, float2 from, bool sprint, int seed, UnitType atkType = null)
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            var rng = new System.Random(seed);
            float J() => (float)(rng.NextDouble() - 0.5) * 0.6f;
            var def = new List<Entity>();
            var atk = new List<Entity>();
            var atkFacing = -math.normalize(from);
            for (int i = 0; i < 100; i++)
            {
                def.Add(field.Spawn(UnitCatalog.Swordsman, 0, new float2((i % 10 - 4.5f) * 1.3f + J(), (i / 10 - 4.5f) * 1.3f - 8f + J()), North));
                var side = new float2(-atkFacing.y, atkFacing.x);
                atk.Add(field.Spawn(atkType ?? UnitCatalog.Swordsman, 1, from * 1.6f + side * ((i % 10 - 4.5f) * 1.3f + J()) - atkFacing * ((i / 10) * 1.3f + J()), atkFacing));
            }
            foreach (var u in def) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            foreach (var u in atk) field.SquadsOf(1).EnlistNew(u, s => s.Index == 0);
            field.SquadsOf(0).Squads[0].Formation = defKind;
            field.SquadsOf(1).Squads[0].Formation = atkKind;

            // 지키는 쪽: 원점에 진형으로 서서 북쪽을 본다 (12초), 공격 쪽은 멀리서 기다림
            field.IssueFormationMove(new[] { def }, new[] { defKind }, defKind, float2.zero, North);
            field.IssueFormationMove(new[] { atk }, new[] { atkKind }, atkKind, from * 1.6f, atkFacing);
            for (int t = 0; t < 12 / SimTime.TickSeconds; t++) field.Tick();

            field.IssueFormationMove(new[] { atk }, new[] { atkKind }, atkKind, float2.zero, atkFacing, attackMove: true);
            if (sprint) field.Sprint(atk);
            int ticks = 0, max = (int)(240 / SimTime.TickSeconds);
            while (ticks < max && field.CountAlive(0) > 0 && field.CountAlive(1) > 0) { field.Tick(); ticks++; }
            return (field.CountAlive(0), field.CountAlive(1), ticks * SimTime.TickSeconds);
        }

        [Test, Order(1)]
        public void 진형_보병_100대100()
        {
            if (!Run("formation")) return;
            const int games = 5;
            var sb = new StringBuilder("\n## 1) 진형 (검병 100 대 100, 5판 평균)\n\n");
            sb.Append("공격 쪽 검병 100 은 45m 밖에서 진형을 갖춘 뒤 공격 이동. 지키는 쪽은 원점에서 북쪽을 보고 선다. 판마다 처음 자리를 ±0.3m 흔든다. 240초에서 끊는다.\n\n");
            sb.Append("| 경우 | 지킨 쪽 남음 | 공격 쪽 남음 | 걸린 시간 |\n|---|---|---|---|\n");
            var east = new float2(28f, 0);   // 옆(90°): 북쪽을 보는 지킨 쪽의 동쪽
            var northF = new float2(0, 28f); // 정면
            var cases = new List<(string Name, FormationKind Def, FormationKind Atk, float2 From, bool Sprint)>
            {
                ("옆 공격(횡진, 걸어서) → 지킴 방진", FormationKind.Box, FormationKind.Line, east, false),
                ("옆 공격(횡진, 걸어서) → 지킴 횡진", FormationKind.Line, FormationKind.Line, east, false),
                ("옆 공격(횡진, 걸어서) → 지킴 원진", FormationKind.Circle, FormationKind.Line, east, false),
                ("정면 돌격 추행진 뛰기 → 지킴 방진", FormationKind.Box, FormationKind.Wedge, northF, true),
                ("정면 돌격 횡진 뛰기 → 지킴 방진", FormationKind.Box, FormationKind.Line, northF, true),
                // 기준 판 (기획·밸런스 요청 2026-12-24): 먼저 공격하는 쪽의 이점과 추행진 모양의 손해를 가른다
                ("기준: 정면 횡진 걷기 → 지킴 횡진", FormationKind.Line, FormationKind.Line, northF, false),
                ("기준: 정면 횡진 걷기 → 지킴 방진", FormationKind.Box, FormationKind.Line, northF, false),
                ("기준: 정면 추행진 걷기 → 지킴 방진", FormationKind.Box, FormationKind.Wedge, northF, false),
            };
            foreach (var c in cases)
            {
                var r = Enumerable.Range(0, games).Select(g => Fight(c.Def, c.Atk, c.From, c.Sprint, 100 + g)).ToList();
                string line = $"| {c.Name} | {r.Average(x => x.Def):0.#} | {r.Average(x => x.Atk):0.#} | {r.Average(x => x.Seconds):0.#}초 |";
                sb.Append(line + "\n");
                UnityEngine.Debug.Log($"[sim13] {line}  판별 " + string.Join(" / ", r.Select(x => $"{x.Def}:{x.Atk} {x.Seconds:0}s")));
            }
            Report.Append(sb);
            Write();
        }

        /// <summary>기병 정면 돌격 (기획·밸런스 요청 2026-12-24): AI 는 기병이 절반 이상일 때만 추행진을 쓴다. PJ1_SIM13_ONLY=cavalry</summary>
        [Test, Order(1)]
        public void 진형_기병_100_대_검병_방진_100()
        {
            if (!Run("cavalry")) return;
            const int games = 5;
            var sb = new StringBuilder("\n## 1-2) 기병 100 정면 공격 → 검병 방진 100 (5판)\n\n| 공격 | 지킨 쪽 남음 | 공격 쪽 남음 | 걸린 시간 | 판별(지킨:공격) |\n|---|---|---|---|---|\n");
            foreach (var type in new[] { UnitCatalog.SwordCavalry, UnitCatalog.Lancer })
                foreach (var kind in new[] { FormationKind.Line, FormationKind.Wedge })
                {
                    var r = Enumerable.Range(0, games).Select(g => Fight(FormationKind.Box, kind, new float2(0, 28f), false, 100 + g, type)).ToList();
                    string line = $"| {type.Name} {(kind == FormationKind.Line ? "횡진" : "추행진")} | {r.Average(x => x.Def):0.#} | {r.Average(x => x.Atk):0.#} | {r.Average(x => x.Seconds):0.#}초 | " + string.Join(", ", r.Select(x => $"{x.Def}:{x.Atk}")) + " |";
                    sb.Append(line + "\n");
                    UnityEngine.Debug.Log($"[sim13] {line}");
                }
            Report.Append(sb);
            Write();
        }

        // ── 2) 보급망 ───────────────────────────────────────

        [UnityTest, Order(2), Timeout(6 * 60 * 60 * 1000)]
        public IEnumerator 보급망_AI_4팀_20분()
        {
            if (!Run("supply")) yield break;
            const int minutes = 20;
            int seeds = Seeds;
            var at = new[] { 5, 10, 15, 20 };
            // [분 인덱스][팀] 누적: 유닛, 보급 안, 굶주림 1단계, 2단계, 보급원, 이어진 저장소, 저장소
            var sum = new double[at.Length, 4, 7];
            int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            var watch = Stopwatch.StartNew();
            for (int seed = 0; seed < seeds; seed++)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = 2000 + seed, Teams = 4, UnitsPerTeam = 0, PlayerAi = true, RealGame = true, Economy = true });
                var field = session.Battlefield;
                for (int tick = 1; tick <= minutes * ticksPerMinute; tick++)
                {
                    session.Tick();
                    int idx = Array.IndexOf(at, tick / ticksPerMinute);
                    if (tick % ticksPerMinute == 0 && idx >= 0)
                        for (byte team = 0; team < 4; team++)
                        {
                            int n = 0, inSup = 0, s1 = 0, s2 = 0;
                            foreach (var u in field.Units())
                            {
                                if (u.Team != team) continue;
                                n++;
                                if (!u.Strategy.OutOfSupply) inSup++;
                                if (u.Strategy.StarvationStage == 1) s1++;
                                if (u.Strategy.StarvationStage == 2) s2++;
                            }
                            var sources = field.SupplySourcesOf(team);
                            int store = 0, linked = 0;
                            foreach (var b in field.BuildingsOf(team))
                            {
                                var info = field.BuildingOf(b);
                                if (!info.Complete || info.Kind != BuildingKind.Storehouse) continue;
                                store++;
                                var p = field.PositionOf(b);
                                if (sources.Any(s => math.distance(s.Position, p) < 0.1f)) linked++;
                            }
                            double[] v = { n, inSup, s1, s2, sources.Count, linked, store };
                            for (int k = 0; k < v.Length; k++) sum[idx, team, k] += v[k];
                        }
                    if (tick % TicksPerFrame == 0) yield return null;
                }
                UnityEngine.Debug.Log($"[sim13] 보급망 시드 {seed} 끝 ({watch.Elapsed.TotalSeconds:0}초)");
            }
            var sb = new StringBuilder($"\n## 2) 보급망 (실제 게임 모드 AI 4팀 20분, 시드 {seeds}판 평균)\n\n");
            sb.Append("보급 안 비율 = 보급 범위(사령부까지 이어진 보급망·주둔 요충지) 안 유닛 / 팀 전체 유닛(일꾼·정찰 포함).\n\n");
            sb.Append("| 분 | 팀 | 유닛 | 보급 안 비율 | 굶주림 1단계 | 굶주림 2단계 | 보급원 | 저장소(이어짐/전체) |\n|---|---|---|---|---|---|---|---|\n");
            for (int i = 0; i < at.Length; i++)
                for (int t = 0; t < 4; t++)
                {
                    double D(int k) => sum[i, t, k] / seeds;
                    sb.Append($"| {at[i]} | {t} | {D(0):0.#} | {(D(0) > 0 ? D(1) / D(0) * 100 : 0):0}% | {D(2):0.#} | {D(3):0.#} | {D(4):0.#} | {D(5):0.#}/{D(6):0.#} |\n");
                }
            Report.Append(sb);
            Write();
        }

        // ── 3) 승리·패배 ────────────────────────────────────

        [UnityTest, Order(3), Timeout(10 * 60 * 60 * 1000)]
        public IEnumerator 승리패배_AI_4팀_최대60분()
        {
            if (!Run("victory")) yield break;
            const int maxMinutes = 60;
            int seeds = Seeds;
            int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            var sb = new StringBuilder($"\n## 3) 승리·패배 (실제 게임 모드 AI 4팀, 최대 {maxMinutes}분, 시드 {seeds}판)\n\n");
            var watch = Stopwatch.StartNew();
            for (int seed = 0; seed < seeds; seed++)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = 3000 + seed, Teams = 4, UnitsPerTeam = 0, PlayerAi = true, RealGame = true, Economy = true });
                var field = session.Battlefield;
                var defeatAt = new float?[4];
                var watches = Enumerable.Range(0, 4).Select(t => new AttackWatch(field, (byte)t)).ToArray();
                int tick = 0;
                for (; tick < maxMinutes * ticksPerMinute && !field.GameOver; tick++)
                {
                    session.Tick();
                    foreach (var w in watches) w.Observe(tick + 1);
                    if (tick % 30 == 0)
                        for (byte t = 0; t < 4; t++)
                            if (defeatAt[t] == null && field.IsDefeated(t)) defeatAt[t] = tick * SimTime.TickSeconds;
                    if (tick % TicksPerFrame == 0) yield return null;
                }
                for (byte t = 0; t < 4; t++)
                    if (defeatAt[t] == null && field.IsDefeated(t)) defeatAt[t] = tick * SimTime.TickSeconds;
                float end = field.GameOver ? field.GameOverTime : tick * SimTime.TickSeconds;
                sb.Append($"### 판 {seed + 1} (시드 {3000 + seed}): {(field.GameOver ? $"끝 {Clock(end)}, 승자 {(field.Winner < 0 ? "없음(무승부)" : $"팀 {field.Winner}")}" : $"{maxMinutes}분 안에 안 끝남")}\n\n");
                sb.Append("| 팀 | 패배 시각 | 만든 병력 | 잃은 병력 | 모은 식량 | 끝날 때 건물 | 끝날 때 병력 |" + AttackWatch.Header + "\n|---|---|---|---|---|---|---|" + AttackWatch.Rule + "\n");
                for (byte t = 0; t < 4; t++)
                {
                    var e = field.EconomyOf(t);
                    int buildings = field.BuildingsOf(t).Count(b => field.BuildingOf(b).Complete);
                    sb.Append($"| {t} | {(defeatAt[t] is float d ? Clock(d) : "-")} | {e?.UnitsTrained ?? 0} | {e?.UnitsLost ?? 0} | {e?.Produced ?? 0:0} | {buildings} | {field.CountAlive(t)} |{watches[t].Cells()}\n");
                }
                sb.Append("\n");
                UnityEngine.Debug.Log($"[sim13] 승리 시드 {seed} 끝 {Clock(end)} ({watch.Elapsed.TotalSeconds:0}초)");
            }
            sb.Append(AttackWatch.Note);
            Report.Append(sb);
            Write();
        }
    }
}
