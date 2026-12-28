using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// AI 주둔 표시 유지 (사용자 결정 2026-12-26 "싸운 부대가 온 맵으로 쫓아감 → 28m 제한 + 제자리로 돌아오기", AI 몫):
    /// 요충지 주둔·전선 수비대가 싸우다 자리 반경 밖으로 나가도 자리에서 40m(<see cref="SquadRules.ReturnDistance"/>) 안이거나 돌아오는 중이면
    /// 다음 판단에서 주둔 표시가 풀리지 않고, 병력을 또 보내지 않는다.
    /// </summary>
    public class AiGarrisonKeepTests
    {
        static readonly float2 Point = new float2(10, 20);

        // 이 판은 우리 20기 대 적 6기라 주둔 풀기(기본 켬, 2026-12-28)가 수비대를 절반으로 줄인다. 여기서는 온 수비대로 표시 유지만 본다 (주둔 풀기는 AiReleaseTests 몫)
        [SetUp] public void NoRelease() => TeamAi.ReleaseGarrisonsWhenWinning = TeamAi.KeepsHomeGuard = false;   // 본진 몫도 끈다 (AiHomeGuardTests 몫)
        [TearDown] public void Restore() => TeamAi.ReleaseGarrisonsWhenWinning = TeamAi.KeepsHomeGuard = true;

        static UnitStrategy Held(float2 at) => new UnitStrategy { HasGarrison = true, GarrisonPoint = at };

        [Test]
        public void 자리에서_40m_안이면_유지_넘으면_풂()
        {
            var order = new UnitOrder();
            Assert.IsTrue(TeamAi.KeepsGarrison(Held(Point), order, Point + new float2(39f, 0f), Point));
            Assert.IsFalse(TeamAi.KeepsGarrison(Held(Point), order, Point + new float2(41f, 0f), Point));
        }

        [Test]
        public void 돌아오는_중이면_멀어도_유지()
        {
            var order = new UnitOrder { Returning = true };
            Assert.IsTrue(TeamAi.KeepsGarrison(Held(Point), order, Point + new float2(80f, 0f), Point));
        }

        [Test]
        public void 다른_자리_표시나_표시가_없으면_세지_않는다()
        {
            var order = new UnitOrder();
            Assert.IsFalse(TeamAi.KeepsGarrison(Held(Point + new float2(5f, 0f)), order, Point, Point));
            Assert.IsFalse(TeamAi.KeepsGarrison(new UnitStrategy(), order, Point, Point));
        }

        // ── 전선 수비대 (저장소 보급 반경 30m) ─────────────────

        static readonly float2 Home = new float2(-120, 0);

        /// <summary>AiAdvanceTests 와 같은 판: 본진에 검병 20기(부대 10기씩), 적 검병 6기는 멀리 오른쪽, 본진 밖 저장소 하나.</summary>
        static Battlefield Setup(out List<Entity> army, out float2 store)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 500f, wood: 500f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, 20));
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, -20));
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
            field.Spawn(UnitCatalog.Worker, 0, Home + new float2(8, 0));
            army = Enumerable.Range(0, 20)
                .Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(12 + (i % 5) * 2f, (i / 5) * 2f - 4f))).ToList();
            for (int i = 0; i < army.Count; i++)
            {
                int squad = i / 10;
                field.SquadsOf(0).EnlistNew(army[i], s => s.Index == squad);
            }
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(150f, i * 1.5f - 4f));
            for (float x = -160; x <= 110f; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));
            store = Home + new float2(60, 0);   // 본진 반경 40 밖
            field.SpawnBuilding(BuildingKind.Storehouse, 0, store);
            field.Stop(field.UnitsOf(0).ToList());
            ScoutHelpers.Run(field, 0.5f);
            return field;
        }

        static void MoveTo(Battlefield field, Entity u, float2 at) => field.EntityManager.SetComponentData(u, new Position { Value = at });

        [Test]
        public void 수비대가_보급_반경_밖_40m_안에서_싸우면_표시를_유지하고_더_보내지_않는다()
        {
            using var field = Setup(out var army, out var store);
            var ai = new TeamAi(field, 0) { AllowSentries = false };   // 수비대만 본다 (파수도 주둔 표시를 달아 같이 세어진다, 파수는 AiDefenseTests 몫)
            ai.Think();
            var guards = army.Where(e => field.StrategyOf(e).HasGarrison).ToList();
            Assert.That(guards.Count, Is.GreaterThan(0));
            int sent = ai.FrontGuardsSent;

            // 수비대는 8기까지만 센다(부대째로 10기가 감): 8기가 자리에 와 서고, 남는 기는 본진으로 돌려보낸다
            Assert.That(guards.Count, Is.GreaterThanOrEqualTo(TeamAi.FrontGuardSize));
            foreach (var extra in guards.Skip(TeamAi.FrontGuardSize)) MoveTo(field, extra, Home + new float2(14f, 10f));
            guards = guards.Take(TeamAi.FrontGuardSize).ToList();
            for (int i = 0; i < guards.Count; i++) MoveTo(field, guards[i], store + new float2(-4f + (i % 5) * 2f, (i / 5) * 2f));
            ScoutHelpers.Run(field, 0.1f);
            ai.Think();
            sent = ai.FrontGuardsSent;
            Assert.IsTrue(guards.All(g => field.StrategyOf(g).HasGarrison), "자리에 선 8기는 수비대");

            // 셋이 싸우러 보급 반경(30m) 밖 35m 로 나감
            var outside = guards.Take(3).ToList();
            foreach (var g in outside) MoveTo(field, g, store + new float2(0f, 35f));
            field.Stop(guards);
            ScoutHelpers.Run(field, 0.1f);

            ai.Think();
            foreach (var g in outside)
            {
                Assert.IsTrue(field.StrategyOf(g).HasGarrison, "40m 안이면 수비대 표시 유지");
                Assert.That(math.distance(field.StrategyOf(g).GarrisonPoint, store), Is.LessThan(0.01f));
            }
            Assert.That(ai.FrontGuardsSent, Is.EqualTo(sent), "나가 있는 수비대를 모자란 것으로 세어 더 보내지 않는다");

            // 40m 를 넘으면 풀린다
            MoveTo(field, outside[0], store + new float2(0f, 45f));
            ScoutHelpers.Run(field, 0.1f);
            ai.Think();
            Assert.IsFalse(field.StrategyOf(outside[0]).HasGarrison, "40m 넘으면 표시를 푼다");
        }
    }
}
