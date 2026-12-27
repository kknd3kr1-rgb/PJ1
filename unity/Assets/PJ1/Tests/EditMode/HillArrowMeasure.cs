using System;
using System.Collections.Generic;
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
    /// 언덕 지킴 보너스가 화살에도 ÷1.4 를 줄지 정하는 확인 측정 (사용자 결정 2026-12-26 "먼저 재고 정하기", 세션 6). 평소에는 건너뛴다.
    /// 켜기: PJ1_SIMHILLARROW=1, 결과 unity/Logs/hill-arrow.md. 2가지 싸움 × 규칙 2 × 자리 2 × 비율 3 × 3판 = 72판.
    /// 게임 코드는 그대로 두고, "화살은 그대로 받음"은 쏜 직후의 화살 피해에서 ÷1.4 를 되돌려 잰다 (<see cref="ArrowUndo"/>).
    /// </summary>
    public class HillArrowMeasure
    {
        const int Guards = 40, Repeat = 3;
        const float Gap = 0.54f;
        static readonly float2 Up = new(0, 1);

        /// <summary>가운데 48m 정사각형 2단계 언덕 + 둘레 6m 1단계 띠 (GroundMeasure 의 계단형 언덕과 같음).</summary>
        static TerrainMap Hill()
        {
            var map = new TerrainMap(120, 120, 2f);
            map.Fill(45, 45, 74, 74, TerrainType.Mountain);
            for (int y = 45; y <= 74; y++)
                for (int x = 45; x <= 74; x++)
                    map.SetMountainLevel(x, y, x >= 48 && x <= 71 && y >= 48 && y <= 71 ? 2 : 1);
            return map;
        }

        /// <summary>
        /// 틱마다: 새로 쏜 화살 가운데 언덕 지킴 보너스를 받는 유닛에게 가는 것의 피해를 되돌린다 (off 면 세기만 한다).
        /// 피해는 쏠 때 정해지므로, 쏘기 전(틱 시작)의 보너스 표시로 가린다. 날아가는 피해 예약(IncomingDamage)도 같이 맞춘다.
        /// </summary>
        sealed class ArrowUndo
        {
            readonly Battlefield _field;
            readonly bool _undo;
            readonly EntityQuery _query;
            readonly HashSet<Entity> _seen = new(), _guarding = new();

            public int Arrows { get; private set; }
            public double Damage { get; private set; }

            public ArrowUndo(Battlefield field, bool undo)
            {
                _field = field;
                _undo = undo;
                _query = field.EntityManager.CreateEntityQuery(typeof(Projectile));
            }

            public void Tick()
            {
                _guarding.Clear();
                foreach (var u in _field.Units()) if (u.Strategy.HillGuard) _guarding.Add(u.Entity);
                _field.Tick();
                var em = _field.EntityManager;
                using var arrows = _query.ToEntityArray(Allocator.Temp);
                foreach (var a in arrows)
                {
                    if (!_seen.Add(a)) continue;
                    var p = em.GetComponentData<Projectile>(a);
                    if (p.Splash > 0f || !_guarding.Contains(p.Target) || !em.Exists(p.Target)) continue;
                    if (_undo)
                    {
                        float more = p.Damage * (HillGuardRules.Bonus - 1f);
                        p.Damage += more;
                        em.SetComponentData(a, p);
                        var incoming = em.GetComponentData<IncomingDamage>(p.Target);
                        incoming.Value += more;
                        em.SetComponentData(p.Target, incoming);
                    }
                    Arrows++;
                    Damage += p.Damage;
                }
            }
        }

        // 첫 줄이 앞, 섞인 부대는 앞 병종부터 앞줄에 (GroundMeasure.측정_언덕_지킴_보너스 와 같음)
        static List<Entity> Squad(Battlefield field, UnitType[] types, int n, byte team, float2 front, float2 facing)
        {
            var units = Enumerable.Range(0, n).Select(i => field.Spawn(types[i * types.Length / n], team,
                front + new float2(i % 20 - (math.min(n, 20) - 1) * 0.5f, 0) * Gap - facing * (i / 20 * Gap), facing)).ToList();
            foreach (var u in units) field.SquadsOf(team).EnlistNew(u, _ => true, 0);
            field.SetSquadFront(units, facing);
            return units;
        }

        static (int Guards, int Foes, ArrowUndo Arrows) Fight(UnitType[] guardTypes, UnitType[] foeTypes, float ratio, float front, int round, bool undo, int seconds = 180)
        {
            using var field = new Battlefield(Hill());
            var guards = Squad(field, guardTypes, Guards, 0, new float2(0, front), -Up);
            var foes = Squad(field, foeTypes, (int)math.round(Guards * ratio), 1, new float2((round - (Repeat - 1) * 0.5f) * 2.5f, -65f), Up);
            field.IssueAttackMove(foes, new float2(0, front));
            var arrows = new ArrowUndo(field, undo);
            int Alive(List<Entity> units) => units.Count(field.IsAlive);
            for (int t = 0; t < seconds * 60; t++)
            {
                arrows.Tick();
                if (t % 30 == 0 && (Alive(guards) == 0 || Alive(foes) == 0)) break;
            }
            return (Alive(guards), Alive(foes), arrows);
        }

        [Test]
        public void 측정_언덕_지킴_화살()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMHILLARROW") != "1") return;
            var ratios = new[] { 1.2f, 1.35f, 1.5f };
            var sword = UnitCatalog.Swordsman; var spear = UnitCatalog.Spearman; var archer = UnitCatalog.Archer;
            var fights = new (string Name, UnitType[] Guard, UnitType[] Foe)[]
            {
                ("창병 | 궁병", new[] { spear }, new[] { archer }),
                ("검병·궁병 반반 | 검병·궁병 반반", new[] { sword, archer }, new[] { sword, archer }),
            };
            var report = new StringBuilder($"# 언덕 지킴 보너스와 화살: {Guards}기 부대가 2단계 언덕을 지킴 (보너스 켬, {Repeat}판, 최대 180초, 간격 {Gap}m)\n\n"
                + "칸 = 지키는 쪽이 이긴 판 수 (남은 지킴이 / 남은 공격). 꼭대기 끝은 y=-24. 화살 피해 = 보너스를 받는 유닛에게 쏜 화살 한 발의 평균 (규칙이 바르게 걸렸는지 확인용).\n\n"
                + "| 지킴 | 공격 | 규칙 | 자리 | " + string.Join(" | ", ratios.Select(x => $"{x}배")) + " | 화살 피해 (수) |\n|---|---|---|---|" + string.Concat(ratios.Select(_ => "---|")) + "---|\n");
            foreach (var (name, guardTypes, foeTypes) in fights)
                foreach (var (place, front) in new[] { ("끝에서 6m 안쪽", -18f), ("끝에 붙어 섬", -23f) })
                    foreach (bool undo in new[] { false, true })
                    {
                        var cells = new List<string>();
                        int shots = 0;
                        double damage = 0;
                        foreach (float ratio in ratios)
                        {
                            int held = 0;
                            float guardLeft = 0, foeLeft = 0;
                            for (int round = 0; round < Repeat; round++)
                            {
                                var (g, f, arrows) = Fight(guardTypes, foeTypes, ratio, front, round, undo);
                                guardLeft += g;
                                foeLeft += f;
                                if (g > 0 && f == 0) held++;
                                shots += arrows.Arrows;
                                damage += arrows.Damage;
                            }
                            cells.Add($"{held}/{Repeat} ({guardLeft / Repeat:F0} / {foeLeft / Repeat:F0})");
                        }
                        report.AppendLine($"| {name} | {(undo ? "화살은 그대로 받음" : "지금 (화살도 ÷1.4)")} | {place} | {string.Join(" | ", cells)} | {(shots == 0 ? "-" : $"{damage / shots:F1} ({shots})")} |");
                    }
            string path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "hill-arrow.md"));
            File.WriteAllText(path, report.ToString());
            UnityEngine.Debug.Log($"[ground] → {path}");
        }

        /// <summary>잰 값이 맞는지: 언덕을 지키는 창병에게 가는 첫 화살의 피해가 두 규칙에서 꼭 1.4배 차이여야 한다 (평소에도 돈다).</summary>
        [Test]
        public void 화살_되돌리기는_꼭_보너스만큼()
        {
            double First(bool undo)
            {
                using var field = new Battlefield(Hill());
                var guard = field.Spawn(UnitCatalog.Spearman, 0, new float2(0, 0), -Up);
                for (int i = 0; i < HillGuardRules.IntervalTicks * 2; i++) field.Tick();
                Assert.IsTrue(field.StrategyOf(guard).HillGuard, "언덕 지킴 켜짐");
                field.Spawn(UnitCatalog.Archer, 1, new float2(0, -12f), Up);
                var arrows = new ArrowUndo(field, undo);
                for (int i = 0; i < 300 && arrows.Arrows == 0; i++) arrows.Tick();
                Assert.That(arrows.Arrows, Is.EqualTo(1));
                return arrows.Damage;
            }
            Assert.That(First(true) / First(false), Is.EqualTo(HillGuardRules.Bonus).Within(1e-3));
        }
    }
}
