using System;
using System.IO;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>회사·제품 이름을 바꿔도 저장이 남는지 (임시 폴더에서만, 진짜 저장 폴더는 건드리지 않는다).</summary>
    public class SaveFolderTests
    {
        private string _base, _old, _new;

        [SetUp]
        public void 폴더_만들기()
        {
            _base = Path.Combine(Path.GetTempPath(), "pj1-save-" + Guid.NewGuid().ToString("N"));
            _new = Path.Combine(_base, "새 회사", "새 게임");
            _old = SaveFolder.OldFolder(_new);
            Directory.CreateDirectory(_new);
        }

        [TearDown]
        public void 폴더_지우기() => Directory.Delete(_base, true);

        private static void Put(string folder, string name, string text)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private string New(string name) => File.ReadAllText(Path.Combine(_new, name));

        private void PutOldFiles()
        {
            Put(_old, "unit_skins.json", "스킨");
            Put(_old, "squad_presets.json", "프리셋");
            Put(_old, "achievements.json", "도전과제");
            Put(_old, "achievements-76561190000000001.json", "계정");
            Put(_old, "Saves/manual.pj1", "직접");
            Put(_old, "Saves/auto.pj1", "자동");
            Put(_old, "Player.log", "기록");
        }

        [Test]
        public void 옛_폴더는_회사와_제품_이름만_다르다()
            => Assert.AreEqual(Path.Combine(_base, SaveFolder.OldCompany, SaveFolder.OldProduct), _old);

        [Test]
        public void 옛_폴더의_저장을_복사하고_옛_것은_남긴다()
        {
            PutOldFiles();
            var time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(_old, "Saves/manual.pj1"), time);
            Assert.AreEqual(6, SaveFolder.MoveOnce(_old, _new));
            Assert.AreEqual("스킨", New("unit_skins.json"));
            Assert.AreEqual("프리셋", New("squad_presets.json"));
            Assert.AreEqual("도전과제", New("achievements.json"));
            Assert.AreEqual("계정", New("achievements-76561190000000001.json"));
            Assert.AreEqual("직접", New("Saves/manual.pj1"));
            Assert.AreEqual("자동", New("Saves/auto.pj1"));
            Assert.AreEqual(time, File.GetLastWriteTimeUtc(Path.Combine(_new, "Saves/manual.pj1")), "이어하기가 나중 저장을 고르게 시각 유지");
            Assert.IsFalse(File.Exists(Path.Combine(_new, "Player.log")), "기록은 옮기지 않음");
            Assert.IsTrue(File.Exists(Path.Combine(_old, "Saves/manual.pj1")), "옛 것은 남음");
            Assert.IsEmpty(Directory.GetFiles(_new, "*.tmp", SearchOption.AllDirectories));
        }

        [Test]
        public void 새_폴더에_있는_파일은_덮어쓰지_않는다()
        {
            PutOldFiles();
            Put(_new, "Saves/manual.pj1", "새 저장");
            Assert.AreEqual(5, SaveFolder.MoveOnce(_old, _new));
            Assert.AreEqual("새 저장", New("Saves/manual.pj1"));
        }

        [Test]
        public void 한_번만_옮긴다()
        {
            PutOldFiles();
            SaveFolder.MoveOnce(_old, _new);
            File.Delete(Path.Combine(_new, "Saves/manual.pj1"));
            Assert.AreEqual(0, SaveFolder.MoveOnce(_old, _new));
            Assert.IsFalse(File.Exists(Path.Combine(_new, "Saves/manual.pj1")), "지운 저장이 되살아나지 않음");
        }

        [Test]
        public void 이름이_그대로면_아무_일도_하지_않는다()
        {
            PutOldFiles();
            int before = Directory.GetFiles(_old, "*", SearchOption.AllDirectories).Length;
            Assert.AreEqual(_old, SaveFolder.OldFolder(_old));
            Assert.AreEqual(0, SaveFolder.MoveOnce(SaveFolder.OldFolder(_old), _old));
            Assert.AreEqual(before, Directory.GetFiles(_old, "*", SearchOption.AllDirectories).Length, "표시 파일도 만들지 않음");
        }

        [Test]
        public void 옛_폴더가_없어도_된다()
            => Assert.AreEqual(0, SaveFolder.MoveOnce(_old, _new));

        [Test]
        public void 실패하면_나머지는_옮기고_다음에_다시_한다()
        {
            PutOldFiles();
            using (new FileStream(Path.Combine(_old, "unit_skins.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(() => SaveFolder.MoveOnce(_old, _new));
            Assert.AreEqual("직접", New("Saves/manual.pj1"), "다른 파일은 옮겨짐");
            Assert.AreEqual(1, SaveFolder.MoveOnce(_old, _new), "빠진 것만 다시");
            Assert.AreEqual("스킨", New("unit_skins.json"));
        }
    }
}
