using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 가 보급 수레를 만들어 쓰는 규칙 (docs/game-design.md 13-2 2단계).</summary>
    public class AiCartTests
    {
        static readonly float2 Home = new float2(-120, 0);

        /// <summary>사령부 하나와, armyX 에 선 창병 부대(F1, F2 …)들.</summary>
        static (Battlefield Field, Entity Command) Setup(float armyX, int squads = 1, float food = 1000f, float wood = 1000f, int size = 12)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food, wood);
            var command = field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            for (int k = 0; k < squads; k++)
                for (int i = 0; i < size; i++)
                {
                    int index = k;
                    var u = field.Spawn(UnitCatalog.Spearman, 0, new float2(armyX + i % 4, k * 25f + i / 4));
                    field.SquadsOf(0).EnlistNew(u, s => s.Index == index);
                    field.Stop(new[] { u });
                }
            return (field, command);
        }

        static void FillWorkers(Battlefield field)   // 사령부가 일꾼 대신 수레를 만들 수 있게
        {
            for (int i = 0; i < 40; i++) field.Spawn(UnitCatalog.Worker, 0, Home + new float2(-12 - i % 8, -10 + i / 8));
        }

        [Test]
        public void 부대가_보급_밖이면_수레를_하나_만들고_그_부대에_맡긴다()
        {
            var (field, command) = Setup(60f);
            using var _ = field;
            FillWorkers(field);
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(field.QueuedCarts(command), Is.EqualTo(1));
            ai.Think();
            Assert.That(field.QueuedCarts(command), Is.EqualTo(1), "만드는 동안 더 넣지 않음");

            var cart = field.SpawnSupplyCart(0, Home);
            ai.Think();
            Assert.That(field.CartSquad(cart), Is.EqualTo(0));
        }

        [Test]
        public void 부대가_보급_안이면_만들지_않는다()
        {
            var (field, command) = Setup(Home.x + 15f);
            using var _ = field;
            FillWorkers(field);
            new TeamAi(field, 0).Think();
            Assert.That(field.QueuedCarts(command), Is.EqualTo(0));
        }

        [Test]
        public void 식량이_모자라거나_쉬움이면_만들지_않는다()
        {
            var (poor, a) = Setup(60f, food: SupplyCartRules.Price.Food + 10f);
            using (poor)
            {
                FillWorkers(poor);
                new TeamAi(poor, 0).Think();
                Assert.That(poor.QueuedCarts(a), Is.EqualTo(0));
            }
            var (field, b) = Setup(60f);
            using var _ = field;
            FillWorkers(field);
            new TeamAi(field, 0) { Difficulty = AiDifficulty.Easy }.Think();
            Assert.That(field.QueuedCarts(b), Is.EqualTo(0));
        }

        [Test]
        public void 수레를_부대마다_나눠_맡기고_부대_수보다_많이_만들지_않는다()
        {
            var (field, command) = Setup(60f, squads: 2);
            using var _ = field;
            FillWorkers(field);
            var first = field.SpawnSupplyCart(0, Home);
            var second = field.SpawnSupplyCart(0, Home + new float2(3, 0));
            field.AssignCart(first, 0);
            field.AssignCart(second, 0);
            new TeamAi(field, 0).Think();
            Assert.That(new[] { field.CartSquad(first), field.CartSquad(second) }, Is.EquivalentTo(new int?[] { 0, 1 }));
            Assert.That(field.QueuedCarts(command), Is.EqualTo(0));
        }
    }
}
