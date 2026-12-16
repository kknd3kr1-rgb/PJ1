using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>
    /// 피해·사거리·시야 계산 (core CombatTests·MountainTests 의 계산 부분).
    /// 1:1 결투 상성(유닛이 실제로 다가가 싸우는 것)은 이동·전투 시스템을 옮길 때 넣는다.
    /// </summary>
    public class CombatRulesTests
    {
        static readonly TerrainInfo Field = TerrainTable.Of(TerrainType.Field);
        static readonly TerrainInfo Forest = TerrainTable.Of(TerrainType.Forest);
        static readonly TerrainInfo Mountain = TerrainTable.Of(TerrainType.Mountain);

        static float Damage(UnitType a, UnitType d, TerrainInfo at, TerrainInfo dt, bool charging = false)
            => CombatRules.ComputeDamage(a.Stats, d.Stats, at, dt, charging);

        [Test]
        public void 돌격은_들판에서_3배_숲에서는_무효()
        {
            float normal = Damage(UnitCatalog.Lancer, UnitCatalog.Swordsman, Field, Field);
            float charge = Damage(UnitCatalog.Lancer, UnitCatalog.Swordsman, Field, Field, true);
            float forestCharge = Damage(UnitCatalog.Lancer, UnitCatalog.Swordsman, Forest, Field, true);

            Assert.That(charge, Is.EqualTo(normal * 3f).Within(1e-3f));
            Assert.That(forestCharge, Is.EqualTo(normal).Within(1e-3f));
        }

        [Test]
        public void 창병은_돌격을_무효화한다()
        {
            float normal = Damage(UnitCatalog.Lancer, UnitCatalog.Spearman, Field, Field);
            float charge = Damage(UnitCatalog.Lancer, UnitCatalog.Spearman, Field, Field, true);
            Assert.That(charge, Is.EqualTo(normal).Within(1e-3f));
        }

        [Test]
        public void 숲은_원거리_피해를_줄이고_단검병은_숲에서_강해진다()
        {
            float open = Damage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Field);
            float covered = Damage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Forest);
            Assert.That(covered, Is.LessThan(open));

            float dagger = Damage(UnitCatalog.Dagger, UnitCatalog.Archer, Field, Field);
            float ambush = Damage(UnitCatalog.Dagger, UnitCatalog.Archer, Forest, Field);
            Assert.That(ambush, Is.EqualTo(dagger * 1.3f).Within(1e-3f));
        }

        [Test]
        public void 고지대는_피해와_원거리_사거리를_늘린다()
        {
            float flat = Damage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Field);
            float high = Damage(UnitCatalog.Archer, UnitCatalog.Spearman, Mountain, Field);
            Assert.That(high, Is.EqualTo(flat * 1.1f).Within(1e-3f));   // 산 1단계 - 들판 = 1단계 차

            var longbow = UnitCatalog.Longbowman.Stats;
            var spear = UnitCatalog.Spearman.Stats;
            Assert.That(CombatRules.EffectiveRange(longbow, Mountain, Field), Is.GreaterThan(longbow.AttackRange));
            Assert.That(CombatRules.EffectiveRange(spear, Mountain, Field), Is.EqualTo(spear.AttackRange));
        }

        [TestCase(1, 1.1f)]
        [TestCase(3, 1.3f)]
        [TestCase(5, 1.5f)]
        [TestCase(6, 1.5f)]    // 상한 5단계
        [TestCase(-1, 0.92f)]
        [TestCase(-5, 0.6f)]
        [TestCase(-6, 0.6f)]
        [TestCase(0, 1f)]
        public void 높이_차_1단계당_높은_쪽_10퍼센트_낮은_쪽_8퍼센트(int diff, float expected)
            => Assert.That(CombatRules.HeightMultiplier(diff), Is.EqualTo(expected).Within(1e-3f));

        [Test]
        public void 높은_산일수록_피해가_커지고_낮은_쪽은_근접_원거리_모두_줄어든다()
        {
            var level5 = TerrainTable.Mountain(5);
            var sword = UnitCatalog.Swordsman;
            float flat = Damage(sword, sword, Field, Field);
            Assert.That(Damage(sword, sword, level5, Field), Is.EqualTo(flat * 1.5f).Within(1e-3f));
            Assert.That(Damage(sword, sword, Field, level5), Is.EqualTo(flat * 0.6f).Within(1e-3f));

            float shot = Damage(UnitCatalog.Archer, sword, Field, Field);
            Assert.That(Damage(UnitCatalog.Archer, sword, Field, level5),
                Is.EqualTo(shot * 0.6f * level5.RangedDamageTaken).Within(1e-3f));   // 산은 원거리 피해도 줄인다
        }

        [Test]
        public void 고지대_사거리_보너스는_4단계까지만_붙는다()
        {
            var level5 = TerrainTable.Mountain(5);
            var level2 = TerrainTable.Mountain(2);
            var archer = UnitCatalog.Archer.Stats;
            var longbow = UnitCatalog.Longbowman.Stats;
            Assert.That(CombatRules.EffectiveRange(archer, level2, Field), Is.EqualTo(archer.AttackRange + 4f).Within(1e-3f));
            Assert.That(CombatRules.EffectiveRange(archer, level5, Field), Is.EqualTo(archer.AttackRange + 8f).Within(1e-3f));
            Assert.That(CombatRules.EffectiveRange(longbow, level5, Field), Is.EqualTo(longbow.AttackRange + 12f).Within(1e-3f));
            Assert.That(CombatRules.EffectiveRange(archer, Field, level5), Is.EqualTo(archer.AttackRange).Within(1e-3f));   // 아래에서 위로는 보너스 없음
        }

        [Test]
        public void 망치는_중갑에_강하고_베기는_중갑에_약하다()
        {
            Assert.That(CombatRules.ArmorMultiplier(DamageType.Blunt, ArmorType.Heavy), Is.GreaterThan(1f));
            Assert.That(CombatRules.ArmorMultiplier(DamageType.Slash, ArmorType.Heavy), Is.LessThan(1f));
            Assert.That(CombatRules.ArmorMultiplier(DamageType.Bolt, ArmorType.Heavy), Is.GreaterThan(1f));
        }

        [Test]
        public void 시야는_높이_단계당_10퍼센트_늘어난다()
        {
            var archer = UnitCatalog.Archer.Stats;
            Assert.That(CombatRules.EffectiveSight(archer, Field), Is.EqualTo(archer.SightRange));
            Assert.That(CombatRules.EffectiveSight(archer, TerrainTable.Of(TerrainType.Valley)), Is.EqualTo(archer.SightRange));
            Assert.That(CombatRules.EffectiveSight(archer, TerrainTable.Mountain(3)), Is.EqualTo(archer.SightRange * 1.3f).Within(1e-3f));
            Assert.That(CombatRules.EffectiveSight(archer, TerrainTable.Mountain(5)), Is.EqualTo(archer.SightRange * 1.5f).Within(1e-3f));
            Assert.That(CombatRules.UnitSight(archer, Field, 0.5f), Is.EqualTo(archer.SightRange * 1.5f).Within(1e-3f));
        }

        /// <summary>
        /// core 수치를 그대로 옮겼는지: 몇 가지 대표 피해값을 core 식으로 직접 계산한 값과 비교한다.
        /// (core 의 BalanceTables 표와 같은 값이어야 한다)
        /// </summary>
        [Test]
        public void 대표_상성_피해값이_core_와_같다()
        {
            // 창병→창기병: 15 × 관통·중갑 0.9 × 기병 1.4
            Assert.That(Damage(UnitCatalog.Spearman, UnitCatalog.Lancer, Field, Field), Is.EqualTo(15f * 0.9f * 1.4f).Within(1e-3f));
            // 망치병→단검병: 22 × 둔기·경갑 0.8 × 망치 경갑 0.75
            Assert.That(Damage(UnitCatalog.Hammerman, UnitCatalog.Dagger, Field, Field), Is.EqualTo(22f * 0.8f * 0.75f).Within(1e-3f));
            // 석궁병→중갑기병: 24 × 볼트·중장갑 1.4 × 1.6
            Assert.That(Damage(UnitCatalog.Crossbowman, UnitCatalog.HeavyCavalry, Field, Field), Is.EqualTo(24f * 1.4f * 1.6f).Within(1e-3f));
            // 궁병→검병: 15 × 관통·중갑 0.9 × 방패 0.5
            Assert.That(Damage(UnitCatalog.Archer, UnitCatalog.Swordsman, Field, Field), Is.EqualTo(15f * 0.9f * 0.5f).Within(1e-3f));
            // 기병 정찰대→정찰병: 6 × 베기·경갑 1.2 × 정찰대끼리 1.5
            Assert.That(Damage(UnitCatalog.ScoutCavalry, UnitCatalog.Scout, Field, Field), Is.EqualTo(6f * 1.2f * 1.5f).Within(1e-3f));
        }

        [Test]
        public void 병종_번호는_목록_순서이고_키로_찾을_수_있다()
        {
            Assert.That(UnitCatalog.All.Count, Is.EqualTo(14));   // 전투 13종 + 일꾼
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                Assert.That(UnitCatalog.All[i].Id, Is.EqualTo(i));
                Assert.That(UnitCatalog.ByKey(UnitCatalog.All[i].Key), Is.SameAs(UnitCatalog.All[i]));
            }
            using var table = UnitCatalog.CreateStatsTable(Unity.Collections.Allocator.Temp);
            Assert.That(table[UnitCatalog.Lancer.Id].ChargeMultiplier, Is.EqualTo(3f));
        }
    }
}
