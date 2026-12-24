using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>저장·불러오기 (13-8): 저장→불러오기→저장이 같은 바이트인지, 불러온 두 판이 같은 결과로 이어지는지.</summary>
    public class SaveLoadTests
    {
        /// <summary>작은 맵, 경제·AI 를 켠 2팀에 시작 군대를 두어 전투·건설이 섞이게 한다.</summary>
        static PlaySession Played(int ticks)
        {
            var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, UnitsPerTeam = 60, MapCells = 160, PlayerAi = true });
            var field = session.Battlefield;
            var target = session.StartOf(1);
            field.IssueAttackMove(field.UnitsOf(0).Where(u => field.SquadsOf(0).SquadOf(u) != null).ToList(), target);
            field.IssueAttackMove(field.UnitsOf(1).Where(u => field.SquadsOf(1).SquadOf(u) != null).ToList(), session.StartOf(0));
            Run(session, ticks);
            return session;
        }

        static void Run(PlaySession s, int ticks)
        {
            for (int i = 0; i < ticks; i++) s.Tick();
        }

        static void AssertSame(byte[] a, byte[] b, string message) => Assert.IsTrue(a.AsSpan().SequenceEqual(b), message);

        [Test]
        public void SaveLoadSave_GivesTheSameBytes([Values(10, 900, 2400)] int ticks)
        {
            using var original = Played(ticks);
            var saved = SaveGame.Save(original);
            using var loaded = SaveGame.Load(saved);
            Assert.AreEqual(original.Battlefield.TickNumber, loaded.Battlefield.TickNumber);
            for (byte t = 0; t < 2; t++)
            {
                Assert.AreEqual(original.Battlefield.CountAlive(t), loaded.Battlefield.CountAlive(t));
                Assert.AreEqual(original.Battlefield.EconomyOf(t).Food, loaded.Battlefield.EconomyOf(t).Food);
            }
            AssertSame(saved, SaveGame.Save(loaded), "불러온 판을 다시 저장하면 같은 바이트여야 한다");
        }

        [Test]
        public void LoadedTwice_ContinuesTheSame()
        {
            byte[] saved;
            using (var original = Played(1500)) saved = SaveGame.Save(original);
            using var a = SaveGame.Load(saved);
            using var b = SaveGame.Load(saved);
            Run(a, 300);
            Run(b, 300);
            AssertSame(SaveGame.Save(a), SaveGame.Save(b), "같은 저장을 두 번 불러와 이어 가면 결과가 같아야 한다");
        }

        /// <summary>재현성 (13-8·13-10): 저장한 뒤 이어 간 원본과 불러온 판이 같은 결과가 된다.</summary>
        [Test]
        public void Loaded_ContinuesTheSameAsTheOriginal([Values(300, 1500)] int ticks)
        {
            using var original = Played(ticks);
            using var loaded = SaveGame.Load(SaveGame.Save(original));
            for (int step = 0; step < 10; step++)
            {
                Run(original, 60);
                Run(loaded, 60);
                AssertSameUnits(original.Battlefield, loaded.Battlefield, (step + 1) * 60);
            }
            AssertSame(SaveGame.Save(original), SaveGame.Save(loaded), "유닛은 같은데 다른 상태가 갈라짐");
        }

        /// <summary>어디서 갈라졌는지 알 수 있게 유닛부터 견준다.</summary>
        static void AssertSameUnits(Battlefield a, Battlefield b, int after)
        {
            for (byte t = 0; t < 2; t++)
            {
                var ua = a.UnitsOf(t);
                var ub = b.UnitsOf(t);
                Assert.AreEqual(ua.Count, ub.Count, $"{after}틱 뒤 팀 {t} 유닛 수");
                for (int i = 0; i < ua.Count; i++)
                {
                    Assert.IsTrue(a.PositionOf(ua[i]).Equals(b.PositionOf(ub[i])), $"{after}틱 뒤 팀 {t} 유닛 {i} 위치 {a.PositionOf(ua[i])} / {b.PositionOf(ub[i])}");
                    Assert.AreEqual(a.HealthOf(ua[i]), b.HealthOf(ub[i]), $"{after}틱 뒤 팀 {t} 유닛 {i} 체력");
                }
                Assert.AreEqual(a.EconomyOf(t).Food, b.EconomyOf(t).Food, $"{after}틱 뒤 팀 {t} 식량");
                Assert.AreEqual(a.EconomyOf(t).Wood, b.EconomyOf(t).Wood, $"{after}틱 뒤 팀 {t} 나무");
            }
        }

        [Test]
        public void SavedComponents_CoverEveryComponent()
        {
            using var session = Played(1);
            var em = session.Battlefield.EntityManager;
            AssertCovers(em, session.Battlefield.UnitsOf(0)[0], Battlefield.SavedUnitComponents);
            using var buildings = em.CreateEntityQuery(typeof(Building)).ToEntityArray(Allocator.Temp);
            AssertCovers(em, buildings[0], Battlefield.SavedBuildingComponents);
        }

        static void AssertCovers(EntityManager em, Entity e, Type[] saved)
        {
            using var types = em.GetComponentTypes(e, Allocator.Temp);
            var missing = new List<string>();
            foreach (var t in types)
            {
                var type = t.GetManagedType();
                if (type != typeof(Simulate) && !saved.Contains(type)) missing.Add(type.Name);
            }
            Assert.IsEmpty(missing, "저장 목록에 없는 컴포넌트");
        }

        [Test]
        public void WriteSafely_ReplacesTheOldFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "pj1-save-test-" + Guid.NewGuid().ToString("N"), "a.pj1");
            try
            {
                Presentation.SaveFiles.WriteSafely(path, new byte[] { 1, 2 });
                Presentation.SaveFiles.WriteSafely(path, new byte[] { 3 });
                Assert.AreEqual(new byte[] { 3 }, File.ReadAllBytes(path));
                Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(path)).Length, "임시 파일이 남지 않는다");
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), true);
            }
        }

        /// <summary>Capture·Pack 으로 나눠 저장해도 한 번에 저장한 것과 같은 파일이 된다.</summary>
        [Test]
        public void CaptureThenPack_IsTheSameFile()
        {
            using var session = Played(300);
            var whole = SaveGame.Save(session);
            AssertSame(whole, SaveGame.Pack(SaveGame.Capture(session)), "나눠 저장한 파일이 다르다");
            using var loaded = SaveGame.Load(whole);
            Assert.AreEqual(session.Battlefield.TickNumber, loaded.Battlefield.TickNumber);
        }

        /// <summary>지금 지형으로 계산한 흐름장은 저장할 때 다시 계산하지 않는다 (불러온 판은 모두 계산). 그래도 파일은 같다.</summary>
        [Test]
        public void SecondSave_RebuildsNoFlows()
        {
            using var session = Played(900);
            var first = SaveGame.Save(session);
            var second = SaveGame.Save(session);
            Assert.AreEqual(0, session.Battlefield.LastFlowRebuilds, "바뀌지 않은 지형인데 흐름장을 다시 계산했다");
            AssertSame(first, second, "두 번째 저장 파일이 다르다");
            using var loaded = SaveGame.Load(first);
            Assert.Greater(loaded.Battlefield.LastFlowRebuilds, 0, "불러온 판은 흐름장을 계산해야 한다");
        }

        [Test]
        public void BrokenFile_IsRejected()
        {
            using var session = Played(1);
            var saved = SaveGame.Save(session);
            Assert.Throws<InvalidDataException>(() => SaveGame.Load(new byte[] { 1, 2, 3 }));
            Assert.Throws<InvalidDataException>(() => SaveGame.Load(new byte[64]));
            Assert.Throws<InvalidDataException>(() => SaveGame.Load(saved.Take(saved.Length / 2).ToArray()));
        }

        /// <summary>설계 목표: 8,000기에서 1초 안쪽, 1MB 안팎. 시간은 컴퓨터마다 달라 기록만 하고, 크기는 넉넉히 확인한다.</summary>
        [Test]
        public void BigBattle_SizeAndTime()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 4, UnitsPerTeam = 2000, PlayerAi = true });
            Run(session, 60);
            var raw = SaveGame.Capture(session);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var saved = SaveGame.Pack(raw);
            long packMs = watch.ElapsedMilliseconds;
            watch.Restart();
            using var loaded = SaveGame.Load(saved);
            Debug.Log($"[저장] 8,000기: {saved.Length / 1024} KB (압축 전 {raw.Length / 1024} KB), 게임 멈춤 {SaveGame.LastCaptureMs:F0} ms (그중 흐름장 {SaveGame.LastFlowMs:F0} ms, 다시 계산 {session.Battlefield.LastFlowRebuilds}개, 잡 기다림 {SaveGame.LastJobWaitMs:F0} ms, 지형 사본 {SaveGame.LastTerrainMs:F0} ms = 만들기 {SaveGame.LastTerrainMs - SaveGame.LastGridCompareMs:F0} ms + 비교 {SaveGame.LastGridCompareMs:F0} ms), "
                      + $"뒤에서 압축 {packMs} ms, 불러오기 {watch.ElapsedMilliseconds} ms");
            Assert.Less(saved.Length, 4 * 1024 * 1024);
        }
    }
}
