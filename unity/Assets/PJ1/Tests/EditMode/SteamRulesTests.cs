using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>스팀 연결을 켜고 끄는 규칙과 라이선스 표시 (실제 연결은 스팀을 켠 빌드로 확인).</summary>
    public class SteamRulesTests
    {
        [Test]
        public void 보통_실행에서만_스팀을_켠다()
        {
            Assert.IsTrue(SteamRules.ShouldStart(false, false, new[] { "PJ1.exe" }));
            Assert.IsFalse(SteamRules.ShouldStart(true, false, new[] { "Unity.exe" }), "에디터");
            Assert.IsFalse(SteamRules.ShouldStart(false, true, new[] { "PJ1.exe", "-batchmode" }), "batchmode");
            Assert.IsFalse(SteamRules.ShouldStart(false, false, new[] { "PJ1.exe", "-pj1bench" }), "성능 측정");
            Assert.IsFalse(SteamRules.ShouldStart(false, false, new[] { "PJ1.exe", "-pj1-capture=C:/x" }), "캡처");
        }

        [Test]
        public void 시험_번호로는_스팀으로_다시_켜지_않는다()
        {
            Assert.IsFalse(SteamRules.ShouldRestartThroughSteam(SteamRules.TestAppId));
            Assert.IsFalse(SteamRules.ShouldRestartThroughSteam(0));
            Assert.IsTrue(SteamRules.ShouldRestartThroughSteam(1234560));
        }

        [Test]
        public void 만든_이_화면에_스팀_라이브러리_라이선스가_있다()
        {
            string all = string.Join("\n", Credits.Sections.Select(s => s.Text));
            StringAssert.Contains("Steamworks.NET", all);
            StringAssert.Contains("Copyright (c) 2013-2022 Riley Labrecque", all);
            StringAssert.Contains("Valve Corporation", all, "steam_api64.dll 은 밸브의 것");
        }
    }
}
