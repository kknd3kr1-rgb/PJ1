using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>회사·제품 이름을 바꿔도 옵션이 남는지 (진짜 옵션 값은 바꾸지 않는다).</summary>
    public class OptionPrefsTests
    {
        static Dictionary<string, object> Old() => new Dictionary<string, object>
        {
            [OptionPrefs.Quality] = 0, [OptionPrefs.SoundMusic] = 0.25f, [OptionPrefs.Keys] = "Farm=z",
        };

        static int Copy(Dictionary<string, object> old, Dictionary<string, object> now)
            => OptionPrefs.CopyMissing((name, type) => old.TryGetValue(name, out var v) ? v : null, now.ContainsKey, (name, v) => now[name] = v);

        [Test]
        public void 옛_옵션을_가져오고_없는_것은_기본값으로_둔다()
        {
            var old = Old();
            var now = new Dictionary<string, object>();
            Assert.AreEqual(3, Copy(old, now));
            Assert.That(now, Is.EquivalentTo(Old()));
            Assert.That(old, Is.EquivalentTo(Old()), "옛 것은 그대로");
        }

        [Test]
        public void 새로_고른_옵션은_덮어쓰지_않는다()
        {
            var now = new Dictionary<string, object> { [OptionPrefs.Quality] = 2 };
            Assert.AreEqual(2, Copy(Old(), now));
            Assert.AreEqual(2, now[OptionPrefs.Quality]);
        }

        [Test]
        public void 하나를_못_읽어도_나머지는_가져온다()
        {
            var old = Old();
            var now = new Dictionary<string, object>();
            Assert.Throws<IOException>(() => OptionPrefs.CopyMissing(
                (name, type) => name == OptionPrefs.Quality ? throw new IOException("막힘") : old.TryGetValue(name, out var v) ? v : null,
                now.ContainsKey, (name, v) => now[name] = v));
            Assert.AreEqual(2, now.Count);
            Assert.AreEqual(1, Copy(old, now), "다음에 빠진 것만");
        }

        [Test]
        public void 이름이_그대로면_옮기지_않는다()
        {
            Assert.IsFalse(OptionPrefs.Renamed(SaveFolder.OldCompany, SaveFolder.OldProduct));
            Assert.IsTrue(OptionPrefs.Renamed("새 회사", SaveFolder.OldProduct));
            Assert.IsTrue(OptionPrefs.Renamed(SaveFolder.OldCompany, "새 게임"));
        }

        // 유니티가 실제로 적은 이름 (2026-12-26 이 컴퓨터의 레지스트리에서 옮겨 적음)
        [TestCase("pj1.quality", ExpectedResult = "pj1.quality_h2797942125")]
        [TestCase("pj1.sound.master", ExpectedResult = "pj1.sound.master_h2224154705")]
        [TestCase("pj1.keys", ExpectedResult = "pj1.keys_h2064380964")]
        [TestCase("Screenmanager Fullscreen mode", ExpectedResult = "Screenmanager Fullscreen mode_h3630240806")]
        public string 레지스트리_이름이_유니티와_같다(string name) => OptionPrefs.RegistryName(name);

        [Test]
        public void 레지스트리_값을_되돌린다()
        {
            Assert.AreEqual(2, OptionPrefs.Decode(BitConverter.GetBytes(2), typeof(int)));
            Assert.AreEqual(0.8f, OptionPrefs.Decode(BitConverter.GetBytes((double)0.8f), typeof(float)));
            Assert.AreEqual("Farm=z", OptionPrefs.Decode(Encoding.UTF8.GetBytes("Farm=z\0"), typeof(string)));
            Assert.AreEqual("", OptionPrefs.Decode(new byte[] { 0 }, typeof(string)));
            Assert.IsNull(OptionPrefs.Decode(new byte[8], typeof(int)), "종류가 다르면 버린다");
            Assert.IsNull(OptionPrefs.Decode(null, typeof(int)));
        }

        static (bool Windowed, Vector2Int Size)? Screen(int? mode, int native, int w, int h)
            => OptionPrefs.OldScreen((name, type) => name.EndsWith("mode") ? mode : name.EndsWith("Native") ? native : name.EndsWith("Width") ? w : (object)h);

        [Test]
        public void 옛_창_모드와_크기를_읽는다()
        {
            Assert.AreEqual((true, new Vector2Int(1600, 900)), Screen(3, 0, 1600, 900));
            Assert.AreEqual((false, new Vector2Int(1280, 720)), Screen(1, 0, 1280, 720));
            Assert.IsNull(Screen(1, 1, 1920, 1080), "화면 크기 그대로인 전체 화면은 기본값");
            Assert.IsNull(Screen(null, 0, 1600, 900));
            Assert.IsNull(Screen(3, 0, 0, 0));
        }

        [Test]
        public void 옵션_이름은_모두_목록에_있다()
        {
            var names = typeof(OptionPrefs).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.Name != nameof(OptionPrefs.MovedMark))
                .Select(f => (string)f.GetRawConstantValue());
            Assert.That(OptionPrefs.All.Select(p => p.Name), Is.EquivalentTo(names));
        }

        [Test]
        public void 화면_코드는_옵션_이름을_직접_적지_않는다()
        {
            foreach (string file in Directory.GetFiles(Path.Combine(Application.dataPath, "PJ1/Presentation"), "*.cs", SearchOption.AllDirectories))
                Assert.IsFalse(Regex.IsMatch(File.ReadAllText(file), @"PlayerPrefs\.\w+\(\s*\$?"""), $"{Path.GetFileName(file)}: OptionPrefs 의 이름을 쓴다");
        }

#if UNITY_EDITOR_WIN
        [Test]
        public void 유니티가_적은_값을_레지스트리에서_읽는다()
        {
            string folder = $@"Software\Unity\UnityEditor\{Application.companyName}\{Application.productName}";
            string i = "pj1.test.int", f = "pj1.test.float", s = "pj1.test.text";
            try
            {
                PlayerPrefs.SetInt(i, -7);
                PlayerPrefs.SetFloat(f, 0.35f);
                PlayerPrefs.SetString(s, "Farm=z;한글");
                PlayerPrefs.Save();
                Assert.AreEqual(-7, OptionPrefs.ReadRegistry(folder, i, typeof(int)));
                Assert.AreEqual(0.35f, OptionPrefs.ReadRegistry(folder, f, typeof(float)));
                Assert.AreEqual("Farm=z;한글", OptionPrefs.ReadRegistry(folder, s, typeof(string)));
                Assert.IsNull(OptionPrefs.ReadRegistry(folder, "pj1.test.none", typeof(int)));
                Assert.IsNull(OptionPrefs.ReadRegistry(folder + " 없는 자리", i, typeof(int)));
            }
            finally
            {
                foreach (string name in new[] { i, f, s }) PlayerPrefs.DeleteKey(name);
                PlayerPrefs.Save();
            }
        }
#endif
    }
}
