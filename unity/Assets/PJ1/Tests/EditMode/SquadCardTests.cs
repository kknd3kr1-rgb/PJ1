using System.Collections.Generic;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>부대 카드 숫자 (graphics-plan 7단계 17번): 체력 막대 = 살아 있는 병사 체력 합 ÷ 최대 체력 합, 대표 병종, 교전 표시.</summary>
    public class SquadCardTests
    {
        static Battlefield OpenField() => new Battlefield(new TerrainMap(80, 80, 2f));

        [Test]
        public void 부대_체력은_살아_있는_병사_체력_합을_최대_체력_합으로_나눈_값()
        {
            using var field = OpenField();
            var em = field.EntityManager;
            var units = new List<Entity>();
            for (int i = 0; i < 4; i++) units.Add(field.Spawn(UnitCatalog.Swordsman, 0, new float2(i * 2f, 0), new float2(0, 1)));
            units.Add(field.Spawn(UnitCatalog.Archer, 0, new float2(10f, 0), new float2(0, 1)));
            float sword = UnitCatalog.Swordsman.Stats.MaxHp, archer = UnitCatalog.Archer.Stats.MaxHp;
            Assert.AreEqual(1f, SquadCardMath.HealthFraction(em, units), 1e-4f, "가득");

            em.SetComponentData(units[0], new Health { Value = sword * 0.5f });
            em.SetComponentData(units[4], new Health { Value = archer * 0.25f });
            float expect = (sword * 0.5f + sword * 3 + archer * 0.25f) / (sword * 4 + archer);
            Assert.AreEqual(expect, SquadCardMath.HealthFraction(em, units), 1e-4f, "일부 다침");

            em.SetComponentData(units[1], new Health { Value = 0f });   // 죽은 병사는 합에서 빠진다
            expect = (sword * 0.5f + sword * 2 + archer * 0.25f) / (sword * 3 + archer);
            Assert.AreEqual(expect, SquadCardMath.HealthFraction(em, units), 1e-4f, "죽은 병사 제외");
            Assert.AreEqual(0f, SquadCardMath.HealthFraction(em, new List<Entity>()), "빈 부대");
        }

        [Test]
        public void 대표_병종은_가장_많은_병종()
        {
            var counts = new Dictionary<string, int> { [UnitCatalog.Archer.Key] = 30, [UnitCatalog.Spearman.Key] = 50, [UnitCatalog.Swordsman.Key] = 50 };
            var lead = SquadCardMath.Lead(counts);
            Assert.That(lead.Key == UnitCatalog.Spearman.Key || lead.Key == UnitCatalog.Swordsman.Key, $"대표 {lead.Name}");
            Assert.IsNull(SquadCardMath.Lead(new Dictionary<string, int>()));
        }

        [Test]
        public void 교전_표시는_적을_노리고_최근에_공격한_병사가_있을_때()
        {
            using var field = OpenField();
            var em = field.EntityManager;
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0), new float2(0, 1));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(30, 30), new float2(0, -1));
            var list = new List<Entity> { a };
            var c = em.GetComponentData<UnitCombat>(a);
            c.Target = Entity.Null; c.TimeSinceAttack = 0.5f;
            em.SetComponentData(a, c);
            Assert.IsFalse(SquadCardMath.InCombat(em, list), "대상 없음");
            c.Target = enemy;
            em.SetComponentData(a, c);
            Assert.IsTrue(SquadCardMath.InCombat(em, list), "대상 있고 0.5초 전 공격");
            c.TimeSinceAttack = 5f;
            em.SetComponentData(a, c);
            Assert.IsFalse(SquadCardMath.InCombat(em, list), "오래전 공격");
        }

        [Test]
        public void 언덕_지킴_표시는_지키는_병사가_있으면_준비_그_병사가_싸우면_적용_중()
        {
            using var field = OpenField();
            var em = field.EntityManager;
            var guard = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0), new float2(0, 1));
            var other = field.Spawn(UnitCatalog.Archer, 0, new float2(3, 0), new float2(0, 1));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(30, 30), new float2(0, -1));
            var list = new List<Entity> { other, guard };
            void Guard(Entity e, bool on) { var s = em.GetComponentData<UnitStrategy>(e); s.HillGuard = on; em.SetComponentData(e, s); }
            void Fight(Entity e, bool on)
            {
                var c = em.GetComponentData<UnitCombat>(e);
                c.Target = on ? enemy : Entity.Null; c.TimeSinceAttack = 0.5f;
                em.SetComponentData(e, c);
            }
            void Expect(int count, bool combat, bool fighting, int state, string why)
            {
                var m = SquadCardMath.Measure(em, list);
                Assert.AreEqual((count, combat, fighting), (m.HillGuard, m.InCombat, m.HillFighting), why);
                Assert.AreEqual(state, SquadCardMath.HillGuardState(em, list), why + " (깃발)");
            }

            Guard(guard, false); Fight(guard, false); Fight(other, false);
            Expect(0, false, false, 0, "지키는 병사 없음");
            Guard(guard, true);
            Expect(1, false, false, 1, "준비 중");
            Fight(other, true);   // 보너스가 없는 궁병만 싸우면 적용 중이 아니다
            Expect(1, true, false, 1, "궁병만 싸움");
            Fight(guard, true);
            Expect(1, true, true, 2, "지키는 병사가 싸움");
            em.SetComponentData(guard, new Health { Value = 0f });
            Expect(0, true, false, 0, "지키던 병사가 죽음");
        }
    }
}
