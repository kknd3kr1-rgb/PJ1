using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>순수 이동 계산 (MoveRules, Battle 이 쓴다).</summary>
    public class MovementTests
    {
        [Test]
        public void 한_틱에_속도만큼_움직이고_목표를_지나치지_않는다()
        {
            var p = MoveRules.Step(float2.zero, new float2(10, 0), speed: 6f, dt: 0.5f, out bool arrived);
            Assert.That(p.x, Is.EqualTo(3f).Within(1e-4f));
            Assert.IsFalse(arrived);

            p = MoveRules.Step(new float2(9, 0), new float2(10, 0), speed: 6f, dt: 0.5f, out arrived);
            Assert.That(p, Is.EqualTo(new float2(10, 0)));
            Assert.IsTrue(arrived);
        }
    }
}
