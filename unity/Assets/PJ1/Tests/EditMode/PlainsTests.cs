using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>평지와 강 (사용자 결정 2026-12-29): 숲·산에 선 적에게는 돌격이 통하지 않음, 다리 위는 평지 높이.</summary>
    public class PlainsTests
    {
        static readonly TerrainInfo Field = TerrainTable.Of(TerrainType.Field);
        static readonly TerrainInfo Valley = TerrainTable.Of(TerrainType.Valley);
        static TerrainInfo Water(WaterKind kind) => TerrainTable.WithWater(Valley, kind);

        /// <summary>들판의 창기병이 그 땅의 검병을 돌격으로 친 피해 ÷ 그냥 친 피해.</summary>
        static float ChargeRatio(TerrainInfo target)
        {
            UnitStats lancer = UnitCatalog.Lancer.Stats, sword = UnitCatalog.Swordsman.Stats;
            return CombatRules.ComputeDamage(lancer, sword, Field, target, true) / CombatRules.ComputeDamage(lancer, sword, Field, target, false);
        }

        [Test]
        public void 숲과_산에_선_적에게는_돌격이_통하지_않는다()
        {
            Assert.That(ChargeRatio(TerrainTable.Of(TerrainType.Forest)), Is.EqualTo(1f).Within(1e-4f), "숲");
            for (int level = 1; level <= TerrainTable.MaxMountainLevel; level++)
                Assert.That(ChargeRatio(TerrainTable.Mountain(level)), Is.EqualTo(1f).Within(1e-4f), $"산 {level}단계");
        }

        [Test]
        public void 들판과_물과_다리와_협곡의_적에게는_돌격이_통한다()
        {
            Assert.That(ChargeRatio(Field), Is.EqualTo(3f).Within(1e-4f), "들판");
            Assert.That(ChargeRatio(TerrainTable.Of(TerrainType.DirtRoad)), Is.EqualTo(3f).Within(1e-4f), "흙길");
            Assert.That(ChargeRatio(Water(WaterKind.Stream)), Is.EqualTo(3f).Within(1e-4f), "물줄기에 든 적");
            Assert.That(ChargeRatio(Water(WaterKind.Ford)), Is.EqualTo(3f).Within(1e-4f), "여울");
            Assert.That(ChargeRatio(Water(WaterKind.Bridge)), Is.EqualTo(3f).Within(1e-4f), "다리");
            Assert.That(ChargeRatio(TerrainTable.Of(TerrainType.Canyon)), Is.EqualTo(3f).Within(1e-4f), "협곡");
        }

        [Test]
        public void 보병_추행진_덤도_숲과_산에_선_적에게는_없다()
        {
            var sword = UnitCatalog.Swordsman.Stats;
            float Wedge(TerrainInfo target) => CombatRules.FormationChargeMultiplier(true, FormationKind.Wedge, true, sword, sword, Field, target);
            Assert.That(Wedge(Field), Is.EqualTo(CombatRules.WedgeChargeDamage), "들판");
            Assert.That(Wedge(Water(WaterKind.Stream)), Is.EqualTo(CombatRules.WedgeChargeDamage), "물줄기에 든 적");
            Assert.That(Wedge(TerrainTable.Of(TerrainType.Forest)), Is.EqualTo(1f), "숲");
            Assert.That(Wedge(TerrainTable.Mountain(1)), Is.EqualTo(1f), "산");
        }

        /// <summary>
        /// 들판을 달려온 추행진 부대원이 맵 가운데 칸의 검병을 처음 친 피해. 그 칸만 ground 로 바꿔 치는 쪽은 늘 들판에 있다.
        /// 검병은 자리 지키기로 세워 마중 나오지 않게 하고, 11m 에서 달려 숲에 숨은 보병이 보이는 거리(12m) 안에 늘 있게 한다.
        /// </summary>
        static float FirstChargeHit(UnitType type, TerrainType ground)
        {
            var map = new TerrainMap(100, 100, 2f);
            var cell = new int2(50, 50);
            map[cell.x, cell.y] = ground;
            using var field = new Battlefield(map);
            var at = map.CenterOf(cell.x, cell.y);
            var toEast = new float2(1, 0);
            var victim = field.Spawn(UnitCatalog.Swordsman, 0, at, -toEast);
            var rider = field.Spawn(type, 1, at - toEast * 11f, toEast);
            field.SquadsOf(1).EnlistNew(rider, s => s.Index == 0);
            field.SquadsOf(1).Squads[0].Formation = FormationKind.Wedge;
            field.SetSquadFront(new[] { rider }, toEast);
            field.HoldPosition(new[] { victim });
            field.IssueAttack(new[] { rider }, victim);
            float before = field.HealthOf(victim);
            for (int i = 0; i < 600 && field.HealthOf(victim) == before; i++) field.Tick();
            Assert.That(field.HealthOf(victim), Is.LessThan(before), $"{ground}: 때리지 못함");
            Assert.That(map.TypeAt(field.PositionOf(rider)), Is.EqualTo(TerrainType.Field), $"{ground}: 치는 쪽은 들판에 있어야 함");
            Assert.That(map.TypeAt(field.PositionOf(victim)), Is.EqualTo(ground), "맞는 쪽이 그 칸을 벗어남");
            return before - field.HealthOf(victim);
        }

        [Test]
        public void 실제로_달려가_치면_창기병은_들판에서만_3배다()
        {
            float field = FirstChargeHit(UnitCatalog.Lancer, TerrainType.Field), forest = FirstChargeHit(UnitCatalog.Lancer, TerrainType.Forest);
            Assert.That(field / forest, Is.EqualTo(3f * CombatRules.WedgeChargeDamage).Within(0.05f), "들판 = 창기병 ×3 과 추행진 ×1.15, 숲 = 둘 다 없음");
        }

        [Test]
        public void 실제로_달려가_치면_보병_추행진도_들판에서만_덤을_받는다()
        {
            float field = FirstChargeHit(UnitCatalog.Swordsman, TerrainType.Field), forest = FirstChargeHit(UnitCatalog.Swordsman, TerrainType.Forest);
            Assert.That(field / forest, Is.EqualTo(CombatRules.WedgeChargeDamage).Within(0.02f));
        }

        [Test]
        public void 다리_위는_평지_높이고_걷으면_다시_낮은_땅이다()
        {
            var map = new TerrainMap(40, 40, 2f);
            map.Fill(0, 15, 39, 24, TerrainType.Valley);
            Waterways.Mark(map);
            var c = new int2(-1, 20);
            for (int x = 0; x < map.Width && c.x < 0; x++) if (map.WaterAt(x, c.y) == WaterKind.Stream) c.x = x;
            Assert.That(c.x, Is.GreaterThanOrEqualTo(0), "물줄기가 있어야 함");
            Assert.That(map.ElevationAt(c.x, c.y), Is.EqualTo(-1), "물줄기");

            map.SetBridge(c.x, c.y, true);
            var deck = map.InfoAt(c.x, c.y);
            Assert.That((deck.Elevation, deck.DamageTaken, deck.AllowCharge), Is.EqualTo((0, 1f, true)));
            using (var grid = TerrainGrid.From(map, Unity.Collections.Allocator.Temp))
                Assert.That(grid.InfoAt(c).Elevation, Is.EqualTo(0), "잡용 사본도 같은 높이");

            map.SetBridge(c.x, c.y, false);
            Assert.That(map.ElevationAt(c.x, c.y), Is.EqualTo(-1), "다리가 부서지면");
        }

        [Test]
        public void 다리_위에서는_강가_들판과_주고받는_피해와_사거리가_같다()
        {
            UnitStats sword = UnitCatalog.Swordsman.Stats, archer = UnitCatalog.Archer.Stats;
            TerrainInfo deck = Water(WaterKind.Bridge), ford = Water(WaterKind.Ford);
            float flat = CombatRules.ComputeDamage(sword, sword, Field, Field, false);
            Assert.That(CombatRules.ComputeDamage(sword, sword, deck, Field, false), Is.EqualTo(flat).Within(1e-4f), "다리에서 들판으로");
            Assert.That(CombatRules.ComputeDamage(sword, sword, Field, deck, false), Is.EqualTo(flat).Within(1e-4f), "들판에서 다리로");
            Assert.That(CombatRules.EffectiveRange(archer, Field, deck), Is.EqualTo(archer.AttackRange).Within(1e-4f), "들판에서 다리 위를 쏠 때 사거리 덤 없음");
            Assert.That(CombatRules.ComputeDamage(sword, sword, ford, Field, false), Is.LessThan(flat), "여울은 전처럼 낮은 땅");
            Assert.That(CombatRules.ComputeDamage(sword, sword, deck, ford, false), Is.GreaterThan(flat), "다리 위에서 여울의 적은 내려친다");
        }
    }
}
