using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>벌목장을 모두 잃어도 다시 짓는 AI (2026-12-26, TeamAiEconomy.cs): 첫 공격 뒤 나무 3~7, 수입 0 으로 판 끝까지 멈춰 있던 문제.</summary>
    public class AiLumberTests
    {
        static readonly float2 Home = new float2(-120, 0);

        static Battlefield Base(float food, float wood)
        {
            var map = new TerrainMap(200, 100, 2f);
            map.Fill(30, 60, 60, 75, TerrainType.Forest);
            var field = new Battlefield(map);
            field.StartEconomy(0, food: food, wood: wood);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, -25));
            return field;
        }

        [Test]
        public void 벌목장_한도는_병영_수에_2를_더하고_12에서_멈춘다()
        {
            // 안 A (기획 2026-12-28): 병영 수 + 2. 상한 6 → 12 (AI 생산량 늘리기, 사용자 결정 2026-12-30)
            Assert.That(TeamAi.MaxLumberCamps, Is.EqualTo(12));
            Assert.That(Enumerable.Range(0, 13).Select(TeamAi.LumberCampTarget), Is.EqualTo(new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 12, 12 }));
        }

        [Test]
        public void 벌목장은_나무_없이_짓는다()
            => Assert.That(BuildingCatalog.LumberCamp.WoodCost, Is.EqualTo(0f));

        [Test]
        public void 벌목장을_모두_잃으면_무엇보다_먼저_다시_짓는다()
        {
            using var field = Base(500f, 0f);
            new TeamAi(field, 0).Think();
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp), Is.EqualTo(1));
        }

        [Test]
        public void 벌목장을_모두_잃으면_전선_저장소보다_먼저_짓는다()
        {
            // 주력이 보급 밖이라 전선 저장소를 원하지만 나무가 모자란 상태
            using var field = Base(500f, 0f);
            var army = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(i % 5 * 1.5f, i / 5 * 1.5f))).ToList();
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            field.Stop(army);
            ScoutHelpers.Run(field, 2f);
            new TeamAi(field, 0).Think();
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp), Is.EqualTo(1));
        }

        [Test]
        public void 적이_숲_곁에_있으면_기다렸다가_물러나면_짓는다()
        {
            using var field = Base(500f, 0f);
            // 사령부 시야 80m 면 숲 전체(x -140~-80, y 20~50)가 보이므로 숲 위아래 가장자리를 모두 막는다 (숲 안은 숨어서 못 봄)
            var foes = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, Home + new float2(-25 + i % 6 * 14, i < 6 ? 15 : 55))).ToList();
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp), Is.EqualTo(0));

            foreach (var f in foes) field.AddDamage(f, f, 100000f);
            ScoutHelpers.Run(field, 0.1f);
            ai.Think();
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp), Is.EqualTo(1));
        }
    }
}
