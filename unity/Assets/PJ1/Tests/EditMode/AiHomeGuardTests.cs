using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>본진에 한 부대 남기기 (2026-12-28, TeamAiHomeGuard.cs).</summary>
    public class AiHomeGuardTests
    {
        static readonly float2 Home = new float2(-120, 0);
        static readonly float2 Point = new float2(20, 30);   // 본진에서 약 143m

        [SetUp] public void NoRelease() => TeamAi.ReleaseGarrisonsWhenWinning = false;   // 수비대 수를 20 으로 고정
        [TearDown]
        public void Restore()
        {
            TeamAi.ReleaseGarrisonsWhenWinning = true;
            TeamAi.KeepsHomeGuard = true;
        }

        /// <summary>본진 곁에서 쉬는 부대들과, 멀리 나가 있는 병력 away 기.</summary>
        sealed class Scene : IDisposable
        {
            public readonly Battlefield Field = new Battlefield(new TerrainMap(200, 100, 2f));
            public readonly List<List<Entity>> AtHome = new List<List<Entity>>();
            public readonly TeamAi Ai;

            public Scene(int away, int[] atHome, bool storehouse = false, AiDifficulty difficulty = AiDifficulty.Normal)
            {
                Field.StartEconomy(0, food: 0f);
                Field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
                if (storehouse) Field.SpawnBuilding(BuildingKind.Storehouse, 0, Point);
                else Field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.Pass, Point, 12) });
                for (int s = 0; s < atHome.Length; s++) AtHome.Add(Squad(s, atHome[s], Home + new float2(12 + s * 12, 0)));   // 앞 번호일수록 사령부에 가깝다
                var gone = Squad(atHome.Length, away, new float2(100, -60));
                Field.Stop(AtHome.SelectMany(q => q).ToList());
                Field.IssueAttackMove(gone, new float2(170, -60));   // 가는 중이라 이번 판단에서 쓰지 못한다
                Ai = new TeamAi(Field, 0)
                {
                    Difficulty = difficulty, SeizeStrategicPoints = !storehouse, AllowFrontStorehouses = storehouse, AllowSentries = false,
                };
                Ai.Think();
            }

            List<Entity> Squad(int squad, int count, float2 at)
            {
                var units = Enumerable.Range(0, count).Select(i => Field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i % 5 * 1.5f, i / 5 * 1.5f))).ToList();
                foreach (var u in units) Field.SquadsOf(0).EnlistNew(u, q => q.Index == squad);
                return units;
            }

            /// <summary>본진 부대마다 주둔 표시가 붙은 수.</summary>
            public int[] Posted => AtHome.Select(q => q.Count(u => Field.StrategyOf(u).HasGarrison)).ToArray();

            public void Dispose() => Field.Dispose();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void 본진에_남은_한_부대는_주둔에_보내지_않는다(bool storehouse)
        {
            using (var s = new Scene(20, new[] { 12 }, storehouse)) Assert.That(s.Posted, Is.EqualTo(new[] { 0 }));
            TeamAi.KeepsHomeGuard = false;
            using (var s = new Scene(20, new[] { 12 }, storehouse)) Assert.That(s.Posted[0], Is.GreaterThan(0), "끄면 전처럼 보낸다");
        }

        [Test]
        public void 부대가_더_있으면_가까운_부대를_남기고_나머지를_보낸다()
        {
            using var s = new Scene(10, new[] { 12, 20 });
            Assert.That(s.Posted, Is.EqualTo(new[] { 0, 20 }));
        }

        [Test]
        public void 쉬움은_남기지_않는다()
        {
            using var s = new Scene(32, new[] { 12 }, difficulty: AiDifficulty.Easy);   // 44기 - 공격 24기 = 요충지 한 곳
            Assert.That(s.Posted[0], Is.GreaterThan(0));
        }

        [Test]
        public void 남긴_부대도_공격에는_나선다()
        {
            using var s = new Scene(20, new[] { 12 });
            for (int i = 0; i < 3; i++) s.Field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, i * 1.5f));
            s.Field.Tick();
            s.Ai.Think();
            Assert.That(s.Posted, Is.EqualTo(new[] { 0 }));
            Assert.That(s.AtHome[0].All(u => s.Field.OrderOf(u).Kind == OrderKind.AttackMove), "본진 몫은 주둔에서만 뺀다");
        }
    }
}
