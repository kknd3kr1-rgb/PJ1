using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>언덕 지킴 보너스 (사용자 결정 2026-12-26, docs/game-design.md 6장): 명령 없이 언덕에 선 근접 병력, 언덕 둘레 10m 안.</summary>
    public class HillGuardTests
    {
        const int Lo = 40, Hi = 59;   // 언덕 칸 (가장자리 = ±20m)

        /// <summary>200m 들판 가운데 40m 정사각형 1단계 언덕.</summary>
        static TerrainMap Hill()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(Lo, Lo, Hi, Hi, TerrainType.Mountain);
            for (int y = Lo; y <= Hi; y++) for (int x = Lo; x <= Hi; x++) map.SetMountainLevel(x, y, 1);
            return map;
        }

        static void Run(Battlefield field, int ticks) { for (int i = 0; i < ticks; i++) field.Tick(); }
        static bool Guards(Battlefield field, Entity u) => field.StrategyOf(u).HillGuard;
        static void MoveTo(Battlefield field, Entity u, float2 at) => field.EntityManager.SetComponentData(u, new Position { Value = at });

        [Test]
        public void 명령을_받으면_지우고_싸우는_동안은_그대로_둔다()
        {
            Assert.That(HillGuardRules.NextHill(0, false, true, 3), Is.EqualTo(3), "언덕에 자리 잡음");
            Assert.That(HillGuardRules.NextHill(3, false, false, 0), Is.EqualTo(3), "싸우느라 내려옴");
            Assert.That(HillGuardRules.NextHill(0, false, false, 3), Is.EqualTo(0), "싸우며 올라온 쪽");
            Assert.That(HillGuardRules.NextHill(3, true, false, 3), Is.EqualTo(0), "명령받음");
            Assert.That(HillGuardRules.NextHill(3, false, true, 0), Is.EqualTo(0), "들판에 자리 잡음");
            Assert.That(HillGuardRules.Settled(false, false, 2.9f, 99f), Is.False);
            Assert.That(HillGuardRules.Settled(false, false, 3f, 3f), Is.True);
            Assert.That(HillGuardRules.Attack(true) * HillGuardRules.Taken(true), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void 언덕_번호는_둘레_10m_까지_가까운_언덕으로_적는다()
        {
            var map = Hill();
            map.Fill(70, 45, 75, 50, TerrainType.Mountain);   // 다른 언덕: 사이가 20m
            using var grid = TerrainGrid.From(map, Allocator.Temp);
            var hills = new NativeArray<int>(100 * 100, Allocator.Temp);
            HillGuardRules.FindHills(grid, hills);
            int At(int x, int y) => hills[y * 100 + x];
            Assert.That(At(50, 50), Is.EqualTo(At(Lo, Lo)).And.GreaterThan(0));
            Assert.That(At(50, Lo - 5), Is.EqualTo(At(50, 50)), "가장자리에서 9m");
            Assert.That(At(50, Lo - 6), Is.EqualTo(0), "가장자리에서 11m");
            Assert.That(At(72, 47), Is.GreaterThan(0).And.Not.EqualTo(At(50, 50)), "떨어진 언덕은 다른 번호");
            Assert.That(At(62, 47), Is.EqualTo(At(50, 50)));
            Assert.That(At(68, 47), Is.EqualTo(At(72, 47)));
            hills.Dispose();
        }

        [Test]
        public void 언덕에_선_근접_병력만_받는다()
        {
            using var field = new Battlefield(Hill());
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var archer = field.Spawn(UnitCatalog.Archer, 0, new float2(5, 0));
            var plain = field.Spawn(UnitCatalog.Swordsman, 0, new float2(25, 0));   // 둘레 안이지만 언덕에 선 적이 없음
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(-5, 0), new float2(0, 1));
            Run(field, 30);
            Assert.That(Guards(field, sword), Is.True);
            Assert.That(Guards(field, archer), Is.False, "궁병");
            Assert.That(Guards(field, plain), Is.False, "언덕 옆 들판");
            Assert.That(Guards(field, ram), Is.False, "충차");
        }

        [Test]
        public void 자기_산성_안에서는_받지_않고_밖의_언덕에서는_받는다()
        {
            using var field = new Battlefield(Hill());
            field.SpawnBuilding(BuildingKind.Fortress, 0, float2.zero);
            var inside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(3, 0));
            var outside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(17, 0));
            Run(field, 60);
            Assert.That(field.StrategyOf(inside).DamageTakenMultiplier, Is.LessThan(1f), "산성 보정은 받음");
            Assert.That(Guards(field, inside), Is.False, "산성 안");
            Assert.That(Guards(field, outside), Is.True, "산성 밖 언덕");
        }

        [Test]
        public void 이동_명령을_받으면_사라지고_언덕에_다시_서면_돌아온다()
        {
            using var field = new Battlefield(Hill());
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            Run(field, 30);
            field.IssueMove(new[] { sword }, new float2(8, 0));
            Run(field, HillGuardRules.IntervalTicks);
            Assert.That(Guards(field, sword), Is.False, "이동 중");
            Run(field, 600);
            Assert.That(Guards(field, sword), Is.True, "도착해서 다시 섬");
        }

        [Test]
        public void 싸우며_내려가도_둘레_10m_안이면_남는다()
        {
            using var field = new Battlefield(Hill());
            var guard = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, -15));
            Run(field, 30);
            void Fight(float2 at)   // 방금 때린 것으로 하고 자리만 옮긴다
            {
                var c = field.EntityManager.GetComponentData<UnitCombat>(guard);
                c.TimeSinceAttack = 0f;
                field.EntityManager.SetComponentData(guard, c);
                MoveTo(field, guard, at);
                Run(field, HillGuardRules.IntervalTicks);
            }
            Fight(new float2(0, -28));
            Assert.That(Guards(field, guard), Is.True, "가장자리에서 8m");
            Fight(new float2(0, -33));
            Assert.That(Guards(field, guard), Is.False, "가장자리에서 13m");
            Fight(new float2(0, -27));
            Assert.That(Guards(field, guard), Is.True, "둘레로 돌아옴");
        }

        /// <summary>언덕에 선 검병과 적 검병이 맞붙었을 때 적이 준 피해, 받은 피해 (첫 타격).</summary>
        static (float Taken, float Dealt) Exchange(bool on)
        {
            using var field = new Battlefield(Hill()) { HillGuardOn = on };
            var guard = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var foe = field.Spawn(UnitCatalog.Swordsman, 1, new float2(80, 0));
            Run(field, 30);
            foreach (var u in new[] { guard, foe }) field.EntityManager.SetComponentData(u, new Health { Value = 10000f });
            MoveTo(field, foe, new float2(1.2f, 0));   // 같은 높이에서 싸움
            field.IssueAttack(new[] { foe }, guard);
            float taken = 0f, dealt = 0f;
            for (int i = 0; i < 300 && (taken == 0f || dealt == 0f); i++)
            {
                field.Tick();
                if (taken == 0f) taken = 10000f - field.HealthOf(guard);
                if (dealt == 0f) dealt = 10000f - field.HealthOf(foe);
            }
            return (taken, dealt);
        }

        [Test]
        public void 주는_피해는_1_4배_받는_피해는_1_4분의_1()
        {
            var off = Exchange(false);
            var on = Exchange(true);
            Assert.That(off.Taken, Is.GreaterThan(0f));
            Assert.That(off.Dealt, Is.GreaterThan(0f));
            Assert.That(on.Dealt / off.Dealt, Is.EqualTo(HillGuardRules.Bonus).Within(0.01f));
            Assert.That(on.Taken / off.Taken, Is.EqualTo(1f / HillGuardRules.Bonus).Within(0.01f));
        }
    }
}
