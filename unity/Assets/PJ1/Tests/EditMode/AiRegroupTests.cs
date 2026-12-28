using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 부대 물러나 회복하기 (2026-12-27 기획 결정, TeamAiRegroup.cs, 기본 끔).</summary>
    public class AiRegroupTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        [TearDown]
        public void Restore() => TeamAi.RegroupRetreat = false;

        /// <summary>RetreatTests 와 같은 판: 사령부(0,0), 부대 12기가 (110,0)에서 4기만 남아(33%) 싸우는 중, 둘레에 적 enemies 기.</summary>
        static (Battlefield Field, Squad Squad, TeamAi Ai) Broken(int enemies, bool regroup, bool clearFoes = false)
        {
            TeamAi.RegroupRetreat = regroup;
            var field = new Battlefield(new TerrainMap(150, 150, 2f));
            field.StartEconomy(0, 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var roster = field.SquadsOf(0);
            var units = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(110 + i * 1.5f, 0))).ToList();
            foreach (var u in units) roster.EnlistNew(u, s => s.Index == 0);
            Run(field, 1f);   // 부대 최대 인원 기록
            foreach (var u in units.Skip(4)) field.EntityManager.SetComponentData(u, new Health { Value = 0f });
            Run(field, 1f);
            Assert.That(roster.Squads[0].Count, Is.EqualTo(4));
            var foes = Enumerable.Range(0, enemies).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, new float2(125, i * 1.5f))).ToList();
            field.IssueAttack(units.Take(4).ToList(), foes[0]);
            var ai = new TeamAi(field, 0);
            ai.Think();
            if (clearFoes)   // 물러난 뒤 쫓아와 남은 부대를 없애지 않게 (기다림만 본다)
                foreach (var f in foes) field.EntityManager.SetComponentData(f, new Health { Value = 0f });
            return (field, roster.Squads[0], ai);
        }

        [Test]
        public void 켜면_40퍼센트_아래이고_둘레_적이_더_많을_때만_물러난다()
        {
            var (off, _, offAi) = Broken(5, regroup: false);
            using (off) Assert.That(offAi.RetreatsIssued, Is.EqualTo(0), "끄면 전처럼 30% 아래만 (33% 는 안 물러남)");
            var (on, _, onAi) = Broken(5, regroup: true);
            using (on)
            {
                Assert.That(onAi.RetreatsIssued, Is.EqualTo(1), "33% < 40%, 적 5 > 4");
                Assert.That(onAi.RegroupRetreats, Is.EqualTo(1));
            }
            var (few, _, fewAi) = Broken(3, regroup: true);
            using (few) Assert.That(fewAi.RetreatsIssued, Is.EqualTo(0), "둘레 적 3 ≤ 4 면 버틴다");
        }

        [Test]
        public void 쉰_뒤_다음_집결_부대가_나가면_함께_나간다()
        {
            var (field, squad, ai) = Broken(5, regroup: true, clearFoes: true);
            using var _ = field;
            Assert.That(ai.RegroupRetreats, Is.EqualTo(1));
            for (int t = 0; t < 14; t++) { Run(field, 5f); ai.Think(); }   // 70초: 쉬기(60초)가 끝나도 기다린다
            Assert.That(ai.RegroupJoined + ai.RegroupAlone, Is.EqualTo(0), "다음 부대를 기다린다");
            int gather = ai.GatherSquad;
            Assert.That(gather, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(squad.Index));
            var fresh = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(10 + i % 6 * 1.5f, 10 + i / 6 * 1.5f))).ToList();
            foreach (var u in fresh) field.SquadsOf(0).EnlistNew(u, s => s.Index == gather);
            ai.Think();   // 집결 부대가 12기 모여 나간다
            ai.Think();   // 그다음 판단에서 기다리던 부대를 푼다
            Assert.That(ai.RegroupJoined, Is.EqualTo(1));
        }

        [Test]
        public void 다음_부대가_오래_안_나가면_혼자_나간다()
        {
            var (field, _, ai) = Broken(5, regroup: true, clearFoes: true);
            using var _ = field;
            for (int t = 0; t < 40; t++) { Run(field, 5f); ai.Think(); }   // 200초 > 쉬기 60 + 기다림 120
            Assert.That(ai.RegroupAlone, Is.EqualTo(1));
            Assert.That(ai.RegroupJoined, Is.EqualTo(0));
        }
    }
}
