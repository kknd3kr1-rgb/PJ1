using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 난이도 (사용자 결정 2026-12-22, docs/game-design.md 13-5).</summary>
    public class AiDifficultyTests
    {
        static readonly float2 Home = new float2(-120, 0);

        /// <summary>사령부 옆 부대 하나(count 기)를 가진 팀 0. 식량이 없어 건설·훈련은 하지 않는다.</summary>
        static (Battlefield Field, List<Entity> Army) Setup(int count)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            var army = Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(10 + i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            return (field, army);
        }

        static void Enemies(Battlefield field, int count, float2 at)
        {
            for (int i = 0; i < count; i++) field.Spawn(UnitCatalog.Swordsman, 1, at + new float2(i % 6 * 1.5f, i / 6 * 1.5f));
        }

        [Test]
        public void 판단_주기는_쉬움_2배_어려움_절반()
        {
            Assert.That(TeamAi.IntervalFor(AiDifficulty.Easy), Is.EqualTo(10f));
            Assert.That(TeamAi.IntervalFor(AiDifficulty.Normal), Is.EqualTo(5f));
            Assert.That(TeamAi.IntervalFor(AiDifficulty.Hard), Is.EqualTo(2.5f));
            Assert.That(default(AiDifficulty), Is.EqualTo(AiDifficulty.Normal), "기본값은 보통");
        }

        [Test]
        public void 쉬움은_24기가_모여야_공격하고_후퇴와_전선_저장소를_쓰지_않는다()
        {
            foreach (var (difficulty, count, attacks) in new[] { (AiDifficulty.Normal, 12, true), (AiDifficulty.Easy, 12, false), (AiDifficulty.Easy, 24, true), (AiDifficulty.Hard, 12, true) })
            {
                var (field, _) = Setup(count);
                using var _f = field;
                Enemies(field, 1, new float2(100, 0));
                var ai = new TeamAi(field, 0) { Difficulty = difficulty };
                ai.Think();
                Assert.That(ai.UnitsOrdered > 0, Is.EqualTo(attacks), $"{difficulty} {count}기");
                Assert.That(ai.AllowRetreat && ai.AllowFrontStorehouses, Is.EqualTo(difficulty != AiDifficulty.Easy));
            }
        }

        [Test]
        public void 어려움은_첫_공격_뒤에는_병력이_1점3배일_때만_치고_본진에_온_적은_막는다()
        {
            Assert.IsTrue(TeamAi.WorthAttacking(13, 10));
            Assert.IsFalse(TeamAi.WorthAttacking(12, 10));

            var (field, army) = Setup(12);
            using var _ = field;
            Enemies(field, 9, new float2(100, 0));
            var ai = new TeamAi(field, 0) { Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(12), "첫 공격: 12 ≥ 9 × 1.3 (첫 공격 비교, AiRallyTests)");
            Assert.IsTrue(ai.HasAttacked);
            Enemies(field, 3, new float2(100, 6));
            field.Stop(army);
            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(12), "12 < 12 × 1.3: 미룸");
            Enemies(field, 1, Home + new float2(60, 0));
            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(24), "본진 앞 적은 막는다");
            Assert.That(field.OrderOf(army[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
        }

        [Test]
        public void 어려움은_가까운_적_저장소를_먼저_노린다([Values(AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty)
        {
            var (field, army) = Setup(12);
            using var _ = field;
            Enemies(field, 1, new float2(60, 60));
            field.SpawnBuilding(BuildingKind.Storehouse, 1, new float2(60, -70));
            // 목표 고르기만 본다: 단계 전진(13-17)은 끔 (먼 목표면 보급 끝 +15m 에서 멈추므로, AiAdvanceTests 몫)
            var ai = new TeamAi(field, 0) { Difficulty = difficulty, AllowFrontStorehouses = false };
            ai.Think();
            float y = army.Average(u => field.OrderOf(u).Slot.y);
            Assert.That(y, difficulty == AiDifficulty.Hard ? Is.LessThan(-30f) : Is.GreaterThan(30f));
        }

        [Test]
        public void 게임_옵션의_팀별_난이도가_AI_에_들어간다()
        {
            using var session = new PlaySession(new PlaySession.Options
            {
                Teams = 3, MapCells = 200, Difficulties = new[] { AiDifficulty.Normal, AiDifficulty.Easy, AiDifficulty.Hard },
            });
            Assert.That(session.Ais.Select(a => (a.Team, a.Difficulty)), Is.EqualTo(new[] { ((byte)1, AiDifficulty.Easy), ((byte)2, AiDifficulty.Hard) }));
            using var plain = new PlaySession(new PlaySession.Options { MapCells = 200 });
            Assert.That(plain.Ais.Single().Difficulty, Is.EqualTo(AiDifficulty.Normal), "안 고르면 보통");
        }
    }
}
