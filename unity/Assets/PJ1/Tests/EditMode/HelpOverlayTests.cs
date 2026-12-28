using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>도움말 화면 (사용자 결정 2026-12-27): 단축키는 지금 키 설정대로, 영어에 한국어가 남지 않게.</summary>
    public class HelpOverlayTests
    {
        [TearDown] public void 끝() => Lang.Use(Language.Korean);

        static (string Key, string Text)[] All(KeyMap map) => HelpOverlay.Shortcuts(map).SelectMany(g => g.Rows).ToArray();

        [Test]
        public void 단축키는_지금_키_설정을_보여_준다()
        {
            var map = new KeyMap();
            Assert.That(All(map), Does.Contain(("B", "병영")));
            Assert.That(All(map).Select(r => r.Key), Does.Contain("F1–F9"));
            Assert.That(map.Bind(GameKey.Barracks, "z", out _), Is.True);
            Assert.That(map.Bind(GameKey.Squad3, "tab", out _), Is.True);
            Assert.That(All(map), Does.Contain(("Z", "병영")));
            Assert.That(All(map).Select(r => r.Key), Does.Contain("F1 F2 Tab F4 F5 F6 F7 F8 F9"));
        }

        [Test]
        public void 바꿀_수_있는_키가_빠짐없이_나온다()
        {
            var names = All(new KeyMap()).Select(r => r.Text).ToArray();
            foreach (GameKey k in System.Enum.GetValues(typeof(GameKey)))
                if (KeyMap.WhenOf(k) != KeyMap.When.Scout && (k < GameKey.Squad1 || k > GameKey.Squad9) && k != GameKey.Faster && k != GameKey.Slower
                    && (k < GameKey.Skill1 || k > GameKey.Skill4))   // 스킬은 있는 것만 이름으로 보인다
                    Assert.That(names, Does.Contain(KeyMap.NameOf(k)), k.ToString());
        }

        [Test]
        public void 있는_스킬만_보이고_상성표에_일꾼이_없다()
        {
            Assert.That(All(new KeyMap()), Does.Contain(("Q", "순찰 (정찰대)")));
            Assert.That(All(new KeyMap()).Select(r => r.Text), Has.None.StartsWith("스킬"));
            Assert.That(HelpOverlay.Matchups(), Has.Length.EqualTo(UnitCatalog.All.Count - 1));
            Assert.That(HelpOverlay.Matchups(), Has.None.SameAs(UnitCatalog.Worker));
        }

        [Test]
        public void 영어에_한국어가_남지_않는다()
        {
            Lang.Use(Language.English);
            var shown = HelpOverlay.Controls().Concat(HelpOverlay.Shortcuts(new KeyMap())).SelectMany(g => g.Rows.SelectMany(r => new[] { r.Key, r.Text }).Append(g.Title))
                .Concat(HelpOverlay.Notes().SelectMany(n => n.Lines.Append(n.Title)));
            foreach (string s in shown) Assert.That(Regex.IsMatch(s, "[가-힣]"), Is.False, s);
        }

        [Test]
        public void 닫으면_메뉴로_돌아간다()
        {
            HelpOverlay.Open();
            try
            {
                Assert.That(HelpOverlay.IsOpen, Is.True);
                HelpOverlay.Close();
                Assert.That(HelpOverlay.IsOpen, Is.False);
                Assert.That(OptionsMenu.IsOpen, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(UnityEngine.Object.FindFirstObjectByType<HelpOverlay>().gameObject);
                if (UnityEngine.Object.FindFirstObjectByType<OptionsMenu>() is { } menu) UnityEngine.Object.DestroyImmediate(menu.gameObject);
            }
        }
    }
}
