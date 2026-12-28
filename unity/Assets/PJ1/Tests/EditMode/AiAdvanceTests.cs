using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 단계 전진 (사용자 결정 2026-12-24, docs/game-design.md 13-17, TeamAiAdvance.cs).</summary>
    public class AiAdvanceTests
    {
        // 본진에 한 부대 남기기는 끈다: 여기서는 본진의 작은 부대가 저장소를 지키러 가는 것을 본다 (AiHomeGuardTests 몫)
        [SetUp] public void NoHomeGuard() => TeamAi.KeepsHomeGuard = false;
        [TearDown] public void Restore() => TeamAi.KeepsHomeGuard = true;

        static readonly float2 Home = new float2(-120, 0);

        /// <summary>사령부 보급 끝 + 대기 거리 (사령부 반경 40, 적은 오른쪽).</summary>
        static float HoldX => Home.x + BuildingCatalog.CommandCenter.SupplyRadius + TeamAi.FrontStandOff;

        /// <summary>본진에 검병 armySize 기, 적 검병 6기가 enemyX 에 있는 팀 0. 맵은 모두 풀밭이고 가로줄은 탐색한 곳.</summary>
        static Battlefield Setup(out List<Entity> army, float enemyX = 150f, float wood = 500f, int armySize = 20)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 500f, wood: wood);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, 20));
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, -20));
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
            field.Spawn(UnitCatalog.Worker, 0, Home + new float2(8, 0));
            army = Enumerable.Range(0, armySize)
                .Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(12 + (i % 5) * 2f, (i / 5) * 2f - 4f))).ToList();
            // 부대 10기씩 (사령부 근처의 부대 밖 병력은 편입 대기라 AI 가 움직이지 않는다)
            for (int i = 0; i < army.Count; i++)
            {
                int squad = i / 10;
                field.SquadsOf(0).EnlistNew(army[i], s => s.Index == squad);
            }
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(enemyX, i * 1.5f - 4f));
            // 줄을 따라 밝힌다. 적 가까이(적 시야 안)에는 두지 않는다: 적이 일꾼을 잡으며 줄을 따라 본대까지 오지 않게
            for (float x = -160; x <= enemyX - 40f; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));
            field.Stop(field.UnitsOf(0).ToList());
            ScoutHelpers.Run(field, 0.5f);
            return field;
        }

        static float2 SlotCenter(Battlefield field, IEnumerable<Entity> units)
        {
            // 수비대(본진 밖 저장소에 남은 부대)는 빼고 본대만
            var slots = units.Where(e => field.IsAlive(e) && !field.StrategyOf(e).HasGarrison).Select(e => field.OrderOf(e).Slot).ToList();
            return slots.Aggregate(float2.zero, (a, b) => a + b) / slots.Count;
        }

        [Test]
        public void 보급망에서_먼_적에게는_보급_끝_바로_앞까지만_간다()
        {
            using var field = Setup(out var army);
            var ai = new TeamAi(field, 0) { AllowSentries = false };   // 부대 수만 본다 (파수는 AiDefenseTests 몫)
            ai.Think();
            Assert.That(ai.AdvanceHolds, Is.GreaterThan(0));
            Assert.That(army.All(e => field.OrderOf(e).Kind == OrderKind.AttackMove), "공격 이동");
            var at = SlotCenter(field, army);
            Assert.That(at.x, Is.EqualTo(HoldX).Within(10f), "사령부 보급 끝 + 15m");
            Assert.That(math.abs(at.y), Is.LessThan(10f));
        }

        [Test]
        public void 적이_보급_끝_가까이_있거나_저장소_상한이면_바로_공격한다()
        {
            float near = Home.x + BuildingCatalog.CommandCenter.SupplyRadius + TeamAi.AdvanceReach - 10f;
            using (var field = Setup(out var army, enemyX: near))
            {
                var ai = new TeamAi(field, 0);
                ai.Think();
                Assert.That(ai.AdvanceHolds, Is.EqualTo(0));
                Assert.That(SlotCenter(field, army).x, Is.EqualTo(near).Within(10f));
            }
            using (var full = Setup(out var army))
            {
                // 상한만큼 모두 본진 반경(40m) 안 36m 에 둔다 (밖이면 수비대가 붙어 본대가 남지 않는다). 밭·병영·본대와 겹치지 않는 각도
                var angles = new[] { 100f, 155f, 180f, 205f, 260f, 285f };
                Assert.That(angles.Length, Is.EqualTo(TeamAi.MaxAllStorehouses));
                foreach (var deg in angles)
                {
                    float a = math.radians(deg);
                    full.SpawnBuilding(BuildingKind.Storehouse, 0, Home + 36f * new float2(math.cos(a), math.sin(a)));
                }
                var ai = new TeamAi(full, 0);
                ai.Think();
                Assert.That(ai.AdvanceHolds, Is.EqualTo(0), "더 지을 수 없으면 기다릴 까닭이 없다");
                Assert.That(SlotCenter(full, army).x, Is.GreaterThan(100f));
            }
        }

        /// <summary>army 를 전진 지점에 세워 두고, 처음 멈춘 때부터 <see cref="TeamAi.AdvanceMaxWait"/> 초가 지난 판.</summary>
        static TeamAi WaitedAtHold(Battlefield field, List<Entity> army)
        {
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.AdvanceHolds, Is.GreaterThan(0));
            ScoutHelpers.Run(field, TeamAi.AdvanceMaxWait + 2f);
            PutAt(field, army, new float2(HoldX, 0));
            return ai;
        }

        static void PutAt(Battlefield field, List<Entity> units, float2 at)
        {
            field.Stop(units);
            for (int i = 0; i < units.Count; i++)
                field.EntityManager.SetComponentData(units[i], new Position { Value = at + new float2((i % 5) * 2f - 4f, (i / 5) * 2f - 4f) });
            ScoutHelpers.Run(field, 0.1f);
        }

        [Test]
        public void 오래_기다리면_한_번_곧장_공격하고_다음_부대는_다시_멈춘다()
        {
            using var field = Setup(out var army, wood: 0f);   // 나무가 없어 전선 저장소를 못 짓는다
            var ai = WaitedAtHold(field, army);
            ai.Think();
            Assert.That(ai.AdvanceGiveUps, Is.EqualTo(1));
            Assert.That(SlotCenter(field, army).x, Is.GreaterThan(100f), "적에게 곧장");

            PutAt(field, army, Home + new float2(16, 0));   // 다음 부대가 본진에서 나간다
            ai.Think();
            Assert.That(ai.AdvanceGiveUps, Is.EqualTo(1));
            Assert.That(SlotCenter(field, army).x, Is.EqualTo(HoldX).Within(10f), "다시 보급 끝에서 멈춘다");
        }

        [Test]
        public void 기다리던_부대만_보내고_막_나온_부대는_멈춘다()
        {
            using var field = Setup(out var army, wood: 0f);
            var ai = WaitedAtHold(field, army);
            var fresh = army.Skip(10).ToList();
            PutAt(field, fresh, Home + new float2(14, 0));
            ai.Think();
            Assert.That(ai.AdvanceGiveUps, Is.EqualTo(1));
            Assert.That(SlotCenter(field, army.Take(10)).x, Is.GreaterThan(100f), "기다리던 부대는 적에게");
            Assert.That(SlotCenter(field, fresh).x, Is.EqualTo(HoldX).Within(10f), "막 나온 부대는 보급 끝까지");
        }

        [Test]
        public void 보급망_밖에서_적_가까이_있는_부대는_물러나지_않는다()
        {
            using var field = Setup(out var army, wood: 0f);
            var ai = new TeamAi(field, 0);
            PutAt(field, army, new float2(100f, 0));   // 적(150m)과 50m
            field.Stop(army);
            ai.Think();
            Assert.That(ai.AdvanceHolds, Is.EqualTo(0));
            Assert.That(SlotCenter(field, army).x, Is.GreaterThan(130f));
        }

        [Test]
        public void 큰_부대에서는_필요한_수만_떼어_지키고_나머지는_공격한다()
        {
            using var field = Setup(out var small, wood: 0f);
            var roster = field.SquadsOf(0);
            var big = Enumerable.Range(0, 30).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(24 + (i % 6) * 2f, (i / 6) * 2f - 4f))).ToList();
            foreach (var u in big) roster.EnlistNew(u, s => s.Index == 2);
            var store = Home + new float2(80, 0);   // 큰 부대(x 24~34)가 저장소 보급 반경 30m 밖에 있어야 "지키는 병력 없음"이 된다
            field.SpawnBuilding(BuildingKind.Storehouse, 0, store);
            field.Stop(big);
            ScoutHelpers.Run(field, 0.5f);
            var all = small.Concat(big).ToList();
            List<Entity> Guards() => all.Where(e => field.StrategyOf(e).HasGarrison).ToList();
            var ai = new TeamAi(field, 0) { AllowSentries = false };   // 수비대 수만 본다 (파수는 AiDefenseTests 몫)
            ai.Think();
            var guards = Guards();
            Assert.That(ai.FrontGuardsSent, Is.EqualTo(TeamAi.FrontGuardSize), "8기만");
            Assert.That(guards.Count, Is.EqualTo(TeamAi.FrontGuardSize));
            Assert.That(guards.All(big.Contains), "가까운 큰 부대에서");
            Assert.That(guards.All(g => roster.SquadOf(g) == 2), "원래 부대에 그대로 들어 있다");

            // 본대가 다시 대기가 되어도 가는 중인 수비대를 데려가거나 더 보내지 않는다
            field.Stop(big.Except(guards).ToList());
            ai.Think();
            Assert.That(ai.FrontGuardsSent, Is.EqualTo(TeamAi.FrontGuardSize));
            Assert.That(Guards(), Is.EquivalentTo(guards));
            foreach (var g in guards) Assert.That(math.distance(field.OrderOf(g).Slot, store), Is.LessThan(15f), "저장소로 가던 길 그대로");
            Assert.That(big.Except(guards).All(e => field.OrderOf(e).Kind == OrderKind.AttackMove), "본대는 나선다");
        }

        [Test]
        public void 전진을_멈추면_앞_정찰_2기를_보급_끝_너머로_보낸다()
        {
            using var field = Setup(out _);
            var scouts = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Scout, 0, Home + new float2(-10, i * 2f))).ToList();
            foreach (var s in scouts) field.SetAutoExplore(s, true);
            ScoutHelpers.Run(field, 0.5f);
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.ForwardScoutsSent, Is.EqualTo(TeamAi.ForwardScouts));
            var sent = scouts.Where(s => !field.StrategyOf(s).AutoExplore).ToList();
            Assert.That(sent.Count, Is.EqualTo(TeamAi.ForwardScouts));
            float aimX = Home.x + BuildingCatalog.CommandCenter.SupplyRadius + TeamAi.ForwardScoutDistance;
            foreach (var s in sent)
            {
                Assert.That(field.OrderOf(s).Kind, Is.EqualTo(OrderKind.Move));
                Assert.That(field.OrderOf(s).Slot.x, Is.EqualTo(aimX).Within(10f));
            }

            using var near = Setup(out _, enemyX: Home.x + 60f);
            var ai2 = new TeamAi(near, 0);
            ai2.Think();
            Assert.That(ai2.ForwardScoutsSent, Is.EqualTo(0), "멈춘 부대가 없으면 보내지 않는다");
        }

        [TestCase(20, 1)]   // 공격 기준 12기를 빼면 8기 → 한 곳
        [TestCase(40, 2)]
        public void 수비대는_공격_기준을_채우고_남는_병력에서만_둔다(int armySize, int posts)
        {
            using var field = Setup(out var army, armySize: armySize);
            foreach (float y in new[] { -40f, 40f }) field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(60, y));
            ScoutHelpers.Run(field, 0.5f);
            new TeamAi(field, 0) { AllowSentries = false }.Think();   // 수비대 수만 본다 (파수는 AiDefenseTests 몫)
            var guards = army.Where(e => field.StrategyOf(e).HasGarrison).ToList();
            Assert.That(guards.Select(e => field.StrategyOf(e).GarrisonPoint).Distinct().Count(), Is.EqualTo(posts));
            Assert.That(guards.Count, Is.EqualTo(posts * 10), "10기 부대를 통째로");
        }

        [Test]
        public void 본진_밖_저장소에_수비대_8기_이상을_부대째로_남긴다()
        {
            using var field = Setup(out var army);
            var store = Home + new float2(60, 0);   // 본진 반경 40 밖
            field.SpawnBuilding(BuildingKind.Storehouse, 0, store);
            ScoutHelpers.Run(field, 0.5f);
            var ai = new TeamAi(field, 0) { AllowSentries = false };   // 부대 수만 본다 (파수는 AiDefenseTests 몫)
            ai.Think();
            int sentCount = ai.FrontGuardsSent;
            Assert.That(sentCount, Is.EqualTo(10), "8기가 필요하면 10기 부대 하나를 통째로");
            var guards = army.Where(e => field.StrategyOf(e).HasGarrison).ToList();
            Assert.That(guards.Count, Is.EqualTo(sentCount));
            foreach (var g in guards)
            {
                Assert.That(math.distance(field.StrategyOf(g).GarrisonPoint, store), Is.LessThan(0.01f));
                Assert.That(math.distance(field.OrderOf(g).Slot, store), Is.LessThan(15f), "저장소로 간다");
            }

            ai.Think();   // 다음 판단에도 같은 수만큼만 (가는 중인 수비대를 다시 세지 않는다)
            Assert.That(ai.FrontGuardsSent, Is.EqualTo(sentCount));
            Assert.That(army.Count(e => field.StrategyOf(e).HasGarrison), Is.EqualTo(sentCount));
        }
    }
}
