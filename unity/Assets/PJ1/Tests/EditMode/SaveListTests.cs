using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>저장 목록 화면 (사용자 결정 2026-12-26): 머리글, 정렬, 이름 검사, 파일 지우기·이름 바꾸기.</summary>
    public class SaveListTests
    {
        static readonly DateTime Day = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        static readonly byte[] Body = { 0x50, 0x4A, 0x31, 0x53, SaveGame.Version, 0, 0, 0, 9, 8, 7 };   // "PJ1S" + 형식 번호 + 내용

        static SaveInfo Info(string name, int hours = 0) => new SaveInfo
        {
            Name = name, SavedAtUtc = Day.AddHours(hours), Format = SaveGame.Version, MapCells = 512, Seed = 77, Teams = 3, Seconds = 750,
            Difficulties = new[] { AiDifficulty.Normal, AiDifficulty.Hard },
        };

        static SaveEntry Entry(string name, int hours = 0, bool auto = false) => new SaveEntry { Path = name + hours, Info = Info(name, hours), Auto = auto };

        [Test]
        public void 머리글을_붙였다_떼면_그대로이고_앞부분만_읽어도_정보를_안다()
        {
            var file = Info("강가 전투").Wrap(Body);
            Assert.AreEqual(Body, SaveInfo.Unwrap(file));
            var read = SaveInfo.Read(new MemoryStream(file, 0, file.Length - Body.Length), default);   // 판 내용 없이 머리글까지만
            Assert.AreEqual("강가 전투", read.Name);
            Assert.AreEqual(Day, read.SavedAtUtc);
            Assert.AreEqual((SaveGame.Version, 512, 77, 3, 750f), (read.Format, read.MapCells, read.Seed, read.Teams, read.Seconds));
            Assert.AreEqual(new[] { AiDifficulty.Normal, AiDifficulty.Hard }, read.Difficulties);
        }

        [Test]
        public void 머리글이_없는_예전_파일은_날짜와_형식만_알고_내용은_그대로다()
        {
            Assert.AreSame(Body, SaveInfo.Unwrap(Body));
            var read = SaveInfo.Read(new MemoryStream(Body), Day);
            Assert.AreEqual(SaveGame.Version, read.Format);
            Assert.AreEqual(Day, read.SavedAtUtc);
            Assert.IsFalse(read.HasDetails);
            Assert.AreEqual("", SaveList.Details(read));
        }

        [Test]
        public void 깨진_파일은_오류_없이_열_수_없는_줄이_된다()
        {
            var whole = Info("가").Wrap(Body);
            foreach (var bytes in new[] { new byte[0], new byte[] { 1, 2, 3 }, new byte[64], whole.Take(20).ToArray() })
            {
                var read = SaveInfo.Read(new MemoryStream(bytes), Day);
                Assert.AreEqual("저장 파일이 깨져서 열 수 없습니다", SaveList.Problem(read.Format, 7));
            }
            whole[7] = 0x7F;   // 머리글 길이가 터무니없음
            Assert.Throws<InvalidDataException>(() => SaveInfo.Unwrap(whole));
        }

        [Test]
        public void 형식이_다르면_까닭을_알려_준다()
        {
            Assert.IsNull(SaveList.Problem(7, 7));
            StringAssert.Contains("예전 버전", SaveList.Problem(6, 7));
            StringAssert.Contains("새로운 버전", SaveList.Problem(8, 7));
        }

        [Test]
        public void 최근_저장이_위로_온다()
            => Assert.AreEqual(new[] { "나", "다", "가" }, SaveList.Sorted(new[] { Entry("가", 1), Entry("나", 9), Entry("다", 5) }).Select(e => e.Title));

        [Test]
        public void 설명_글()
        {
            Assert.AreEqual("맵 512칸 (지도 77) · AI 2팀 보통·어려움 · 12분 30초", SaveList.Details(Info("가")));
            Assert.AreEqual("0분 05초", SaveList.PlayTime(5.9f));
            Assert.AreEqual("1시간 05분", SaveList.PlayTime(3900));
            Assert.AreEqual("12월 26일 09:05", SaveList.Date(new DateTime(2026, 12, 26, 9, 5, 0), new DateTime(2026, 12, 30)));
            Assert.AreEqual("2026년 12월 26일 09:05", SaveList.Date(new DateTime(2026, 12, 26, 9, 5, 0), new DateTime(2027, 1, 2)));
        }

        [Test]
        public void 지형_성격이_남고_모르면_적지_않는다()
        {
            foreach (var (terrain, text) in new (TerrainStyle?, string)[] { (TerrainStyle.Mountains, "512칸 산악 ("), (TerrainStyle.Plains, "512칸 평야 ("), (TerrainStyle.Balanced, "512칸 균형 ("), (null, "512칸 (") })
            {
                var info = Info("가");
                info.Terrain = terrain;
                var read = SaveInfo.Read(new MemoryStream(info.Wrap(Body)), default);
                Assert.AreEqual(terrain, read.Terrain);
                StringAssert.Contains(text, SaveList.Details(read));
            }
        }

        [Test]
        public void 이름_검사()
        {
            var items = new List<SaveEntry> { Entry("저장 1"), Entry("첫 판"), Entry("", 0, auto: true) };
            Assert.AreEqual("산성 지키기", SaveList.CleanName("  산성 \t 지키기\n"));
            Assert.AreEqual(SaveList.MaxName, SaveList.CleanName(new string('가', 50)).Length);
            Assert.IsNotNull(SaveList.NameProblem("   ", items), "빈 이름");
            Assert.IsNotNull(SaveList.NameProblem("첫  판 ", items), "겹치는 이름");
            Assert.IsNotNull(SaveList.NameProblem("자동 저장", items), "자동 저장 칸의 이름");
            Assert.IsNull(SaveList.NameProblem("첫 판", items, items[1]), "자기 이름 그대로");
            Assert.IsNull(SaveList.NameProblem("둘째 판", items));
            Assert.AreEqual("저장 2", SaveList.NewName(items));
        }

        [Test]
        public void 직접_저장은_100칸까지이고_자동과_비상_저장은_세지_않는다()
        {
            var items = Enumerable.Range(0, 99).Select(i => Entry("칸" + i)).ToList();
            items.Add(Entry("", 0, auto: true));
            items.Add(new SaveEntry { Path = "emergency.pj1", Info = Info("비상 저장"), Emergency = true });
            Assert.IsFalse(SaveList.Full(items), "직접 저장 99칸");
            items.Add(Entry("마지막 칸"));
            Assert.IsTrue(SaveList.Full(items), "직접 저장 100칸");
            items.RemoveAt(0);
            Assert.IsFalse(SaveList.Full(items), "하나 지우면 다시 됨");
        }

        [Test]
        public void 자동과_비상_저장_칸에는_덮어쓸_수_없다()
        {
            var mine = Entry("내 저장");
            var items = new List<SaveEntry> { Entry("", 0, auto: true), new SaveEntry { Path = "emergency.pj1", Info = Info("비상 저장"), Emergency = true }, mine };
            Assert.AreEqual(new[] { mine }, SaveList.ForSaving(items), "저장하는 화면에는 손으로 한 저장만");
        }

        [Test]
        public void 파일_이름으로_자동과_비상_저장을_가린다()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pj1-list-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string name in new[] { "auto", "emergency", "save_1" }) SaveFiles.WriteSafely(Path.Combine(dir, name + ".pj1"), Info(name).Wrap(Body));
                var list = SaveFiles.List(dir);
                Assert.AreEqual(new[] { "auto.pj1" }, list.Where(e => e.Auto).Select(e => Path.GetFileName(e.Path)));
                Assert.AreEqual(new[] { "emergency.pj1" }, list.Where(e => e.Emergency).Select(e => Path.GetFileName(e.Path)));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void 폴더_목록_이름_바꾸기_지우기()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pj1-list-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.IsEmpty(SaveFiles.List(dir), "폴더가 없어도 된다");
                string old = Path.Combine(dir, "manual.pj1");
                SaveFiles.WriteSafely(old, Body);   // 머리글이 없는 예전 저장
                File.SetLastWriteTimeUtc(old, Day);
                SaveFiles.WriteSafely(Path.Combine(dir, "auto.pj1"), Info("", 3).Wrap(Body));
                File.WriteAllText(Path.Combine(dir, "auto.pj1.tmp"), "쓰다 만 파일");

                var list = SaveFiles.List(dir);
                Assert.AreEqual(new[] { "자동 저장", "이름 없는 저장" }, list.Select(e => e.Title));

                Assert.IsNull(SaveFiles.Rename(list[1], "옛 판"));
                list = SaveFiles.List(dir);
                Assert.AreEqual("옛 판", list[1].Title);
                Assert.AreEqual(Day, list[1].Info.SavedAtUtc, "이름을 바꿔도 저장한 날짜는 그대로");
                Assert.AreEqual(Body, SaveInfo.Unwrap(File.ReadAllBytes(old)), "판 내용은 그대로");

                Assert.IsNull(SaveFiles.Delete(list[1]));
                Assert.AreEqual(new[] { "자동 저장" }, SaveFiles.List(dir).Select(e => e.Title));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void 실제_판의_머리글과_내용이_맞는다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 9, Teams = 3, MapCells = 200, Terrain = TerrainStyle.Mountains, Difficulties = new[] { AiDifficulty.Normal, AiDifficulty.Easy, AiDifficulty.Hard } });
            for (int i = 0; i < 60; i++) session.Tick();
            var file = SaveInfo.Of(session, "시험", auto: false).Wrap(SaveGame.Save(session));
            var info = SaveInfo.Read(new MemoryStream(file), default);
            Assert.AreEqual((200, 9, 3), (info.MapCells, info.Seed, info.Teams));
            Assert.AreEqual(TerrainStyle.Mountains, info.Terrain);
            Assert.AreEqual(new[] { AiDifficulty.Easy, AiDifficulty.Hard }, info.Difficulties);
            using var loaded = SaveGame.Load(SaveInfo.Unwrap(file));
            Assert.AreEqual(session.Battlefield.TickNumber, loaded.Battlefield.TickNumber);
        }
    }
}
