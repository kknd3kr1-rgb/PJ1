using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// AI 집결 부대와 첫 공격 비교 (사용자 결정 2026-12-26 "가 + 나", TeamAiRally.cs).
    /// 가. 병영이 새 병력을 본진의 집결 부대로 보내고, 12기가 모이거나 90초가 지나면 내보낸 뒤 다음 빈 부대로 바꾼다.
    /// 나. 첫 공격 전에는 아는 적과 병력을 비교해(보통 1.0배·어려움 1.3배) 모자라면 보급망 끝에서 기다린다.
    /// </summary>
    public class AiRallyTests
    {
        static readonly float2 Home = new float2(-120, 0);

        /// <summary>사령부·병영이 있는 팀 0 (식량이 없어 훈련은 하지 않는다)과 멀리 있는 적 검병.</summary>
        static (Battlefield Field, Entity Barracks) Setup(int enemies)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
            for (int i = 0; i < enemies; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(100 + i % 6 * 1.5f, i / 6 * 1.5f));
            return (field, barracks);
        }

        static List<Entity> Army(Battlefield field, int squad, int count, float2 at)
        {
            var army = Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == squad);
            field.Stop(army);
            return army;
        }

        [Test]
        public void 첫_공격_배수는_보통_1배_어려움_1점3배_쉬움은_비교_안함()
        {
            Assert.IsTrue(TeamAi.FirstAttackStrongEnough(10, 10, AiDifficulty.Normal));
            Assert.IsFalse(TeamAi.FirstAttackStrongEnough(9, 10, AiDifficulty.Normal));
            Assert.IsTrue(TeamAi.FirstAttackStrongEnough(13, 10, AiDifficulty.Hard));
            Assert.IsFalse(TeamAi.FirstAttackStrongEnough(12, 10, AiDifficulty.Hard));
            Assert.IsTrue(TeamAi.FirstAttackStrongEnough(1, 50, AiDifficulty.Easy));
        }

        [Test]
        public void 병영은_집결_부대로_보내고_12기가_모이면_내보낸_뒤_다음_부대로_바꾼다()
        {
            var (field, barracks) = Setup(1);
            using var _ = field;
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.GatherSquad, Is.EqualTo(0), "앞 번호 빈 부대");
            Assert.That(field.RallySquadOf(barracks), Is.EqualTo(0));

            var army = Army(field, 0, 11, Home + new float2(10, 0));
            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(0), "11기: 모이는 중");
            Assert.That(ai.RallySquadsSent, Is.EqualTo(0));

            army.AddRange(Army(field, 0, 1, Home + new float2(10, 8)));
            ai.Think();
            Assert.That(ai.RallySquadsSent, Is.EqualTo(1));
            Assert.That(ai.GatherSquad, Is.EqualTo(1), "다음 빈 부대");
            Assert.That(field.RallySquadOf(barracks), Is.EqualTo(1));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(12), "내보낸 부대가 공격");
            Assert.That(field.OrderOf(army[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
        }

        [Test]
        public void 집결_부대는_90초가_지나면_모인_만큼_내보낸다()
        {
            var (field, _b) = Setup(1);
            using var _ = field;
            var ai = new TeamAi(field, 0);
            Army(field, 1, 12, Home + new float2(10, -10));   // 먼저 모인 부대 (빈 부대 0 이 집결 부대가 된다)
            ai.Think();
            Assert.That(ai.GatherSquad, Is.EqualTo(0));
            Assert.IsTrue(ai.HasAttacked);
            var few = Army(field, 0, 3, Home + new float2(10, 10));
            ai.Think();
            Assert.That(ai.RallySquadsSent, Is.EqualTo(0), "3기: 모이는 중");
            Assert.That(field.OrderOf(few[0]).Kind, Is.Not.EqualTo(OrderKind.AttackMove));

            ScoutHelpers.Run(field, TeamAi.RallyMaxWait + 1f);
            ai.Think();
            Assert.That(ai.RallySquadsSent, Is.EqualTo(1));
            Assert.That(ai.GatherSquad, Is.EqualTo(2));
            Assert.That(field.OrderOf(few[0]).Kind, Is.EqualTo(OrderKind.AttackMove), "90초: 3기라도 내보낸다");
        }

        [Test]
        public void 첫_공격은_병력이_모자라면_보급망_끝에서_기다렸다가_다음_부대와_합쳐_간다()
        {
            var (field, _b) = Setup(20);
            using var _ = field;
            // 단계 전진(13-17)은 끔: 켜 두면 합쳐 나간 공격도 먼 적이라 보급망 끝에서 다시 멈춘다 (그건 AiAdvanceTests 몫)
            var ai = new TeamAi(field, 0) { AllowFrontStorehouses = false };
            var first = Army(field, 0, 12, Home + new float2(10, 0));
            ai.Think();
            Assert.IsFalse(ai.HasAttacked, "12 < 20: 첫 공격을 미룬다");
            Assert.That(ai.FirstAttackHolds, Is.EqualTo(1));
            var o = field.OrderOf(first[0]);
            Assert.That(o.Kind != OrderKind.AttackMove || o.Slot.x < 0f, "적(x=100)까지 가지 않고 보급망 끝까지만");

            // 기다리는 자리에 다음 부대가 닿으면 합쳐 22 ≥ 20
            var at = field.PositionOf(first[0]);
            foreach (var u in first) field.EntityManager.SetComponentData(u, new Position { Value = at + (field.PositionOf(u) - field.PositionOf(first[0])) });
            field.Stop(first);
            Army(field, 2, 10, at + new float2(0, 6));
            ai.Think();
            Assert.IsTrue(ai.HasAttacked, "합친 병력으로 첫 공격");
            Assert.That(field.OrderOf(first[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
            Assert.That(field.OrderOf(first[0]).Slot.x, Is.GreaterThan(0f), "이번엔 적 쪽으로");
        }
    }
}
