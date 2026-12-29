using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>어려움 AI 높은 대기 자리 (TeamAiHighGround.cs)와 지형 효과별 피해 계측 (TerrainEdge.cs) — 기획 2026-12-29, unity/Logs/terrain-audit-ai.md 안 ①.</summary>
    public class TerrainHoldTests
    {
        /// <summary>center 둘레 반쪽 폭 half 칸을 산 level 단계로.</summary>
        static void Hill(TerrainMap map, float2 center, int half, int level)
        {
            var c = map.CellOf(center);
            map.Fill(c.x - half, c.y - half, c.x + half, c.y + half, TerrainType.Mountain);
            for (int y = c.y - half; y <= c.y + half; y++)
                for (int x = c.x - half; x <= c.x + half; x++) map.SetMountainLevel(x, y, level);
        }

        [Test]
        public void 둘레_30m_안의_가장_높은_산_칸을_고른다()
        {
            var map = new TerrainMap(100, 100, 2f);
            Assert.That(TeamAi.HighHoldSpot(map, float2.zero), Is.Null, "평지뿐이면 그대로");
            Hill(map, new float2(-12, 0), 2, 1);
            Hill(map, new float2(20, 0), 2, 2);
            var at = TeamAi.HighHoldSpot(map, float2.zero).Value;
            Assert.That(map.InfoAt(at).Elevation, Is.EqualTo(2), "더 높은 쪽");
            Assert.That(math.distance(at, float2.zero), Is.LessThanOrEqualTo(TeamAi.HighHoldRadius));
        }

        [Test]
        public void 기병이_못_오르는_산_먼_산_곧은_길이_막힌_산은_고르지_않는다()
        {
            var steep = new TerrainMap(100, 100, 2f);
            Hill(steep, new float2(16, 0), 3, 4);
            Assert.That(TeamAi.HighHoldSpot(steep, float2.zero), Is.Null, "4단계는 기병 통행 불가");

            var far = new TerrainMap(100, 100, 2f);
            Hill(far, new float2(50, 0), 3, 2);
            Assert.That(TeamAi.HighHoldSpot(far, float2.zero), Is.Null, "30m 밖");

            var walled = new TerrainMap(100, 100, 2f);
            Hill(walled, new float2(20, 0), 2, 2);
            var c = walled.CellOf(new float2(10, 0));
            walled.Fill(c.x, c.y - 20, c.x + 1, c.y + 20, TerrainType.Cliff);
            Assert.That(TeamAi.HighHoldSpot(walled, float2.zero), Is.Null, "절벽 너머는 뒷길로 크게 돌아야 하므로 빼기");
        }

        static readonly float2 Home = new float2(-120, 0);
        static float HoldX => Home.x + BuildingCatalog.CommandCenter.SupplyRadius + TeamAi.FrontStandOff;

        [Test]
        public void 어려움만_단계_전진_대기_자리를_언덕으로_옮긴다([Values(AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty)
        {
            TeamAi.KeepsHomeGuard = false;
            try
            {
                var map = new TerrainMap(200, 100, 2f);
                var hill = new float2(HoldX, 20f);
                Hill(map, hill, 4, 2);
                using var field = new Battlefield(map);
                field.StartEconomy(0, food: 500f, wood: 500f);
                field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
                field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, 20));
                field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, -20));
                field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
                field.Spawn(UnitCatalog.Worker, 0, Home + new float2(8, 0));
                var army = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(12 + (i % 5) * 2f, (i / 5) * 2f - 4f))).ToList();
                for (int i = 0; i < army.Count; i++)
                {
                    int squad = i / 10;
                    field.SquadsOf(0).EnlistNew(army[i], s => s.Index == squad);
                }
                for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(150f, i * 1.5f - 4f));
                for (float x = -160; x <= 110f; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));
                field.Stop(field.UnitsOf(0).ToList());
                ScoutHelpers.Run(field, 0.5f);

                var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = difficulty };
                ai.Think();
                Assert.That(ai.AdvanceHolds, Is.GreaterThan(0), "단계 전진으로 기다림");
                var slots = army.Where(e => field.IsAlive(e) && !field.StrategyOf(e).HasGarrison).Select(e => field.OrderOf(e).Slot).ToList();
                var at = slots.Aggregate(float2.zero, (a, b) => a + b) / slots.Count;
                if (difficulty == AiDifficulty.Hard)
                {
                    Assert.That(ai.HighHolds, Is.GreaterThan(0));
                    Assert.That(math.distance(at, hill), Is.LessThan(10f), "언덕 위");
                }
                else
                {
                    Assert.That(ai.HighHolds, Is.EqualTo(0));
                    Assert.That(math.abs(at.y), Is.LessThan(10f), "보통은 원래 자리");
                }
            }
            finally { TeamAi.KeepsHomeGuard = true; }
        }

        [Test]
        public void 지형_효과_비트()
        {
            var sword = UnitCatalog.Swordsman.Stats;
            var dagger = UnitCatalog.Dagger.Stats;
            var bow = UnitCatalog.Archer.Stats;
            var field = TerrainTable.Of(TerrainType.Field);
            var forest = TerrainTable.Of(TerrainType.Forest);
            var hill = TerrainTable.Mountain(2);
            var stream = TerrainTable.WithWater(TerrainTable.Of(TerrainType.Valley), WaterKind.Stream);
            Assert.That(TerrainEdge.Of(sword, field, field, false, false), Is.EqualTo(0));
            Assert.That(TerrainEdge.Of(sword, hill, field, true, false), Is.EqualTo(TerrainEdge.High | TerrainEdge.HillGuard));
            Assert.That(TerrainEdge.Of(sword, field, hill, false, true), Is.EqualTo(TerrainEdge.Low | TerrainEdge.Guarded));
            Assert.That(TerrainEdge.Of(dagger, forest, field, false, false), Is.EqualTo(TerrainEdge.ForestBlade));
            Assert.That(TerrainEdge.Of(sword, forest, field, false, false), Is.EqualTo(0), "숲 보너스 없는 병종");
            Assert.That(TerrainEdge.Of(bow, field, forest, false, false), Is.EqualTo(TerrainEdge.ForestCover));
            Assert.That(TerrainEdge.Of(sword, field, stream, false, false) & TerrainEdge.Stream, Is.EqualTo(TerrainEdge.Stream));
            Assert.That(TerrainEdge.Of(sword, field, field, false, false, ambush: true), Is.EqualTo(TerrainEdge.Ambush), "숨어 있다 덮침");
            Assert.That(TerrainEdge.Of(sword, hill, field, false, false) & TerrainEdge.Plateau, Is.EqualTo(0), "대지 칸은 아직 없다");
        }

        [Test]
        public void 저장하는_구조체_크기는_그대로다()
        {
            // Edge 는 Rear 뒤 빈 바이트에 들어간다: 크기가 바뀌면 저장 형식 16 을 못 읽는다
            Assert.That(UnsafeUtility.SizeOf<Projectile>(), Is.EqualTo(64));
            Assert.That(UnsafeUtility.SizeOf<DamageEvent>(), Is.EqualTo(36));
        }

        [Test]
        public void 높은_곳에서_친_피해를_양쪽_팀에_센다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(0, 0, 49, 99, TerrainType.Mountain);   // 왼쪽 절반 (x < 0) 산 2단계
            for (int y = 0; y < 100; y++) for (int x = 0; x < 50; x++) map.SetMountainLevel(x, y, 2);
            using var field = new Battlefield(map);
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-1f, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, new float2(1.2f, 0));
            for (int i = 0; i < 120 && field.IsAlive(a) && field.IsAlive(b); i++) field.Tick();
            var up = field.TerrainDamageOf(0);
            var down = field.TerrainDamageOf(1);
            Assert.That(up.Dealt[0], Is.GreaterThan(0f), "싸웠다");
            Assert.That(up.DealtPercent(TerrainEdge.High), Is.EqualTo(100f).Within(0.01f));
            Assert.That(down.TakenPercent(TerrainEdge.High), Is.EqualTo(100f).Within(0.01f));
            Assert.That(down.DealtPercent(TerrainEdge.Low), Is.EqualTo(100f).Within(0.01f));
            Assert.That(up.Taken[0], Is.EqualTo(down.Dealt[0]).Within(0.01f), "두 팀뿐이면 받은 피해 = 상대가 준 피해");
            Assert.That(field.TerrainDamageOf(9).Dealt[0], Is.EqualTo(0f), "상한 밖 팀");
        }
    }
}
