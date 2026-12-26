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
    /// 본진 방어 조사용 (테스트 세션, 2026-12-26 econ4 에서 병력을 두고 사령부를 잃은 판). 켜기: PJ1_DEFDIAG=1.
    /// 진 팀 사령부 80m 안에 적 전투 유닛이 있는 동안 1초마다, 자기 병력이 왜 안 오는지 상태별로 센다. 결과: unity/Logs/defense-diag-*.txt
    /// </summary>
    public class DefenseDiagnose
    {
        static readonly (string Name, AiDifficulty[] Kinds, byte Watch)[] Games =
        {
            ("hard-easy-swap", new[] { AiDifficulty.Hard, AiDifficulty.Easy }, 0),     // econ4 11.3분
            ("easy-normal", new[] { AiDifficulty.Easy, AiDifficulty.Normal }, 1),      // econ4 13.3분
            ("easy-hard", new[] { AiDifficulty.Easy, AiDifficulty.Hard }, 1),          // econ4 16.1분
        };

        [UnityTest, Timeout(60 * 60 * 1000)]
        public IEnumerator 본진_방어_기록()
        {
            if (Environment.GetEnvironmentVariable("PJ1_DEFDIAG") != "1") yield break;
            int minutes = int.TryParse(Environment.GetEnvironmentVariable("PJ1_DEFDIAG_MIN"), out int mm) ? mm : 25;
            string tag = Environment.GetEnvironmentVariable("PJ1_DEFDIAG_TAG") ?? "base";
            foreach (var g in Games)
            {
                var log = new StringBuilder();
                using var session = new PlaySession(new PlaySession.Options { Seed = 4000, Teams = 2, PlayerAi = true, Difficulties = g.Kinds });
                var f = session.Battlefield;
                var ai = session.Ais.First(a => a.Team == g.Watch);
                int perSec = (int)math.round(1f / SimTime.TickSeconds);
                string P(float2 p) => $"({p.x:0},{p.y:0})";
                log.AppendLine($"{g.Name}: 지켜보는 팀 {g.Watch} ({g.Kinds[g.Watch]}), 본진 {P(session.StartOf(g.Watch))}");
                for (int tick = 0; tick < minutes * 60 * perSec && !f.GameOver; tick++)
                {
                    session.Tick();
                    double min = (tick + 1) / (60.0 * perSec);
                    foreach (var d in f.DestroyedBuildingsThisTick)
                        if (d.Team == g.Watch)
                            log.AppendLine($"{min:0.00} 부서짐 {d.Kind} {P(d.Position)}");
                    if ((tick + 1) % perSec != 0) continue;

                    var homes = f.BuildingsOf(g.Watch).Where(b => f.BuildingOf(b).Kind == BuildingKind.CommandCenter).Select(b => f.PositionOf(b)).ToList();
                    if (homes.Count == 0) continue;
                    var units = f.Units();
                    bool NearHome(float2 p, float r) => homes.Any(h => math.distancesq(h, p) <= r * r);
                    var foes = units.Where(u => u.Team != g.Watch && !u.Stats.IsScout && !TeamAi.IsWorker(u) && NearHome(u.Position, TeamAi.HomeDefendRadius)).ToList();
                    if (foes.Count == 0) continue;
                    int known = foes.Count(u => ai.Knows(u));
                    var at = foes.Aggregate(float2.zero, (s, u) => s + u.Position) / foes.Count;
                    var roster = f.SquadsOf(g.Watch);

                    // 자기 전투 병력을 적 한가운데에서의 거리·상태로 나눈다
                    var mine = units.Where(u => u.Team == g.Watch && !u.Stats.IsScout && !TeamAi.IsWorker(u)).ToList();
                    string Band(Func<UnitView, bool> pick)
                    {
                        int a = 0, b = 0, c = 0;
                        foreach (var u in mine.Where(pick))
                        {
                            float d = math.distance(u.Position, at);
                            if (d <= 40f) a++; else if (d <= TeamAi.HomeCallRadius) b++; else c++;
                        }
                        return $"{a}/{b}/{c}";
                    }
                    log.AppendLine($"{min:0.00} 적 80m 안 {foes.Count}기(아는 {known}) 가운데 {P(at)} | 우리 40m/200m/그 밖: "
                        + $"싸움 {Band(u => u.Combat.Target != Entity.Null)} · 공격이동 {Band(u => u.Combat.Target == Entity.Null && u.Order.Kind == OrderKind.AttackMove)} · "
                        + $"이동 {Band(u => u.Combat.Target == Entity.Null && u.Order.Kind == OrderKind.Move)} · 서 있음 {Band(u => u.Combat.Target == Entity.Null && !u.HasMoveOrder)} · "
                        + $"주둔표 {Band(u => u.Strategy.HasGarrison)} · 부대 밖 {Band(u => roster.SquadOf(u.Entity) == null)} · 자동탐색 {Band(u => u.Strategy.AutoExplore)} | 방어 보냄 누적 {ai.HomeDefendersSent}, 판단 {ai.Thinks}");
                }
                log.AppendLine($"끝 {f.TickNumber * SimTime.TickSeconds / 60f:0.0}분 끝남 {f.GameOver} 승자 {f.Winner}");
                File.WriteAllText(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", $"defense-diag-{tag}-{g.Name}.txt"), log.ToString());
                yield return null;
            }
        }
    }
}
