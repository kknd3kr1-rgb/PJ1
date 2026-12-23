using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>어려움 AI 우회 공격 (docs/game-design.md 13-5).</summary>
    public class AiFlankTests
    {
        static readonly float2 From = new float2(-100, 0), Enemy = new float2(100, 0);

        [Test]
        public void 옆_지점은_적_옆_70m_이고_막히면_반대쪽_둘_다_막히면_정면()
        {
            var map = new TerrainMap(200, 200, 2f);
            Assert.That(TeamAi.FlankPoint(map, From, Enemy, 0), Is.Null, "정면 몫");
            Assert.That(TeamAi.FlankPoint(map, new float2(0, 0), Enemy, 1), Is.Null, "가까우면 바로");
            Assert.That(math.distance(TeamAi.FlankPoint(map, From, Enemy, 1).Value, new float2(100, 70)), Is.LessThan(0.01f));
            Assert.That(math.distance(TeamAi.FlankPoint(map, From, Enemy, -1).Value, new float2(100, -70)), Is.LessThan(0.01f));

            var up = map.CellOf(new float2(100, 40));
            map.Fill(up.x - 5, up.y, up.x + 5, up.y + 1, TerrainType.Cliff);
            Assert.That(TeamAi.FlankPoint(map, From, Enemy, 1).Value.y, Is.LessThan(0f), "왼쪽이 막히면 오른쪽");
            var down = map.CellOf(new float2(100, -40));
            map.Fill(down.x - 5, down.y, down.x + 5, down.y + 1, TerrainType.Cliff);
            Assert.That(TeamAi.FlankPoint(map, From, Enemy, 1), Is.Null, "둘 다 막히면 정면");
        }

        [Test]
        public void 옆_지점에_선_부대는_다시_돌지_않는다()
        {
            var map = new TerrainMap(200, 200, 2f);
            var point = TeamAi.FlankPoint(map, From, Enemy, 1).Value;
            Assert.That(TeamAi.FlankPoint(map, point, Enemy, 1), Is.Null);
        }

        [Test]
        public void 어려움만_둘째_부대가_옆으로_돈다([Values(AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty)
        {
            using var field = new Battlefield(new TerrainMap(200, 200, 2f));
            var squads = new List<List<Entity>>();
            for (int s = 0; s < 2; s++)
            {
                int index = s;
                var units = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, From + new float2(i % 6 * 1.5f, index * 6f + i / 6 * 1.5f))).ToList();
                foreach (var u in units) field.SquadsOf(0).EnlistNew(u, q => q.Index == index);
                squads.Add(units);
            }
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, Enemy + new float2(i * 1.5f, 0));
            var ai = new TeamAi(field, 0) { Difficulty = difficulty };
            ai.Think();
            float Side(List<Entity> units) => math.abs(units.Average(u => field.OrderOf(u).Slot.y));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(24));
            Assert.That(Side(squads[0]) < 20f || Side(squads[1]) < 20f, "한 부대는 정면");
            bool flanked = Side(squads[0]) > 50f || Side(squads[1]) > 50f;
            Assert.That(flanked, Is.EqualTo(difficulty == AiDifficulty.Hard));
            Assert.That(ai.FlanksIssued, Is.EqualTo(difficulty == AiDifficulty.Hard ? 1 : 0));
        }
    }
}
