using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 진형 사용 (docs/game-design.md 13-3).</summary>
    public class AiFormationTests
    {
        [Test]
        public void 구성에_맞는_진형을_고른다()
        {
            Assert.That(TeamAi.AttackFormation(10, 5, 0), Is.EqualTo(FormationKind.Wedge));
            Assert.That(TeamAi.AttackFormation(10, 4, 5), Is.EqualTo(FormationKind.Line));
            Assert.That(TeamAi.AttackFormation(10, 3, 3), Is.EqualTo(FormationKind.FishScale));
        }

        [Test]
        public void 부대마다_그_진형으로_공격_이동한다()
        {
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            var types = new[] { UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Lancer };
            for (int s = 0; s < types.Length; s++)
            {
                int index = s;
                foreach (var u in Enumerable.Range(0, 8).Select(i => field.Spawn(types[s], 0, new float2(-120 + i % 4 * 2f, s * 12f + i / 4 * 2f))).ToList())
                    field.SquadsOf(0).EnlistNew(u, q => q.Index == index);
            }
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(120, 0));
            new TeamAi(field, 0).Think();
            Assert.That(field.SquadsOf(0).Squads.Take(3).Select(s => s.Formation),
                Is.EqualTo(new[] { FormationKind.FishScale, FormationKind.Line, FormationKind.Wedge }));
            foreach (var u in field.UnitsOf(0)) Assert.That(field.OrderOf(u).Kind, Is.EqualTo(OrderKind.AttackMove));
        }
    }
}
