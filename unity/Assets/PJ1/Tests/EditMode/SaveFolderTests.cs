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

        private const ulong A = 76561190000000001, B = 76561190000000002;

        private string Mine(ulong account, string name) => Path.Combine(_old, account.ToString(), name);

        [Test]
        public void 첫_스팀_계정은_스팀_없이_쌓은_저장을_한_번만_가져온다()
        {
            PutOldFiles();
            Assert.AreEqual(Path.Combine(_old, A.ToString()), SaveFolder.AccountFolder(_old, A));
            Assert.AreEqual("직접", File.ReadAllText(Mine(A, "Saves/manual.pj1")));
            Assert.AreEqual("스킨", File.ReadAllText(Mine(A, "unit_skins.json")));
            Assert.IsFalse(File.Exists(Mine(A, "Player.log")), "기록은 클라우드 폴더에 넣지 않음");
            Assert.AreEqual("직접", File.ReadAllText(Path.Combine(_old, "Saves/manual.pj1")), "원본은 남음");

            File.Delete(Mine(A, "Saves/manual.pj1"));
            SaveFolder.AccountFolder(_old, A);
            Assert.IsFalse(File.Exists(Mine(A, "Saves/manual.pj1")), "지운 저장이 되살아나지 않음");
        }

        [Test]
        public void 두_번째_스팀_계정은_남의_저장을_가져오지_않는다()
        {
            PutOldFiles();
            SaveFolder.AccountFolder(_old, A);
            string second = SaveFolder.AccountFolder(_old, B);
            Assert.IsTrue(Directory.Exists(second));
            Assert.IsEmpty(Directory.GetFiles(second, "*", SearchOption.AllDirectories));
        }

        [Test]
        public void 도전과제_기록은_저마다_제_계정_폴더로_간다()
        {
            PutOldFiles();
            Put(_old, $"achievements-{B}.json", "둘째");
            SaveFolder.AccountFolder(_old, A);
            SaveFolder.AccountFolder(_old, B);
            Assert.AreEqual("계정", File.ReadAllText(Mine(A, $"achievements-{A}.json")));
            Assert.AreEqual("둘째", File.ReadAllText(Mine(B, $"achievements-{B}.json")));
            Assert.AreEqual(1, Directory.GetFiles(Mine(A, ""), "achievements*").Length, "남의 기록은 안 옴");
            Assert.AreEqual(1, Directory.GetFiles(Mine(B, ""), "achievements*").Length);
        }

        [Test]
        public void 스팀_없이_쌓은_도전과제는_아직_아무도_안_가져갔을_때만_준다()
        {
            Put(_old, "achievements.json", "스팀 없이");
            SaveFolder.AccountFolder(_old, A);
            Assert.AreEqual("스팀 없이", File.ReadAllText(Mine(A, $"achievements-{A}.json")));

            // 다른 폴더에서: 첫 계정의 기록이 이미 있는데 둘째 계정이 먼저 켬
            string root = Path.Combine(_base, "다른 컴퓨터");
            Put(root, "achievements.json", "스팀 없이");
            Put(root, $"achievements-{A}.json", "계정");
            Assert.IsEmpty(Directory.GetFiles(SaveFolder.AccountFolder(root, B), "achievements*"));
        }

        [Test]
        public void 옮김_표시는_계정_폴더_밖에_있다()
        {
            PutOldFiles();
            string folder = SaveFolder.AccountFolder(_old, A);
            Assert.IsTrue(File.Exists(SaveFolder.AccountMarker(_old, A)));
            Assert.IsEmpty(Directory.GetFiles(folder, "*.txt", SearchOption.AllDirectories), "표시가 클라우드로 가지 않음");
        }

        [Test]
        public void 새_컴퓨터에서_클라우드를_먼저_받아도_그_컴퓨터의_저장을_가져온다()
        {
            PutOldFiles();
            Put(_old, $"{A}/Saves/auto.pj1", "클라우드");
            Put(_old, $"{A}/Saves/save_1.pj1", "클라우드 직접");
            Put(_old, $"{A}/unit_skins.json", "클라우드 스킨");
            SaveFolder.AccountFolder(_old, A);
            Assert.AreEqual("클라우드", File.ReadAllText(Mine(A, "Saves/auto.pj1")), "받은 것은 덮지 않음");
            Assert.AreEqual("클라우드 스킨", File.ReadAllText(Mine(A, "unit_skins.json")));
            Assert.AreEqual("직접", File.ReadAllText(Mine(A, "Saves/manual.pj1")));
            string[] beside = Directory.GetFiles(Mine(A, "Saves"), "save_local_*_auto.pj1");
            Assert.AreEqual(1, beside.Length, "이름이 겹친 자동 저장은 다른 이름으로 나란히");
            Assert.AreEqual("자동", File.ReadAllText(beside[0]));
            Assert.AreEqual(4, Directory.GetFiles(Mine(A, "Saves")).Length);
        }

        [Test]
        public void 계정_폴더로_옮기다_실패하면_다음에_다시_한다()
        {
            PutOldFiles();
            using (new FileStream(Path.Combine(_old, "unit_skins.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(() => SaveFolder.AccountFolder(_old, A));
            Assert.IsFalse(File.Exists(SaveFolder.AccountMarker(_old, A)));
            Assert.IsFalse(File.Exists(Mine(A, $"achievements-{A}.json")), "도전과제는 맨 뒤");
            Put(_old, $"achievements-{A}.json", "그사이 더 함");
            SaveFolder.AccountFolder(_old, A);
            Assert.AreEqual("스킨", File.ReadAllText(Mine(A, "unit_skins.json")));
            Assert.AreEqual("그사이 더 함", File.ReadAllText(Mine(A, $"achievements-{A}.json")));
            Assert.AreEqual(2, Directory.GetFiles(Mine(A, "Saves")).Length, "이미 옮긴 저장이 두 벌이 되지 않음");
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
