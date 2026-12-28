using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>화면 크기 × 글자 크기마다 게임 중 화면의 칸이 화면 안에 있고 서로 겹치지 않는다 (docs/screen-sizes.md).</summary>
    public class ScreenFitTests
    {
        [Test]
        public void 게임_중_칸이_화면_안에_있고_겹치지_않는다(
            [Values("1280x720", "1280x800", "1366x768", "1920x1080", "1920x1200", "2560x1440", "3840x2160", "2560x1080", "3440x1440", "5120x1440")] string screen,
            [Values(0, 1, 2)] int text)
        {
            var wh = screen.Split('x').Select(int.Parse).ToArray();
            var old = GameHud.ScreenOverride;
            bool colors = AccessibilityOptions.SafeColors;
            int before = AccessibilityOptions.TextSize;
            var hud = new GameObject("시험 HUD").AddComponent<GameHud>();
            try
            {
                GameHud.ScreenOverride = new Vector2Int(wh[0], wh[1]);
                AccessibilityOptions.UseForNow(false, text);
                float s = AccessibilityOptions.HudScale(wh[0], wh[1]), mid = wh[0] * 0.5f;
                var full = new Rect(-0.5f, -0.5f, wh[0] + 1f, wh[1] + 1f);
                float map = GameHud.BandHeight * s;
                var boxes = new (string Name, Rect Box)[]
                {
                    ("안내", new Rect(10f * s, AccessibilityOptions.GuideTop * s, 560f * s, 118f * s)),
                    ("공격 경고", new Rect(mid - 260f * s, 62f * s, 520f * s, 26f * s)),
                    ("도전과제", AchievementToast.Box),
                    ("미니맵", new Rect(10f * s, wh[1] - 10f * s - map, map, map)),
                    ("부대 카드", hud.SquadBarRect),
                    ("명령판", hud.PanelRect),
                    ("진형", hud.FormationCell(0)),
                };
                foreach (var (name, box) in boxes)
                    Assert.IsTrue(full.Contains(box.min) && full.Contains(box.max), $"{name} 이(가) 화면 밖: {box}");
                for (int i = 0; i < boxes.Length; i++)
                    for (int j = i + 1; j < boxes.Length; j++)
                        Assert.IsFalse(boxes[i].Box.Overlaps(boxes[j].Box), $"{boxes[i].Name} 과(와) {boxes[j].Name} 겹침: {boxes[i].Box} {boxes[j].Box}");
            }
            finally
            {
                GameHud.ScreenOverride = old;
                AccessibilityOptions.UseForNow(colors, before);
                Object.DestroyImmediate(hud.gameObject);
            }
        }

        [TestCase(100f, 100f)]
        [TestCase(1910f, 500f)]
        [TestCase(900f, 1075f)]
        [TestCase(1915f, 1075f)]
        public void 마우스_옆_글은_화면을_넘지_않고_마우스를_가리지_않는다(float x, float y)
        {
            var r = AccessibilityOptions.BesideMouse(new Vector2(x, y), new Vector2(420f, 26f), 1f, 1920f, 1080f);
            Assert.IsTrue(r.xMin >= 0f && r.yMin >= 0f && r.xMax <= 1920f && r.yMax <= 1080f, $"{r}");
            Assert.IsFalse(r.Contains(new Vector2(x, y)));
        }
    }
}
