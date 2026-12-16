using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>병종 스킬 Q·W·E·R (정찰병 순찰·자동 정찰)과 나무·돌 자원 (2026-12-16).</summary>
    public class SkillTests
    {
        static Battlefield OpenField() => new Battlefield(new TerrainMap(60, 60, 2f));

        [Test]
        public void 정찰병과_기병_정찰대만_Q_칸에_순찰을_갖는다()
        {
            Assert.That(UnitSkills.For(UnitCatalog.Scout.Stats)[0].Kind, Is.EqualTo(SkillKind.Patrol));
            Assert.That(UnitSkills.For(UnitCatalog.ScoutCavalry.Stats)[0].Kind, Is.EqualTo(SkillKind.Patrol));
            Assert.That(UnitSkills.For(UnitCatalog.Swordsman.Stats), Has.All.Matches<SkillInfo>(s => s.Kind == SkillKind.None));
            Assert.That(UnitSkills.For(UnitCatalog.Worker.Stats), Has.All.Matches<SkillInfo>(s => s.Kind == SkillKind.None));
            var group = UnitSkills.ForGroup(new[] { UnitCatalog.Swordsman.Stats, UnitCatalog.Scout.Stats });
            Assert.That(group[0].Kind, Is.EqualTo(SkillKind.Patrol), "섞어 고르면 가진 유닛이 하나라도 있는 스킬을 보인다");
            Assert.That(group.Length, Is.EqualTo(UnitSkills.SlotCount));
        }

        [Test]
        public void 순찰_스킬은_정찰병만_따르고_자동_정찰을_끈다()
        {
            using var field = OpenField();
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-10, 0));
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-10, 4));
            field.SetAutoExplore(scout, true);

            int used = field.UseSkill(new[] { scout, sword }, SkillKind.Patrol, new float2(20, 0));

            Assert.That(used, Is.EqualTo(1));
            Assert.IsTrue(field.IsPatrolling(scout));
            Assert.IsFalse(field.IsPatrolling(sword));
            Assert.IsFalse(field.StrategyOf(scout).AutoExplore, "손으로 순찰을 쓰면 자동 정찰은 꺼진다");
            Assert.That(field.UseSkill(new[] { sword }, SkillKind.Patrol, new float2(20, 0)), Is.EqualTo(0));
        }

        [Test]
        public void 순찰_자동_사용을_켜고_끄면_자동_정찰이_바뀌고_스킬_없는_유닛은_그대로다()
        {
            using var field = OpenField();
            var scout = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(4, 0));
            var units = new[] { scout, sword };

            field.SetSkillAuto(units, SkillKind.Patrol, true);
            Assert.IsTrue(field.IsSkillAuto(units, SkillKind.Patrol));
            Assert.IsTrue(field.StrategyOf(scout).AutoExplore);
            Assert.IsFalse(field.StrategyOf(sword).AutoExplore);
            Assert.IsFalse(field.IsSkillAuto(new[] { sword }, SkillKind.Patrol));

            field.SetSkillAuto(units, SkillKind.Patrol, false);
            Assert.IsFalse(field.IsSkillAuto(units, SkillKind.Patrol));
        }

        [Test]
        public void 경제를_시작하면_나무와_돌을_시작값만큼_갖는다()
        {
            using var field = OpenField();
            var economy = field.StartEconomy(0);
            Assert.That(economy.Wood, Is.EqualTo(EconomyRules.StartWood));
            Assert.That(economy.Stone, Is.EqualTo(EconomyRules.StartStone));
        }
    }
}
