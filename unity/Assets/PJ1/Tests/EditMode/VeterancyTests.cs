using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>부대 숙련 (사용자 결정 2026-12-22, docs/game-design.md 13-6 A): 처치 수가 인원 × 0.5/1.5/3 이면 1~3단계, 단계마다 공격 +5%·받는 피해 −5%.</summary>
    public class VeterancyTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        [Test]
        public void 단계_규칙()
        {
            Assert.That(SquadRules.VeterancyLevel(4, 10, 0), Is.EqualTo(0));
            Assert.That(SquadRules.VeterancyLevel(5, 10, 0), Is.EqualTo(1));
            Assert.That(SquadRules.VeterancyLevel(15, 10, 0), Is.EqualTo(2));
            Assert.That(SquadRules.VeterancyLevel(30, 10, 0), Is.EqualTo(3));
            Assert.That(SquadRules.VeterancyLevel(99, 10, 3), Is.EqualTo(3), "최고 단계");
            Assert.That(SquadRules.VeterancyLevel(0, 20, 2), Is.EqualTo(2), "인원이 늘어도 내려가지 않음");
            Assert.That(SquadRules.VeterancyLevel(15, 20, 1), Is.EqualTo(1), "다음 요구치만 늘어남 (20 × 1.5 = 30)");
            Assert.That(SquadRules.VeterancyLevel(5, 0, 1), Is.EqualTo(1), "빈 부대");
            Assert.That(SquadRules.NextVeterancyKills(0, 10), Is.EqualTo(5));
            Assert.That(SquadRules.NextVeterancyKills(1, 10), Is.EqualTo(15));
            Assert.That(SquadRules.NextVeterancyKills(3, 10), Is.EqualTo(0));
            Assert.That(CombatRules.VeterancyAttack(2), Is.EqualTo(1.1f).Within(1e-5f));
            Assert.That(CombatRules.VeterancyTaken(3), Is.EqualTo(0.85f).Within(1e-5f));
            Assert.That(CombatRules.VeterancyAttack(0), Is.EqualTo(1f));
        }

        [Test]
        public void 부대가_적을_죽이면_처치가_쌓여_숙련이_오르고_새_부대원도_물려받는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var roster = field.SquadsOf(0);
            var squadUnits = Enumerable.Range(0, 2).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(i * 1.5f, 0))).ToList();
            foreach (var u in squadUnits) roster.EnlistNew(u, s => s.Index == 0);
            var enemy = field.Spawn(UnitCatalog.Scout, 1, new float2(0.7f, 2f));
            field.Stop(new[] { enemy });
            field.IssueAttack(squadUnits, enemy);
            for (int i = 0; i < 60 && field.IsAlive(enemy); i++) Run(field, 0.5f);
            Assert.That(field.IsAlive(enemy), Is.False);
            Run(field, 0.1f);

            var squad = roster.Squads[0];
            Assert.That(squad.Kills, Is.EqualTo(1));
            Assert.That(squad.Veterancy, Is.EqualTo(1), "2명 × 0.5 = 1 처치");
            foreach (var u in squadUnits) Assert.That(field.StrategyOf(u).Veterancy, Is.EqualTo(1));

            var recruit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(4, 0));
            roster.EnlistNew(recruit, s => s.Index == 0);
            Assert.That(field.StrategyOf(recruit).Veterancy, Is.EqualTo(1), "새 부대원은 부대 단계를 물려받음");
            Assert.That(squad.Veterancy, Is.EqualTo(1), "인원이 늘어도 그대로");
        }

        [Test]
        public void 부대_밖_유닛이_죽이면_세지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var squadMember = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-30, 0));
            field.SquadsOf(0).EnlistNew(squadMember, s => s.Index == 0);
            field.Stop(new[] { squadMember });
            var loner = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var enemy = field.Spawn(UnitCatalog.Scout, 1, new float2(0, 1.5f));
            field.Stop(new[] { enemy });
            field.IssueAttack(new[] { loner }, enemy);
            for (int i = 0; i < 60 && field.IsAlive(enemy); i++) Run(field, 0.5f);
            Assert.That(field.IsAlive(enemy), Is.False);
            Run(field, 0.1f);
            Assert.That(field.SquadsOf(0).Squads[0].Kills, Is.EqualTo(0));
        }
    }
}
