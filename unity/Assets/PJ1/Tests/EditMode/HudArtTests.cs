using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>인터페이스 일러스트 (HudArt): 버튼 그림이 상태마다 만들어지고, 선형 색 공간 보정이 맞는지.</summary>
    public class HudArtTests
    {
        [Test]
        public void ButtonHasBackgroundForEveryState()
        {
            var s = HudArt.Button(new GUIStyle());
            Assert.NotNull(s.normal.background);
            Assert.NotNull(s.hover.background);
            Assert.NotNull(s.active.background);
            Assert.AreNotSame(s.normal.background, s.active.background, "누름은 다른 그림");
            Assert.AreEqual(6, s.border.left);
        }

        [Test]
        public void GuiColorKeepsAlphaAndMatchesColorSpace()
        {
            var c = new Color(0.5f, 0.2f, 0.1f, 0.7f);
            var g = HudArt.Gui(c);
            Assert.AreEqual(0.7f, g.a, 1e-5f);
            var expect = QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear.r : c.r;
            Assert.AreEqual(expect, g.r, 1e-5f);
        }
    }
}
