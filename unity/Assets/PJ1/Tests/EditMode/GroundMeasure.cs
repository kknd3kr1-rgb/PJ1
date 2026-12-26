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
    /// 고지대·산성·보급 소비·나무 비용 측정 (세션 5, 2026-12-24, 기준은 기획·밸런스 세션). 평소에는 건너뛴다.
    /// 켜기: PJ1_SIMGROUND=1 (고지대·산성·보급), PJ1_SIMWOOD=1 (AI 2팀 20분, 판 수 PJ1_SIMWOOD_SEEDS 기본 3, 안 하나만 PJ1_SIMWOOD_ONLY=지금).
    /// 결과: unity/Logs/ground-balance.md, wood-balance.md. 값 = 식량+나무+돌, 병력은 병영 묶음 값.
    /// 기준: 고지 2단계 1.3~1.5배, 산성 20기 1.5~2배(공성 없이), 보급 밖 굶주림 3~5분, 나무 모자람 30% 아래.
    /// </summary>
    public class GroundMeasure
    {
        static bool Off(string key) => Environment.GetEnvironmentVariable(key) != "1";
        static readonly StringBuilder Ground = new();
        static readonly float2 Up = new(0, 1);
        const int Rounds = 3;

        static void Write(string file, string text)
        {
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", file));
            File.WriteAllText(path, text);
            UnityEngine.Debug.Log($"[ground] → {path}");
        }

        static float Sum(Cost c) => c.Food + c.Wood + c.Stone;
        static float ValueOf(UnitType t) => Sum(EconomyRules.BatchPrice(t)) / EconomyRules.BatchCount(t);

        static List<Entity> Block(Battlefield field, UnitType type, int n, byte team, float2 front, float2 facing, int perRow)
            => Enumerable.Range(0, n).Select(i => field.Spawn(type, team,
                front + new float2(i % perRow - (math.min(n, perRow) - 1) * 0.5f, 0) * 1.3f - facing * (i / perRow * 1.3f), facing)).ToList();

        static int Alive(Battlefield field, List<Entity> units) => units.Count(field.IsAlive);

        /// <summary>가운데 정사각형 언덕. top = 꼭대기 단계, stair = 둘레에 절반 높이(2·3단계면 1단계) 띠를 두르는지 (실제 맵의 산처럼).</summary>
        static TerrainMap Hill(int half, int top, bool stair)
        {
            var map = new TerrainMap(120, 120, 2f);
            if (top == 0) return map;
            const int Band = 3;   // MapGenOptions.MountainStepCells (본 게임)
            int lo = 60 - half, hi = 59 + half, outer = stair ? Band : 0;
            map.Fill(lo - outer, lo - outer, hi + outer, hi + outer, TerrainType.Mountain);
            for (int y = lo - outer; y <= hi + outer; y++)
                for (int x = lo - outer; x <= hi + outer; x++)
                    map.SetMountainLevel(x, y, x >= lo && x <= hi && y >= lo && y <= hi ? top : math.max(1, top / 2));
            return map;
        }

        [Test]
        public void 측정_고지대_지키기()
        {
            if (Off("PJ1_SIMGROUND")) return;
            const int Guards = 40;
            var ratios = new[] { 1f, 1.2f, 1.35f, 1.5f, 1.75f, 2f, 2.5f };
            Ground.AppendLine($"\n## 고지대: 같은 병종 {Guards}기가 지킴, 아래에서 공격 이동 (판마다 자리를 조금 옮겨 {Rounds}판, 최대 180초)\n");
            Ground.AppendLine("칸 = 지키는 쪽이 이긴 판 수 (남은 지킴이 평균 / 남은 공격 평균). 절벽형 = 들판에서 바로 2단계, 계단형 = 1단계 띠 6m 를 거침(실제 맵).\n");
            Ground.AppendLine("| 병종 | 땅 | " + string.Join(" | ", ratios.Select(r => $"{r}배")) + " |\n|---|---|" + string.Concat(ratios.Select(_ => "---|")));
            foreach (var type in new[] { UnitCatalog.Swordsman, UnitCatalog.Spearman, UnitCatalog.Archer })
                foreach (var (name, top, stair) in new[] { ("평지", 0, false), ("2단계 계단형", 2, true), ("2단계 절벽형", 2, false) })
                {
                    var cells = new List<string>();
                    foreach (float ratio in ratios)
                    {
                        int held = 0, count = (int)math.round(Guards * ratio);
                        float guardLeft = 0, foeLeft = 0;
                        for (int round = 0; round < Rounds; round++)
                        {
                            using var field = new Battlefield(Hill(12, top, stair));   // 꼭대기 48m
                            var guards = Block(field, type, Guards, 0, new float2(0, -18f), -Up, 20);
                            var foes = Block(field, type, count, 1, new float2((round - 1) * 5f, -65f), Up, 20);
                            field.IssueAttackMove(foes, new float2(0, -18f));
                            for (int t = 0; t < 180 * 60; t++)
                            {
                                field.Tick();
                                if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) == 0)) break;
                            }
                            int g = Alive(field, guards), f = Alive(field, foes);
                            guardLeft += g;
                            foeLeft += f;
                            if (g > 0 && f == 0) held++;
                        }
                        cells.Add($"{held}/{Rounds} ({guardLeft / Rounds:F0} / {foeLeft / Rounds:F0})");
                    }
                    Ground.AppendLine($"| {type.Name} | {name} | {string.Join(" | ", cells)} |");
                }
            Write("ground-balance.md", "# 고지대·산성·보급 측정\n" + Ground);
        }

        /// <summary>
        /// 근접 병력의 고지 보정 후보. 보정은 높이 1단계마다 같은 양이고 보병은 단계가 달라도 똑같이 느려지며 근접에는 사거리 보너스가 없으므로,
        /// 3·4·5단계 언덕이 "2단계 언덕에서 보정 ×1.5·×2·×2.5" 와 같다 (시야만 단계당 +10% 더 넓다). 게임 코드를 바꾸지 않고 잰다.
        /// </summary>
        [Test]
        public void 측정_고지대_근접_보정_후보()
        {
            if (Off("PJ1_SIMGROUND")) return;
            const int Guards = 40;
            var ratios = new[] { 1f, 1.2f, 1.35f, 1.5f, 1.75f };
            Ground.AppendLine($"\n## 고지대 근접 보정 후보: 같은 병종 {Guards}기가 계단형 언덕을 지킴 ({Rounds}판, 최대 180초)\n");
            Ground.AppendLine("칸 = 지키는 쪽이 이긴 판 수 (남은 지킴이 평균 / 남은 공격 평균). 3·4·5단계 언덕으로 2단계 보정 ×1.5·×2·×2.5 를 흉내 냄. 시야 2배 = 지키는 쪽이 늦게 반응하는 불리함(ground-flat.md)을 뺀 값.\n");
            Ground.AppendLine("| 병종 | 지키는 쪽 시야 | 2단계 언덕의 보정 (위에서 / 아래에서) | " + string.Join(" | ", ratios.Select(r => $"{r}배")) + " |\n|---|---|---|" + string.Concat(ratios.Select(_ => "---|")));
            foreach (var type in new[] { UnitCatalog.Swordsman, UnitCatalog.Spearman })
                foreach (var (top, sight) in new[] { (2, 1f), (3, 1f), (4, 1f), (5, 1f), (2, 2f), (3, 2f), (4, 2f) })
                {
                    var cells = new List<string>();
                    foreach (float ratio in ratios)
                    {
                        int held = 0;
                        float guardLeft = 0, foeLeft = 0;
                        for (int round = 0; round < Rounds; round++)
                        {
                            using var field = new Battlefield(Hill(12, top, true));
                            var stats = type.Stats;
                            stats.SightRange *= sight;
                            var guards = Enumerable.Range(0, Guards).Select(i => field.Spawn(stats, 0, new float2((i % 20 - 9.5f) * 1.3f, -18f + i / 20 * 1.3f), -Up)).ToList();
                            var foes = Block(field, type, (int)math.round(Guards * ratio), 1, new float2((round - 1) * 5f, -65f), Up, 20);
                            field.IssueAttackMove(foes, new float2(0, -18f));
                            for (int t = 0; t < 180 * 60; t++)
                            {
                                field.Tick();
                                if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) == 0)) break;
                            }
                            int g = Alive(field, guards), f = Alive(field, foes);
                            guardLeft += g;
                            foeLeft += f;
                            if (g > 0 && f == 0) held++;
                        }
                        cells.Add($"{held}/{Rounds} ({guardLeft / Rounds:F0} / {foeLeft / Rounds:F0})");
                    }
                    Ground.AppendLine($"| {type.Name} | {sight}배 | ×{CombatRules.HeightMultiplier(top):0.00} / ×{CombatRules.HeightMultiplier(-top):0.00} | {string.Join(" | ", cells)} |");
                }
            Write("ground-balance.md", "# 고지대·산성·보급 측정\n" + Ground);
        }

        /// <summary>
        /// 평지에서 같은 수의 근접 병력이 붙으면 왜 서서 지키는 쪽이 지는가: 조건을 하나씩만 바꿔 본다 ("부대" 조건 말고는 부대에 들지 않은 유닛이라 후방 공격 판정과 함께 싸우기 규칙이 없다).
        /// 결과는 unity/Logs/ground-flat.md.
        /// </summary>
        [Test]
        public void 측정_평지_지키는_쪽이_지는_까닭()
        {
            if (Off("PJ1_SIMGROUND")) return;
            const int N = 40, Games = 6;
            var cases = new (string Name, byte Guard, bool FoesFirst, bool GuardsMove, bool FoesStop, int GuardRow, int FoeRow, float Sight)[]
            {
                ("기준: 서서 지킴 대 공격 이동", 0, false, false, false, 20, 20, 1f),
                ("팀 번호만 바꿈", 1, false, false, false, 20, 20, 1f),
                ("만드는 차례만 바꿈", 0, true, false, false, 20, 20, 1f),
                ("양쪽 모두 공격 이동", 0, false, true, false, 20, 20, 1f),
                ("둘 다 서 있음 (8m 앞에서 시작)", 0, false, false, true, 20, 20, 1f),
                ("지키는 쪽만 한 줄 40기", 0, false, false, false, 40, 20, 1f),
                ("양쪽 모두 한 줄 40기", 0, false, false, false, 40, 40, 1f),
                ("지키는 쪽 시야 2배", 0, false, false, false, 20, 20, 2f),
                ("양쪽 모두 부대", 0, false, false, false, 20, 20, 1f),
                ("양쪽 모두 부대, 지키는 쪽 한 줄 40기", 0, false, false, false, 40, 20, 1f),
            };
            var report = new StringBuilder($"# 평지 같은 수 근접 싸움: 지키는 쪽 {N}기 대 공격 {N}기 ({Games}판, 최대 180초)\n\n"
                + "첫 5초 = 양쪽 통틀어 처음 다친 때부터 5초 동안 잃은 체력 (한 기 최대 체력을 1로 셈, 평균).\n\n"
                + "| 병종 | 조건 | 지키는 쪽이 이긴 판 | 남은 지킴이 / 공격 | 첫 5초 잃은 체력: 지킴이 / 공격 |\n|---|---|---|---|---|\n");
            foreach (var type in new[] { UnitCatalog.Swordsman, UnitCatalog.Spearman })
                foreach (var c in cases)
                {
                    int held = 0;
                    float guardLeft = 0, foeLeft = 0, guardLost = 0, foeLost = 0;
                    for (int game = 0; game < Games; game++)
                    {
                        using var field = new Battlefield(new TerrainMap(120, 120, 2f));
                        byte foeTeam = (byte)(1 - c.Guard);
                        var stats = type.Stats;
                        stats.SightRange *= c.Sight;
                        float shift = (game - (Games - 1) * 0.5f) * 2f;
                        List<Entity> Guards() => c.Sight == 1f ? Block(field, type, N, c.Guard, new float2(0, -18f), -Up, c.GuardRow)
                            : Enumerable.Range(0, N).Select(i => field.Spawn(stats, c.Guard, new float2((i % c.GuardRow - (c.GuardRow - 1) * 0.5f) * 1.3f, -18f + i / c.GuardRow * 1.3f), -Up)).ToList();
                        List<Entity> Foes() => Block(field, type, N, foeTeam, new float2(shift, c.FoesStop ? -26f : -65f), Up, c.FoeRow);
                        List<Entity> guards, foes;
                        if (c.FoesFirst) { foes = Foes(); guards = Guards(); } else { guards = Guards(); foes = Foes(); }
                        if (c.Name.Contains("부대"))
                        {
                            foreach (var u in guards) field.SquadsOf(c.Guard).EnlistNew(u, s => s.Index == 0);
                            foreach (var u in foes) field.SquadsOf(foeTeam).EnlistNew(u, s => s.Index == 0);
                            field.SetSquadFront(guards, -Up);
                        }
                        if (c.GuardsMove) field.IssueAttackMove(guards, new float2(0, -65f));
                        if (!c.FoesStop) field.IssueAttackMove(foes, new float2(0, -18f));
                        float full = N * type.Stats.MaxHp;
                        float Hp(List<Entity> units) => units.Where(field.IsAlive).Sum(field.HealthOf);
                        int contact = -1;
                        for (int t = 0; t < 180 * 60; t++)
                        {
                            field.Tick();
                            if (contact < 0 && Hp(guards) + Hp(foes) < full * 2f - 0.01f) contact = t;
                            if (contact >= 0 && t == contact + 300)
                            {
                                guardLost += (full - Hp(guards)) / type.Stats.MaxHp;
                                foeLost += (full - Hp(foes)) / type.Stats.MaxHp;
                            }
                            if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) == 0)) break;
                        }
                        int g = Alive(field, guards), f = Alive(field, foes);
                        guardLeft += g;
                        foeLeft += f;
                        if (g > 0 && f == 0) held++;
                    }
                    report.AppendLine($"| {type.Name} | {c.Name} | {held}/{Games} | {guardLeft / Games:F1} / {foeLeft / Games:F1} | {guardLost / Games:F1} / {foeLost / Games:F1} |");
                }
            Write("ground-flat.md", report.ToString());
        }

        /// <summary>
        /// 근접 병력의 고지 보정을 키워도 나아지지 않는 까닭: 지키는 쪽이 언덕을 내려가 싸우면 보정이 사라진다.
        /// "제자리" 는 지키는 쪽을 못 움직이게(이동 속도 0) 해서 언덕 위에 붙잡아 둔 것 (뒷줄도 못 나오므로 실제 규칙보다 불리하다). 결과 unity/Logs/ground-hill.md.
        /// </summary>
        [Test]
        public void 측정_고지대에서_내려가_싸우는지()
        {
            if (Off("PJ1_SIMGROUND")) return;
            const int Guards = 40;
            var ratios = new[] { 1f, 1.2f, 1.35f, 1.5f };
            var report = new StringBuilder($"# 고지대에서 내려가 싸우는지: 근접 {Guards}기가 계단형 언덕을 지킴 ({Rounds}판, 최대 180초)\n\n"
                + "칸 = 지키는 쪽이 이긴 판 수 (남은 지킴이 / 남은 공격), 처음 다친 때부터 10초 동안 꼭대기에 있던 지킴이 %. 꼭대기 끝은 y=-24.\n\n"
                + "| 병종 | 보정 (위 / 아래) | 지키는 쪽 | " + string.Join(" | ", ratios.Select(x => $"{x}배")) + " |\n|---|---|---|" + string.Concat(ratios.Select(_ => "---|")) + "\n");
            foreach (var type in new[] { UnitCatalog.Swordsman, UnitCatalog.Spearman })
                foreach (int top in new[] { 2, 4 })
                    foreach (var (name, front, hold) in new[] { ("지금 규칙, 끝에서 6m 안쪽", -18f, false), ("지금 규칙, 끝에 붙어 섬", -23f, false), ("제자리, 끝에 붙어 섬", -23f, true), ("제자리, 끝에서 6m 안쪽", -18f, true) })
                    {
                        var cells = new List<string>();
                        foreach (float ratio in ratios)
                        {
                            int held = 0, samples = 0;
                            float guardLeft = 0, foeLeft = 0, onTop = 0;
                            for (int round = 0; round < Rounds; round++)
                            {
                                using var field = new Battlefield(Hill(12, top, true));
                                var stats = type.Stats;
                                if (hold) stats.MoveSpeed = 0f;
                                var guards = Enumerable.Range(0, Guards).Select(i => field.Spawn(stats, 0, new float2((i % 20 - 9.5f) * 1.3f, front + i / 20 * 1.3f), -Up)).ToList();
                                var foes = Block(field, type, (int)math.round(Guards * ratio), 1, new float2((round - 1) * 5f, -65f), Up, 20);
                                field.IssueAttackMove(foes, new float2(0, front));
                                int contact = -1;
                                for (int t = 0; t < 180 * 60; t++)
                                {
                                    field.Tick();
                                    if (contact < 0 && guards.Concat(foes).Any(u => !field.IsAlive(u) || field.HealthOf(u) < type.Stats.MaxHp)) contact = t;
                                    if (contact >= 0 && t < contact + 600 && t % 30 == 0)
                                    {
                                        var alive = guards.Where(field.IsAlive).ToList();
                                        if (alive.Count > 0) { onTop += alive.Count(u => field.Terrain.InfoAt(field.PositionOf(u)).Elevation >= top) / (float)alive.Count; samples++; }
                                    }
                                    if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) == 0)) break;
                                }
                                int g = Alive(field, guards), f = Alive(field, foes);
                                guardLeft += g;
                                foeLeft += f;
                                if (g > 0 && f == 0) held++;
                            }
                            cells.Add($"{held}/{Rounds} ({guardLeft / Rounds:F0} / {foeLeft / Rounds:F0}), {100f * onTop / math.max(1, samples):F0}%");
                        }
                        report.AppendLine($"| {type.Name} | ×{CombatRules.HeightMultiplier(top):0.00} / ×{CombatRules.HeightMultiplier(-top):0.00} | {name} | {string.Join(" | ", cells)} |");
                    }
            Write("ground-hill.md", report.ToString());
        }

        [Test]
        public void 측정_산성_지키기()
        {
            if (Off("PJ1_SIMGROUND")) return;
            var setups = new (string Name, (UnitType Type, int Count)[] Men)[]
            {
                ("궁병 10·창병 10", new[] { (UnitCatalog.Archer, 10), (UnitCatalog.Spearman, 10) }),
                ("궁병 20", new[] { (UnitCatalog.Archer, 20) }),
            };
            Ground.AppendLine($"\n## 산성: 20기가 지키는 1단계 산성(산 2~3단계)을 검병이 공격 ({Rounds}판, 최대 240초)\n");
            Ground.AppendLine("공격 값 = 지키는 병력 값의 배수(산성 값은 빼고). 충차는 산 2단계에 못 올라 투석기만 넣는다. 투석기가 있으면 검병은 목책을 치지 않고 투석기 앞(산성에서 38m)에 서서 지키다가, 산성이 무너지면 올라간다.\n");
            Ground.AppendLine("| 지킴 | 산성 | 공격 방법 | 배수 | 검병 + 투석기 | 버틴 판 | 산성 무너진 판 | 남은 지킴 | 남은 검병 | 산성 체력 | 남은 투석기 | 산성 무너진 때 (초, 평균) |\n|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var (name, men) in setups)
            {
                float guardValue = men.Sum(m => m.Count * ValueOf(m.Type));
                var cases = new List<(bool Fort, bool AtWall, float Ratio, int Catapults)>();
                // 산성 체력 6000·보병 피해 ×0.1 (2026-12-24) 뒤: 보병만으로 뚫리는 배수와, 투석기를 섞었을 때 뚫리는 배수를 찾는다
                foreach (float r in new[] { 3f, 5f }) cases.Add((true, true, r, 0));
                cases.Add((true, false, 4f, 0));
                foreach (float r in new[] { 1.5f, 2f, 2.5f, 3f }) cases.Add((true, true, r, 2));
                foreach (float r in new[] { 2.5f, 3f, 4f }) cases.Add((true, true, r, 4));
                foreach (var c in cases.OrderByDescending(c => c.Fort).ThenBy(c => c.Catapults).ThenByDescending(c => c.AtWall).ThenBy(c => c.Ratio))
                {
                    int swords = math.max(1, (int)math.round((guardValue * c.Ratio - c.Catapults * Sum(SiegeRules.CatapultPrice)) / ValueOf(UnitCatalog.Swordsman)));
                    int held = 0, fell = 0;
                    float guardLeft = 0, foeLeft = 0, wall = 0, engineLeft = 0, fellAt = 0;
                    for (int round = 0; round < Rounds; round++)
                    {
                        var map = Hill(15, 2, true);
                        for (int y = 58; y <= 61; y++) for (int x = 58; x <= 61; x++) map.SetMountainLevel(x, y, 3);
                        using var field = new Battlefield(map);
                        var center = new float2(1, 1);
                        var fort = c.Fort ? field.SpawnBuilding(BuildingKind.Fortress, 0, center) : Entity.Null;
                        var guards = new List<Entity>();
                        for (int m = 0; m < men.Length; m++)
                            guards.AddRange(Block(field, men[m].Type, men[m].Count, 0, center + new float2(0, -3f + m * 5f), -Up, 7));
                        float shift = (round - 1) * 5f;
                        var foes = Block(field, UnitCatalog.Swordsman, swords, 1, new float2(shift, -65f), Up, 15);
                        var engines = Enumerable.Range(0, c.Catapults).Select(i => field.SpawnSiege(SiegeKind.Catapult, 1, new float2(shift + 12f + i * 4f, -62f), Up)).ToList();
                        if (c.Catapults > 0) field.IssueAttackMove(foes, new float2(shift + 14f, -37f));   // 투석기 호위
                        else if (c.AtWall) field.IssueAttack(foes, fort); else field.IssueAttackMove(foes, center);
                        if (engines.Count > 0) field.IssueAttack(engines, fort);
                        float full = c.Fort ? field.HealthOf(fort) : 1f;
                        bool standing = c.Fort;
                        for (int t = 0; t < 240 * 60; t++)
                        {
                            field.Tick();
                            if (standing && !field.IsBuilding(fort))
                            {
                                standing = false;
                                fellAt += t * SimTime.TickSeconds;
                                field.IssueAttackMove(foes.Concat(engines).Where(field.IsAlive).ToList(), center);
                            }
                            if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) + Alive(field, engines) == 0)) break;
                        }
                        int g = Alive(field, guards), f = Alive(field, foes);
                        guardLeft += g;
                        foeLeft += f;
                        engineLeft += Alive(field, engines);
                        if (g > 0 && (!c.Fort || standing)) held++;
                        if (c.Fort && !standing) fell++;
                        if (standing) wall += field.HealthOf(fort) / full;
                    }
                    Ground.AppendLine($"| {name} | {(c.Fort ? "있음" : "없음")} | {(c.Catapults > 0 ? "투석기 호위" : c.AtWall ? "목책 치기" : "공격 이동")} | {c.Ratio} | {swords} + {c.Catapults} | {held}/{Rounds} | {(c.Fort ? $"{fell}/{Rounds}" : "-")} | {guardLeft / Rounds:F0}/20 | {foeLeft / Rounds:F0}/{swords} | {(c.Fort ? $"{wall / Rounds * 100f:F0}%" : "-")} | {engineLeft / Rounds:F1}/{c.Catapults} | {(fell > 0 ? $"{fellAt / fell:F0}" : "-")} |");
                }
            }
            Write("ground-balance.md", "# 고지대·산성·보급 측정\n" + Ground);
        }

        /// <summary>
        /// 언덕 지킴 보너스 (HillGuardRules, 사용자 결정 2026-12-26) 확인: 양쪽 모두 부대, 병사 간격 0.54m, 계단형 2단계 언덕.
        /// 켜기: PJ1_SIMHILLGUARD=1, 결과 unity/Logs/hill-guard.md. 목표 = 근접끼리 1.35배까지 버팀.
        /// </summary>
        [Test]
        public void 측정_언덕_지킴_보너스()
        {
            if (Off("PJ1_SIMHILLGUARD")) return;
            const int Guards = 40, Repeat = 3;   // 4가지 싸움 × 보너스 2 × 자리 2 × 비율 3 × 3판 = 144판
            const float Gap = 0.54f;
            var ratios = new[] { 1.2f, 1.35f, 1.5f };   // 목표: 1.35배까지 버티고 1.5배부터 짐
            var report = new StringBuilder($"# 언덕 지킴 보너스: {Guards}기 부대가 2단계 언덕을 지킴 ({Repeat}판, 최대 180초, 간격 {Gap}m)\n\n"
                + "칸 = 지키는 쪽이 이긴 판 수 (남은 지킴이 / 남은 공격). 꼭대기 끝은 y=-24.\n\n"
                + "| 지킴 | 공격 | 보너스 | 자리 | " + string.Join(" | ", ratios.Select(x => $"{x}배")) + " |\n|---|---|---|---|" + string.Concat(ratios.Select(_ => "---|")) + "\n");
            var sword = UnitCatalog.Swordsman; var spear = UnitCatalog.Spearman; var archer = UnitCatalog.Archer;
            // 마지막 둘: 궁병이 섞인 지킴(근접만 받는지), 아래에서 궁병으로 치기(여전히 답이 되는지)
            var fights = new (string Name, UnitType[] Guard, UnitType[] Foe)[]
            {
                ("검병 | 검병", new[] { sword }, new[] { sword }), ("창병 | 창병", new[] { spear }, new[] { spear }),
                ("검병·궁병 반반 | 검병·궁병 반반", new[] { sword, archer }, new[] { sword, archer }), ("검병 | 궁병", new[] { sword }, new[] { archer }),
            };
            // 첫 줄이 앞, 섞인 부대는 앞 병종부터 앞줄에
            List<Entity> Squad(Battlefield field, UnitType[] types, int n, byte team, float2 front, float2 facing)
            {
                var units = Enumerable.Range(0, n).Select(i => field.Spawn(types[i * types.Length / n], team,
                    front + new float2(i % 20 - (math.min(n, 20) - 1) * 0.5f, 0) * Gap - facing * (i / 20 * Gap), facing)).ToList();
                foreach (var u in units) field.SquadsOf(team).EnlistNew(u, _ => true, 0);
                field.SetSquadFront(units, facing);
                return units;
            }
            foreach (var (name, guardTypes, foeTypes) in fights)
                foreach (bool on in new[] { false, true })
                    foreach (var (place, front) in new[] { ("끝에서 6m 안쪽", -18f), ("끝에 붙어 섬", -23f) })
                    {
                        var cells = new List<string>();
                        foreach (float ratio in ratios)
                        {
                            int held = 0;
                            float guardLeft = 0, foeLeft = 0;
                            for (int round = 0; round < Repeat; round++)
                            {
                                using var field = new Battlefield(Hill(12, 2, true)) { HillGuardOn = on };
                                var guards = Squad(field, guardTypes, Guards, 0, new float2(0, front), -Up);
                                var foes = Squad(field, foeTypes, (int)math.round(Guards * ratio), 1, new float2((round - (Repeat - 1) * 0.5f) * 2.5f, -65f), Up);
                                field.IssueAttackMove(foes, new float2(0, front));
                                for (int t = 0; t < 180 * 60; t++)
                                {
                                    field.Tick();
                                    if (t % 30 == 0 && (Alive(field, guards) == 0 || Alive(field, foes) == 0)) break;
                                }
                                int g = Alive(field, guards), f = Alive(field, foes);
                                guardLeft += g;
                                foeLeft += f;
                                if (g > 0 && f == 0) held++;
                            }
                            cells.Add($"{held}/{Repeat} ({guardLeft / Repeat:F0} / {foeLeft / Repeat:F0})");
                        }
                        report.AppendLine($"| {name} | {(on ? "켬" : "끔")} | {place} | {string.Join(" | ", cells)} |");
                    }
            Write("hill-guard.md", report.ToString());
        }

        [Test]
        public void 측정_보급_밖_굶주림까지()
        {
            if (Off("PJ1_SIMGROUND")) return;
            using var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-150, -150));
            var men = Block(field, UnitCatalog.Swordsman, 200, 0, new float2(50, 50), Up, 20);
            var roster = field.SquadsOf(0);
            foreach (var u in men) roster.EnlistNew(u, _ => true, 0);
            Assert.That(roster.Squads[0].Count, Is.EqualTo(200));
            float first = -1, second = -1;
            for (int t = 0; t < 8 * 60 * 60 && second < 0; t++)
            {
                field.Tick();
                if (first < 0 && roster.Squads[0].StarvationStage >= 1) first = t * SimTime.TickSeconds;
                if (roster.Squads[0].StarvationStage >= 2) second = t * SimTime.TickSeconds;
            }
            Ground.AppendLine($"\n## 보급: 가득 채운 200기 부대가 보급 밖에 있으면 {first / 60f:F1}분에 굶주림 1단계, {second / 60f:F1}분에 2단계 (팀 식량 {field.EconomyOf(0).Food:F0} 남음 = 부대 식량만 씀)");
            Write("ground-balance.md", "# 고지대·산성·보급 측정\n" + Ground);
        }

        [UnityTest, Timeout(4 * 60 * 60 * 1000)]
        public IEnumerator 측정_나무_모자람()
        {
            if (Off("PJ1_SIMWOOD")) yield break;
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMWOOD_SEEDS"), out var n) && n > 0 ? n : 3;
            var only = Environment.GetEnvironmentVariable("PJ1_SIMWOOD_ONLY");   // 안 이름의 일부 (예: 지금), 비우면 모두
            if (string.IsNullOrEmpty(only)) only = null;
            const int Minutes = 20;
            var report = new StringBuilder($"# 나무·돌 비용 측정 (AI 2팀 보통, {Minutes}분, 판 {seeds}개, 팀 평균)\n\n"
                + "건물 막힘 = 짓는 것이 없고 병영이 상한보다 적고 병영 식량은 있는데 나무가 모자란 판단. 훈련 막힘 = 빈 병영이 있고 창병 묶음 식량은 있는데 나무가 모자란 판단.\n판단 직후의 자원으로 바깥에서 본 어림값이다 (AI 코드는 고치지 않음).\n\n"
                + "| 안 | 건물 막힘 % | 훈련 막힘 % | 둘 중 하나 % | 돌 모자람 % | 첫 병영 완성 (분) | 병영 없는 팀 | 10분 병력 | 20분 병력 | 20분 병영 | 20분 나무 | 20분 돌 |\n|---|---|---|---|---|---|---|---|---|---|---|---|\n");
            // 못 자란 팀·일찍 끝난 판이 비율을 흐리는지 보려고 팀마다도 적는다 (비율은 끝날 때까지의 판단)
            var perTeam = new StringBuilder("\n## 팀별\n\n| 안 | 시드 | 팀 | 판 | 나무 막힘 % | 판단 수 | 첫 병영 (분) | 만든 병력 | 끝날 때 나무 |\n|---|---|---|---|---|---|---|---|---|\n");
            var barracks = BuildingCatalog.Barracks; var farm = BuildingCatalog.Farm; var store = BuildingCatalog.Storehouse;
            var old = (barracks.WoodCost, farm.WoodCost, store.WoodCost);
            var spear = EconomyRules.BatchPrice(UnitCatalog.Spearman);
            var sword = EconomyRules.BatchPrice(UnitCatalog.Swordsman);
            try
            {
                foreach (var (name, b, f, s, start) in new[] { ("지금", old.Item1, old.Item2, old.Item3, 0f), ("건물 나무 2/3", 55f, 20f, 40f, 0f), ("시작 나무 200", old.Item1, old.Item2, old.Item3, 100f) })
                {
                    if (only != null && !name.Contains(only)) continue;
                    barracks.WoodCost = b; farm.WoodCost = f; store.WoodCost = s;
                    int thinks = 0, build = 0, train = 0, any = 0, stone = 0, teams = 0, never = 0, teams10 = 0, teams20 = 0;
                    float firstSum = 0, army10 = 0, army20 = 0, bar20 = 0, wood20 = 0, stone20 = 0;
                    for (int seed = 0; seed < seeds; seed++)
                    {
                        using var session = new PlaySession(new PlaySession.Options { Seed = 1000 + seed, Teams = 2, PlayerAi = true });
                        var field = session.Battlefield;
                        var seen = new int[2];
                        var blocked = new int[2];
                        float ended = Minutes;
                        var first = new[] { -1f, -1f };
                        if (start > 0f)
                            for (byte t = 0; t < 2; t++)
                                typeof(TeamEconomy).GetProperty("Wood").SetValue(field.EconomyOf(t), field.EconomyOf(t).Wood + start);
                        for (int tick = 1; tick <= Minutes * 3600; tick++)
                        {
                            session.Tick();
                            foreach (var ai in session.Ais)
                            {
                                if (ai.Thinks == seen[ai.Team]) continue;
                                seen[ai.Team] = ai.Thinks;
                                var e = field.EconomyOf(ai.Team);
                                var infos = field.BuildingsOf(ai.Team).Select(x => (Entity: x, Info: field.BuildingOf(x))).ToList();
                                var bars = infos.Where(x => x.Info.Kind == BuildingKind.Barracks).ToList();
                                if (first[ai.Team] < 0 && bars.Any(x => x.Info.Complete)) first[ai.Team] = tick * SimTime.TickSeconds / 60f;
                                bool idle = bars.Any(x => x.Info.Complete && field.QueueLength(x.Entity) == 0);
                                bool wantsBuild = infos.All(x => x.Info.Complete && !x.Info.Upgrading) && bars.Count < TeamAi.MaxBarracks && e.Food >= barracks.FoodCost && e.Wood < barracks.WoodCost;
                                bool wantsTrain = idle && e.Food >= spear.Food + TeamAi.ArmyFoodReserve && e.Wood < spear.Wood;
                                thinks++;
                                if (wantsBuild) build++;
                                if (wantsTrain) train++;
                                if (wantsBuild || wantsTrain) { any++; blocked[ai.Team]++; }
                                if (idle && e.Food >= sword.Food + TeamAi.ArmyFoodReserve && e.Stone < sword.Stone) stone++;
                            }
                            if (tick == 10 * 3600 || tick == 20 * 3600)
                                for (byte t = 0; t < 2; t++)
                                {
                                    int army = field.UnitsOf(t).Count(u => field.TypeOf(u) != null && field.TypeOf(u).Id != UnitCatalog.Worker.Id && !field.TypeOf(u).Stats.IsScout && !field.IsSupplyCart(u));
                                    if (tick == 10 * 3600) { army10 += army; teams10++; continue; }
                                    army20 += army; teams20++;
                                    bar20 += field.BuildingsOf(t).Count(x => field.BuildingOf(x).Kind == BuildingKind.Barracks && field.BuildingOf(x).Complete);
                                    wood20 += field.EconomyOf(t).Wood; stone20 += field.EconomyOf(t).Stone;
                                }
                            if (tick % 600 == 0) yield return null;
                            if (session.TeamsAlive < 2) { ended = tick * SimTime.TickSeconds / 60f; break; }   // 끝난 판은 그 뒤 평균에서 뺀다
                        }
                        for (byte t = 0; t < 2; t++)
                        {
                            var e = field.EconomyOf(t);
                            perTeam.Append($"| {name} | {1000 + seed} | {t} | {(ended < Minutes ? $"{ended:F1}분에 끝남" : "20분까지")} | {100f * blocked[t] / math.max(1, seen[t]):F0} | {seen[t]} | {(first[t] < 0 ? "없음" : $"{first[t]:F1}")} | {e?.UnitsTrained ?? 0} | {e?.Wood ?? 0f:F0} |\n");
                        }
                        foreach (float v in first) { teams++; if (v < 0) never++; else firstSum += v; }
                        UnityEngine.Debug.Log($"[wood] {name} 판 {seed} 끝");
                    }
                    string P(int v) => $"{100f * v / math.max(1, thinks):F0}";
                    string A(float v, int c) => c == 0 ? "-" : $"{v / c:F1}";
                    report.Append($"| {name} | {P(build)} | {P(train)} | {P(any)} | {P(stone)} | {A(firstSum, teams - never)} | {never}/{teams} | {A(army10, teams10)} | {A(army20, teams20)} | {A(bar20, teams20)} | {A(wood20, teams20)} | {A(stone20, teams20)} |\n");
                    Write("wood-balance.md", report + perTeam.ToString());
                }
            }
            finally { (barracks.WoodCost, farm.WoodCost, store.WoodCost) = old; }
        }
    }
}
