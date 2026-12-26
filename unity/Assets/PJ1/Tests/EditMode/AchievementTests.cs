using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>도전과제 (사용자 결정 2026-12-26, docs/achievements-plan.md): 목록, 조건, 판에서 세는 값, 기록.</summary>
    public class AchievementTests
    {
        static bool Met(string key, AchievementFacts f) => Achievements.Find(key).Met(f);

        // ── 목록 ──

        [Test]
        public void 목록은_18개이고_열쇠가_겹치지_않는다()
        {
            Assert.That(Achievements.All.Count, Is.EqualTo(18));
            Assert.That(Achievements.All.Select(a => a.Key).Distinct().Count(), Is.EqualTo(18));
            foreach (var a in Achievements.All)
            {
                Assert.That(a.Key, Does.Match("^[A-Z_]+$"));
                foreach (string s in new[] { a.Name, a.Text, a.NameEn, a.TextEn }) Assert.That(s, Is.Not.Empty, a.Key);
                Assert.IsFalse(a.Met(new AchievementFacts { Teams = 2, NormalAis = 1 }), $"{a.Key}: 막 시작한 판");
            }
            Assert.That(Achievements.All.Where(a => a.Hidden).Select(a => a.Key), Is.EqualTo(new[] { "NOT_OVER_YET" }));
            Assert.That(Achievements.All.Where(a => a.Goal > 0).Select(a => a.Key), Is.EqualTo(new[] { Achievements.FieldMaster }));
        }

        // ── 조건 ──

        [Test]
        public void 수치_조건은_딱_채웠을_때부터()
        {
            void Edge(string key, Func<int, AchievementFacts> at, int need)
            {
                Assert.IsFalse(Met(key, at(need - 1)), $"{key} {need - 1}");
                Assert.IsTrue(Met(key, at(need)), $"{key} {need}");
            }
            Edge("BREADBASKET", n => new AchievementFacts { FarmsInOneFort = n }, 3);
            Edge("HONED_TO_PERFECTION", n => new AchievementFacts { LowestResearch = n }, 2);
            Edge("BATTLE_HARDENED", n => new AchievementFacts { BestVeterancy = n }, 3);
            Edge("BLIND_THE_ENEMY", n => new AchievementFacts { ScoutKills = n }, 10);
            Edge("SEVERED_SUPPLY", n => new AchievementFacts { CartKills = n }, 5);
            Edge("LIFELINE", n => new AchievementFacts { SupplyPoints = n }, 7);
            Edge("HOLD_THE_HILL", n => new AchievementFacts { HillKills = n }, 50);
            Edge("CASTLE_IN_THE_CLOUDS", n => new AchievementFacts { FortressLevel = n }, 3);
            Edge("A_MIGHTY_HOST", n => new AchievementFacts { PeakArmy = n }, 500);
            Edge("EIGHT_THOUSAND_STRONG", n => new AchievementFacts { Teams = 4, UnitsPerTeam = 2000, Kills = n }, 1000);
        }

        [Test]
        public void 난이도별_승리()
        {
            string[] Won(int easy, int normal, int hard) => new[] { "FIRST_VICTORY", "WORTHY_OPPONENT", "SEASONED_COMMANDER", "AGAINST_ALL_ODDS" }
                .Where(k => Met(k, new AchievementFacts { Teams = 1 + easy + normal + hard, Won = true, EasyAis = easy, NormalAis = normal, HardAis = hard })).ToArray();
            Assert.That(Won(1, 0, 0), Is.EqualTo(new[] { "FIRST_VICTORY" }));
            Assert.That(Won(1, 0, 2), Is.EqualTo(new[] { "FIRST_VICTORY" }), "쉬움이 섞임");
            Assert.That(Won(0, 1, 1), Is.EqualTo(new[] { "FIRST_VICTORY", "WORTHY_OPPONENT" }));
            Assert.That(Won(0, 0, 1), Is.EqualTo(new[] { "FIRST_VICTORY", "WORTHY_OPPONENT", "SEASONED_COMMANDER" }));
            Assert.That(Won(0, 0, 3).Length, Is.EqualTo(4));
            Assert.IsFalse(Met("HOLDING_THE_KEYS", new AchievementFacts { Won = true }));
            Assert.IsTrue(Met("HOLDING_THE_KEYS", new AchievementFacts { Won = true, WonByPoints = true }));
            Assert.IsFalse(Met("NOT_OVER_YET", new AchievementFacts { LostCommand = true }), "아직 이기지 못함");
            Assert.IsTrue(Met("NOT_OVER_YET", new AchievementFacts { LostCommand = true, Won = true }));
        }

        [Test]
        public void 전투_연습에서는_팔천의_전장만()
        {
            var all = new AchievementFacts
            {
                UnitsPerTeam = 2000, Teams = 4, HardAis = 3, Won = true, WonByPoints = true, LostCommand = true, FormationChanged = true, FarmsInOneFort = 99,
                LowestResearch = 99, BestVeterancy = 99, SupplyPoints = 99, FortressLevel = 99, PeakArmy = 9999, Kills = 9999, ScoutKills = 99, CartKills = 99, HillKills = 99,
            };
            Assert.That(Achievements.All.Where(a => a.Met(all)).Select(a => a.Key), Is.EqualTo(new[] { "EIGHT_THOUSAND_STRONG" }));
            all.Teams = 3;
            Assert.IsFalse(Met("EIGHT_THOUSAND_STRONG", all), "세 팀");
            all.UnitsPerTeam = 0;
            Assert.That(Achievements.All.Count(a => a.Met(all)), Is.EqualTo(16), "본 게임: 팔천의 전장과 쌓는 것만 빼고 모두");
        }

        // ── 기록 ──

        [Test]
        public void 이미_딴_것은_다시_알리지_않고_여러_개면_차례로_알린다()
        {
            var record = new AchievementRecord();
            var told = new List<string>();
            record.Unlocked += a => told.Add(a.Key);
            var f = new AchievementFacts { Won = true, NormalAis = 1 };
            record.Check(f);
            record.Check(f);
            Assert.That(told, Is.EqualTo(new[] { "FIRST_VICTORY", "WORTHY_OPPONENT" }));

            var loaded = new AchievementRecord();
            loaded.Unlocked += a => Assert.Fail("파일에서 읽은 것은 알리지 않는다");
            loaded.Restore(record.UnlockedKeys, record.ProgressValues);
            loaded.Check(f);
            Assert.IsTrue(loaded.IsUnlocked("FIRST_VICTORY"));
        }

        [Test]
        public void 전장의_지배자는_쌓다가_목표에서_한_번_준다()
        {
            var record = new AchievementRecord();
            int told = 0, changed = 0;
            record.Unlocked += a => told++;
            record.Changed += () => changed++;
            record.AddProgress(Achievements.FieldMaster, 4999);
            Assert.That((record.Progress(Achievements.FieldMaster), told, changed), Is.EqualTo((4999, 0, 1)));
            record.AddProgress(Achievements.FieldMaster, 1);
            Assert.That((told, changed), Is.EqualTo((1, 2)));
            record.AddProgress(Achievements.FieldMaster, 10);
            Assert.That((record.Progress(Achievements.FieldMaster), told, changed), Is.EqualTo((5010, 1, 3)));
            record.AddProgress(Achievements.FieldMaster, 0);
            record.AddProgress("FIRST_VICTORY", 5);
            Assert.That(changed, Is.EqualTo(3), "0 이거나 쌓지 않는 도전과제");
        }

        // ── 기록 파일 (임시 폴더에서만, 진짜 저장 폴더는 건드리지 않는다) ──

        static void InTempFolder(Action<string> test)
        {
            string folder = Path.Combine(Path.GetTempPath(), "pj1-ach-" + Guid.NewGuid().ToString("N"));
            try { test(Path.Combine(folder, AchievementStore.FileName)); }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void 바뀌면_바로_저장하고_다시_열면_남아_있다() => InTempFolder(path =>
        {
            var record = AchievementStore.Open(path);
            Assert.IsFalse(File.Exists(path), "바뀌기 전에는 쓰지 않는다");
            record.AddProgress(Achievements.FieldMaster, 120);
            record.Unlock(Achievements.Find("FORM_UP"));
            var again = AchievementStore.Open(path);
            Assert.IsTrue(again.IsUnlocked("FORM_UP"));
            Assert.IsFalse(again.IsUnlocked("FIRST_VICTORY"));
            Assert.That(again.Progress(Achievements.FieldMaster), Is.EqualTo(120));
            Assert.IsFalse(File.Exists(path + ".tmp"));
        });

        [Test]
        public void 모르는_열쇠도_지우지_않는다() => InTempFolder(path =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "{\"Unlocked\":[\"from_the_future\"],\"Progress\":[{\"Key\":\"later\",\"Value\":7}]}");
            AchievementStore.Open(path).Unlock(Achievements.Find("FORM_UP"));
            var again = AchievementStore.Open(path);
            Assert.IsTrue(again.IsUnlocked("from_the_future"));
            Assert.That(again.Progress("later"), Is.EqualTo(7));
        });

        [Test]
        public void 망가진_파일은_옆에_남기고_새로_시작한다() => InTempFolder(path =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "{ 망가짐");
            var record = AchievementStore.Open(path);
            Assert.That(record.UnlockedKeys, Is.Empty);
            record.Unlock(Achievements.Find("FORM_UP"));
            Assert.That(File.ReadAllText(path + ".bad"), Is.EqualTo("{ 망가짐"));
            Assert.IsTrue(AchievementStore.Open(path).IsUnlocked("FORM_UP"));
        });

        [Test]
        public void 첫_스팀_계정만_스팀_없이_쌓은_기록을_가져온다() => InTempFolder(plain =>
        {
            string folder = Path.GetDirectoryName(plain);
            AchievementStore.OpenFor(folder, 0).Unlock(Achievements.Find("FORM_UP"));
            string original = File.ReadAllText(plain);

            var first = AchievementStore.OpenFor(folder, 111);
            Assert.IsTrue(first.IsUnlocked("FORM_UP"), "첫 계정");
            first.Unlock(Achievements.Find("FIRST_VICTORY"));
            Assert.That(File.ReadAllText(plain), Is.EqualTo(original), "원본은 그대로");

            var second = AchievementStore.OpenFor(folder, 222);
            Assert.That(second.UnlockedKeys, Is.Empty, "둘째 계정은 빈 기록");
            second.Unlock(Achievements.Find("LIFELINE"));

            AchievementStore.OpenFor(folder, 0).Unlock(Achievements.Find("BREADBASKET"));
            var again = AchievementStore.OpenFor(folder, 111);
            Assert.That(again.UnlockedKeys, Is.EquivalentTo(new[] { "FORM_UP", "FIRST_VICTORY" }), "있는 계정 파일은 덮어쓰지 않음");
            Assert.That(AchievementStore.OpenFor(folder, 222).UnlockedKeys, Is.EquivalentTo(new[] { "LIFELINE" }));
            Assert.That(Directory.GetFiles(folder, "*.tmp"), Is.Empty);
        });

        [Test]
        public void 폴더가_없어도_스팀_계정_기록을_연다() => InTempFolder(plain =>
        {
            string folder = Path.GetDirectoryName(plain);
            AchievementStore.OpenFor(folder, 111).Unlock(Achievements.Find("FORM_UP"));
            Assert.IsTrue(AchievementStore.OpenFor(folder, 111).IsUnlocked("FORM_UP"));
        });

        // ── 판에서 세는 값 ──

        static void Kill(Battlefield field, Entity killer, Entity victim)
        {
            field.AddDamage(killer, victim, 100000f);
            field.Tick();
            field.Tick();
        }

        [Test]
        public void 정찰병과_실은_수레와_언덕에서_죽인_수를_센다()
        {
            var map = new TerrainMap(200, 200, 2f);
            map.Fill(90, 90, 109, 109, TerrainType.Mountain);   // 가운데 40m 언덕
            for (int y = 90; y <= 109; y++) for (int x = 90; x <= 109; x++) map.SetMountainLevel(x, y, 1);
            using var field = new Battlefield(map);
            field.StartEconomy(0);
            field.StartEconomy(1);
            var plain = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-120, 0));
            var guard = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            for (int i = 0; i < HillGuardRules.IntervalTicks * 2; i++) field.Tick();
            Assert.IsTrue(field.StrategyOf(guard).HillGuard, "언덕 지킴 켜짐");
            Assert.IsFalse(field.StrategyOf(plain).HillGuard);

            var far = new float2(150, 150);
            Kill(field, plain, field.Spawn(UnitCatalog.Scout, 1, far));
            Kill(field, plain, field.SpawnSupplyCart(1, far, load: 50f));
            Kill(field, plain, field.SpawnSupplyCart(1, far, load: 0f));
            Kill(field, guard, field.Spawn(UnitCatalog.Swordsman, 1, far));
            Kill(field, plain, field.Spawn(UnitCatalog.Scout, 0, far));   // 우리 편은 세지 않는다
            var s = field.StatsOf(0);
            Assert.That((s.Kills, s.ScoutKills, s.CartKills, s.HillKills), Is.EqualTo((4, 1, 1, 1)));
        }

        static PlaySession Small() => new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 160 });

        [Test]
        public void 감시자는_진형을_바꾸면_주고_AI_가_대신_하는_판에는_주지_않는다()
        {
            using var session = Small();
            var record = new AchievementRecord();
            using var watcher = new AchievementWatcher(session, record);
            for (int i = 0; i < AchievementWatcher.IntervalTicks + 1; i++) session.Tick();
            Assert.That(record.UnlockedKeys, Is.Empty, "시작하자마자 주는 것이 없다");
            session.Battlefield.SquadsOf(session.PlayerTeam).Squads[0].Formation = FormationKind.Wedge;
            for (int i = 0; i < AchievementWatcher.IntervalTicks + 1; i++) session.Tick();
            Assert.That(record.UnlockedKeys, Is.EqualTo(new[] { "FORM_UP" }));

            using var watched = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 160, PlayerAi = true });
            Assert.IsTrue(AchievementWatcher.Counts(session));
            Assert.IsFalse(AchievementWatcher.Counts(watched));
        }

        [Test]
        public void 이기면_승리와_합계를_한_번만_주고_불러온_판도_이어서_센다()
        {
            byte[] saved;
            using (var first = Small())
            {
                var f = first.Battlefield;
                var mine = f.UnitsOf(0).First(f.IsScoutUnit);
                Kill(f, mine, f.UnitsOf(1).First(f.IsScoutUnit));
                saved = SaveGame.Save(first);
            }
            using var session = SaveGame.Load(saved);
            var field = session.Battlefield;
            Assert.That(field.StatsOf(0).ScoutKills, Is.EqualTo(1), "저장한 판의 합계");

            var record = new AchievementRecord();
            using var watcher = new AchievementWatcher(session, record);
            int limit = (int)((VictoryRules.CommandGraceSeconds + 5f) / SimTime.TickSeconds);
            for (int i = 0; i < limit && !field.GameOver; i++)
            {
                foreach (var b in field.BuildingsOf(1).ToList()) field.EntityManager.SetComponentData(b, new Health { Value = 0f });   // AI 가 다시 짓지 못하게
                session.Tick();
            }
            Assert.IsTrue(field.GameOver);
            Assert.IsTrue(field.StatsOf(1).LostCommand);
            Assert.IsFalse(field.StatsOf(0).LostCommand);
            int kills = field.StatsOf(0).Kills;
            Assert.That(kills, Is.GreaterThanOrEqualTo(1));
            Assert.That(record.Progress(Achievements.FieldMaster), Is.EqualTo(kills));
            Assert.IsTrue(record.IsUnlocked("FIRST_VICTORY"));
            Assert.IsTrue(record.IsUnlocked("WORTHY_OPPONENT"), "기본 난이도는 보통");
            Assert.IsFalse(record.IsUnlocked("SEASONED_COMMANDER"));
            Assert.IsFalse(record.IsUnlocked("NOT_OVER_YET"));

            for (int i = 0; i < 70; i++) session.Tick();
            using var again = new AchievementWatcher(session, record);   // 끝난 판에 다시 붙어도
            for (int i = 0; i < 70; i++) session.Tick();
            Assert.That(record.Progress(Achievements.FieldMaster), Is.EqualTo(kills), "한 번만 더한다");
        }

        [Test]
        public void 산성_단계와_보급_거점과_성채_안_밭을_읽는다()
        {
            using var session = Small();
            var field = session.Battlefield;
            using var watcher = new AchievementWatcher(session, new AchievementRecord());
            var home = field.PositionOf(field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter));
            int before = watcher.Read().SupplyPoints;
            field.SpawnBuilding(BuildingKind.Storehouse, 0, home + new float2(12, 0));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, home + new float2(0, 30));
            float2 at = field.PositionOf(fort);
            field.SpawnBuilding(BuildingKind.Farm, 0, at);
            field.SpawnBuilding(BuildingKind.Farm, 0, at + new float2(6, 0));
            field.SpawnBuilding(BuildingKind.Farm, 0, at + new float2(60, 0));
            field.SpawnBuilding(BuildingKind.Farm, 0, at + new float2(-6, 0), complete: false);
            var castle = field.SpawnBuilding(BuildingKind.Fortress, 0, home + new float2(-60, 0));
            var b2 = field.BuildingOf(castle);
            b2.Level = 3;
            field.EntityManager.SetComponentData(castle, b2);
            var f = watcher.Read();
            Assert.That(f.SupplyPoints, Is.GreaterThan(before));
            Assert.That(f.FarmsInOneFort, Is.EqualTo(2), "밖의 밭과 짓는 중인 밭은 빼고");
            Assert.That(f.FortressLevel, Is.EqualTo(3));
        }
    }
}
