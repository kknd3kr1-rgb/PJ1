using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>영어 화면: 표에 빠진 글이 없는지, 끼워 넣는 값이 맞는지, 언어를 고르는 규칙.</summary>
    public class LangTests
    {
        static readonly Regex Korean = new Regex("[가-힣]");
        static readonly Regex Slot = new Regex(@"\{\d+[^}]*\}");

        [SetUp] public void 시작() => Lang.Use(Language.Korean);
        [TearDown] public void 끝() => Lang.Use(Language.Korean);

        static IEnumerable<string> Sources()
            => new[] { "Simulation", "Presentation" }.SelectMany(d => Directory.GetFiles(Path.Combine(Application.dataPath, "PJ1", d), "*.cs", SearchOption.AllDirectories));

        /// <summary>코드의 Lang.T("…")·Lang.F($"…") 에 적힌 글을 표의 왼쪽과 같은 꼴로 모은다.</summary>
        static IEnumerable<string> Keys(string code)
        {
            foreach (Match m in Regex.Matches(code, @"Lang\.([TF])\((\$?)"""))
            {
                int i = m.Index + m.Length;
                bool slots = m.Groups[2].Value == "$";
                var key = new StringBuilder();
                int n = 0;
                for (; code[i] != '"'; i++)
                {
                    if (code[i] == '\\') { i++; key.Append(code[i] == 'n' ? '\n' : code[i]); continue; }
                    if (!slots || code[i] != '{') { key.Append(code[i]); continue; }
                    int end = SlotEnd(code, i + 1, out int format);
                    key.Append('{').Append(n++).Append(format < 0 ? "" : code.Substring(format, end - format)).Append('}');
                    i = end;
                }
                var place = Regex.Match(code.Substring(i, Math.Min(24, code.Length - i)), @"^"", ""(\w+)""\)");
                yield return place.Success ? key + "|" + place.Groups[1].Value : key.ToString();
            }
        }

        /// <summary>끼워 넣는 자리의 닫는 괄호 자리. format 은 자리 꼴(:0.# 등)이 시작하는 곳 (없으면 -1).</summary>
        static int SlotEnd(string code, int i, out int format)
        {
            format = -1;
            for (int depth = 0; ; i++)
            {
                char c = code[i];
                if (c == '"') { i = StringEnd(code, i, i > 0 && code[i - 1] == '$'); continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == '}' && depth == 0) return i;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if ((c == ':' || c == ',') && depth == 0 && format < 0) format = i;
            }
        }

        static int StringEnd(string code, int i, bool slots)
        {
            for (i++; code[i] != '"'; i++)
            {
                if (code[i] == '\\') i++;
                else if (slots && code[i] == '{') i = SlotEnd(code, i + 1, out _);
            }
            return i;
        }

        [Test]
        public void 코드의_모든_글에_영어가_있다()
        {
            var missing = new List<string>();
            int count = 0;
            foreach (string path in Sources())
                foreach (string key in Keys(File.ReadAllText(path).Replace("\r\n", "\n")))
                {
                    count++;
                    if (!LangEnglish.Table.ContainsKey(key)) missing.Add($"{Path.GetFileName(path)}: {key}");
                }
            Assert.That(count, Is.GreaterThan(400), "글을 제대로 모았는지");
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        [Test]
        public void 영어에_한국어가_남지_않고_끼워_넣는_값이_같다()
        {
            foreach (var pair in LangEnglish.Table)
            {
                Assert.That(pair.Value, Is.Not.Empty, pair.Key);
                Assert.IsFalse(Korean.IsMatch(pair.Value), pair.Key);
                CollectionAssert.AreEquivalent(
                    Slot.Matches(pair.Key).Cast<Match>().Select(m => m.Value), Slot.Matches(pair.Value).Cast<Match>().Select(m => m.Value), pair.Key);
            }
        }

        [Test]
        public void 미리_만들어_둔_이름도_모두_영어로_나온다()
        {
            Lang.Use(Language.English);
            var shown = new List<string>();
            foreach (var u in UnitCatalog.All) shown.AddRange(new[] { u.Name, u.Strength, u.Weakness });
            shown.AddRange(BuildingCatalog.All.Select(b => b.Name));
            shown.Add(BuildingCatalog.Bridge.Name);
            shown.Add(UnitSkills.Patrol.Name);
            for (int i = 0; i < KeyMap.Count; i++) shown.Add(KeyMap.NameOf((GameKey)i));
            foreach (string key in new[] { "escape", "space", "p", "backquote", "pause", "leftArrow", "numpadPlus", "leftShift", "leftMeta", "a", "s", "o", "q", "u", "5" })
                foreach (GameKey target in new[] { GameKey.Skill1, GameKey.Squad1, GameKey.Faster })
                    if (!new KeyMap().Bind(target, key, out string message)) shown.Add(message);
            foreach (string key in new[] { "", "numpadEnter", "numpadPlus", "numpad7" }) shown.Add(KeyMap.Label(key));
            shown.AddRange(UnitRenderer.Palette.Select(p => Lang.T(p.Name)));
            shown.AddRange(UnitRenderer.Palette.Select(p => ResultScreen.ColorName(p.Color)));
            shown.AddRange(new[] { "자주", "초록" }.Select(Lang.T));   // 색약용 묶음에만 있는 색
            shown.AddRange(PlaySession.StartSquadTemplates.Select(t => Lang.T(t.Name)));
            shown.AddRange(GraphicsOptions.QualityNames.Select(q => Lang.T(q, "quality")));
            foreach (var (title, text) in Credits.Sections) shown.AddRange(new[] { Lang.T(title), Lang.T(text) });
            shown.AddRange(AchievementRow.All(new AchievementRecord()).SelectMany(r => new[] { r.Title, r.Body }));
            foreach (string s in shown) Assert.IsFalse(Korean.IsMatch(s ?? ""), s);
        }

        /// <summary>코드에는 Lang 을 거치지 않은 채 예외에 적혀, 저장을 못 여는 까닭이 한국어로 나오던 것을 막는다.</summary>
        [Test]
        public void 저장을_못_여는_까닭도_영어로_나온다()
        {
            foreach (string path in Sources().Where(p => p.Contains("Save")))
                Assert.IsFalse(Regex.IsMatch(File.ReadAllText(path), @"InvalidDataException\(\$?""[^""]*[가-힣]"), Path.GetFileName(path) + ": Lang.T 로 감싼다");
            Lang.Use(Language.English);
            // 앞머리: 저장 파일 표시(SaveGame.Magic) + 형식 번호
            byte[] Head(int version) => new[] { 0x53314A50, version, 0 }.SelectMany(BitConverter.GetBytes).ToArray();
            foreach (var file in new[] { new byte[16], new byte[2], Head(SaveGame.Version + 1), Head(SaveGame.Version) })
            {
                var e = Assert.Throws<InvalidDataException>(() => SaveGame.Load(file));
                Assert.IsFalse(Korean.IsMatch(e.Message), e.Message);
            }
        }

        [Test]
        public void 한국어는_그대로이고_영어는_값을_끼운다()
        {
            Assert.AreEqual("부대 3개 후퇴", Lang.F($"부대 {3}개 후퇴"));
            Assert.AreEqual("창병", UnitCatalog.Spearman.Name);
            Lang.Use(Language.English);
            Assert.AreEqual("Squads retreating: 3", Lang.F($"부대 {3}개 후퇴"));
            Assert.AreEqual("Spearman", UnitCatalog.Spearman.Name);
            Assert.AreEqual("Spear", Lang.T("창"));
            Assert.AreEqual("Windowed", Lang.T("창", "window"));
            Assert.AreEqual("표에 없는 글", Lang.T("표에 없는 글"), "없으면 한국어로");
            Assert.IsNull(Lang.T(null));
        }

        [Test]
        public void 영어_건설_단추는_짧은_말이고_그림도_찾는다()
        {
            Assert.AreEqual("사령부", BuildingCatalog.CommandCenter.ButtonName);
            Lang.Use(Language.English);
            Assert.AreEqual("HQ", BuildingCatalog.CommandCenter.ButtonName);
            Assert.AreEqual("Headquarters", BuildingCatalog.CommandCenter.Name, "단추 밖에서는 긴 이름");
            foreach (var b in BuildingCatalog.All)
            {
                Assert.That(b.ButtonName.Length, Is.LessThanOrEqualTo(10), b.ButtonName);
                Assert.IsNotNull(HudIcons.ForPanelLabel(b.ButtonName + "\n(C)"), b.ButtonName);
            }
            foreach (var t in UnitCatalog.All) Assert.That(t.ButtonName.Length, Is.LessThanOrEqualTo(12), t.ButtonName);   // 훈련 단추는 한 줄 3칸이라 건설 단추(4칸)보다 넓다 (1280x720 그림에서 Horse Archer 가 다 들어감)
            Assert.AreEqual("Longbow", UnitCatalog.All.First(t => t.Name == "Longbowman").ButtonName);
            Assert.IsNotNull(HudIcons.ForPanelLabel(Lang.F($"증설 {2}단계\n(U)")));
            Assert.IsNotNull(HudIcons.ForPanelLabel(Lang.F($"편입 부대\n{"F1"}")));
            Assert.IsNotNull(HudIcons.ForPanelLabel(Lang.F($"흙길\n({"R"})")));
            Assert.IsNotNull(HudIcons.ForPanelLabel(Lang.F($"돌길\n({"T"})")));
            Assert.AreEqual("Swordsman 100+Archer 100", SquadPreset.NameFor(new[] { new SquadSlot("swordsman", 100), new SquadSlot("archer", 100) }));
        }

        [Test]
        public void 첫_화면의_버전은_실제_게임_버전이다()
        {
            Assert.AreEqual("버전 " + Application.version, MainMenu.Version);
            Lang.Use(Language.English);
            Assert.AreEqual("Version " + Application.version, MainMenu.Version);
        }

        [Test]
        public void 언어를_바꾸면_첫_화면의_저장_설명도_따라간다()
        {
            const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic;
            var go = new GameObject("메뉴");
            try
            {
                var menu = go.AddComponent<MainMenu>();
                void Call(string name) => typeof(MainMenu).GetMethod(name, I).Invoke(menu, null);
                string Info() => (string)typeof(MainMenu).GetField("_saveInfo", I).GetValue(menu);
                var info = new SaveInfo { SavedAtUtc = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc), Format = SaveGame.Version, Difficulties = new AiDifficulty[0] };
                typeof(MainMenu).GetField("_slots", I).SetValue(menu, new List<SaveEntry> { new SaveEntry { Path = "auto", Info = info, Auto = true } });
                Call("DescribeSaves");
                StringAssert.StartsWith("자동 저장", Info());
                Lang.Use(Language.English);
                Call("FollowLanguage");
                StringAssert.StartsWith("Autosave", Info());
                Assert.IsFalse(Korean.IsMatch(Info()), Info());
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void 언어를_고르는_차례()
        {
            string[] none = { "PJ1.exe" }, english = { "PJ1.exe", "-pj1lang", "en" };
            Assert.AreEqual(Language.Korean, LangOptions.Pick(none, false, -1, SystemLanguage.Korean));
            Assert.AreEqual(Language.English, LangOptions.Pick(none, false, -1, SystemLanguage.German), "처음 켤 때는 컴퓨터 언어로");
            Assert.AreEqual(Language.Korean, LangOptions.Pick(none, false, (int)Language.Korean, SystemLanguage.English), "고른 언어가 먼저");
            Assert.AreEqual(Language.Korean, LangOptions.Pick(none, true, (int)Language.English, SystemLanguage.English), "창 없는 시험은 한국어");
            Assert.AreEqual(Language.English, LangOptions.Pick(english, true, -1, SystemLanguage.Korean), "촬영은 영어로도");
        }
    }
}
