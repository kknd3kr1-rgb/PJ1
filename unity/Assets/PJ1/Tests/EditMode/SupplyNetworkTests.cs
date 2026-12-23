using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>보급망 (사용자 결정 2026-12-22, docs/game-design.md 13-2 B): 반경이 겹쳐 사령부까지 이어진 사령부·저장소·성만 보급한다.</summary>
    public class SupplyNetworkTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        [Test]
        public void 건물별_보급_반경()
        {
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.CommandCenter, 1), Is.EqualTo(40f));
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.Storehouse, 1), Is.EqualTo(30f));
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.Fortress, 1), Is.EqualTo(25f), "목책 10 + 15");
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.Fortress, 3), Is.EqualTo(33f));
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.PlainFort, 1), Is.EqualTo(29f), "목책 14 + 15");
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.PlainFort, 3), Is.EqualTo(37f));
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.Farm, 1), Is.EqualTo(0f));
            Assert.That(EconomyRules.SupplyRadiusOf(BuildingKind.Barracks, 1), Is.EqualTo(0f));
        }

        [Test]
        public void 반경이_겹쳐_사령부까지_이어진_건물만_보급망이다()
        {
            var root = (new float2(0, 0), 40f, true);
            var near = (new float2(65, 0), 30f, false);    // 65 ≤ 40 + 30
            var bridge = (new float2(120, 0), 30f, false); // 55 ≤ 30 + 30
            var far = (new float2(160, 0), 30f, false);    // 다리 없이는 95 > 60
            Assert.That(EconomyRules.SupplyNetwork(new[] { root, near, far }), Is.EqualTo(new[] { true, true, false }), "끊김");
            Assert.That(EconomyRules.SupplyNetwork(new[] { root, near, far, bridge }), Is.EqualTo(new[] { true, true, true, true }), "가운데를 이으면 이어짐");
            Assert.That(EconomyRules.SupplyNetwork(new[] { near, bridge, far }), Is.EqualTo(new[] { false, false, false }), "사령부가 없으면 보급망 없음");
            var touching = (new float2(70, 0), 30f, false);   // 딱 닿음 (70 = 40 + 30)
            Assert.That(EconomyRules.SupplyNetwork(new[] { root, touching })[1], Is.True);
        }

        [Test]
        public void 전장의_보급원은_이어진_저장소와_성을_포함하고_다른_팀과_섞이지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0);
            field.StartEconomy(1);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-80, 0));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-15, 0));   // 65 ≤ 70
            field.SpawnBuilding(BuildingKind.PlainFort, 0, new float2(40, 0));     // 55 ≤ 30 + 29
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-60, 80));  // 사령부와 82 > 70: 끊김
            field.SpawnBuilding(BuildingKind.Storehouse, 1, new float2(-40, -60)); // 다른 팀, 사령부 없음
            Run(field, 0.2f);

            var sources = field.SupplySourcesOf(0);
            Assert.That(sources.Count, Is.EqualTo(3));
            Assert.That(sources.Any(s => math.distance(s.Position, new float2(40, 0)) < 0.1f && s.Radius == 29f), Is.True, "성채가 보급원");
            Assert.That(sources.Any(s => math.distance(s.Position, new float2(-60, 80)) < 0.1f), Is.False, "끊긴 저장소");
            Assert.That(field.SupplySourcesOf(1).Count, Is.EqualTo(0), "사령부 없는 팀");

            // 성채 둘레(목책 밖 15m 안)의 유닛은 보급 범위 안, 끊긴 저장소 옆은 밖
            var atFort = field.Spawn(UnitCatalog.Swordsman, 0, new float2(65, 0));
            var atCut = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, 70));
            field.Stop(new[] { atFort, atCut });
            Run(field, 1f);
            Assert.That(field.StrategyOf(atFort).OutOfSupply, Is.False);
            Assert.That(field.StrategyOf(atCut).OutOfSupply, Is.True);
        }

        [Test]
        public void 부대_정리_정찰_팀_보급_판정은_서로_다른_틱에_돈다()
        {
            // 한 틱에 몰리면 4팀×2,000기에서 +4~6ms 튄다 (테스트 세션 측정 2026-12-23). 다른 0.5초 주기 일(주둔 2·부대 앞 4·승패 5)과도 겹치지 않게.
            var phases = new[] { EconomyRules.SquadPhase, EconomyRules.ScoutTeamPhase, EconomyRules.SupplyPhase, SupplyCartRules.Phase };
            Assert.That(phases.Distinct().Count(), Is.EqualTo(4));
            foreach (int p in phases)
            {
                Assert.That(p, Is.InRange(0, EconomyRules.SupplyIntervalTicks - 1));
                Assert.That(p % EconomyRules.UpdateIntervalTicks, Is.Not.EqualTo(0), "건설·생산 갱신 틱과 겹침");
                Assert.That(p % Battlefield.VisionIntervalTicks, Is.Not.EqualTo(1), "시야 틱과 겹침");
                Assert.That(p, Is.Not.EqualTo(2).And.Not.EqualTo(4).And.Not.EqualTo(5));
            }
        }
    }
}
