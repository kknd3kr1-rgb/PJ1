using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>도전과제 목록·달성 알림의 보이는 글과 차례 (docs/achievements-plan.md).</summary>
    public class AchievementViewTests
    {
        static AchievementRow Row(string key = "a", bool hidden = false, bool unlocked = false, int progress = 0, int goal = 0)
            => new AchievementRow(key, "이름", "조건", hidden, unlocked, progress, goal);

        [Test]
        public void 숨김_도전과제는_달성하기_전에는_이름과_조건을_숨긴다()
        {
            var locked = Row(hidden: true, progress: 3, goal: 10);
            Assert.AreEqual("???", locked.Title);
            StringAssert.DoesNotContain("조건", locked.Body);
            Assert.IsFalse(locked.HasBar, "막대로도 드러나지 않는다");
            var open = Row(hidden: true, unlocked: true);
            Assert.AreEqual(("이름", "조건"), (open.Title, open.Body));
            Assert.AreEqual("이름", Row().Title, "숨김이 아니면 처음부터 보인다");
            Assert.IsNull(locked.Icon, "그림으로도 드러나지 않는다");
            Assert.AreEqual("PJ1/Achievements/form_up", Row("FORM_UP", unlocked: true).Icon);
            Assert.AreEqual("PJ1/Achievements/form_up_off", Row("FORM_UP").Icon);
        }

        [Test]
        public void 진행_막대는_목표가_있고_달성하기_전에만()
        {
            var row = Row(progress: 1250, goal: 5000);
            Assert.IsTrue(row.HasBar);
            Assert.AreEqual(0.25f, row.Fraction, 1e-5f);
            Assert.AreEqual("1,250 / 5,000", row.BarText);
            Assert.AreEqual((1f, "5,000 / 5,000"), (Row(progress: 9000, goal: 5000).Fraction, Row(progress: 9000, goal: 5000).BarText), "넘쳐도 가득까지만");
            Assert.IsFalse(Row(unlocked: true, progress: 5000, goal: 5000).HasBar);
            Assert.IsFalse(Row().HasBar);
        }

        [Test]
        public void 알림은_하나씩_차례로_한_번만_나온다()
        {
            var queue = new AchievementQueue();
            Assert.IsFalse(queue.Advance(1f));
            queue.Add(Row("a"));
            queue.Add(Row("b"));
            queue.Add(Row("a"));
            Assert.IsTrue(queue.Advance(0.1f), "나타날 때 소리");
            Assert.AreEqual("a", queue.Current?.Key);
            Assert.AreEqual(0f, queue.Alpha, "서서히 나타난다");
            Assert.IsFalse(queue.Advance(1f), "보이는 동안에는 소리를 다시 내지 않는다");
            Assert.AreEqual(1f, queue.Alpha);
            Assert.IsTrue(queue.Advance(AchievementQueue.ShowSeconds), "다음 것");
            Assert.AreEqual("b", queue.Current?.Key);
            Assert.IsFalse(queue.Advance(AchievementQueue.ShowSeconds));
            Assert.IsNull(queue.Current, "같은 도전과제는 다시 나오지 않는다");
        }
    }
}
