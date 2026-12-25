using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>유닛 LOD 고르기: 줌·유닛 수 기준과, 유닛 수가 상한 근처에서 오르내려도 모양이 깜빡이지 않는 것.</summary>
    public class UnitLodTests
    {
        [Test]
        public void 줌과_유닛_수로_고른다()
        {
            Assert.AreEqual(0, UnitRenderer.ChooseLod(45f, 400, 0));
            Assert.AreEqual(1, UnitRenderer.ChooseLod(45f, 401, 0));
            Assert.AreEqual(2, UnitRenderer.ChooseLod(45f, 2501, 0));
            Assert.AreEqual(1, UnitRenderer.ChooseLod(27f, 2500, 1));
            Assert.AreEqual(2, UnitRenderer.ChooseLod(13.5f, 10, 0));   // 1080p 기본 줌 40
        }

        [Test]
        public void 상한_근처에서_깜빡이지_않는다()
        {
            int lod = 1, changes = 0;
            for (int i = 0; i < 100; i++)
            {
                int next = UnitRenderer.ChooseLod(27f, i % 2 == 0 ? 2510 : 2490, lod);
                if (next != lod) changes++;
                lod = next;
            }
            Assert.AreEqual(1, changes);
            Assert.AreEqual(2, lod);
            Assert.AreEqual(1, UnitRenderer.ChooseLod(27f, 2125, 2));   // 충분히 줄면 돌아온다
        }

        [Test]
        public void 줌을_당기면_유닛이_적을_때_바로_자세해진다()
        {
            Assert.AreEqual(1, UnitRenderer.ChooseLod(27f, 100, 2));
            Assert.AreEqual(0, UnitRenderer.ChooseLod(45f, 100, 2));
        }
    }
}
