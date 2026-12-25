using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 사용자 요청 2026-12-24 (테스트 세션): 병종을 섞은 100기 부대 5개씩, 500 대 500 이 평지에서 붙으면 승패가 나기까지 얼마나 걸리나.
    /// 두 팀은 같은 다섯 부대(거울 배치). 자리를 바꾼 판과 부대 순서를 뒤집은 판도 잰다.
    /// 켜기: PJ1_SIMMIX=1. 결과: unity/Logs/mixed-battle.md
    /// </summary>
    public class MixedSquadBattle
    {
        static readonly (string Name, (UnitType Type, int Count)[] Units)[] Squads =
        {
            ("검병 60 + 궁병 40", new[] { (UnitCatalog.Swordsman, 60), (UnitCatalog.Archer, 40) }),
            ("창병 60 + 장궁병 40", new[] { (UnitCatalog.Spearman, 60), (UnitCatalog.Longbowman, 40) }),
            ("망치병 50 + 석궁병 50", new[] { (UnitCatalog.Hammerman, 50), (UnitCatalog.Crossbowman, 50) }),
            ("단검병 40 + 검병 30 + 궁병 30", new[] { (UnitCatalog.Dagger, 40), (UnitCatalog.Swordsman, 30), (UnitCatalog.Archer, 30) }),
            ("기병(검) 40 + 창기병 30 + 기마궁수 30", new[] { (UnitCatalog.SwordCavalry, 40), (UnitCatalog.Lancer, 30), (UnitCatalog.HorseArcher, 30) }),
        };

        const float MaxSeconds = 900f;

        [Test, Timeout(1800000)]
        public void 측정_혼성_부대_500_대_500()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMMIX") != "1") return;
            var sb = new StringBuilder("# 혼성 부대 500 대 500 (평지, 부대 5개 × 100기, 양쪽 같은 구성)\n\n");
            sb.Append("부대: " + string.Join(" / ", Squads.Select(s => s.Name)) + "\n\n");
            sb.Append("두 팀은 120m 떨어져 서로를 향해 공격 이동으로 시작한다. 승패 = 한 팀이 0기가 된 때. 처음 맞붙음 = 양쪽 통틀어 처음 피해를 입은 때.\n\n");
            sb.Append("| 판 | 처음 맞붙음 (초) | 승패 난 때 (초) | 맞붙은 뒤 걸린 시간 (초) | 이긴 팀 | 남은 병력 (팀 0 / 팀 1) | 절반 아래로 떨어진 때 (팀 0 / 팀 1, 초) |\n|---|---|---|---|---|---|---|\n");
            var survivors = new List<string>();
            foreach (var (name, swap, reverse) in new[] { ("기본", false, false), ("자리 바꿈", true, false), ("팀 1 부대 순서 뒤집음", false, true) })
            {
                var r = Run(swap, reverse);
                string F(float? v) => v is float x ? $"{x:0}" : "-";
                sb.Append($"| {name} | {F(r.Contact)} | {F(r.End)} | {F(r.End - r.Contact)} | {(r.Winner < 0 ? "안 끝남" : $"팀 {r.Winner}")} | {r.Left[0]} / {r.Left[1]} | {F(r.Half[0])} / {F(r.Half[1])} |\n");
                survivors.Add($"- {name}: " + string.Join(", ", r.ByType.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value}")));
            }
            sb.Append("\n이긴 팀의 남은 병종:\n\n" + string.Join("\n", survivors) + "\n");
            File.WriteAllText(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "mixed-battle.md"), sb.ToString());
            UnityEngine.Debug.Log("[혼성 전투]\n" + sb);
        }

        struct Result { public float? Contact, End; public int Winner; public int[] Left; public float?[] Half; public Dictionary<string, int> ByType; }

        static Result Run(bool swap, bool reverse)
        {
            using var field = new Battlefield(new TerrainMap(200, 160, 2f, TerrainType.Field));
            var teamUnits = new[] { new List<Entity>(), new List<Entity>() };
            var squadUnits = new List<(byte Team, List<Entity> Units, float2 Target)>();
            for (byte t = 0; t < 2; t++)
            {
                float side = (t == 0) != swap ? -1f : 1f;
                var forward = new float2(-side, 0f);
                var roster = field.SquadsOf(t);
                for (int i = 0; i < Squads.Length; i++)
                {
                    int slot = t == 1 && reverse ? Squads.Length - 1 - i : i;
                    var (squadName, units) = Squads[i];
                    float y = (slot - 2) * 40f;
                    var home = new float2(side * 60f, y);
                    roster.SetPreset(i, SquadPreset.Of(units.Select(u => new SquadSlot(u.Type.Key, u.Count)).ToArray()));
                    var types = units.SelectMany(u => Enumerable.Repeat(u.Type, u.Count)).OrderBy(u => u.Stats.IsRanged ? 1 : 0).ToList();   // 근접이 앞줄
                    var offsets = Formation.Grid(types.Count, 1.2f, forward);
                    var list = types.Select((type, k) => field.Spawn(type, t, home + offsets[k], forward)).ToList();
                    foreach (var e in list) roster.Enlist(e);
                    teamUnits[t].AddRange(list);
                    squadUnits.Add((t, list, new float2(-side * 60f, y)));
                }
            }
            foreach (var s in squadUnits) field.IssueAttackMove(s.Units, s.Target);

            var r = new Result { Winner = -1, Left = new int[2], Half = new float?[2], ByType = new Dictionary<string, int>() };
            var healthStart = teamUnits.SelectMany(l => l).ToDictionary(e => e, e => field.HealthOf(e));
            for (int tick = 1; tick <= MaxSeconds / SimTime.TickSeconds; tick++)
            {
                field.Tick();
                float now = tick * SimTime.TickSeconds;
                if (r.Contact == null && (tick % 6 == 0) && teamUnits.SelectMany(l => l).Any(e => !field.IsAlive(e) || field.HealthOf(e) < healthStart[e])) r.Contact = now;
                if (tick % 30 != 0) continue;
                for (int t = 0; t < 2; t++)
                    if (r.Half[t] == null && field.CountAlive((byte)t) < 250) r.Half[t] = now;
                int a = field.CountAlive(0), b = field.CountAlive(1);
                if (a == 0 || b == 0) { r.End = now; r.Winner = a > 0 ? 0 : b > 0 ? 1 : -1; break; }
            }
            r.Left[0] = field.CountAlive(0);
            r.Left[1] = field.CountAlive(1);
            if (r.Winner >= 0)
                foreach (var e in teamUnits[r.Winner].Where(field.IsAlive))
                {
                    var key = field.TypeOf(e)?.Name ?? "?";
                    r.ByType[key] = r.ByType.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            return r;
        }
    }
}
