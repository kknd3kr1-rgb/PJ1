using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 부대가 함께 싸우기 + 28m 제한 (2026-12-27 고침안): 앞줄이 싸우면 28m 밖 뒷줄도 동료가 치는 적들 둘레에서 적을 찾아 거든다.
    /// 부대 밖 유닛은 그대로 28m 밖 적을 찾지 않는다.
    /// </summary>
    public class SquadAssistTests
    {
        static Battlefield Setup(out Entity front, out Entity rear, out Entity loner)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            front = field.Spawn(UnitCatalog.HeavyCavalry, 0, new float2(0, 0));   // 시험 동안 죽지 않게 튼튼한 앞줄
            rear = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 0));    // 앞줄에서 40m 뒤 (시야 14m × 2 = 28m 밖)
            loner = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 20));  // 부대 밖
            field.SquadsOf(0).EnlistNew(front, s => s.Index == 0);
            field.SquadsOf(0).EnlistNew(rear, s => s.Index == 0);
            for (int i = 0; i < 3; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(2, i * 1.2f - 1.2f));
            return field;
        }

        [Test]
        public void 앞줄이_싸우면_28m_밖_뒷줄도_거든다()
        {
            using var field = Setup(out var front, out var rear, out _);
            ScoutHelpers.Run(field, 2f);
            Assert.IsTrue(field.IsAlive(front) && field.TargetOf(front) != Entity.Null, "앞줄은 싸운다");
            Assert.That(field.TargetOf(rear), Is.Not.EqualTo(Entity.Null), "뒷줄도 동료가 치는 적을 찾는다");
        }

        [Test]
        public void 부대_밖_유닛은_28m_밖_싸움에_끼지_않는다()
        {
            using var field = Setup(out _, out _, out var loner);
            ScoutHelpers.Run(field, 2f);
            Assert.That(field.TargetOf(loner), Is.EqualTo(Entity.Null));
        }
    }
}
