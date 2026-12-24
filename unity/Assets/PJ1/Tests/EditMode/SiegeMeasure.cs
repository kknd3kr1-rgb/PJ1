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
    /// 공성 병기 수치 측정 (설계 13-11 임시값, 세션 7 2026-12-24). 평소에는 건너뛴다.
    /// 켜기: PJ1_SIMSIEGE=1. 결과: unity/Logs/siege-balance.md. 값 = 식량+나무+돌, 병력은 병영 묶음 값(4기 = 한 기 값 × 2).
    /// </summary>
    public class SiegeMeasure
    {
        static bool Off => Environment.GetEnvironmentVariable("PJ1_SIMSIEGE") != "1";
        static readonly StringBuilder Report = new();

        static float Sum(Cost c) => c.Food + c.Wood + c.Stone;
        static float ValueOf(UnitType t) => Sum(EconomyRules.BatchPrice(t)) / EconomyRules.BatchCount(t);

        static void Write()
        {
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "siege-balance.md"));
            File.WriteAllText(path, "# 공성 병기 측정 (설계 13-11 임시값)\n" + Report);
            UnityEngine.Debug.Log($"[simsiege] → {path}");
        }

        /// <summary>앞(+y)을 보는 줄 맞춘 무리. center = 맨 앞줄 가운데.</summary>
        static List<Entity> Block(Battlefield field, UnitType type, int n, byte team, float2 center, float2 facing, int perRow = 20)
            => Enumerable.Range(0, n).Select(i => field.Spawn(type, team,
                center + new float2(i % perRow - (math.min(n, perRow) - 1) * 0.5f, 0) * 1.3f - facing * (i / perRow * 1.3f), facing)).ToList();

        static List<Entity> Siege(Battlefield field, SiegeKind kind, int n, float2 center)
            => Enumerable.Range(0, n).Select(i => field.SpawnSiege(kind, 0, center + new float2((i - (n - 1) * 0.5f) * 4f, 0), new float2(0, 1))).ToList();

        static readonly float2 Up = new(0, 1);

        [Test]
        public void 측정_건물_부수기()
        {
            if (Off) return;
            Report.AppendLine("\n## 1. 지키는 사람 없는 건물 부수기 (35m 앞에서 출발, 최대 180초)\n");
            Report.AppendLine("| 건물 (체력) | 공격 쪽 | 값 | 첫 피해 (초) | 무너짐 (초) | 치기 시작한 뒤 (초) |\n|---|---|---|---|---|---|");
            foreach (var kind in new[] { BuildingKind.Barracks, BuildingKind.CommandCenter, BuildingKind.PlainFort })
            {
                foreach (var (name, value, spawn) in new (string, float, Func<Battlefield, float2, List<Entity>>)[]
                {
                    ("충차 1", Sum(SiegeRules.RamPrice), (f, at) => Siege(f, SiegeKind.Ram, 1, at)),
                    ("충차 3", 3 * Sum(SiegeRules.RamPrice), (f, at) => Siege(f, SiegeKind.Ram, 3, at)),
                    ("투석기 1", Sum(SiegeRules.CatapultPrice), (f, at) => Siege(f, SiegeKind.Catapult, 1, at)),
                    ("투석기 3", 3 * Sum(SiegeRules.CatapultPrice), (f, at) => Siege(f, SiegeKind.Catapult, 3, at)),
                    ("망치병 20", 20 * ValueOf(UnitCatalog.Hammerman), (f, at) => Block(f, UnitCatalog.Hammerman, 20, 0, at, Up)),
                    ("검병 40", 40 * ValueOf(UnitCatalog.Swordsman), (f, at) => Block(f, UnitCatalog.Swordsman, 40, 0, at, Up)),
                })
                {
                    using var field = new Battlefield(new TerrainMap(120, 120, 2f));
                    var building = field.SpawnBuilding(kind, 1, float2.zero);
                    var units = spawn(field, new float2(0, -BuildingCatalog.Of(kind).Radius - 35f));
                    field.IssueAttack(units, building);
                    float full = field.HealthOf(building), first = -1, end = -1;
                    for (int t = 0; t < 180 * 60; t++)
                    {
                        field.Tick();
                        bool gone = !field.IsBuilding(building);
                        if (first < 0 && (gone || field.HealthOf(building) < full)) first = t * SimTime.TickSeconds;
                        if (gone) { end = t * SimTime.TickSeconds; break; }
                    }
                    string took = end >= 0 ? $"{end - first:F0}" : $"못 부숨 (체력 {field.HealthOf(building) / full:P0} 남음)";
                    Report.AppendLine($"| {BuildingCatalog.Of(kind).Name} ({full:F0}) | {name} | {value:F0} | {first:F0} | {(end >= 0 ? $"{end:F0}" : "-")} | {took} |");
                }
            }
            Write();
        }

        [Test]
        public void 측정_호위_없을_때_버티기()
        {
            if (Off) return;
            Report.AppendLine("\n## 2. 호위 없는 공성 병기가 버티는 시간 (적이 공격하러 옴, 최대 120초)\n");
            Report.AppendLine("| 병기 | 적 | 첫 피해 뒤 부서짐 (초) |\n|---|---|---|");
            foreach (var kind in new[] { SiegeKind.Ram, SiegeKind.Catapult })
                foreach (var (type, n) in new[] { (UnitCatalog.Archer, 20), (UnitCatalog.Crossbowman, 20), (UnitCatalog.Spearman, 10), (UnitCatalog.Swordsman, 10), (UnitCatalog.Swordsman, 20), (UnitCatalog.SwordCavalry, 10) })
                {
                    using var field = new Battlefield(new TerrainMap(120, 120, 2f));
                    var target = field.SpawnSiege(kind, 0, float2.zero, Up);
                    var foes = Block(field, type, n, 1, new float2(0, 30f), -Up);
                    field.IssueAttack(foes, target);
                    float full = field.HealthOf(target), first = -1, end = -1;
                    for (int t = 0; t < 120 * 60; t++)
                    {
                        field.Tick();
                        bool gone = !field.IsAlive(target);
                        if (first < 0 && (gone || field.HealthOf(target) < full)) first = t * SimTime.TickSeconds;
                        if (gone) { end = t * SimTime.TickSeconds; break; }
                    }
                    Report.AppendLine($"| {SiegeRules.NameOf(kind)} | {type.Name} {n} | {(end >= 0 ? $"{end - first:F1}" : "살아남음")} |");
                }
            Write();
        }

        [Test]
        public void 측정_투석기가_무리를_쏘기()
        {
            if (Off) return;
            Report.AppendLine("\n## 3. 투석기가 15m 앞(시야 20m 안)에 멈춰 선 검병 100기를 60초 쏘기 (검병은 때리지 않음)\n");
            Report.AppendLine("| 투석기 | 값 | 쓰러뜨린 검병 | 준 피해 | 검병 몇 기 값인지 |\n|---|---|---|---|---|");
            foreach (int n in new[] { 1, 3, 5 })
            {
                using var field = new Battlefield(new TerrainMap(120, 120, 2f));
                Siege(field, SiegeKind.Catapult, n, float2.zero);
                var spots = Block(field, UnitCatalog.Swordsman, 100, 1, new float2(0, 15f), -Up, 10);
                var at = spots.Select(field.PositionOf).ToList();
                for (int t = 0; t < 60 * 60; t++)
                {
                    if (t % 30 == 0)   // 제자리에 붙들어 둔다
                        for (int i = 0; i < spots.Count; i++)
                            if (field.IsAlive(spots[i])) field.EntityManager.SetComponentData(spots[i], new Position { Value = at[i] });
                    field.Tick();
                }
                int dead = spots.Count(u => !field.IsAlive(u));
                float damage = spots.Sum(u => UnitCatalog.Swordsman.Stats.MaxHp - (field.IsAlive(u) ? field.HealthOf(u) : 0f));
                float value = n * Sum(SiegeRules.CatapultPrice);
                Report.AppendLine($"| {n} | {value:F0} | {dead} | {damage:F0} | {value / ValueOf(UnitCatalog.Swordsman):F0} |");
            }
            Write();
        }

        [Test]
        public void 측정_지키는_성채_공격()
        {
            if (Off) return;
            const int Army = 160;
            Report.AppendLine($"\n## 4. 궁병 40·검병 20이 지키는 평야 성채를 같은 값의 군대로 공격 (최대 180초, 3판)\n");
            Report.AppendLine($"기준 = 검병 {Army}기. 공성 병기를 넣은 만큼 검병을 뺀다.\n");
            Report.AppendLine("| 공격 쪽 | 판 | 성채 | 지키는 쪽 남음 | 공격 보병 남음 | 병기 남음 | 끝난 때 (초) | 성 한가운데까지 가장 가까이: 검병 / 병기 (m) |\n|---|---|---|---|---|---|---|---|");
            foreach (var (name, rams, catapults) in new[] { ("보병만", 0, 0), ("충차 2", 2, 0), ("충차 4", 4, 0), ("투석기 2", 0, 2), ("투석기 4", 0, 4), ("충차 2·투석기 2", 2, 2) })
            {
                float spent = rams * Sum(SiegeRules.RamPrice) + catapults * Sum(SiegeRules.CatapultPrice);
                int infantry = Army - (int)math.round(spent / ValueOf(UnitCatalog.Swordsman));
                for (int seed = 0; seed < 3; seed++)
                {
                    using var field = new Battlefield(new TerrainMap(150, 150, 2f));
                    var fort = field.SpawnBuilding(BuildingKind.PlainFort, 1, float2.zero);
                    float shift = (seed - 1) * 6f;   // 판마다 오는 자리를 조금씩 다르게
                    var guards = Block(field, UnitCatalog.Archer, 40, 1, new float2(0, -5f), -Up, 10);
                    guards.AddRange(Block(field, UnitCatalog.Swordsman, 20, 1, new float2(0, -8f), -Up, 10));
                    var men = Block(field, UnitCatalog.Swordsman, infantry, 0, new float2(shift, -50f), Up);
                    var engines = Siege(field, SiegeKind.Ram, rams, new float2(shift - 12f, -46f));
                    engines.AddRange(Siege(field, SiegeKind.Catapult, catapults, new float2(shift + 12f, -46f)));
                    field.IssueAttackMove(men, float2.zero);
                    if (engines.Count > 0) field.IssueAttack(engines, fort);
                    float full = field.HealthOf(fort), end = 180f, fell = -1f, menNear = 999f, engineNear = 999f;
                    for (int t = 0; t < 180 * 60; t++)
                    {
                        field.Tick();
                        if (fell < 0 && !field.IsBuilding(fort)) fell = t * SimTime.TickSeconds;
                        if (t % 30 != 0) continue;
                        foreach (var u in men) if (field.IsAlive(u)) menNear = math.min(menNear, math.length(field.PositionOf(u)));
                        foreach (var u in engines) if (field.IsAlive(u)) engineNear = math.min(engineNear, math.length(field.PositionOf(u)));
                        bool menGone = !men.Any(field.IsAlive), guardsGone = !guards.Any(field.IsAlive);
                        if ((menGone && !engines.Any(field.IsAlive)) || (guardsGone && fell >= 0)) { end = t * SimTime.TickSeconds; break; }
                    }
                    string state = fell >= 0 ? $"{fell:F0}초에 무너짐" : $"체력 {field.HealthOf(fort) / full:P0}";
                    Report.AppendLine($"| {name} + 검병 {infantry} | {seed + 1} | {state} | {guards.Count(field.IsAlive)}/60 | {men.Count(field.IsAlive)}/{infantry} | {engines.Count(field.IsAlive)}/{engines.Count} | {end:F0} | {menNear:F1} / {(engines.Count > 0 ? $"{engineNear:F1}" : "-")} |");
                }
            }
            Write();
        }

        /// <summary>
        /// 충차 체력 후보 비교 (게임 수치는 바꾸지 않고 시험용 능력치로). 궁병은 성문 앞이 시야·사거리에 드는 자리에 선다.
        /// </summary>
        [Test]
        public void 측정_충차_후보()
        {
            if (Off) return;
            Entity Ram(Battlefield f, int hp, float2 at)
            {
                var stats = SiegeRules.Ram;
                stats.MaxHp = hp;
                return f.Spawn(stats, 0, at, Up);
            }
            Report.AppendLine("\n## 5. 충차 후보 (체력만 바꿈)\n");
            Report.AppendLine("궁병 40·검병 20이 지키는 평야 성채를 충차 3 + 검병 145기로 공격 (최대 120초).\n");
            Report.AppendLine("| 충차 체력 | 호위 | 판 | 성채 | 충차 남음 | 검병 남음 | 지키는 쪽 남음 |\n|---|---|---|---|---|---|---|");
            foreach (int hp in new[] { 500, 750, 1000 })
                foreach (int escort in new[] { 0, 145 })
                    for (int seed = 0; seed < 3; seed++)
                    {
                        using var field = new Battlefield(new TerrainMap(150, 150, 2f));
                        var fort = field.SpawnBuilding(BuildingKind.PlainFort, 1, float2.zero);
                        float shift = (seed - 1) * 6f;
                        var guards = Block(field, UnitCatalog.Archer, 40, 1, new float2(0, -5f), -Up, 10);
                        guards.AddRange(Block(field, UnitCatalog.Swordsman, 20, 1, new float2(0, -8f), -Up, 10));
                        var men = Block(field, UnitCatalog.Swordsman, escort, 0, new float2(shift, -50f), Up);
                        var rams = Enumerable.Range(0, 3).Select(i => Ram(field, hp, new float2(shift + (i - 1) * 4f, -44f))).ToList();
                        if (men.Count > 0) field.IssueAttackMove(men, float2.zero);
                        field.IssueAttack(rams, fort);
                        float full = field.HealthOf(fort), fell = -1f;
                        for (int t = 0; t < 120 * 60 && fell < 0; t++)
                        {
                            field.Tick();
                            if (!field.IsBuilding(fort)) fell = t * SimTime.TickSeconds;
                            else if (t % 30 == 0 && !rams.Any(field.IsAlive)) break;
                        }
                        string state = fell >= 0 ? $"{fell:F0}초에 무너짐" : $"체력 {field.HealthOf(fort) / full:P0}";
                        Report.AppendLine($"| {hp} | 검병 {escort} | {seed + 1} | {state} | {rams.Count(field.IsAlive)}/3 | {men.Count(field.IsAlive)}/{escort} | {guards.Count(field.IsAlive)}/60 |");
                    }
            Report.AppendLine("\n| 충차 체력 (호위 없음) | 적 | 첫 피해 뒤 부서짐 (초) |\n|---|---|---|");
            foreach (int hp in new[] { 500, 750, 1000 })
                foreach (var (type, n) in new[] { (UnitCatalog.Archer, 20), (UnitCatalog.Swordsman, 20) })
                {
                    using var field = new Battlefield(new TerrainMap(120, 120, 2f));
                    var ram = Ram(field, hp, float2.zero);
                    field.IssueAttack(Block(field, type, n, 1, new float2(0, 30f), -Up), ram);
                    float first = -1, end = -1;
                    for (int t = 0; t < 120 * 60 && end < 0; t++)
                    {
                        field.Tick();
                        bool gone = !field.IsAlive(ram);
                        if (first < 0 && (gone || field.HealthOf(ram) < hp)) first = t * SimTime.TickSeconds;
                        if (gone) end = t * SimTime.TickSeconds;
                    }
                    Report.AppendLine($"| {hp} | {type.Name} {n} | {(end >= 0 ? $"{end - first:F1}" : "살아남음")} |");
                }
            Write();
        }

        /// <summary>
        /// 완성된 성이 공성 병기 아닌 유닛에게 받는 피해 배율 k 후보 비교 (목표: 보병만 60초 이상, 충차 3 + 호위 30~60초, 투석기 2 + 호위 60초 안).
        /// 게임 규칙 대신 성 체력과 공성 병기의 피해를 똑같이 1/k 배로 키워 흉내 낸다 (공성 병기 피해는 건물에만 쓰이므로 결과가 같다).
        /// </summary>
        [Test]
        public void 측정_성이_보병에게_받는_피해_후보()
        {
            if (Off) return;
            Report.AppendLine("\n## 6. 성이 무너지는 시간 (배율 1 = 게임 규칙 그대로)\n");
            Report.AppendLine("궁병 40·검병 20이 지키는 평야 성채 1단계, 공격 쪽 값은 모두 검병 160기와 같음, 최대 240초, 3판.\n");
            Report.AppendLine("| 배율 | 공격 쪽 | 무너진 때 (초, 판별) | 못 부쉈을 때 성 체력 | 공격 보병 남음 | 병기 남음 |\n|---|---|---|---|---|---|");
            float budget = 160 * ValueOf(UnitCatalog.Swordsman);
            foreach (float k in new[] { 1f })   // 1 = 게임 규칙 그대로. 다른 값은 지금 규칙에 더 곱한 배율을 흉내 낸다
                foreach (var (name, type, rams, catapults) in new[]
                {
                    ("검병만", UnitCatalog.Swordsman, 0, 0), ("망치병만", UnitCatalog.Hammerman, 0, 0),
                    ("충차 3 + 검병", UnitCatalog.Swordsman, 3, 0), ("투석기 2 + 검병", UnitCatalog.Swordsman, 0, 2),
                })
                {
                    int infantry = (int)math.round((budget - rams * Sum(SiegeRules.RamPrice) - catapults * Sum(SiegeRules.CatapultPrice)) / ValueOf(type));
                    var fallen = new List<string>();
                    var left = new List<string>();
                    var menLeft = new List<int>();
                    var enginesLeft = new List<int>();
                    for (int seed = 0; seed < 3; seed++)
                    {
                        using var field = new Battlefield(new TerrainMap(150, 150, 2f));
                        var fort = field.SpawnBuilding(BuildingKind.PlainFort, 1, float2.zero);
                        float full = field.HealthOf(fort) / k;
                        field.EntityManager.SetComponentData(fort, new Health { Value = full });
                        float shift = (seed - 1) * 6f;
                        var guards = Block(field, UnitCatalog.Archer, 40, 1, new float2(0, -5f), -Up, 10);
                        guards.AddRange(Block(field, UnitCatalog.Swordsman, 20, 1, new float2(0, -8f), -Up, 10));
                        var men = Block(field, type, infantry, 0, new float2(shift, -50f), Up);
                        var engines = new List<Entity>();
                        UnitStats Strong(UnitStats stats) { stats.Damage /= k; return stats; }
                        for (int i = 0; i < rams; i++) engines.Add(field.Spawn(Strong(SiegeRules.Ram), 0, new float2(shift + (i - 1) * 4f, -44f), Up));
                        for (int i = 0; i < catapults; i++) engines.Add(field.Spawn(Strong(SiegeRules.Catapult), 0, new float2(shift + (i * 2 - 1) * 3f, -46f), Up));
                        field.IssueAttackMove(men, float2.zero);
                        if (engines.Count > 0) field.IssueAttack(engines, fort);
                        float fell = -1f;
                        for (int t = 0; t < 240 * 60 && fell < 0; t++)
                        {
                            field.Tick();
                            if (!field.IsBuilding(fort)) fell = t * SimTime.TickSeconds;
                            else if (t % 30 == 0 && !men.Any(field.IsAlive) && !engines.Any(field.IsAlive)) break;
                        }
                        fallen.Add(fell >= 0 ? $"{fell:F0}" : "-");
                        if (fell < 0) left.Add($"{field.HealthOf(fort) / full:P0}");
                        menLeft.Add(men.Count(field.IsAlive));
                        enginesLeft.Add(engines.Count(field.IsAlive));
                    }
                    Report.AppendLine($"| {k:0.00} | {name} {infantry} | {string.Join(" / ", fallen)} | {(left.Count > 0 ? string.Join(" / ", left) : "-")} | {string.Join(" / ", menLeft)} | {(rams + catapults > 0 ? string.Join(" / ", enginesLeft) : "-")} |");
                }
            Write();
        }
    }
}
