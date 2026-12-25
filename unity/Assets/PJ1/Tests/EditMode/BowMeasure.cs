using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 활 병종이 2026-12-17 보다 비용 대비 세진 원인 찾기 (수치 밸런싱 모음, 세션 4, 2026-12-24). 환경 변수 PJ1_SIMBOW=1 일 때만 돈다.
    /// 같은 비용 대결(<see cref="BalanceSimCost"/>)을 네 가지로 되풀이한다. 게임 코드는 그대로 두고 틱마다 유닛 상태만 고쳐 예전 규칙을 흉내 낸다.
    /// · 지금: 그대로
    /// · 함께 찾기: 적을 못 찾은 유닛이 모두 같은 틱에 다시 찾는다 (580121e 이전, <see cref="UnitCombatRules.NextSearchDelay"/> 가 없던 때)
    /// · 포기 1명: 포기한 적을 하나만 기억한다 (fa5c8ae 이전, <see cref="IgnoredTargets"/>)
    /// · 둘 다
    /// 결과: unity/Logs/bow-measure.md, 로그 "[simbow]". 사용 (unity 폴더, bash): PJ1_SIMBOW=1 unity test . --mode EditMode --filter BowMeasure
    /// </summary>
    public class BowMeasure
    {
        const int Interval = 30;
        static readonly string[] Bows = { "archer", "longbow", "crossbow" };
        static readonly string[] Foes = { "dagger", "lancer", "swordsman", "spearman" };
        static readonly (string Name, bool Sync, bool One)[] Modes = { ("지금", false, false), ("함께 찾기", true, false), ("포기 1명", false, true), ("둘 다", true, true) };

        [Test, Timeout(600000)]
        public void 활_병종이_세진_원인()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMBOW") != "1") return;
            const int seeds = 2;
            var watch = Stopwatch.StartNew();
            var sb = new StringBuilder($"# 활 병종 원인 측정 (같은 비용 대결, 시드 {seeds}개 × 좌우 2판 평균)\n\n칸 = 활 병종이 남은 비율 − 상대가 남은 비율 (%).\n\n| 활 | 상대 | "
                                       + string.Join(" | ", Modes.Select(m => m.Name)) + " |\n|---|---|" + string.Concat(Modes.Select(_ => "---|")) + "\n");
            var sums = new double[Modes.Length];
            foreach (var bow in Bows)
                foreach (var foe in Foes)
                {
                    UnitType a = UnitCatalog.ByKey(bow), b = UnitCatalog.ByKey(foe);
                    var cells = new double[Modes.Length];
                    for (int m = 0; m < Modes.Length; m++)
                    {
                        for (int seed = 0; seed < seeds; seed++)
                            cells[m] += Fight(a, b, seed, Modes[m].Sync, Modes[m].One) - Fight(b, a, seed, Modes[m].Sync, Modes[m].One);
                        cells[m] *= 100.0 / (2 * seeds);
                        sums[m] += cells[m] / (Bows.Length * Foes.Length);
                    }
                    string line = $"| {a.Name} | {b.Name} | {string.Join(" | ", cells.Select(c => c.ToString("+0;-0;0")))} |";
                    sb.Append(line + "\n");
                    UnityEngine.Debug.Log($"[simbow] {line} ({watch.Elapsed.TotalSeconds:0}초)");
                }
            sb.Append($"| **평균** | | {string.Join(" | ", sums.Select(c => c.ToString("+0;-0;0")))} |\n");
            File.WriteAllText(Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "bow-measure.md")), sb.ToString());
        }

        /// <summary>왼쪽 병종 남은 비율 − 오른쪽 병종 남은 비율. 배치·명령은 <see cref="BalanceSim100"/> 의 Fight 와 같다.</summary>
        static double Fight(UnitType a, UnitType b, int seed, bool sync, bool one)
        {
            int na = BalanceSimCost.CountFor(a), nb = BalanceSimCost.CountFor(b);
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var rng = new Unity.Mathematics.Random((uint)(seed * 7919 + 17));
            float2 J() => seed == 0 ? float2.zero : rng.NextFloat2(-0.4f, 0.4f);
            var left = Formation.Grid(na, 1.1f, east).Select(o => field.Spawn(a, 0, new float2(-30, 0) + o + J(), east)).ToList();
            var right = Formation.Grid(nb, 1.1f, -east).Select(o => field.Spawn(b, 1, new float2(30, 0) + o + J(), -east)).ToList();
            field.IssueAttackMove(left, new float2(30, 0));
            field.IssueAttackMove(right, new float2(-30, 0));
            using var query = field.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<UnitCombat>());
            for (int tick = 1; tick < 180 / SimTime.TickSeconds && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; tick++)
            {
                field.Tick();
                if (sync || one) Rewind(query, tick, sync, one);
            }
            return field.CountAlive(0) / (double)na - field.CountAlive(1) / (double)nb;
        }

        static void Rewind(EntityQuery query, int tick, bool sync, bool one)
        {
            var combats = query.ToComponentDataArray<UnitCombat>(Allocator.Temp);
            for (int i = 0; i < combats.Length; i++)
            {
                var c = combats[i];
                if (sync && c.Target == Entity.Null && c.SearchTimer > 0f)
                    c.SearchTimer = (Interval - tick % Interval - 0.5f) * SimTime.TickSeconds;   // 모두 30틱마다 같은 틱에
                if (one)   // 마지막에 포기한 적만 남긴다 (Next 의 바로 앞 자리)
                {
                    int last = (c.Ignored.Next + 2) % 3;
                    if (last != 0) c.Ignored.A = Entity.Null;
                    if (last != 1) c.Ignored.B = Entity.Null;
                    if (last != 2) c.Ignored.C = Entity.Null;
                }
                combats[i] = c;
            }
            query.CopyFromComponentDataArray(combats);
            combats.Dispose();
        }
    }
}
