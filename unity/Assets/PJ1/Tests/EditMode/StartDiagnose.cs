using System;
using System.Collections;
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
    /// 진단 (테스트 세션, 2026-12-24): AI 가 어떤 맵·자리에서 병력을 거의 못 만드는 까닭을 찾는다. 평소에는 건너뛴다.
    /// 켜기: PJ1_SIMSTART=1, 시드 PJ1_SIMSTART_SEEDS (쉼표, 기본 4000,1001,1005,1000). AI 2팀, 앞 10분. 결과: unity/Logs/start-diagnose.md
    /// </summary>
    public class StartDiagnose
    {
        const int Minutes = 10;

        [UnityTest, Timeout(60 * 60 * 1000)]
        public IEnumerator 시작_자리_진단()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMSTART") != "1") yield break;
            var seeds = (Environment.GetEnvironmentVariable("PJ1_SIMSTART_SEEDS") ?? "4000,1001,1005,1000").Split(',').Select(int.Parse).ToArray();
            int perMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            var sb = new StringBuilder($"# 시작 자리 진단 (AI 2팀 보통, 앞 {Minutes}분)\n");
            foreach (int seed in seeds)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = 2, PlayerAi = true });
                var field = session.Battlefield;
                sb.Append($"\n## 시드 {seed}\n\n");
                var homes = new float2[2];
                for (byte t = 0; t < 2; t++)
                {
                    homes[t] = field.PositionOf(field.BuildingsOf(t).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter));
                    string Near(ResourceKind k) => field.FindResource(k, homes[t], TeamAi.ResourceSiteRadius) is float2 p ? $"{math.distance(p, homes[t]):0}m" : "없음";
                    sb.Append($"- 팀 {t}: 사령부 ({homes[t].x:0}, {homes[t].y:0}), 가장 가까운 나무 {Near(ResourceKind.Wood)}, 돌 {Near(ResourceKind.Stone)}\n");
                }
                sb.Append("\n| 분 | 팀 | 식량 | 나무 | 돌 | 벌목장 | 채석장 | 숙소 | 밭 | 병영 | 저장소 | 성 | 짓는 중(진행 %) | 짓는 길 | 만든 병력 | 잃은 병력 | 전투 병력 |\n|"
                          + string.Concat(Enumerable.Repeat("---|", 17)) + "\n");
                for (int tick = 1; tick <= Minutes * perMinute && !field.GameOver; tick++)
                {
                    session.Tick();
                    if (tick % perMinute == 0) for (byte t = 0; t < 2; t++) Row(sb, field, t, tick / perMinute, homes[t]);
                    if (tick % 600 == 0) yield return null;
                }
                sb.Append(field.GameOver ? $"\n끝: {field.GameOverTime / 60f:0.0}분, 승자 팀 {field.Winner}\n" : "\n10분까지 안 끝남\n");
                File.WriteAllText(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "start-diagnose.md"), sb.ToString());
            }
        }

        /// <summary>맵 100개에서 두 자리의 사령부와 가장 가까운 나무·돌 거리 (맵만 만들고 틱은 돌리지 않음). 켜기: PJ1_SIMSTART_SCAN=1. 결과: unity/Logs/start-scan.md</summary>
        [Test]
        public void 시작_자리_나무_거리()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMSTART_SCAN") != "1") return;
            const int maps = 100;
            var gap = new[] { new System.Collections.Generic.List<float>(), new System.Collections.Generic.List<float>() };
            var bad = new System.Collections.Generic.List<string>();
            var far = new System.Collections.Generic.List<string>();   // 60m 안에 숲이 없는 자리 (사용자 결정 2026-12-24: 모든 시작 자리 60m 안에 숲 보장)
            for (int seed = 1; seed <= maps; seed++)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = 2 });
                var field = session.Battlefield;
                var wood = new float[2];
                for (byte t = 0; t < 2; t++)
                {
                    var home = field.PositionOf(field.BuildingsOf(t).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter));
                    float Far(ResourceKind k) => field.FindResource(k, home, TeamAi.ResourceSiteRadius) is float2 p ? math.distance(p, home) : float.PositiveInfinity;
                    wood[t] = Far(ResourceKind.Wood);
                    gap[0].Add(wood[t]);
                    gap[1].Add(Far(ResourceKind.Stone));
                }
                for (int t = 0; t < 2; t++) if (wood[t] > 60f) far.Add($"{seed}·팀 {t}({(float.IsInfinity(wood[t]) ? "없음" : $"{wood[t]:0}")})");
                if (wood.Any(float.IsInfinity)) bad.Add($"{seed}({string.Join("/", wood.Select(w => float.IsInfinity(w) ? "없음" : $"{w:0}"))})");
            }
            var sb = new StringBuilder($"# 시작 자리와 자원 거리 (맵 {maps}개 × 2자리, AI 가 찾는 반경 {TeamAi.ResourceSiteRadius:0}m)\n\n| 자원 | 30m 안 | 60m 안 | 100m 안 | 150m 안 | 150m 안에 없음 |\n|---|---|---|---|---|---|\n");
            for (int k = 0; k < 2; k++)
                sb.Append($"| {(k == 0 ? "나무" : "돌")} | " + string.Join(" | ", new[] { 30f, 60f, 100f, 150f }.Select(r => $"{100.0 * gap[k].Count(d => d <= r) / gap[k].Count:0.#}%")) + $" | {100.0 * gap[k].Count(float.IsInfinity) / gap[k].Count:0.#}% |\n");
            sb.Append($"\n한 자리라도 나무가 없는 맵 {bad.Count}개 (시드, 팀 0/팀 1 거리 m): {string.Join(", ", bad)}\n\n60m 안에 나무가 없는 자리 {far.Count}개 / {maps * 2}: {string.Join(", ", far)}\n");
            File.WriteAllText(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "start-scan.md"), sb.ToString());
        }

        static void Row(StringBuilder sb, Battlefield field, byte t, int minute, float2 home)
        {
            var e = field.EconomyOf(t);
            var units = field.Units().Where(u => u.Team == t).ToList();
            var infos = field.BuildingsOf(t).Select(b => (Info: field.BuildingOf(b), At: field.PositionOf(b))).ToList();
            int Done(BuildingKind k) => infos.Count(b => b.Info.Kind == k && b.Info.Complete);
            var sites = infos.Where(b => !b.Info.Complete).Select(b => $"{b.Info.Kind} {math.distance(b.At, home):0}m {b.Info.Progress * 100:0}%");
            sb.Append($"| {minute} | {t} | {e.Food:0} | {e.Wood:0} | {e.Stone:0} | {Done(BuildingKind.LumberCamp)} | {Done(BuildingKind.Quarry)} | {Done(BuildingKind.Lodge)} | "
                      + $"{Done(BuildingKind.Farm)} | {Done(BuildingKind.Barracks)} | {Done(BuildingKind.Storehouse)} | {infos.Count(b => EconomyRules.IsFort(b.Info.Kind) && b.Info.Complete)} | "
                      + $"{string.Join(", ", sites)} | {field.RoadSites.Count(r => r.Team == t && !r.Complete)} | {e.UnitsTrained} | {e.UnitsLost} | "
                      + $"{units.Count(u => !u.Stats.IsScout && !TeamAi.IsWorker(u))} |\n");
        }
    }
}
