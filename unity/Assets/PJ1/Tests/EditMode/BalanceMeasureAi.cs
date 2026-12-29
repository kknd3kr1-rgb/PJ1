using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 밸런스 측정: AI 난이도 맞대결 (평소에는 건너뜀). 실제 게임 모드 AI 2팀, 최대 <see cref="Minutes"/> 분.
    /// 난이도 쌍마다 시드 N 개를 자리를 바꿔 두 번씩 돌려 승패와 보급·후퇴·연구 횟수를 센다.
    /// 켜기: PJ1_SIMAI=1, 시드 수 PJ1_SIMAI_SEEDS (기본 3). 결과: unity/Logs/balance-ai.md (한 판 끝날 때마다 다시 씀)
    /// </summary>
    public class BalanceMeasureAi
    {
        static int Minutes => int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMAI_MINUTES"), out int m) && m > 0 ? m : 30;
        const int TicksPerFrame = 600;

        /// <summary>규칙대로일 때 수비대 최대 수 (요충지 20기 × 3 + 저장소 8기 × 2 = 76).</summary>
        const int GuardLimit = TeamAi.GarrisonSize * TeamAi.MaxGarrisons + TeamAi.FrontGuardSize * TeamAi.GuardedStorehouses;

        static readonly (AiDifficulty A, AiDifficulty B)[] Pairs =
        {
            (AiDifficulty.Easy, AiDifficulty.Normal), (AiDifficulty.Normal, AiDifficulty.Hard), (AiDifficulty.Easy, AiDifficulty.Hard),
        };

        static string Name(AiDifficulty d) => d switch { AiDifficulty.Easy => "쉬움", AiDifficulty.Hard => "어려움", _ => "보통" };

        [UnityTest, Timeout(8 * 60 * 60 * 1000)]
        public IEnumerator 난이도_맞대결()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMAI") != "1") yield break;
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMAI_SEEDS"), out int v) && v > 0 ? v : 3;
            int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            var games = new StringBuilder("| 시드 | 자리 | 팀 | 난이도 | 결과 | 끝난 때 | 만든 병력 | 잃은 병력 | 남은 병력 | 보급 밖 % (평균) | 전선 저장소 | 후퇴 | 연구 단계 | 연구 몫 나무/돌 (평균) | 우회 | 전진 멈춤 | 전진 포기 | 앞 정찰 | 전선 수비 | 끝날 때 기병 % | 본진 방어 | 적 모름 % | 전투 병력 5/10분 | 밭·벌목장·채석장·병영 (5분) | (10분) | 끝날 때 병력: 싸움/공격 이동/주둔/편입 대기/서 있음 | 부대 수 (평균 인원) | 기마병영 완성 (분) | 뽑은 기병 | 가진 돌 10/20분/끝 | 수비대 최대 | 수비대 76기 넘은 분 | 후퇴에 딸려 간 수비대 |" + AttackWatch.Header + SupplyWatch.Header + ShortageWatch.Header + RecoveryWatch.Header + TerrainWatch.Header + FortWatch.Header + "\n"
                                          + "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|" + AttackWatch.Rule + SupplyWatch.Rule + ShortageWatch.Rule + RecoveryWatch.Rule + TerrainWatch.Rule + FortWatch.Rule + "\n");
            var summary = new StringBuilder("| 쌍 | 앞쪽 승 | 뒤쪽 승 | 안 끝남 | 평균 시간(분) |\n|---|---|---|---|---|\n");
            var flow = new StringBuilder(ArmyTimeline.Title);   // 5분마다의 흐름 (ArmyTimeline.cs)
            // PJ1_SIMAI_PAIR=0·1·2 이면 그 쌍 하나만 돈다 (없으면 세 쌍 모두)
            var pairs = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMAI_PAIR"), out int only) && only >= 0 && only < Pairs.Length ? new[] { Pairs[only] } : Pairs;
            foreach (var (a, b) in pairs)
            {
                int winA = 0, winB = 0, open = 0;
                double minutes = 0;
                for (int g = 0; g < seeds * 2; g++)
                {
                    bool swap = g % 2 == 1;   // 같은 시드에서 자리만 바꾼다
                    int seed = 4000 + g / 2;
                    var kinds = swap ? new[] { b, a } : new[] { a, b };
                    using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = 2, PlayerAi = true, Difficulties = kinds });
                    var field = session.Battlefield;
                    var outShare = new double[2];
                    var samples = new int[2];
                    var held = new double[2, 2];   // 연구 몫으로 묶인 나무·돌 합 (1분마다)
                    int heldSamples = 0;
                    var blind = new int[2];   // 아는 적이 하나도 없던 횟수 (1분마다)
                    var early = new[,] { { "-", "-" }, { "-", "-" } };
                    var built = new[,] { { "-", "-" }, { "-", "-" } };
                    // 기마병영 (2026-12-26): 처음 완성된 때, 뽑은 기병 수 (정찰 병종·시작 병력 빼고, 5초마다 새로 보인 것), 가진 돌
                    var stableAt = new[] { "-", "-" };
                    var stone = new[,] { { "-", "-" }, { "-", "-" } };
                    var riders = new[] { 0, 0 };
                    var seenRiders = new HashSet<Unity.Entities.Entity>(field.Units().Where(u => u.Stats.Mounted).Select(u => u.Entity));
                    // 수비대 (2026-12-26, 필요한 수만 떼어 보내기 확인): 주둔 표시가 있는 병력 수(1분마다)와, 주둔하다 부대 후퇴에 딸려 간 수(5초마다)
                    int[] guardsMax = { 0, 0 }, guardsOver = { 0, 0 }, guardsPulled = { 0, 0 };
                    var guarding = new HashSet<Unity.Entities.Entity>();
                    void WatchGuards()
                    {
                        var now = new HashSet<Unity.Entities.Entity>();
                        foreach (var u in field.Units())
                        {
                            if (u.Team > 1) continue;
                            if (u.Order.Retreating) { if (guarding.Contains(u.Entity)) guardsPulled[u.Team]++; }   // 한 번 센 유닛은 다음부터 빠진다
                            else if (u.Strategy.HasGarrison) now.Add(u.Entity);
                        }
                        guarding = now;
                    }
                    int stableTicks = ticksPerMinute / 12;
                    void WatchStable(int now)
                    {
                        for (byte t = 0; t < 2; t++)
                            if (stableAt[t] == "-" && field.CountBuildings(t, BuildingKind.Stable, completeOnly: true) > 0)
                                stableAt[t] = (now / (double)ticksPerMinute).ToString("0.0", CultureInfo.InvariantCulture);
                        foreach (var u in field.Units())
                            if (u.Stats.Mounted && !u.Stats.IsScout && u.Team < 2 && seenRiders.Add(u.Entity)) riders[u.Team]++;
                    }
                    var watches = new[] { new AttackWatch(field, 0), new AttackWatch(field, 1) };
                    var recovery = new[] { new RecoveryWatch(field, 0), new RecoveryWatch(field, 1) };   // 부상 회복·후퇴 (RecoveryWatch.cs)
                    foreach (var w in recovery) w.Observe(0);
                    var supply = new[] { 0, 1 }.Select(t => session.Ais.First(x => x.Team == t)).Select(x => new SupplyWatch(field, x.Team, () => x.SentryUnits)).ToArray();   // 주둔 자리·보급 밖 (SupplyWatch.cs)
                    var shortage = new[] { 0, 1 }.Select(t => new ShortageWatch(field, session.Ais.First(x => x.Team == t))).ToArray();
                    var forts = new[] { 0, 1 }.Select(t => new FortWatch(field, session.Ais.First(x => x.Team == t))).ToArray();   // 가진 식량·나무, 산성 값 모으기 (FortWatch.cs)   // 나무·돌 모자란 판단 (ShortageWatch.cs)
                    var timeline = new ArmyTimeline(field, $"{seed} | {(swap ? "바꿈" : "그대로")}", kinds.Select(Name).ToArray());
                    int tick = 0;
                    for (; tick < Minutes * ticksPerMinute && !field.GameOver; tick++)
                    {
                        foreach (var w in shortage) w.BeforeTick();
                        session.Tick();
                        foreach (var w in watches) w.Observe(tick + 1);
                        foreach (var w in recovery) w.Observe(tick + 1);
                        foreach (var w in supply) w.Observe(tick + 1);
                        foreach (var w in forts) w.Observe(tick + 1, ticksPerMinute);
                        timeline.Observe(tick + 1);
                        if ((tick + 1) % stableTicks == 0)
                        {
                            WatchStable(tick + 1);
                            WatchGuards();
                        }
                        int stoneAt = tick + 1 == 10 * ticksPerMinute ? 0 : tick + 1 == 20 * ticksPerMinute ? 1 : -1;
                        if (stoneAt >= 0)
                            for (byte t = 0; t < 2; t++) stone[t, stoneAt] = field.EconomyOf(t).Stone.ToString("0", CultureInfo.InvariantCulture);
                        if (tick % ticksPerMinute == 0)   // 1분마다 전투 병력의 보급 밖 비율
                        {
                            heldSamples++;
                            foreach (var x in session.Ais)
                            {
                                held[x.Team, 0] += x.ResearchWoodHeld;
                                held[x.Team, 1] += x.ResearchStoneHeld;
                            }
                            var army = new int[2];
                            var outside = new int[2];
                            var posted = new int[2];
                            foreach (var u in field.Units())
                            {
                                if (u.Stats.IsScout || TeamAi.IsWorker(u)) continue;
                                army[u.Team]++;
                                if (u.Strategy.HasGarrison) posted[u.Team]++;
                                if (u.Strategy.OutOfSupply) outside[u.Team]++;
                            }
                            for (int t = 0; t < 2; t++)
                            {
                                guardsMax[t] = Math.Max(guardsMax[t], posted[t]);
                                if (posted[t] > GuardLimit) guardsOver[t]++;
                            }
                            foreach (var x in session.Ais) if (x.KnownEnemyGroups == 0) blind[x.Team]++;
                            int at = tick == 5 * ticksPerMinute ? 0 : tick == 10 * ticksPerMinute ? 1 : -1;
                            if (at >= 0)
                                for (byte t = 0; t < 2; t++)
                                {
                                    early[t, at] = army[t].ToString();
                                    built[t, at] = string.Join("·", new[] { BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Quarry, BuildingKind.Barracks }
                                        .Select(k => field.CountBuildings(t, k, completeOnly: true)));
                                }
                            for (int t = 0; t < 2; t++)
                                if (army[t] > 0) { outShare[t] += 100.0 * outside[t] / army[t]; samples[t]++; }
                        }
                        if (tick % TicksPerFrame == 0) yield return null;
                    }
                    WatchStable(tick);
                    flow.Append(timeline.Finish(tick));
                    double end = tick / (double)ticksPerMinute;
                    minutes += end;
                    if (!field.GameOver || field.Winner < 0) open++;
                    else if (kinds[field.Winner] == a) winA++;
                    else winB++;
                    for (byte t = 0; t < 2; t++)
                    {
                        var e = field.EconomyOf(t);
                        var ai = session.Ais.First(x => x.Team == t);
                        string result = !field.GameOver ? "안 끝남" : field.Winner == t ? "승" : field.Winner < 0 ? "무" : "패";
                        var alive = field.Units().Where(u => u.Team == t && !u.Stats.IsScout && !TeamAi.IsWorker(u)).ToList();
                        double cavalry = 100.0 * alive.Count(u => u.Stats.Mounted) / Math.Max(1, alive.Count);
                        // 이긴 쪽도 판을 못 끝내는 까닭 (2026-12-26): 끝날 때 전투 병력이 무엇을 하고 있었는지
                        var where = new int[5];
                        var squads = field.SquadsOf(t);
                        foreach (var u in alive)
                            where[u.Combat.Target != Unity.Entities.Entity.Null ? 0 : u.Strategy.HasGarrison ? 2 : u.Order.Kind == OrderKind.AttackMove ? 1 : squads.SquadOf(u.Entity) == null ? 3 : 4]++;
                        var sizes = squads.Squads.Where(s => s.Count > 0).Select(s => s.Count).ToList();
                        string standing = $"{string.Join("/", where)} | {sizes.Count} ({(sizes.Count == 0 ? 0 : sizes.Average()):0})";
                        string research = string.Join("/", TroopResearch.Groups.Select(r => e.ResearchOf(r)));
                        games.Append(string.Format(CultureInfo.InvariantCulture,
                            "| {0} | {1} | {2} | {3} | {4} | {5:0.0} | {6} | {7} | {8} | {9:0} | {10} | {11} | {12} | {13:0}/{14:0} | {15} |{16}\n",
                            seed, swap ? "바꿈" : "그대로", t, Name(kinds[t]), result, end, e.UnitsTrained, e.UnitsLost, field.CountAlive(t),
                            samples[t] > 0 ? outShare[t] / samples[t] : 0, ai.FrontStorehousesPlaced, ai.RetreatsIssued, research,
                            held[t, 0] / Math.Max(1, heldSamples), held[t, 1] / Math.Max(1, heldSamples), ai.FlanksIssued, $" {ai.AdvanceHolds} | {ai.AdvanceGiveUps} | {ai.ForwardScoutsSent} | {ai.FrontGuardsSent} | {cavalry:0} | {ai.HomeDefendersSent} | {100.0 * blind[t] / Math.Max(1, heldSamples):0} | {early[t, 0]}/{early[t, 1]} | {built[t, 0]} | {built[t, 1]} | {standing} | {stableAt[t]} | {riders[t]} | {stone[t, 0]}/{stone[t, 1]}/{e.Stone:0} | {guardsMax[t]} | {guardsOver[t]} | {guardsPulled[t]} |{watches[t].Cells()}{supply[t].Cells(ai.SentriesSent)}{shortage[t].Cells()}{recovery[t].Cells()}{TerrainWatch.Cells(field, t, ai.HighHolds)}{forts[t].Cells()}"));
                    }
                    UnityEngine.Debug.Log($"[simai] {Name(a)} 대 {Name(b)} 시드 {seed}{(swap ? " 바꿈" : "")} 끝 {end:0.0}분 승자 {field.Winner}");
                    Write(seeds, summary, games, flow);
                }
                summary.Append(string.Format(CultureInfo.InvariantCulture, "| {0} 대 {1} | {2} | {3} | {4} | {5:0.0} |\n", Name(a), Name(b), winA, winB, open, minutes / (seeds * 2)));
                Write(seeds, summary, games, flow);
            }
        }

        static void Write(int seeds, StringBuilder summary, StringBuilder games, StringBuilder flow)
        {
            string path = Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "balance-ai.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, $"# AI 난이도 맞대결 (AI 2팀, 최대 {Minutes}분, 시드 {seeds}개 × 자리 바꿈)\n\n{summary}\n## 판별\n\n연구 단계 = 보병/기병/궁병. {AttackWatch.Note}\n{SupplyWatch.Note}\n{ShortageWatch.Note}\n{RecoveryWatch.Note}\n{TerrainWatch.Note}{FortWatch.Note}{games}\n{flow}");
        }
    }
}
