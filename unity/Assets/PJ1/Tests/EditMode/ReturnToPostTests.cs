using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>싸운 부대가 온 맵으로 쫓지 않고 28m 안만 찾는 것, 40m 넘게 벗어나면 제자리로 돌아오는 것 (사용자 결정 2026-12-26).</summary>
    public class ReturnToPostTests
    {
        static readonly float2 North = new float2(0, -1f);

        static Battlefield Open() => new Battlefield(new TerrainMap(120, 120, 2f));

        static Entity Guard(Battlefield field, float2 at)
        {
            var stats = UnitCatalog.Swordsman.Stats;
            stats.MaxHp = 100000;
            stats.Damage = 200f;   // 금방 잡게
            return field.Spawn(stats, 0, at, North);
        }

        /// <summary>제자리에 서서 다가오지 않는 적.</summary>
        static Entity Dummy(Battlefield field, float2 at)
        {
            var stats = UnitCatalog.Swordsman.Stats;
            stats.MoveSpeed = 0f;
            stats.SightRange = 1f;
            return field.Spawn(stats, 1, at, -North);
        }

        static void Run(Battlefield field, float seconds)
        {
            for (int i = 0; i < seconds * 60f; i++) field.Tick();
        }

        [Test]
        public void 한_번_싸운_유닛은_28m_안의_다음_적만_찾는다()
        {
            using var field = Open();
            var guard = Guard(field, float2.zero);
            var near = Dummy(field, new float2(3f, 0));
            var next = Dummy(field, new float2(25f, 0));   // 시야 14m 밖, 28m 안
            var far = Dummy(field, new float2(65f, 0));
            Run(field, 40f);
            Assert.That(field.IsAlive(near) || field.IsAlive(next), Is.False, "28m 안의 적은 찾아가 잡는다");
            Assert.That(field.IsAlive(far), Is.True);
            Assert.That(field.PositionOf(guard).x, Is.InRange(15f, 32f), "멀리 있는 적은 쫓지 않고, 40m 안이면 그 자리에 선다");
        }

        [Test]
        public void 공격_이동을_마친_유닛도_먼_적을_쫓지_않는다()
        {
            using var field = Open();
            var guard = Guard(field, new float2(-30f, 0));
            var onTheWay = Dummy(field, new float2(-20f, 0));
            var far = Dummy(field, new float2(50f, 0));
            field.IssueAttackMove(new[] { guard }, float2.zero);
            Run(field, 40f);
            Assert.That(field.IsAlive(onTheWay), Is.False);
            Assert.That(field.IsAlive(far), Is.True);
            Assert.That(math.length(field.PositionOf(guard)), Is.LessThan(3f), "도착한 자리에 선다");
        }

        [Test]
        public void 제자리에서_40m_넘게_벗어나면_싸움이_끝난_뒤_돌아온다()
        {
            using var field = Open();
            var guard = Guard(field, float2.zero);
            var baits = new[] { 3f, 23f, 43f, 63f };   // 다음 적이 늘 28m 안이라 조금씩 끌려 나간다
            var foes = System.Array.ConvertAll(baits, x => Dummy(field, new float2(x, 0)));
            float farthest = 0f;
            bool returning = false;
            for (int i = 0; i < 90 * 60; i++)
            {
                field.Tick();
                farthest = math.max(farthest, field.PositionOf(guard).x);
                returning |= field.OrderOf(guard).Returning;
            }
            foreach (var f in foes) Assert.That(field.IsAlive(f), Is.False);
            Assert.That(farthest, Is.GreaterThan(SquadRules.ReturnDistance));
            Assert.That(returning, Is.True);
            Assert.That(math.length(field.PositionOf(guard)), Is.LessThan(3f), "처음 싸운 자리로 돌아온다");
            Assert.That(field.OrderOf(guard).Returning, Is.False);
            Assert.That(field.OrderOf(guard).Kind, Is.EqualTo(OrderKind.None));
        }

        [Test]
        public void 돌아오는_중에_새_명령을_받으면_그대로_따른다()
        {
            using var field = Open();
            var guard = Guard(field, float2.zero);
            foreach (float x in new[] { 3f, 23f, 43f, 63f }) Dummy(field, new float2(x, 0));
            for (int i = 0; i < 60 * 60 && !field.OrderOf(guard).Returning; i++) field.Tick();
            Assert.That(field.OrderOf(guard).Returning, Is.True, "돌아오는 중");
            var goal = new float2(60f, 40f);
            field.IssueMove(new[] { guard }, goal);
            Assert.That(field.OrderOf(guard).Returning, Is.False);
            Run(field, 40f);
            Assert.That(math.distance(field.PositionOf(guard), goal), Is.LessThan(3f), "옛 자리로 돌아가지 않는다");
        }

        [Test]
        public void 직접_찍은_적을_잡은_유닛은_그_자리에_남는다()
        {
            using var field = Open();
            var guard = Guard(field, float2.zero);
            field.IssueMove(new[] { guard }, new float2(2f, 0));
            Run(field, 3f);
            var target = Dummy(field, new float2(60f, 0));
            field.IssueAttack(new[] { guard }, target);
            Run(field, 40f);
            Assert.That(field.IsAlive(target), Is.False);
            Assert.That(field.PositionOf(guard).x, Is.GreaterThan(50f));
        }
    }
}
