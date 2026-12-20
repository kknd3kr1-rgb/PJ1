using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>유닛 공격 동작 (사용자 요청 2026-12-20): 맞는 장면이 피해 순간에 오고, 맞음 동작이 구워져 있다.</summary>
    public class UnitMotionTests
    {
        [Test]
        public void 피해_순간에_동작이_맞는_장면이다()
        {
            Assert.AreEqual(0.4f, UnitRenderer.AttackProgress(true, false, 0f, 1.5f, 1.5f, 1.2f, 0.4f), 1e-5f);
        }

        [Test]
        public void 공격_전에_젖히기를_시작한다()
        {
            // 다음 공격까지 0.24초 (젖히기 0.48초 안): 맞는 장면 전
            float p = UnitRenderer.AttackProgress(true, false, 1.26f, 0.24f, 1.5f, 1.2f, 0.4f);
            Assert.That(p, Is.GreaterThan(0f).And.LessThan(0.4f));
            // 움직이는 중이면 젖히지 않는다 (쓸 대상에 다가가는 중)
            Assert.AreEqual(1f, UnitRenderer.AttackProgress(true, true, 1.26f, 0.24f, 1.5f, 1.2f, 0.4f));
        }

        [Test]
        public void 마무리가_끝나면_쉬는_자세()
        {
            Assert.AreEqual(1f, UnitRenderer.AttackProgress(true, false, 0.9f, 0.6f, 1.5f, 1.2f, 0.4f));
            Assert.AreEqual(1f, UnitRenderer.AttackProgress(false, false, 0f, 1.5f, 1.5f, 1.2f, 0.4f));
            // 다음 공격이 오래 늦어지면 맞는 자세로 멈춰 있지 않는다
            Assert.AreEqual(1f, UnitRenderer.AttackProgress(true, false, 3f, -1f, 1.5f, 1.2f, 0.4f));
        }

        [Test]
        public void 공격_간격보다_긴_동작은_빨리_튼다()
        {
            // 간격 0.8초, 동작 1.6초: 0.76초로 줄여 마무리(0.532초)와 젖히기(0.228초)가 간격 안에 들어간다
            Assert.AreEqual(1f, UnitRenderer.AttackProgress(true, false, 0.55f, 0.25f, 0.8f, 1.6f, 0.3f));
            Assert.That(UnitRenderer.AttackProgress(true, false, 0.6f, 0.2f, 0.8f, 1.6f, 0.3f), Is.LessThan(0.3f));
        }

        [Test]
        public void 내딛기는_맞는_순간에_가장_크다()
        {
            Assert.AreEqual(1f, UnitRenderer.Lunge(0.4f, 0.4f), 1e-5f);
            Assert.That(UnitRenderer.Lunge(0.1f, 0.4f), Is.LessThan(0.1f));
            Assert.AreEqual(0f, UnitRenderer.Lunge(1f, 0.4f));
        }

        [Test]
        public void 구운_동작에_맞는_순간과_움찔이_있다()
        {
            var clips = UnitModelData.Shared.Clips;
            Assert.IsTrue(clips.ContainsKey("hit"), "맞고 움찔 동작");
            foreach (var name in new[] { "atk_1h_chop", "atk_1h_slice", "atk_1h_stab", "atk_2h_chop", "atk_2h_stab", "atk_dual" })
                Assert.That(clips[name].Impact, Is.GreaterThan(0.1f).And.LessThan(0.9f), name);
        }
    }
}
