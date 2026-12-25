using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
    /// 측정용 (세션 6, 2026-12-24): 병영 연구(13-6 B)·부상 회복(13-4)·후퇴(13-16) 임시값이 적당한지 잰다. 평소에는 건너뛴다.
    /// 켜기: PJ1_GROWTH=1, PJ1_GROWTH_ONLY=research|games 로 하나만, 판 수 PJ1_GROWTH_SEEDS (기본 4). 결과: unity/Logs/growth.md
    /// </summary>
    public class GrowthMeasure
    {
        const int Minutes = 20;
        static readonly StringBuilder Report = new();

        static bool On(string part)
        {
            if (Environment.GetEnvironmentVariable("PJ1_GROWTH") != "1") return false;
            var only = Environment.GetEnvironmentVariable("PJ1_GROWTH_ONLY");
            return string.IsNullOrEmpty(only) || only == part;
        }

        static string F(double v, string format = "0.#") => v.ToString(format, CultureInfo.InvariantCulture);

        static void Write(string extra = "")
        {
            string path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "growth.md"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "# 병영 연구·부상 회복·후퇴 측정\n" + Report + extra);
        }

        // ── 1) 연구가 몇 명 값인지 ─────────────────────────

        /// <summary>연구한 100기(level) 대 연구 안 한 n기, 마주 보고 공격 이동. 남은 수 (연구한 쪽, 안 한 쪽).</summary>
        static (int A, int B) Fight(UnitType type, int level, int n, bool swap, int seed)
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            var rng = new System.Random(seed);
            float J() => (float)(rng.NextDouble() - 0.5) * 0.6f;
            byte strong = (byte)(swap ? 1 : 0);
            var sides = new[] { new List<Entity>(), new List<Entity>() };
            for (byte team = 0; team < 2; team++)
            {
                int count = team == strong ? 100 : n;
                float dir = team == 0 ? -1f : 1f;
                for (int i = 0; i < count; i++)
                {
                    var u = field.Spawn(type, team, new float2((i % 20 - 9.5f) * 1.3f + J(), dir * (25f + i / 20 * 1.3f) + J()), new float2(0, -dir));
                    sides[team].Add(u);
                    if (team != strong) continue;
                    var s = field.EntityManager.GetComponentData<UnitStrategy>(u);
                    s.Research = (byte)level;
                    field.EntityManager.SetComponentData(u, s);
                }
            }
            for (int t = 0; t < 2; t++) field.IssueAttackMove(sides[t], float2.zero);
            int max = (int)(240 / SimTime.TickSeconds);
            for (int t = 0; t < max && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; t++) field.Tick();
            return (field.CountAlive(strong), field.CountAlive((byte)(1 - strong)));
        }

        [UnityTest, Order(1), Timeout(2 * 60 * 60 * 1000)]
        public IEnumerator 연구가_몇_명_값인지()
        {
            if (!On("research")) yield break;
            Report.Append("\n## 1) 연구한 100기 대 연구 안 한 n기 (자리 바꿔 6판)\n\n| 병종 | 단계 | n | 연구한 쪽 승 | 연구한 쪽 남음 | 안 한 쪽 남음 |\n|---|---|---|---|---|---|\n");
            foreach (var type in new[] { UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.SwordCavalry })
                foreach (var (level, counts) in new[] { (0, new[] { 100 }), (1, new[] { 100, 110, 120 }), (2, new[] { 100, 115, 125, 135 }) })
                    foreach (int n in counts)
                    {
                        var r = new List<(int A, int B)>();
                        for (int g = 0; g < 6; g++) { r.Add(Fight(type, level, n, g % 2 == 1, 500 + g / 2)); yield return null; }
                        Report.Append($"| {type.Name} | {level} | {n} | {r.Count(x => x.A > x.B)}/6 | {F(r.Average(x => x.A))} | {F(r.Average(x => x.B))} |\n");
                        Write();
                    }
        }

        // ── 2) AI 게임에서 회복·후퇴·연구 ──────────────────

        sealed class RetreatCase
        {
            public byte Team;
            public int Start, Tick, Peak;
            public List<Entity> Units;
            public int Alive30 = -1, Alive60 = -1, InSupply60 = -1;
        }

        [UnityTest, Order(2), Timeout(8 * 60 * 60 * 1000)]
        public IEnumerator AI_게임에서_회복_후퇴_연구()
        {
            if (!On("games")) yield break;
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("PJ1_GROWTH_SEEDS"), out int v) && v > 0 ? v : 4;
            int perSecond = (int)math.round(1f / SimTime.TickSeconds), perMinute = perSecond * 60;
            var teams = new StringBuilder("| 시드 | 팀 | 끝(분) | 만든/잃은 병력 | 회복한 체력 | 회복에 쓴 식량 | 모은 식량 중 % | 다친 유닛 % | 다친 유닛 중 보급 밖 % | 보급 안·전투 중 % | 식량 0 % | 회복 중 % | 후퇴 | 연구 단계 | 첫 1단계(분, 병력) | 첫 2단계(분, 병력) |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
            var retreats = new StringBuilder("| 시드 | 팀 | 시각(분) | 최대 인원 | 후퇴 때 | 30초 뒤 생존 | 60초 뒤 생존 | 60초 뒤 보급 안 |\n|---|---|---|---|---|---|---|---|\n");
            for (int seed = 5000; seed < 5000 + seeds; seed++)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = 2, PlayerAi = true });
                var field = session.Battlefield;
                var last = new Dictionary<Entity, float>();
                var healed = new double[2];
                var army = new long[2]; var hurt = new long[2]; var outside = new long[2]; var fighting = new long[2]; var starved = new long[2]; var healing = new long[2];
                var first = new string[2, 2];
                var peaks = new Dictionary<(byte, int), int>();
                var ready = new Dictionary<(byte, int), int>();
                var cases = new List<RetreatCase>();
                int tick = 0;
                for (; tick < Minutes * perMinute && !field.GameOver; tick++)
                {
                    session.Tick();
                    for (byte t = 0; t < 2; t++)
                        foreach (var squad in field.SquadsOf(t).Squads)
                        {
                            var key = (t, squad.Index);
                            if (ready.TryGetValue(key, out int before) && squad.RetreatReadyTick > before)
                                cases.Add(new RetreatCase { Team = t, Tick = tick, Peak = peaks.TryGetValue(key, out int p) ? p : 0, Units = squad.Units.Where(field.IsAlive).ToList() });
                            ready[key] = squad.RetreatReadyTick;
                            peaks[key] = squad.PeakCount;
                        }
                    foreach (var c in cases)
                    {
                        int age = tick - c.Tick;
                        if (age == 0) c.Start = c.Units.Count;
                        if (age == 30 * perSecond) c.Alive30 = c.Units.Count(field.IsAlive);
                        if (age != 60 * perSecond) continue;
                        c.Alive60 = c.Units.Count(field.IsAlive);
                        c.InSupply60 = c.Units.Count(u => field.IsAlive(u) && !field.StrategyOf(u).OutOfSupply);
                    }
                    if (tick % perSecond == 0)
                    {
                        var now = new Dictionary<Entity, float>();
                        var counts = new int[2];
                        foreach (var u in field.Units())
                        {
                            if (u.Team > 1 || u.Stats.IsScout || TeamAi.IsWorker(u)) continue;
                            int t = u.Team;
                            float hp = field.HealthOf(u.Entity);
                            now[u.Entity] = hp;
                            counts[t]++;
                            army[t]++;
                            if (last.TryGetValue(u.Entity, out float old) && hp > old) healed[t] += hp - old;
                            if (hp >= u.Stats.MaxHp) continue;
                            hurt[t]++;
                            var combat = field.CombatOf(u.Entity);
                            if (u.Strategy.OutOfSupply) outside[t]++;
                            else if (math.min(combat.TimeSinceAttack, combat.TimeSinceHit) < EconomyRules.RecoveryRestSeconds) fighting[t]++;
                            else if (field.EconomyOf((byte)t).Food <= 0f) starved[t]++;
                            else healing[t]++;
                        }
                        last = now;
                        for (byte t = 0; t < 2; t++)
                            for (int level = 1; level <= 2; level++)
                                if (first[t, level - 1] == null && TroopResearch.Groups.Any(g => field.ResearchLevel(t, g) >= level))
                                    first[t, level - 1] = $"{F(tick / (double)perMinute)}, {counts[t]}";
                    }
                    if (tick % 600 == 0) yield return null;
                }
                for (byte t = 0; t < 2; t++)
                {
                    var e = field.EconomyOf(t);
                    double food = healed[t] * EconomyRules.RecoveryFoodPerHp;
                    string P(long part, long all) => all > 0 ? F(100.0 * part / all, "0") : "-";
                    teams.Append($"| {seed} | {t} | {F(tick / (double)perMinute)} | {e.UnitsTrained}/{e.UnitsLost} | {F(healed[t], "0")} | {F(food, "0")} | {F(e.Produced > 0 ? 100 * food / e.Produced : 0)} | {P(hurt[t], army[t])} | {P(outside[t], hurt[t])} | {P(fighting[t], hurt[t])} | {P(starved[t], hurt[t])} | {P(healing[t], hurt[t])} | {cases.Count(c => c.Team == t)} | "
                                 + string.Join("/", TroopResearch.Groups.Select(g => e.ResearchOf(g))) + $" | {first[t, 0] ?? "-"} | {first[t, 1] ?? "-"} |\n");
                }
                string N(int n) => n < 0 ? "-" : n.ToString();
                foreach (var c in cases)
                    retreats.Append($"| {seed} | {c.Team} | {F(c.Tick / (double)perMinute)} | {c.Peak} | {c.Start} | {N(c.Alive30)} | {N(c.Alive60)} | {N(c.InSupply60)} |\n");
                UnityEngine.Debug.Log($"[growth] 시드 {seed} 끝 {F(tick / (double)perMinute)}분, 후퇴 {cases.Count}번");
                Write($"\n## 2) AI 2팀, 최대 {Minutes}분 (보통 난이도)\n\n일꾼·정찰 제외, 1초마다 셈. 회복한 체력 = 1초 사이 늘어난 체력의 합. 연구 단계 = 보병/기병/궁병.\n\n{teams}\n### 후퇴 하나씩\n\n{retreats}");
            }
        }
    }
}
