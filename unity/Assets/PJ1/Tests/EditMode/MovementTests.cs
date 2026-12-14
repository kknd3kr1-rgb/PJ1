using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>골격 확인: 순수 이동 계산과 ECS 이동 시스템.</summary>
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

        [Test]
        public void 이동_시스템이_많은_유닛을_목표까지_옮긴다()
        {
            using var world = new World("테스트");
            var system = world.CreateSystem<MoveSystem>();
            var em = world.EntityManager;
            const int count = 10000;
            var archetype = em.CreateArchetype(typeof(Position), typeof(MoveOrder));
            using var entities = em.CreateEntity(archetype, count, Unity.Collections.Allocator.Temp);
            for (int i = 0; i < count; i++)
            {
                em.SetComponentData(entities[i], new Position { Value = new float2(i % 100, i / 100) });
                em.SetComponentData(entities[i], new MoveOrder { Target = new float2(i % 100, i / 100 + 5f), Speed = 5f, HasTarget = true });
            }

            for (int tick = 0; tick < 70; tick++)   // 5m 를 5m/s 로 = 60틱
            {
                system.Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();
            }

            for (int i = 0; i < count; i += 997)
            {
                var pos = em.GetComponentData<Position>(entities[i]).Value;
                Assert.That(math.distance(pos, new float2(i % 100, i / 100 + 5f)), Is.LessThan(1e-3f), $"유닛 {i}");
                Assert.IsFalse(em.GetComponentData<MoveOrder>(entities[i]).HasTarget);
            }
        }
    }
}
