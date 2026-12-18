using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>건물을 치는 유닛이 맞을 때 (2026-12-17 기획·밸런스 세션 재현: 반격 판정이 건물의 UnitCore 를 읽어 터짐).</summary>
    public class BuildingCombatTests
    {
        [Test]
        public void 건물을_치는_유닛이_맞아도_터지지_않고_반격한다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            field.StartEconomy(1);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(10, 0));
            var hammer = field.Spawn(UnitCatalog.Hammerman, 0, new float2(3, 0));
            field.IssueAttack(new[] { hammer }, barracks);
            for (int i = 0; i < 60 && field.TargetOf(hammer) != barracks; i++) field.Tick();
            Assert.That(field.TargetOf(hammer), Is.EqualTo(barracks), "망치병이 건물을 노림");

            // 건물을 치는 중인 망치병을 궁병이 먼 곳에서 쏜다 → 반격 판정 (사거리 비교에 건물 반경)
            var archer = field.Spawn(UnitCatalog.Archer, 1, new float2(-12, 0));
            field.IssueAttack(new[] { archer }, hammer);
            Assert.DoesNotThrow(() =>
            {
                for (int i = 0; i < 60 * 10 && field.IsAlive(hammer) && field.IsAlive(archer); i++) field.Tick();
            });
            Assert.That(field.HealthOf(hammer), Is.LessThan(UnitCatalog.Hammerman.Stats.MaxHp), "망치병이 맞음");
        }
    }
}
