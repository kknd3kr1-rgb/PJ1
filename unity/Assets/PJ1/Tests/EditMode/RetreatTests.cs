using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>후퇴 명령 (사용자 결정 2026-12-23, docs/game-design.md 13-16 A).</summary>
    public class RetreatTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        static (Battlefield Field, Squad Squad, List<Entity> Units) Setup(float2 at, int count = 4, bool home = true)
        {
            var field = new Battlefield(new TerrainMap(150, 150, 2f));
            field.StartEconomy(0, 1000f);
            if (home) field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var roster = field.SquadsOf(0);
            var units = Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i * 1.5f, 0))).ToList();
            foreach (var u in units) roster.EnlistNew(u, s => s.Index == 0);
            return (field, roster.Squads[0], units);
        }

        [Test]
        public void 목적지는_가장_가까운_보급원_앞_12m()
        {
            var (field, _, _) = Setup(new float2(100, 0));
            using (field)
            {
                Assert.That(field.RetreatPoint(0, new float2(100, 0)).Value.x, Is.EqualTo(SquadRules.RetreatStandOff).Within(1e-3f));
                Assert.That(field.RetreatPoint(0, new float2(5, 0)).Value.x, Is.EqualTo(5f).Within(1e-3f), "이미 가까우면 지금 자리");
                Assert.IsNull(field.RetreatPoint(1, float2.zero), "보급원 없음");
            }
        }

        [Test]
        public void AI_후퇴_기준()
        {
            Assert.IsTrue(SquadRules.AiShouldRetreat(5, 20));
            Assert.IsFalse(SquadRules.AiShouldRetreat(6, 20), "30% 는 아직");
            Assert.IsFalse(SquadRules.AiShouldRetreat(1, 5), "처음부터 작은 부대");
            Assert.IsFalse(SquadRules.AiShouldRetreat(0, 20));
        }

        [Test]
        public void 반격하지_않고_1점2배로_보급원에_뛰어가_도착하면_풀린다()
        {
            var (field, squad, units) = Setup(new float2(100, 0));
            using var _ = field;
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(103, 3));
            Assert.That(field.Retreat(0, 0), Is.EqualTo(RetreatResult.Ok));
            Run(field, 1f);
            foreach (var u in units) Assert.That(field.TargetOf(u), Is.EqualTo(Entity.Null), "반격 안 함");
            float before = field.PositionOf(units[0]).x;
            Run(field, 2f);
            float speed = (before - field.PositionOf(units[0]).x) / 2f;
            Assert.That(speed, Is.GreaterThan(UnitCatalog.Swordsman.Stats.MoveSpeed * 1.1f));
            Run(field, 40f);
            Assert.IsFalse(field.OrderOf(units[0]).Retreating, "도착하면 끝");
            Assert.That(math.length(field.PositionOf(units[0])), Is.LessThan(EconomyRules.SupplyRadiusOf(BuildingKind.CommandCenter, 1)));
        }

        [Test]
        public void 시작하고_5초_동안_다른_명령을_받지_않는다()
        {
            var (field, squad, units) = Setup(new float2(100, 0));
            using var _ = field;
            field.Retreat(0, 0);
            var slot = field.OrderOf(units[0]).Slot;
            field.IssueMove(units, new float2(100, 80));
            field.IssueMoveKeepingFormation(0, units, new float2(100, 80), attackMove: true);
            field.Stop(units);
            Assert.IsTrue(field.OrderOf(units[0]).Retreating);
            Assert.That(field.OrderOf(units[0]).Slot, Is.EqualTo(slot));
            Run(field, 5.1f);
            field.IssueMove(units, new float2(100, 80));
            Assert.IsFalse(field.OrderOf(units[0]).Retreating);
            Assert.That(field.OrderOf(units[0]).Kind, Is.EqualTo(OrderKind.Move));
        }

        [Test]
        public void 쿨타임_30초와_보급원_없음()
        {
            var (field, squad, _) = Setup(new float2(100, 0));
            using (field)
            {
                Assert.That(field.RetreatCooldownLeft(squad), Is.EqualTo(0f));
                field.Retreat(0, 0);
                Assert.That(field.RetreatCooldownLeft(squad), Is.EqualTo(30f).Within(0.1f));
                Assert.That(field.Retreat(0, 0), Is.EqualTo(RetreatResult.Cooldown));
                Assert.That(field.Retreat(0, 1), Is.EqualTo(RetreatResult.Empty));
                Run(field, 30.1f);
                Assert.That(field.Retreat(0, 0), Is.EqualTo(RetreatResult.Ok));
            }
            var (bare, lost, _) = Setup(new float2(100, 0), home: false);
            using (bare) Assert.That(bare.Retreat(0, lost.Index), Is.EqualTo(RetreatResult.NoSupply));
        }

        [Test]
        public void AI_는_30퍼센트_아래로_줄면_물러나고_쉬움처럼_끄면_안_물러난다([Values] bool allow)
        {
            var (field, squad, units) = Setup(new float2(110, 0), count: 12);
            using var _ = field;
            Run(field, 1f);   // 부대 최대 인원 기록
            Assert.That(squad.PeakCount, Is.EqualTo(12));
            foreach (var u in units.Skip(3)) field.EntityManager.SetComponentData(u, new Health { Value = 0f });
            Run(field, 1f);
            Assert.That(squad.Count, Is.EqualTo(3));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(125, 0));
            field.IssueAttack(units.Take(3).ToList(), enemy);
            var ai = new TeamAi(field, 0) { AllowRetreat = allow };
            ai.Think();
            Assert.That(ai.RetreatsIssued, Is.EqualTo(allow ? 1 : 0));
            Assert.That(field.OrderOf(units[0]).Retreating, Is.EqualTo(allow));
        }
    }
}
