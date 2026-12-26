using System;
using System.Collections;
using System.Collections.Generic;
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
    /// 진단 (코딩 세션, 2026-12-26): AI 가 10분에 병력이 적은 까닭이 못 뽑은 것인지 잃은 것인지, 잃었다면 어디서인지 센다. 평소에는 건너뛴다.
    /// 켜기: PJ1_EARLYARMY=1, 시드 PJ1_EARLYARMY_SEEDS (쉼표, 기본 4000,4001,4002). AI 2팀, 앞 12분. 결과: unity/Logs/early-army.md
    /// </summary>
    public class EarlyArmyDiagnose
    {
        const int Minutes = 12;
        const float BaseRadius = 120f;

        static readonly AiDifficulty[][] Pairs =
        {
            new[] { AiDifficulty.Normal, AiDifficulty.Hard }, new[] { AiDifficulty.Hard, AiDifficulty.Normal }, new[] { AiDifficulty.Normal, AiDifficulty.Normal },
        };

        [UnityTest, Timeout(60 * 60 * 1000)]
        public IEnumerator 초반_병력_진단()
        {
            if (Environment.GetEnvironmentVariable("PJ1_EARLYARMY") != "1") yield break;
            var seeds = (Environment.GetEnvironmentVariable("PJ1_EARLYARMY_SEEDS") ?? "4000,4001,4002").Split(',').Select(int.Parse).ToArray();
            int perSecond = (int)math.round(1f / SimTime.TickSeconds);
            var sb = new StringBuilder($"# 초반 병력 진단 (AI 2팀, 앞 {Minutes}분)\n\n전투 병력만 셈(정찰대·일꾼·보급 수레·공성 병기 제외). 잃은 곳 = 사라지기 1초 안의 자리: 적 사령부 {BaseRadius:0}m 안/우리 사령부 {BaseRadius:0}m 안/그 밖. "
                                       + $"첫 진입 = 병력이 처음 적 사령부 {BaseRadius:0}m 안에 든 때(시각, 든 수, 그때 우리 전체 대 적 전체, 적 사령부 {BaseRadius:0}m 안의 적). 아는 적 = 그 분에 AI 가 노릴 적 무리 수.\n");
            foreach (int seed in seeds)
                foreach (var kinds in Pairs)
                {
                    using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = 2, PlayerAi = true, Difficulties = kinds });
                    var field = session.Battlefield;
                    var last = new[] { new Dictionary<Entity, float2>(), new Dictionary<Entity, float2>() };
                    var lost = new int[2, 3];
                    var entered = new string[2];
                    var firstKnown = new[] { -1f, -1f };
                    var seen = new[] { new HashSet<Entity>(), new HashSet<Entity>() };
                    sb.Append($"\n## 시드 {seed}, 자리 0 {kinds[0]} 대 자리 1 {kinds[1]}\n\n| 분 | 자리 | 나온 병력 누적 | 살아 있음 | 잃은 곳 누적 (적 본진/우리 본진/그 밖) | 적 본진 안 | 우리 본진 안 | 그 밖 | 아는 적 | 식량/나무/돌 |\n|---|---|---|---|---|---|---|---|---|---|\n");
                    for (int tick = 1; tick <= Minutes * 60 * perSecond && !field.GameOver; tick++)
                    {
                        session.Tick();
                        if (tick % 600 == 0) yield return null;
                        if (tick % perSecond != 0) continue;
                        float minute = tick / (60f * perSecond);
                        var now = new[] { new Dictionary<Entity, float2>(), new Dictionary<Entity, float2>() };
                        foreach (var u in field.Units())
                            if (!u.Stats.IsScout && !TeamAi.IsWorker(u)) now[u.Team][u.Entity] = u.Position;
                        int Place(byte t, float2 p) => math.distance(p, session.StartOf((byte)(1 - t))) <= BaseRadius ? 0 : math.distance(p, session.StartOf(t)) <= BaseRadius ? 1 : 2;
                        for (byte t = 0; t < 2; t++)
                        {
                            foreach (var kv in last[t]) if (!now[t].ContainsKey(kv.Key)) lost[t, Place(t, kv.Value)]++;
                            foreach (var e in now[t].Keys) seen[t].Add(e);
                            last[t] = now[t];
                        }
                        for (byte t = 0; t < 2; t++)
                        {
                            var ai = session.Ais.First(a => a.Team == t);
                            if (firstKnown[t] < 0f && ai.KnownEnemyGroups > 0) firstKnown[t] = minute;
                            var at = new int[3];
                            foreach (var p in now[t].Values) at[Place(t, p)]++;
                            if (entered[t] == null && at[0] > 0)
                                entered[t] = $"{minute:0.0}분 {at[0]}기, 전체 {now[t].Count} 대 {now[1 - t].Count}, 지키는 적 {now[1 - t].Values.Count(p => Place((byte)(1 - t), p) == 1)}";
                            if (tick % (60 * perSecond) != 0) continue;
                            var eco = field.EconomyOf(t);
                            sb.Append($"| {minute:0} | {t} | {seen[t].Count} | {now[t].Count} | {lost[t, 0]}/{lost[t, 1]}/{lost[t, 2]} | {at[0]} | {at[1]} | {at[2]} | {ai.KnownEnemyGroups} | {eco.Food:0}/{eco.Wood:0}/{eco.Stone:0} |\n");
                        }
                    }
                    for (int t = 0; t < 2; t++) sb.Append($"\n- 자리 {t}: 적을 처음 안 때 {(firstKnown[t] < 0f ? "없음" : $"{firstKnown[t]:0.0}분")}, 첫 진입 {entered[t] ?? "없음"}");
                    sb.Append(field.GameOver ? $"\n- 끝 {field.GameOverTime / 60f:0.0}분, 승자 자리 {field.Winner}\n" : $"\n- {Minutes}분까지 안 끝남\n");
                    File.WriteAllText(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "early-army.md"), sb.ToString());
                }
        }
    }
}
