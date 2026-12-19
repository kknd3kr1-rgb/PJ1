using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>전투·작업 효과 (사용자 요청 2026-12-19): 병종별 효과 고르기, 그림 묶음 표, 때린 병종 기록, 캐는 일꾼 찾기.</summary>
    public class FxEffectTests
    {
        [Test]
        public void 무기가_같은_병종은_같은_효과를_쓴다()
        {
            foreach (var t in new[] { UnitCatalog.Swordsman, UnitCatalog.Dagger, UnitCatalog.SwordCavalry, UnitCatalog.Scout, UnitCatalog.ScoutCavalry })
                Assert.That(FxRules.Swing(t.Id), Is.EqualTo(FxKind.Sword), t.Key);
            foreach (var t in new[] { UnitCatalog.Spearman, UnitCatalog.Lancer })
                Assert.That(FxRules.Swing(t.Id), Is.EqualTo(FxKind.Spear), t.Key);
            foreach (var t in new[] { UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman, UnitCatalog.HorseArcher, UnitCatalog.Hammerman, UnitCatalog.HeavyCavalry, UnitCatalog.Worker })
                Assert.That(FxRules.Swing(t.Id), Is.Null, t.Key + " 은 휘두름 궤적 없음");
            Assert.That(FxRules.Swing(-1), Is.Null, "때린 쪽을 모르면 궤적 없음");

            foreach (var t in new[] { UnitCatalog.Hammerman, UnitCatalog.HeavyCavalry, UnitCatalog.Lancer })
                Assert.That(FxRules.Impact(t.Id, false), Is.EqualTo(FxKind.Heavy), t.Key);
            foreach (var t in UnitCatalog.All.Where(t => t != UnitCatalog.Hammerman && t != UnitCatalog.HeavyCavalry && t != UnitCatalog.Lancer))
                Assert.That(FxRules.Impact(t.Id, false), Is.EqualTo(FxKind.Hit), t.Key);
            foreach (var t in UnitCatalog.All)
                Assert.That(FxRules.Impact(t.Id, true), Is.EqualTo(FxKind.Wood), t.Key + " 이 건물을 치면 나무 부스러기");
            Assert.That(FxRules.Chips(ResourceKind.Wood), Is.EqualTo(FxKind.Wood));
            Assert.That(FxRules.Chips(ResourceKind.Stone), Is.EqualTo(FxKind.Stone));

            // 쓰러짐 먼지: 말 탄 병종은 크게, 걸어 다니는 병종·모름은 보통
            foreach (var t in UnitCatalog.All)
                Assert.That(FxRules.FallScale(t.Id), Is.EqualTo(t.Stats.Mounted ? 1.4f : 1f), t.Key + " 쓰러짐 먼지 크기");
            Assert.That(FxRules.FallScale(-1), Is.EqualTo(1f));
            Assert.That(FxRules.MarchSpeed, Is.LessThan(FxRules.HoofSpeed), "보병 먼지는 말보다 느린 속도에서도 난다");
        }

        [Test]
        public void 효과_그림_묶음_표에_모든_종류가_있다()
        {
            var table = Resources.Load<TextAsset>("PJ1/Fx/fx");
            Assert.That(table, Is.Not.Null);
            var rows = table.text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(',')).ToList();
            foreach (FxKind kind in System.Enum.GetValues(typeof(FxKind)))
            {
                var row = rows.FirstOrDefault(r => FxEffects.TryKind(r[0], out var k) && k == kind);
                Assert.That(row, Is.Not.Null, kind.ToString());
                int w = int.Parse(row[1]), h = int.Parse(row[2]), frames = int.Parse(row[3]), cols = int.Parse(row[4]);
                var tex = Resources.Load<Texture2D>("PJ1/Fx/fx-" + row[0]);
                Assert.That(tex, Is.Not.Null, kind + " 그림");
                Assert.That(tex.width, Is.EqualTo(int.Parse(row[8])), kind + " 너비");
                Assert.That(cols * w, Is.LessThanOrEqualTo(tex.width), $"{kind} 열");
                Assert.That((frames + cols - 1) / cols * h, Is.LessThanOrEqualTo(tex.height), kind + " 칸이 그림 안");
                Assert.That(frames / float.Parse(row[5]), Is.LessThanOrEqualTo(3.2f), kind + " 효과는 짧게");
            }
        }

        [Test]
        public void 맞음마다_때린_병종과_자리를_남긴다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var spear = field.Spawn(UnitCatalog.Spearman, 1, new float2(1.5f, 0));
            bool sawSword = false, sawSpear = false;
            for (int i = 0; i < 200 && !(sawSword && sawSpear); i++)
            {
                field.Tick();
                Assert.That(field.HitsThisTick.Count, Is.EqualTo(field.HitThisTick.Length), "맞음 목록과 같은 수");
                for (int k = 0; k < field.HitsThisTick.Count; k++)
                {
                    var h = field.HitsThisTick[k];
                    Assert.That(h.Target, Is.EqualTo(field.HitThisTick[k]));
                    if (h.AttackerType == UnitCatalog.Swordsman.Id) { sawSword = true; Assert.That(h.Target, Is.EqualTo(spear)); }
                    if (h.AttackerType == UnitCatalog.Spearman.Id) { sawSpear = true; Assert.That(h.Target, Is.EqualTo(sword)); }
                }
            }
            Assert.That(sawSword && sawSpear, Is.True, "검병·창병이 서로 때린 기록");
        }

        [Test]
        public void 캐는_중인_일꾼만_부스러기_자리로_나온다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(60, 50, 61, 50, TerrainType.Forest);
            using var field = new Battlefield(map);
            field.StartEconomy(0, 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(10, 0));
            var forest = field.Terrain.CenterOf(60, 50);
            var list = new List<(Unity.Entities.Entity Unit, ResourceKind Kind, float2 Spot)>();
            field.WorkingGatherers(list);
            Assert.That(list, Is.Empty);
            field.Gather(new[] { worker }, forest);
            field.WorkingGatherers(list);
            Assert.That(list, Is.Empty, "숲까지 가는 중에는 아님");
            bool working = false;
            for (int i = 0; i < 60 * 20 && !working; i++)
            {
                field.Tick();
                field.WorkingGatherers(list);
                working = list.Any(w => w.Unit == worker && w.Kind == ResourceKind.Wood && math.distance(w.Spot, forest) < 0.01f);
            }
            Assert.That(working, Is.True, "숲에 닿아 캐는 중");
        }
    }
}
