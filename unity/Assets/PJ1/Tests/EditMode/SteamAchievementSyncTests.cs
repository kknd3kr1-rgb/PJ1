using System.Collections.Generic;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>게임 도전과제 기록을 스팀에 맞추는 규칙 (가짜 스팀. 진짜 스팀은 앱 번호가 생긴 뒤 확인).</summary>
    public class SteamAchievementSyncTests
    {
        sealed class Fake : ISteamStats
        {
            public readonly Dictionary<string, bool> Known = new Dictionary<string, bool>();
            public readonly Dictionary<string, int> Stats = new Dictionary<string, int>();
            public readonly List<string> Sets = new List<string>();
            public int Stores;
            public bool Online = true;
            public bool TryGet(string id, out bool achieved) => Known.TryGetValue(id, out achieved);
            public bool Set(string id) { Sets.Add(id); Known[id] = true; return true; }
            public bool SetStat(string name, int value) { if (!Stats.ContainsKey(name)) return false; Stats[name] = value; return true; }
            public bool Store() { Stores++; return Online; }
        }

        readonly List<string> _log = new List<string>();
        SteamAchievementSync Sync(Fake f) { _log.Clear(); return new SteamAchievementSync(f, _log.Add); }

        [Test]
        public void 시작할_때_스팀에_없는_것만_올린다()
        {
            var f = new Fake { Known = { ["A"] = true, ["B"] = false, ["C"] = true, ["D"] = false } };
            Assert.AreEqual(1, Sync(f).Begin(new[] { "A", "B" }));
            CollectionAssert.AreEqual(new[] { "B" }, f.Sets);
            Assert.AreEqual(1, f.Stores);
            Assert.IsTrue(f.Known["C"], "스팀에만 있는 것은 그대로");
            Assert.IsFalse(f.Known["D"], "따지 않은 것은 올리지 않음");
        }

        [Test]
        public void 맞출_것이_없으면_보내지_않는다()
        {
            var f = new Fake { Known = { ["A"] = true } };
            var s = Sync(f);
            Assert.AreEqual(0, s.Begin(new[] { "A" }));
            s.Unlock("A");
            s.Update(1000f);
            Assert.AreEqual(0, f.Stores);
        }

        [Test]
        public void 새로_따면_바로_보내고_실패하면_1분_뒤_다시_보낸다()
        {
            var f = new Fake { Known = { ["A"] = false }, Online = false };
            var s = Sync(f);
            s.Unlock("A");
            Assert.AreEqual(1, f.Stores);
            Assert.IsTrue(s.Pending);
            s.Update(SteamAchievementSync.RetrySeconds - 1f);
            Assert.AreEqual(1, f.Stores, "1분 전에는 다시 보내지 않음");
            f.Online = true;
            s.Update(2f);
            Assert.AreEqual(2, f.Stores);
            Assert.IsFalse(s.Pending);
            s.StoreFailed();   // 서버가 나중에 실패를 알려 옴
            s.Update(SteamAchievementSync.RetrySeconds);
            Assert.AreEqual(3, f.Stores);
        }

        [Test]
        public void 스팀에_없는_이름은_한_번만_알리고_넘어간다()
        {
            var f = new Fake { Known = { ["B"] = false } };
            var s = Sync(f);
            Assert.AreEqual(1, s.Begin(new[] { "NONE", "B" }), "없는 이름이 있어도 나머지는 올림");
            s.Unlock("NONE");
            s.Stat("NO_STAT", 3);
            s.Stat("NO_STAT", 4);
            Assert.AreEqual(2, _log.Count);
        }

        [Test]
        public void 통계는_모아_두었다가_보낸다()
        {
            var f = new Fake { Stats = { ["KILLS"] = 0 } };
            var s = Sync(f);
            s.Stat("KILLS", 10);
            s.Stat("KILLS", 25);
            Assert.AreEqual(0, f.Stores);
            s.Flush();
            s.Flush();
            Assert.AreEqual(1, f.Stores);
            Assert.AreEqual(25, f.Stats["KILLS"]);
        }
    }
}
