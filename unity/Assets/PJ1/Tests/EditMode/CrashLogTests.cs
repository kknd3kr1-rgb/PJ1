using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>오류 기록·안전 저장 (<see cref="CrashLog"/>): 실행 중 표시, 기록 파일 쓰기·정리, 개인정보 지우기.</summary>
    public class CrashLogTests
    {
        string _dir;

        [SetUp] public void Make() => _dir = Path.Combine(Path.GetTempPath(), "pj1-crashlog-" + Guid.NewGuid().ToString("N"));
        [TearDown] public void Clean() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        [Test]
        public void 정상_종료하면_다음_실행은_비정상_종료로_보지_않는다()
        {
            Assert.That(CrashLog.BeginRun(_dir), Is.False, "처음 실행");
            CrashLog.EndRun(_dir);
            Assert.That(CrashLog.BeginRun(_dir), Is.False, "정상 종료 뒤");
        }

        [Test]
        public void 표시를_지우지_못하고_끝나면_다음_실행이_알아챈다()
        {
            CrashLog.BeginRun(_dir);   // 죽어서 EndRun 을 못 부름
            Assert.That(CrashLog.BeginRun(_dir), Is.True);
            CrashLog.EndRun(_dir);
            Assert.That(CrashLog.BeginRun(_dir), Is.False, "한 번 알린 뒤 정상 종료하면 다시 깨끗");
        }

        [Test]
        public void 기록은_머리글을_한_번만_쓰고_이어_붙인다()
        {
            string logs = Path.Combine(_dir, CrashLog.FolderName);
            CrashLog.Append(logs, "error_1.txt", CrashLog.Entry(new DateTime(2026, 12, 27, 1, 2, 3), "첫 오류", "at A"), "머리글", null, null);
            string path = CrashLog.Append(logs, "error_1.txt", CrashLog.Entry(new DateTime(2026, 12, 27, 1, 2, 4), "둘째 오류", "at B"), "머리글", null, null);
            string text = File.ReadAllText(path);
            Assert.That(text.Split(new[] { "머리글" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
            Assert.That(text, Does.Contain("[01:02:03] 첫 오류").And.Contain("[01:02:04] 둘째 오류").And.Contain("at B"));
        }

        [Test]
        public void 오래된_기록은_최근_몇_개만_남긴다()
        {
            Directory.CreateDirectory(_dir);
            for (int i = 1; i <= 8; i++) File.WriteAllText(Path.Combine(_dir, $"error_2026122{i}_000000.txt"), "x");
            File.WriteAllText(Path.Combine(_dir, "다른파일.txt"), "x");
            Assert.That(CrashLog.Prune(_dir, 5), Is.EqualTo(3));
            var left = Directory.GetFiles(_dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.That(left, Does.Contain("다른파일.txt"), "오류 기록이 아닌 파일은 그대로");
            Assert.That(left.Where(n => n.StartsWith("error_")), Is.EqualTo(new[] { "error_20261224_000000.txt", "error_20261225_000000.txt", "error_20261226_000000.txt", "error_20261227_000000.txt", "error_20261228_000000.txt" }));
        }

        [Test]
        public void 기록에는_사용자_폴더와_이름을_남기지_않는다()
        {
            string text = @"Exception at C:\Users\Hong\AppData\LocalLow\x\game.pj1 and c:/users/hong/Desktop/a.cs by Hong";
            string scrubbed = CrashLog.Scrub(text, @"C:\Users\Hong", "Hong");
            Assert.That(scrubbed, Does.Not.Contain("Hong").IgnoreCase);
            Assert.That(scrubbed, Does.Contain(@"<사용자 폴더>\AppData\LocalLow").And.Contain("<사용자 폴더>/Desktop"));

            string logs = Path.Combine(_dir, CrashLog.FolderName);
            string path = CrashLog.Append(logs, "error_1.txt", CrashLog.Entry(DateTime.Now, text, @"at C:\Users\Hong\x.cs"), "머리글", @"C:\Users\Hong", "Hong");
            Assert.That(File.ReadAllText(path), Does.Not.Contain("Hong").IgnoreCase, "파일에도");
        }

        [Test]
        public void 이름이_한_글자거나_없으면_이름은_지우지_않는다()
        {
            Assert.That(CrashLog.Scrub("a b c", null, "a"), Is.EqualTo("a b c"));
            Assert.That(CrashLog.Scrub("abc", "", ""), Is.EqualTo("abc"));
        }
    }
}
