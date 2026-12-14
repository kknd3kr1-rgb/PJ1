using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>성능 시험용 전투 시스템이 동작하는지 (다가가서 때리고, 죽으면 사라짐, 같은 팀은 안 때림).</summary>
    public class BattleTests
    {
        static Entity Spawn(EntityManager em, float2 pos, byte team, float hp = 30f)
        {
            var e = em.CreateEntity(typeof(Position), typeof(Team), typeof(Health), typeof(Fighter), typeof(AttackTarget));
            em.SetComponentData(e, new Position { Value = pos });
            em.SetComponentData(e, new Team { Value = team });
            em.SetComponentData(e, new Health { Value = hp });
            em.SetComponentData(e, new Fighter { Damage = 10f, Range = 1.5f, Cooldown = 1f, Sight = 16f, Speed = 4f });
            return e;
        }

        static void Run(World world, SystemHandle system, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                system.Update(world.Unmanaged);
                world.EntityManager.CompleteAllTrackedJobs();
            }
        }

        [Test]
        public void 시야_안의_적에게_다가가_공격하고_죽으면_사라진다()
        {
            using var world = new World("전투");
            var system = world.CreateSystem<BattleSystem>();
            var em = world.EntityManager;
            var strong = Spawn(em, new float2(0, 0), 0, hp: 1000f);
            var weak = Spawn(em, new float2(10, 0), 1, hp: 30f);

            Run(world, system, 120);   // 10m 를 서로 4m/s 로 다가가 1.5m 안 (찾는 데 최대 10틱)
            Assert.That(math.distance(em.GetComponentData<Position>(strong).Value, em.GetComponentData<Position>(weak).Value), Is.LessThanOrEqualTo(1.6f));

            Run(world, system, 300);   // 30 체력, 1초에 10 피해
            Assert.IsFalse(em.Exists(weak));
            Assert.That(em.GetComponentData<Health>(strong).Value, Is.LessThan(1000f));
        }

        [Test]
        public void 같은_팀과_시야_밖의_적은_공격하지_않는다()
        {
            using var world = new World("전투");
            var system = world.CreateSystem<BattleSystem>();
            var em = world.EntityManager;
            var a = Spawn(em, new float2(0, 0), 0);
            var b = Spawn(em, new float2(1, 0), 0);
            var far = Spawn(em, new float2(40, 0), 1);

            Run(world, system, 120);

            Assert.That(em.GetComponentData<Health>(a).Value, Is.EqualTo(30f));
            Assert.That(em.GetComponentData<Health>(b).Value, Is.EqualTo(30f));
            Assert.That(em.GetComponentData<Position>(far).Value, Is.EqualTo(new float2(40, 0)));
        }
    }
}
