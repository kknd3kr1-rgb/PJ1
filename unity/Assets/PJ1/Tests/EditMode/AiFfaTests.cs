using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>여러 팀 판의 AI 목표 고르기 (2026-12-27 TODO "4팀 판 AI 목표 고르기", TeamAiFfa.cs).</summary>
    public class AiFfaTests
    {
        static readonly float2 Home = new float2(-120, 0);

        [TearDown]
        public void Restore() => TeamAi.SplitEnemyTeams = true;

        static Battlefield Field()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            return field;
        }

        static List<Entity> Group(Battlefield field, byte team, int count, float2 at, int squad = -1)
        {
            var list = Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, team, at + new float2(i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            if (squad >= 0) foreach (var u in list) field.SquadsOf(team).EnlistNew(u, s => s.Index == squad);
            field.Stop(list);
            return list;
        }

        static float2 MeanSlot(Battlefield field, List<Entity> units)
        {
            var sum = float2.zero;
            foreach (var u in units) sum += field.OrderOf(u).Slot;
            return sum / units.Count;
        }

        [Test]
        public void 서로_싸우는_두_적_팀_사이가_아니라_가까운_팀을_노린다([Values(true, false)] bool split)
        {
            TeamAi.SplitEnemyTeams = split;
            using var field = Field();
            var army = Group(field, 0, 12, Home + new float2(10, 0), squad: 0);
            Group(field, 1, 6, new float2(60, 0));    // 한 64m 칸 안에서 팀 1 (가까움)
            Group(field, 2, 6, new float2(75, 10));   // 과 팀 2
            var ai = new TeamAi(field, 0) { AllowFrontStorehouses = false };
            ai.Think();
            Assert.That(field.OrderOf(army[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
            float x = MeanSlot(field, army).x;
            if (split) Assert.That(x, Is.LessThan(68f), "팀 1 무리 가운데(63.75) 쪽");
            else Assert.That(x, Is.GreaterThan(68f), "전에는 두 팀 가운데(71.25)");
        }

        [Test]
        public void 첫_공격_비교는_목표_팀만_센다([Values(true, false)] bool split)
        {
            TeamAi.SplitEnemyTeams = split;
            using var field = Field();
            Group(field, 0, 12, Home + new float2(10, 0), squad: 0);   // 공격 기준(12기) 이상
            Group(field, 1, 6, new float2(60, 0));
            Group(field, 2, 8, new float2(75, 10));   // 팀 1 과 싸우는 다른 팀
            var ai = new TeamAi(field, 0) { AllowFrontStorehouses = false };
            ai.Think();
            Assert.That(ai.HasAttacked, Is.EqualTo(split), split ? "12 ≥ 팀 1 의 6" : "전에는 12 < 6 + 8 이라 기다렸다");
        }

        [Test]
        public void 본진에_두_팀이_함께_오면_큰_무리부터_따로_막는다([Values(true, false)] bool split)
        {
            TeamAi.SplitEnemyTeams = split;
            using var field = Field();
            var defenders = Group(field, 0, 16, Home + new float2(-10, 0));
            Group(field, 1, 3, Home + new float2(60, 40));
            Group(field, 2, 5, Home + new float2(60, -40));
            var ai = new TeamAi(field, 0);
            ai.Think();
            var slots = defenders.Where(u => field.OrderOf(u).Kind == OrderKind.AttackMove).Select(u => field.OrderOf(u).Slot).ToList();
            Assert.That(slots.Count, Is.EqualTo(16), "적 8 × 2");
            int south = slots.Count(s => s.y < -20f), north = slots.Count(s => s.y > 20f);
            if (split)
            {
                Assert.That(south, Is.EqualTo(10), "큰 무리(팀 2, 5기) 먼저 × 2");
                Assert.That(north, Is.EqualTo(6), "남은 병력으로 팀 1 (3기 × 2)");
            }
            else Assert.That(south + north, Is.EqualTo(0), "전에는 두 무리 가운데로");
        }

        static byte[] Play(bool split, float seconds)
        {
            TeamAi.SplitEnemyTeams = split;
            using var session = new PlaySession(new PlaySession.Options { Seed = 31, Teams = 2, UnitsPerTeam = 40, MapCells = 200 });
            for (int i = 0; i < (int)(seconds / SimTime.TickSeconds); i++) session.Tick();
            return SaveGame.Save(session);
        }

        [Test]
        public void 두_팀_판은_전과_똑같다()
        {
            CollectionAssert.AreEqual(Play(false, 60f), Play(true, 60f), "적 팀이 하나면 칸 차례도 같아 판이 바뀌지 않는다");
        }
    }
}
