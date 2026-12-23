using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>부상 회복 (사용자 결정 2026-12-22, docs/game-design.md 13-4 A): 보급 범위 안 10초 비전투 → 초당 최대 체력 1%, 회복 1 마다 팀 식량 0.05.</summary>
    public class RecoveryTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>사령부(0,0) 가 있는 200m 들판과 반쯤 다친 검병 하나 (방금 맞은 상태).</summary>
        static (Battlefield Field, Entity Unit, float Max) Wounded(float2 at, float food = 1000f)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, at);
            float max = UnitCatalog.Swordsman.Stats.MaxHp;
            var em = field.EntityManager;
            em.SetComponentData(unit, new Health { Value = max * 0.5f });
            var c = em.GetComponentData<UnitCombat>(unit);
            c.TimeSinceHit = 0f;
            em.SetComponentData(unit, c);
            return (field, unit, max);
        }

        [Test]
        public void 회복_규칙()
        {
            Assert.IsTrue(EconomyRules.CanRecover(50f, 100f, true, 999f, 10f));
            Assert.IsFalse(EconomyRules.CanRecover(50f, 100f, true, 999f, 9.9f), "맞은 지 10초 안");
            Assert.IsFalse(EconomyRules.CanRecover(50f, 100f, true, 3f, 999f), "때린 지 10초 안");
            Assert.IsFalse(EconomyRules.CanRecover(50f, 100f, false, 999f, 999f), "보급 범위 밖");
            Assert.IsFalse(EconomyRules.CanRecover(100f, 100f, true, 999f, 999f), "다치지 않음");
            Assert.IsFalse(EconomyRules.CanRecover(0f, 100f, true, 999f, 999f), "죽음");
            Assert.That(EconomyRules.RecoveryAmount(50f, 100f, 0.5f, 1000f), Is.EqualTo(0.5f).Within(1e-5f), "초당 1%");
            Assert.That(EconomyRules.RecoveryAmount(99.8f, 100f, 0.5f, 1000f), Is.EqualTo(0.2f).Within(1e-4f), "최대 체력까지만");
            Assert.That(EconomyRules.RecoveryAmount(50f, 100f, 0.5f, 0.01f), Is.EqualTo(0.2f).Within(1e-4f), "식량 0.01 로는 0.2 만");
            Assert.That(EconomyRules.RecoveryAmount(50f, 100f, 0.5f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void 보급_범위_안에서_10초_쉬면_회복하고_팀_식량을_쓴다()
        {
            var (field, unit, max) = Wounded(new float2(10, 0));
            using var _ = field;
            Run(field, 9f);
            Assert.That(field.HealthOf(unit), Is.EqualTo(max * 0.5f).Within(1e-3f), "10초 전에는 그대로");
            float consumed = field.EconomyOf(0).Consumed;
            Run(field, 11f);   // 20초: 약 10초 회복 (판정은 0.5초마다)
            float healed = field.HealthOf(unit) - max * 0.5f;
            Assert.That(healed, Is.InRange(max * 0.09f, max * 0.115f), "약 10초 × 1%");
            Assert.That(field.EconomyOf(0).Consumed - consumed, Is.EqualTo(healed * EconomyRules.RecoveryFoodPerHp).Within(1e-3f), "회복 1 마다 식량 0.05");
            Run(field, 120f);
            Assert.That(field.HealthOf(unit), Is.EqualTo(max).Within(1e-3f), "최대 체력에서 멈춤");
        }

        [Test]
        public void 보급_범위_밖이면_회복하지_않는다()
        {
            var (field, unit, max) = Wounded(new float2(80, 80));
            using var _ = field;
            Run(field, 20f);
            Assert.IsTrue(field.StrategyOf(unit).OutOfSupply);
            Assert.That(field.HealthOf(unit), Is.EqualTo(max * 0.5f).Within(1e-3f));
        }

        [Test]
        public void 팀_식량이_없으면_회복하지_않는다()
        {
            var (field, unit, max) = Wounded(new float2(10, 0), food: 0f);
            using var _ = field;
            Run(field, 20f);
            Assert.That(field.HealthOf(unit), Is.EqualTo(max * 0.5f).Within(1e-3f));
        }

        [Test]
        public void 맞으면_쉬는_시간이_처음부터_다시_시작된다()
        {
            var (field, unit, _) = Wounded(new float2(10, 0));
            using var __ = field;
            var c = field.EntityManager.GetComponentData<UnitCombat>(unit);
            c.TimeSinceHit = 999f;
            field.EntityManager.SetComponentData(unit, c);
            field.Spawn(UnitCatalog.Scout, 1, new float2(10, 2));
            Run(field, 3f);
            Assert.That(field.CombatOf(unit).TimeSinceHit, Is.LessThan(3f), "적에게 맞으면 0 부터 다시");
        }
    }
}
