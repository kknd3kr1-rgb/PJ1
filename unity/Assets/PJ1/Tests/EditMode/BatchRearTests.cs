using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>병영 묶음 생산·후방 공격 (사용자 결정 2026-12-18, docs/game-design.md 7장 뒤).</summary>
    public class BatchRearTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        // ── 묶음 생산 ─────────────────────────────────────────

        [Test]
        public void 묶음_값은_한_기_값의_2배_정찰병과_일꾼은_한_기씩()
        {
            Assert.That(EconomyRules.BatchCount(UnitCatalog.Spearman), Is.EqualTo(4));
            Assert.That(EconomyRules.BatchCount(UnitCatalog.HeavyCavalry), Is.EqualTo(4));
            Assert.That(EconomyRules.BatchCount(UnitCatalog.Scout), Is.EqualTo(1));
            Assert.That(EconomyRules.BatchCount(UnitCatalog.ScoutCavalry), Is.EqualTo(1));
            Assert.That(EconomyRules.BatchCount(UnitCatalog.Worker), Is.EqualTo(1));
            var one = EconomyRules.UnitPrice(UnitCatalog.Swordsman);
            var batch = EconomyRules.BatchPrice(UnitCatalog.Swordsman);
            Assert.That(batch.Food, Is.EqualTo(one.Food * 2f));
            Assert.That(batch.Stone, Is.EqualTo(one.Stone * 2f));
            Assert.That(EconomyRules.BatchPrice(UnitCatalog.Scout).Food, Is.EqualTo(EconomyRules.UnitPrice(UnitCatalog.Scout).Food));
        }

        [Test]
        public void 병영은_전투_병종을_한_번에_4기_뽑고_묶음_값을_낸다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var economy = field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 0));
            float food = economy.Food;
            Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            Assert.That(economy.Food, Is.EqualTo(food - EconomyRules.BatchPrice(UnitCatalog.Spearman).Food).Within(0.01f));
            float seconds = EconomyRules.UnitCost(UnitCatalog.Spearman).Seconds;
            Run(field, seconds - 1f);
            Assert.That(field.CountAlive(0), Is.EqualTo(0));
            Run(field, 1.5f);
            Assert.That(field.UnitsOf(0).Count(u => field.TypeOf(u).Id == UnitCatalog.Spearman.Id), Is.EqualTo(4), "훈련 시간은 한 기와 같고 4기가 나온다");

            var stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(0, 24));   // 정찰병은 기마병영 (2026-12-24)
            Assert.That(field.Train(stable, UnitCatalog.Scout), Is.EqualTo(TrainResult.Ok));
            Run(field, EconomyRules.UnitCost(UnitCatalog.Scout).Seconds + 0.5f);
            Assert.That(field.UnitsOf(0).Count(field.IsScoutUnit), Is.EqualTo(1), "정찰병은 한 기씩");
        }

        // ── 후방 공격 ─────────────────────────────────────────

        [Test]
        public void 뒤쪽_90도만_후방이다()
        {
            var front = new float2(0, 1);
            Assert.That(CombatRules.IsRear(new float2(0, -2), float2.zero, front), Is.True, "정 뒤");
            Assert.That(CombatRules.IsRear(new float2(1.9f, -2), float2.zero, front), Is.True, "뒤 44°");
            Assert.That(CombatRules.IsRear(new float2(2.1f, -2), float2.zero, front), Is.False, "뒤 46° = 옆");
            Assert.That(CombatRules.IsRear(new float2(2, 0), float2.zero, front), Is.False, "옆");
            Assert.That(CombatRules.IsRear(new float2(0, 2), float2.zero, front), Is.False, "앞");
        }

        /// <summary>북쪽을 보는 부대의 병사 하나를 (dx, dy) 쪽의 적 검병이 처음 친 피해. inSquad 가 거짓이면 부대 밖.</summary>
        static (float Damage, bool RearHit) FirstHit(float2 from, bool inSquad = true)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var victim = field.Spawn(UnitCatalog.Spearman, 0, float2.zero, new float2(0, 1));
            if (inSquad) field.SquadsOf(0).EnlistNew(victim, s => s.Index == 0);
            field.SetSquadFront(new[] { victim }, new float2(0, 1));
            var attacker = field.Spawn(UnitCatalog.Swordsman, 1, from, -from);
            field.Stop(new[] { victim, attacker });
            field.IssueAttack(new[] { attacker }, victim);
            float before = field.HealthOf(victim);
            bool rearHit = false;
            for (int i = 0; i < 200 && field.HealthOf(victim) == before; i++)
            {
                field.Tick();
                foreach (var e in field.RearHitThisTick) if (e == victim) rearHit = true;
            }
            return (before - field.HealthOf(victim), rearHit);
        }

        [Test]
        public void 부대_뒤쪽에서_친_공격은_피해_1_43배_부대_밖은_판정_없음()
        {
            var front = FirstHit(new float2(0, 1.4f));
            var rear = FirstHit(new float2(0, -1.4f));
            var outside = FirstHit(new float2(0, -1.4f), inSquad: false);
            Assert.That(front.Damage, Is.GreaterThan(0f));
            Assert.That(rear.Damage, Is.EqualTo(front.Damage * CombatRules.RearDamageMultiplier).Within(0.02f));
            Assert.That(rear.RearHit, Is.True, "화면용 후방 피격 목록");
            Assert.That(front.RearHit, Is.False);
            Assert.That(outside.Damage, Is.EqualTo(front.Damage).Within(0.01f), "부대 밖 유닛은 후방 판정 없음");
        }

        [Test]
        public void 새_부대원은_부대_앞을_물려받고_앞이_없던_부대는_사령부에서_맵_가운데_쪽()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, 0));   // 맵 가운데(원점)는 동쪽
            var roster = field.SquadsOf(0);
            var first = field.Spawn(UnitCatalog.Spearman, 0, new float2(-50, 0));
            roster.EnlistNew(first, s => s.Index == 0);
            var f0 = field.StrategyOf(first);
            Assert.That(f0.HasFront, Is.True);
            Assert.That(f0.Front.x, Is.GreaterThan(0.99f), "사령부 → 맵 가운데");

            field.SetSquadFront(new[] { first }, new float2(0, -1));   // 남쪽으로 명령
            var second = field.Spawn(UnitCatalog.Spearman, 0, new float2(-50, 2));
            roster.EnlistNew(second, s => s.Index == 0);
            Assert.That(field.StrategyOf(second).HasFront, Is.True);
            Assert.That(field.StrategyOf(second).Front.y, Is.LessThan(-0.99f), "부대의 지금 앞을 물려받음");
        }

        [Test]
        public void 이동_명령_방향이_부대_앞이_된다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(i * 1.5f, 0))).ToList();
            foreach (var u in units) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            field.IssueMoveKeepingFormation(0, units, new float2(2, -40));   // 남쪽으로
            var s0 = field.StrategyOf(units[0]);
            Assert.That(s0.HasFront, Is.True);
            Assert.That(s0.Front.y, Is.LessThan(-0.9f));
        }
    }
}
