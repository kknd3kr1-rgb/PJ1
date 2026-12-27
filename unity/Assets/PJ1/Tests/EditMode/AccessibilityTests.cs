using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>접근성 설정 (사용자 결정 2026-12-27): 색약용 팀 색이 실제로 갈리는지, 글자 크기를 키워도 HUD 가 화면에 들어가는지. 플레이어의 옵션은 저장하지 않는다.</summary>
    public class AccessibilityTests
    {
        bool _safe;
        int _text;

        [SetUp] public void Keep() { _safe = AccessibilityOptions.SafeColors; _text = AccessibilityOptions.TextSize; }
        [TearDown] public void Restore() => AccessibilityOptions.UseForNow(_safe, _text);

        // 색약으로 볼 때의 선형 RGB (Machado 2009, 가장 심한 단계)
        static readonly float[][] Eyes =
        {
            new[] { 1f, 0, 0, 0, 1f, 0, 0, 0, 1f },
            new[] { .152286f, 1.052583f, -.204868f, .114503f, .786281f, .099216f, -.003882f, -.048116f, 1.051998f },
            new[] { .367322f, .860646f, -.227968f, .280085f, .672501f, .047413f, -.011820f, .042940f, .968881f },
            new[] { 1.255528f, -.076749f, -.178779f, -.078411f, .930809f, .147602f, .004733f, .691367f, .303900f },
        };

        static Vector3 Lab(Color srgb, float[] m)
        {
            var c = srgb.linear;
            float r = Mathf.Clamp01(m[0] * c.r + m[1] * c.g + m[2] * c.b), g = Mathf.Clamp01(m[3] * c.r + m[4] * c.g + m[5] * c.b), b = Mathf.Clamp01(m[6] * c.r + m[7] * c.g + m[8] * c.b);
            static float F(float t) => t > .008856f ? Mathf.Pow(t, 1f / 3f) : 7.787f * t + 16f / 116f;
            float x = F((.4124f * r + .3576f * g + .1805f * b) / .95047f), y = F(.2126f * r + .7152f * g + .0722f * b), z = F((.0193f * r + .1192f * g + .9505f * b) / 1.08883f);
            return new Vector3(116f * y - 16f, 500f * (x - y), 200f * (y - z));
        }

        /// <summary>앞 count 색 가운데 가장 비슷한 둘의 차이 (Lab 거리, 네 가지 눈 중 가장 작은 것).</summary>
        static float Closest(Color[] colors, int count)
        {
            float min = float.MaxValue;
            foreach (var eye in Eyes)
                for (int i = 0; i < count; i++)
                    for (int j = 0; j < i; j++) min = Mathf.Min(min, Vector3.Distance(Lab(colors[i], eye), Lab(colors[j], eye)));
            return min;
        }

        [Test]
        public void SafeColors_StayApartForEveryEye()
        {
            AccessibilityOptions.UseForNow(false, 0);
            float normal = Closest(UnitRenderer.Palette.Select(p => p.Color).ToArray(), 4);
            AccessibilityOptions.UseForNow(true, 0);
            var safe = UnitRenderer.Palette.Select(p => p.Color).ToArray();
            Debug.Log($"[접근성] 가장 비슷한 두 팀 색의 차이: 기본 {normal:0.0}, 색약용 네 팀 {Closest(safe, 4):0.0}, 여덟 색 모두 {Closest(safe, 8):0.0}");
            Assert.That(Closest(safe, 4), Is.GreaterThan(25f).And.GreaterThan(normal * 2f));
            Assert.That(Closest(safe, 8), Is.GreaterThan(18f), "어느 네 색을 골라도");
        }

        [Test]
        public void SafeColors_KeepTheChosenSlots()
        {
            try
            {
                UnitRenderer.SetTeamColors(new[] { 5, 2, 7, 0 });
                foreach (bool safe in new[] { true, false })
                {
                    AccessibilityOptions.UseForNow(safe, 0);
                    Assert.That(UnitRenderer.Palette.Length, Is.EqualTo(8), "저장 파일은 색 번호를 적으므로 두 묶음의 칸 수가 같아야 한다");
                    Assert.That(UnitRenderer.TeamColors, Is.EqualTo(new[] { 5, 2, 7, 0 }.Select(i => UnitRenderer.Palette[i].Color)));
                    foreach (var (name, color) in UnitRenderer.Palette) Assert.That(ResultScreen.ColorName(color), Is.EqualTo(name));
                }
            }
            finally { UnitRenderer.SetTeamColors(null); }
        }

        [Test]
        public void HealthColor_GoesFromFullToEmptyInBothSets()
        {
            foreach (bool safe in new[] { false, true })
            {
                AccessibilityOptions.UseForNow(safe, 0);
                var bar = new[] { SelectionRenderer.HealthColor(1f), SelectionRenderer.HealthColor(0.5f), SelectionRenderer.HealthColor(0f) };
                if (safe) Assert.That(Closest(bar, 3), Is.GreaterThan(35f));
                Assert.That(bar.Distinct().Count(), Is.EqualTo(3));
            }
        }

        [TestCase(1920, 1080)]
        [TestCase(1280, 720)]
        [TestCase(2560, 1440)]
        [TestCase(3840, 2160)]
        [TestCase(1280, 1024)]
        public void TextSize_GrowsButFitsTheScreen(int w, int h)
        {
            AccessibilityOptions.UseForNow(false, 0);
            float hud = AccessibilityOptions.HudScale(w, h), menu = AccessibilityOptions.MenuScale(w, h, 860f);
            Assert.That(hud, Is.EqualTo(Mathf.Clamp(h / 1080f, 0.75f, 1.6f)).Within(1e-5f), "100% 는 예전 크기");
            float before = hud, menuBefore = menu;
            for (int i = 1; i < AccessibilityOptions.TextSizes.Length; i++)
            {
                AccessibilityOptions.UseForNow(false, i);
                float s = AccessibilityOptions.HudScale(w, h), m = AccessibilityOptions.MenuScale(w, h, 860f);
                Assert.That(s, Is.GreaterThanOrEqualTo(before));
                Assert.That(m, Is.GreaterThanOrEqualTo(menuBefore));
                if (s > hud) Assert.That(s * AccessibilityOptions.HudWidth, Is.LessThanOrEqualTo(w + 0.5f), "키운 만큼은 화면 안에");
                before = s; menuBefore = m;
            }
            if (w == 1920) Assert.That(before, Is.EqualTo(1.3f).Within(1e-5f), "1920×1080 에서는 130% 가 그대로 적용");
        }

        [Test]
        public void Hud_PanelsDoNotOverlapAtTheLargestText()
        {
            var old = GameHud.ScreenOverride;
            var hud = new GameObject("시험 HUD").AddComponent<GameHud>();
            try
            {
                foreach (var size in new[] { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(2560, 1440) })
                {
                    GameHud.ScreenOverride = size;
                    AccessibilityOptions.UseForNow(false, 0);
                    float small = hud.CardRect(0).width / hud.CardRect(0).height;
                    AccessibilityOptions.UseForNow(false, 2);
                    var card = hud.CardRect(0);
                    Assert.That(hud.SquadBarRect.xMax, Is.LessThanOrEqualTo(hud.PanelRect.xMin), $"{size}");
                    Assert.That(card.width / card.height, Is.EqualTo(small).Within(0.03f), $"{size}: 부대 카드가 눌리지 않는다");
                }
            }
            finally { GameHud.ScreenOverride = old; Object.DestroyImmediate(hud.gameObject); }
        }
    }
}
