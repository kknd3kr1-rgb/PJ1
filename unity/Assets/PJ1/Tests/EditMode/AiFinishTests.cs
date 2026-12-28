using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>마무리 공격 (2026-12-27, TeamAiFinish.cs): 넉넉히 이기고 있으면 본 적 있는 적 건물을 노린다.</summary>
    public class AiFinishTests
    {
        static readonly float2 Home = new float2(-120, 0);
        static readonly float2 EnemyBase = new float2(100, -40);   // 사령부에서 본 방향: 아래쪽
        static readonly float2 EnemyField = new float2(60, 70);    // 위쪽. 둘 다 본진 방어 반경(150m) 밖

        [TearDown]
        public void Restore() => TeamAi.FinishOnBuildings = true;

        /// <summary>팀 0 부대 24기, 들판의 적 enemies 기(위쪽), 적 병영 하나(아래쪽). 한 번 공격(첫 공격)시킨 뒤 세우고 다시 판단한 목표 자리의 y (보급 끝에서 멈춰도 방향은 같다).</summary>
        static (float SlotY, int Finish) SecondTarget(AiDifficulty difficulty, int enemies)
        {
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Barracks, 1, EnemyBase);
            var army = Enumerable.Range(0, 24).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(10 + i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            var foes = Enumerable.Range(0, enemies).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, EnemyField + new float2(i % 6 * 1.5f, i / 6 * 1.5f))).ToList();
            field.Stop(foes);
            var ai = new TeamAi(field, 0) { Difficulty = difficulty, AllowFrontStorehouses = false };
            ai.Think();
            Assert.IsTrue(ai.HasAttacked, "첫 공격");
            field.Stop(army);
            ai.Think();
            Assert.That(field.OrderOf(army[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
            var sum = float2.zero;
            foreach (var u in army) sum += field.OrderOf(u).Slot;
            return (sum.y / army.Count, ai.FinishTargets);
        }

        [Test]
        public void 아는_적의_2배가_넘으면_적_건물로_간다()
        {
            var (y, finish) = SecondTarget(AiDifficulty.Normal, 6);
            Assert.That(y, Is.LessThan(0f), "적 병영(아래쪽) 쪽");
            Assert.That(finish, Is.EqualTo(1));
        }

        [Test]
        public void 병력이_2배가_안_되면_전처럼_적_무리로_간다()
        {
            var (y, finish) = SecondTarget(AiDifficulty.Normal, 13);   // 24 < 13 × 2
            Assert.That(y, Is.GreaterThan(0f), "들판의 적 무리(위쪽) 쪽");
            Assert.That(finish, Is.EqualTo(0));
        }

        [Test]
        public void 쉬움과_끈_때는_마무리_공격을_하지_않는다([Values(true, false)] bool easy)
        {
            if (!easy) TeamAi.FinishOnBuildings = false;
            var (y, finish) = SecondTarget(easy ? AiDifficulty.Easy : AiDifficulty.Normal, 6);
            Assert.That(y, Is.GreaterThan(0f));
            Assert.That(finish, Is.EqualTo(0));
        }

        [Test]
        public void 어려움도_마무리_공격을_한다()
        {
            var (_, finish) = SecondTarget(AiDifficulty.Hard, 6);   // 어려움은 옆으로 돌아 들어가기도 해(TeamAiFlank) 자리 대신 수만 본다
            Assert.That(finish, Is.GreaterThanOrEqualTo(1));
        }
    }
}
