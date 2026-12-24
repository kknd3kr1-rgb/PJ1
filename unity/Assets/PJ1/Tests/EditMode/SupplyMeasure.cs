using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 보급망(docs/game-design.md 13-2 B) 측정 (테스트 세션, 2026-12-23). 평소에는 아무것도 하지 않고 환경 변수 PJ1_SIMSUPPLY=1 일 때만 돈다.
    /// ① 성능: 4팀 × 2,000기, 팀당 보급 건물 수(사령부 + 저장소)를 바꿔 가며 보급 판정 틱(30틱마다)과 다른 틱의 시간 차, SupplySourcesOf 한 번 시간.
    /// ② AI 경기: AI 두 팀 실제 게임 <see cref="Minutes"/> 분 × 시드 PJ1_SIMSUPPLY_SEEDS 개(기본 3) — 분마다 보급원·끊긴 저장소·성·보급 밖 유닛·굶주림·식량.
    /// 결과: unity/Logs/supply-measure.md (+ 로그 "[supply]").
    /// 사용 (unity 폴더, bash): PJ1_SIMSUPPLY=1 unity test . --mode EditMode --filter SupplyMeasure
    /// </summary>
    public class SupplyMeasure
    {
        const int Minutes = 20;
        const int TicksPerFrame = 300;
        static readonly StringBuilder Report = new();

        static bool On => Environment.GetEnvironmentVariable("PJ1_SIMSUPPLY") == "1";

        static void Write()
        {
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "supply-measure.md"));
            File.WriteAllText(path, Report.ToString());
            UnityEngine.Debug.Log($"[supply] → {path}");
        }

        [Test, Order(1)]
        public void 성능_8000기_보급_판정()
        {
            if (!On) return;
            Report.Clear();
            Report.Append("# 보급망 측정 (테스트 세션)\n\n## ① 성능: 4팀 × 2,000기, 보급 판정(30틱마다) 비용\n\n");
            Report.Append("| 팀당 보급 건물 | 보급원(4팀 합) | 가장 느린 틱 중앙값 ms (위상) | 다른 틱 중앙값 ms | 차이 ms | 부대 정리 틱 차이 | 정찰 팀 틱 차이 | 보급 판정 틱 차이 | 시야 갱신 틱(위상 1) 차이 | SupplySourcesOf 1회 ms |\n|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (int perTeam in new[] { 1, 5, 20, 60 })
            {
                using var field = new Battlefield(new TerrainMap(400, 400, 2f));
                var quad = new[] { new float2(-200, -200), new float2(200, -200), new float2(-200, 200), new float2(200, 200) };
                for (byte t = 0; t < 4; t++)
                {
                    field.StartEconomy(t, 1_000_000f);
                    field.SpawnBuilding(BuildingKind.CommandCenter, t, quad[t]);
                    // 저장소: 사령부 둘레 격자 50m 간격 (반경 30+30 이 겹쳐 모두 이어짐)
                    int placed = 1;
                    for (int ring = 1; placed < perTeam; ring++)
                        for (int dx = -ring; dx <= ring && placed < perTeam; dx++)
                            for (int dy = -ring; dy <= ring && placed < perTeam; dy++)
                            {
                                if (math.max(math.abs(dx), math.abs(dy)) != ring) continue;
                                field.SpawnBuilding(BuildingKind.Storehouse, t, quad[t] + new float2(dx, dy) * 50f);
                                placed++;
                            }
                    // 유닛 2,000기: 사령부 둘레 2.5m 간격 정사각형 (절반쯤은 보급 범위 밖)
                    for (int i = 0; i < 2000; i++)
                        field.Spawn(UnitCatalog.Swordsman, t, quad[t] + new float2(i % 45 - 22, i / 45 - 22) * 2.5f, new float2(0, 1));
                }
                for (int i = 0; i < 60; i++) field.Tick();   // 워밍업

                // 30틱 위상마다 시간을 모아, 위상별 중앙값 중 가장 느린 위상 = 보급 판정 틱, 위상 중앙값들의 중앙값 = 보통 틱
                var phase = new List<double>[EconomyRules.SupplyIntervalTicks];
                for (int k = 0; k < phase.Length; k++) phase[k] = new List<double>();
                var sw = new Stopwatch();
                for (int i = 0; i < EconomyRules.SupplyIntervalTicks * 40; i++)
                {
                    int k = (field.TickNumber + 1) % EconomyRules.SupplyIntervalTicks;   // Tick() 이 번호를 먼저 올리므로, 이번에 돌 틱의 위상
                    sw.Restart();
                    field.Tick();
                    phase[k].Add(sw.Elapsed.TotalMilliseconds);
                }
                var meds = phase.Select(Median).ToList();
                double supplyMed = meds.Max(), otherMed = Median(meds);
                int slowest = meds.IndexOf(supplyMed);
                // 부대 정리·정찰 팀·보급 판정은 서로 다른 위상 (EconomyRules.SquadPhase 등)
                double squadDiff = meds[EconomyRules.SquadPhase] - otherMed, scoutDiff = meds[EconomyRules.ScoutTeamPhase] - otherMed, supplyDiff = meds[EconomyRules.SupplyPhase] - otherMed;

                int sources = 0;
                sw.Restart();
                for (byte t = 0; t < 4; t++) sources += field.SupplySourcesOf(t).Count;
                double sourcesMs = sw.Elapsed.TotalMilliseconds / 4;

                string line = $"| {perTeam} | {sources} | {supplyMed:F2} ({slowest}) | {otherMed:F2} | {supplyMed - otherMed:F2} | {squadDiff:F2} | {scoutDiff:F2} | {supplyDiff:F2} | {meds[1] - otherMed:F2} | {sourcesMs:F3} |";
                Report.Append(line + "\n");
                UnityEngine.Debug.Log($"[supply] {line}");
            }
            Report.Append("\n보급 틱 = 30틱 위상별 중앙값 중 가장 느린 위상, 다른 틱 = 위상 중앙값들의 중앙값 (40주기). 2026-12-23 부터 부대 정리(위상 3)·정찰 팀(9)·보급 판정(15)을 서로 다른 틱에 돌린다 — 세 열이 각 일의 비용, \"차이\" 는 가장 느린 위상의 튐. 경제 갱신 등 다른 주기 일이 같은 위상에 겹치면 그만큼 더해진다.\n");
            Write();
        }

        static double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? 0 : s[s.Count / 2]; }

        static readonly string[] Columns = { "식량", "전투 병력", "일꾼", "저장소", "이어진 저장소", "성", "이어진 성", "보급원", "보급 밖 유닛", "굶주림",
            "보급 밖 전투 병력", "보급 밖 부대→보급 반경 끝 m", "전선 저장소 누적", "저장소 상한 도달(0~1)", "공격 이동 중 병력", "표적 있는 병력", "보급 수레",
            "가운데는 보급 안인 부대의 밖 병력", "주둔 부대의 밖 병력", "나무", "돌", "수레 때 아껴 둔 나무", "수레 때 아껴 둔 돌", "AI 판단 횟수",
            "수레: 필요 없음", "수레: 충분", "수레: 만드는 중", "수레: 식량 모자람", "수레: 나무 모자람", "수레: 돌 모자람", "수레: 만들 건물 없음",
            "수레: 주문함", "수레: 보급원 없음", "수레: 거절됨",
            "밖 부대 수(8기 이상)", "그중 수레 붙은 부대", "밖 부대 병력", "수레 붙은 밖 병력", "수레 붙은 부대의 굶주림", "밖 부대 식량", "밖 부대 식량 한도", "수레가 나른 식량 누적" };   // 수레 열은 누적, 순서 = TeamAi.CartStop

        [UnityTest, Order(2), Timeout(4 * 60 * 60 * 1000)]
        public IEnumerator AI_경기_보급망()
        {
            if (!On) yield break;
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMSUPPLY_SEEDS"), out var sv) && sv > 0 ? sv : 3;
            var rows = new List<float[]>[Minutes];
            var names = new List<string>[Minutes];   // rows 와 같은 순서의 "판·팀"
            for (int m = 0; m < Minutes; m++) { rows[m] = new List<float[]>(); names[m] = new List<string>(); }
            var ends = new List<string>();
            var watch = Stopwatch.StartNew();
            int maxDisconnected = 0;
            float firstDisconnected = -1;

            for (int seed = 0; seed < seeds; seed++)
            {
                var options = new PlaySession.Options { Seed = 1000 + seed, Teams = 2, UnitsPerTeam = 0, PlayerAi = true, RealGame = true, Economy = true };
                using var session = new PlaySession(options);
                var field = session.Battlefield;
                int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
                var loads = new Dictionary<Unity.Entities.Entity, float>();
                var delivered = new float[2];
                for (int tick = 1; tick <= Minutes * ticksPerMinute; tick++)
                {
                    session.Tick();
                    if (tick % SupplyCartRules.IntervalTicks == 0)   // 수레 짐이 줄어든 만큼 = 부대에 나른 식량 (수레 갱신 주기마다 본다)
                        for (byte team = 0; team < 2; team++)
                            foreach (var cart in field.SupplyCartsOf(team))
                            {
                                float load = field.CartLoad(cart);
                                if (loads.TryGetValue(cart, out var before) && load < before) delivered[team] += before - load;
                                loads[cart] = load;
                            }
                    if (tick % ticksPerMinute == 0)
                    {
                        int m = tick / ticksPerMinute - 1;
                        for (byte team = 0; team < 2; team++)
                        {
                            var row = Snapshot(field, team, session.Ais.FirstOrDefault(a => a.Team == team), delivered[team]);
                            rows[m].Add(row);
                            names[m].Add($"{seed}·{team}");
                            int disc = (int)(row[3] - row[4]);
                            if (disc > maxDisconnected) maxDisconnected = disc;
                            if (disc > 0 && firstDisconnected < 0) firstDisconnected = tick * SimTime.TickSeconds;
                        }
                    }
                    if (tick % TicksPerFrame == 0) yield return null;
                    if (session.TeamsAlive < 2)
                    {
                        // 끝난 판은 그 뒤 평균에서 뺀다 (2026-12-24 전에는 마지막 값으로 채웠다)
                        ends.Add($"판 {seed}: {tick * SimTime.TickSeconds / 60f:0.0}분");
                        break;
                    }
                }
                UnityEngine.Debug.Log($"[supply] 시드 {seed} 끝 ({watch.Elapsed.TotalSeconds:0}초)");
            }

            Report.Append($"\n## ② AI 경기 (AI 두 팀, 사령부·일꾼 4·정찰 2팀 시작, 시드 {seeds}개 × 2팀 평균)\n\n");
            Report.Append("| 분 | " + string.Join(" | ", Columns) + " |\n|" + string.Concat(Enumerable.Repeat("---|", Columns.Length + 1)) + "\n");
            foreach (int m in new[] { 2, 4, 6, 8, 10, 12, 15, 20 })
            {
                if (m > Minutes || rows[m - 1].Count == 0) continue;
                Report.Append($"| {m} | ");
                for (int c = 0; c < Columns.Length; c++) {
                    var known = rows[m - 1].Select(r => r[c]).Where(v => !float.IsNaN(v)).ToList();   // NaN = 그 팀에 해당 없음
                    Report.Append(known.Count == 0 ? "- | " : $"{known.Average():0.##} | ");
                }
                Report.Append("\n");
            }
            Report.Append($"\n일찍 끝난 판 (그 뒤 평균에서 뺌): {(ends.Count == 0 ? "없음" : string.Join(", ", ends))}.\n");
            Report.Append($"\n끊긴 저장소: 한 팀 최대 {maxDisconnected}개, 처음 나온 때 {(firstDisconnected < 0 ? "없음" : $"{(int)(firstDisconnected / 60)}:{(int)(firstDisconnected % 60):00}")}.\n");
            Report.Append($"\n10·15·20분 팀별 (시드·팀 순서):\n\n| 분 | 판·팀 | " + string.Join(" | ", Columns) + " |\n|" + string.Concat(Enumerable.Repeat("---|", Columns.Length + 2)) + "\n");
            foreach (int m in new[] { 10, 15, 20 })
                for (int i = 0; m <= Minutes && i < rows[m - 1].Count; i++)
                    Report.Append($"| {m} | {names[m - 1][i]} | " + string.Join(" | ", rows[m - 1][i].Select(v => float.IsNaN(v) ? "-" : $"{v:0.#}")) + " |\n");
            UnityEngine.Debug.Log($"[supply] 끊긴 저장소 최대 {maxDisconnected}, 처음 {firstDisconnected}초");
            Write();
        }

        static float[] Snapshot(Battlefield field, byte team, TeamAi ai, float delivered)
        {
            var e = field.EconomyOf(team);
            int workers = 0, army = 0, starving = 0, armyOut = 0, attackMove = 0, targeting = 0;
            foreach (var u in field.Units())
            {
                if (u.Team != team) continue;
                if (u.Core.TypeId == UnitCatalog.Worker.Id) workers++;
                else if (!u.Stats.IsScout && !field.IsSupplyCart(u.Entity))
                {
                    army++;
                    if (u.Strategy.OutOfSupply) armyOut++;
                    if (u.Order.Kind == OrderKind.AttackMove) attackMove++;
                    if (u.Combat.Target != Unity.Entities.Entity.Null) targeting++;
                }
                if (u.Strategy.Starving) starving++;
            }
            var sources = field.SupplySourcesOf(team);
            bool Linked(float2 p) => sources.Any(s => math.distance(s.Position, p) < 0.1f);
            int storeAll = 0, store = 0, storeLinked = 0, forts = 0, fortsLinked = 0;
            foreach (var b in field.BuildingsOf(team))
            {
                var info = field.BuildingOf(b);
                if (info.Kind == BuildingKind.Storehouse) storeAll++;
                if (!info.Complete) continue;
                var p = field.PositionOf(b);
                if (info.Kind == BuildingKind.Storehouse) { store++; if (Linked(p)) storeLinked++; }
                else if (EconomyRules.IsFort(info.Kind)) { forts++; if (Linked(p)) fortsLinked++; }
            }
            // 보급 밖 부대(가운데 기준, 요충지 주둔 제외 — TeamAi.ArmyOutOfSupply 와 같은 기준)에서 가장 가까운 보급 반경 끝까지, 병력 수 가중 평균
            float gapSum = 0;
            int gapCount = 0, insideOut = 0, heldOut = 0;
            var cartSquads = new HashSet<int>(field.SupplyCartsOf(team).Select(c => field.CartSquad(c)).Where(i => i.HasValue).Select(i => i.Value));
            int outSquads = 0, outUnits = 0, cartedSquads = 0, cartedUnits = 0, cartedStarving = 0;
            float outFood = 0, outFoodCapacity = 0;
            foreach (var squad in field.SquadsOf(team).Squads)
            {
                if (sources.Count == 0 || !(field.SquadCenter(squad) is float2 center)) continue;
                float gap = sources.Min(s => math.distance(s.Position, center) - s.Radius);
                int outs = squad.Units.Count(u => field.IsAlive(u) && field.StrategyOf(u).OutOfSupply);
                if (gap <= 0) { insideOut += outs; continue; }
                if (squad.Units.Any(u => field.IsAlive(u) && field.StrategyOf(u).HeldPoint >= 0)) { heldOut += outs; continue; }
                gapSum += gap * squad.Count;
                gapCount += squad.Count;
                if (squad.Count < TeamAi.CartMinSquad) continue;   // 수레를 붙이는 기준과 같게 (TeamAi.SquadsBeyondSupply)
                outSquads++;
                outUnits += squad.Count;
                outFood += squad.Food;
                outFoodCapacity += squad.FoodCapacity;
                if (!cartSquads.Contains(squad.Index)) continue;
                cartedSquads++;
                cartedUnits += squad.Count;
                cartedStarving += squad.Units.Count(u => field.IsAlive(u) && field.StrategyOf(u).Starving);
            }
            var row = new List<float> { e?.Food ?? 0, army, workers, store, storeLinked, forts, fortsLinked, sources.Count, e?.OutOfSupplyUnits ?? 0, starving,
                armyOut, gapCount == 0 ? float.NaN : gapSum / gapCount, ai?.FrontStorehousesPlaced ?? 0,
                storeAll >= TeamAi.MaxAllStorehouses ? 1 : 0, attackMove, targeting, field.SupplyCartsOf(team).Count,
                insideOut, heldOut, e?.Wood ?? 0, e?.Stone ?? 0, ai?.LastCartWoodKept ?? 0, ai?.LastCartStoneKept ?? 0, ai?.Thinks ?? 0 };
            for (int i = 0; i < Enum.GetValues(typeof(TeamAi.CartStop)).Length; i++) row.Add(ai?.CartStops[i] ?? 0);
            row.AddRange(new float[] { outSquads, cartedSquads, outUnits, cartedUnits, cartedStarving, outFood, outFoodCapacity, delivered });
            Assert.That(row.Count, Is.EqualTo(Columns.Length));
            return row.ToArray();
        }
    }
}
