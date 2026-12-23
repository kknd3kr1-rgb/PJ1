using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>보급 수레 (docs/game-design.md 13-2 2단계): 만들기, 싣기, 따라가 채우기, 돌아가기, 약탈.</summary>
    public class SupplyCartTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>사령부가 (-120,0) 에 있는 400m 들판. 보급 범위 밖 (20,0) 에 창병 부대(F1)를 세운다.</summary>
        static (Battlefield Field, Entity Command, Squad Squad) Front(float food = 1000f, int units = 20)
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, food, wood: 1000f, stone: 1000f);
            var command = field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            var squad = field.SquadsOf(0).Squads[0];
            for (int i = 0; i < units; i++)
            {
                var u = field.Spawn(UnitCatalog.Spearman, 0, new float2(20 + i % 5, i / 5));
                field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
                field.Stop(new[] { u });
            }
            return (field, command, squad);
        }

        [Test]
        public void 사령부에서_만들고_보급망에서_식량을_싣는다()
        {
            var (field, command, _) = Front(units: 0);
            using var f = field;
            Assert.That(field.TrainSupplyCart(command), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.QueuedName(0, SupplyCartRules.QueueId), Is.EqualTo(SupplyCartRules.Name));
            Run(field, SupplyCartRules.TrainSeconds + 2f);
            var cart = field.SupplyCartsOf(0).Single();
            Run(field, 8f);
            Assert.That(field.CartLoad(cart), Is.EqualTo(SupplyCartRules.Capacity).Within(0.5f));
            Assert.That(field.SquadsOf(0).SquadOf(cart), Is.Null, "부대에 편입되지 않음");
            Assert.That(field.SquadsOf(0).UnassignedCount, Is.EqualTo(0), "대기 병력으로 세지 않음");
        }

        [Test]
        public void 병영에서는_못_만들고_비용이_없으면_거절한다()
        {
            var (field, command, _) = Front(food: 10f, units: 0);
            using var f = field;
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-120, 30));
            Assert.That(field.TrainSupplyCart(barracks), Is.EqualTo(TrainResult.WrongBuilding));
            Assert.That(field.TrainSupplyCart(command), Is.EqualTo(TrainResult.NotEnoughFood));
        }

        [Test]
        public void 보급_범위_밖_부대를_따라가_절반_아래일_때_채운다()
        {
            var (field, _, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity * 0.3f);
            var cart = field.SpawnSupplyCart(0, new float2(-20, 0), SupplyCartRules.Capacity);
            float start = field.CartLoad(cart);
            Run(field, 15f);
            Assert.That(field.CartSquad(cart), Is.EqualTo(0), "자동으로 F1 을 맡음");
            Assert.That(field.CartLoad(cart), Is.LessThan(start));
            Assert.That(squad.Food, Is.GreaterThan(squad.FoodCapacity * 0.5f));
        }

        [Test]
        public void 식량이_넉넉한_부대에는_내리지_않고_곁에_머문다()
        {
            var (field, _, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity);
            var cart = field.SpawnSupplyCart(0, new float2(-10, 0), SupplyCartRules.Capacity);
            Run(field, 12f);
            Assert.That(field.CartLoad(cart), Is.EqualTo(SupplyCartRules.Capacity));
            Assert.That(math.distance(field.PositionOf(cart), field.SquadCenter(squad).Value), Is.LessThan(SupplyCartRules.DeliverRange));
        }

        [Test]
        public void 빈_수레는_보급망으로_돌아가_다시_싣는다()
        {
            var (field, _, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity);
            float radius = field.SupplySourcesOf(0)[0].Radius;
            var cart = field.SpawnSupplyCart(0, new float2(-120 + radius + 12f, 0), 0f);
            Run(field, 20f);
            Assert.That(field.CartLoad(cart), Is.GreaterThan(0f));
        }

        [Test]
        public void 직접_지정하면_그_부대를_맡고_자동으로_돌릴_수_있다()
        {
            var (field, _, _) = Front();
            using var f = field;
            var second = field.Spawn(UnitCatalog.Swordsman, 0, new float2(20, 40));
            field.SquadsOf(0).EnlistNew(second, s => s.Index == 3);
            Assert.That(field.SquadsOf(0).SquadOf(second), Is.EqualTo(3));
            var cart = field.SpawnSupplyCart(0, new float2(0, 0), SupplyCartRules.Capacity);
            field.AssignCart(cart, 3);
            Run(field, 2f);
            Assert.That(field.CartSquad(cart), Is.EqualTo(3));
            Assert.That(field.CartAssigned(cart), Is.True);
            field.AssignCart(cart, null);
            Run(field, 2f);
            Assert.That(field.CartAssigned(cart), Is.False);
            Assert.That(field.CartSquad(cart), Is.Not.Null);
        }

        [Test]
        public void 적이_부수면_실은_식량의_절반을_빼앗는다()
        {
            var (field, _, _) = Front(units: 0);
            using var f = field;
            field.StartEconomy(1, 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(150, 0));   // 창고 자리
            var cart = field.SpawnSupplyCart(0, new float2(60, 0), SupplyCartRules.Capacity);
            var raider = field.Spawn(UnitCatalog.Swordsman, 1, new float2(61, 0));
            field.IssueAttack(new[] { raider }, cart);
            float before = field.EconomyOf(1).Food;
            for (int i = 0; i < 60 && field.IsAlive(cart); i++) Run(field, 1f);
            Assert.That(field.IsAlive(cart), Is.False);
            Assert.That(field.EconomyOf(1).Food - before, Is.EqualTo(SupplyCartRules.Capacity * SupplyCartRules.LootShare).Within(1f));
        }

        [Test]
        public void 수레는_적이_가까워도_싸우지_않는다()
        {
            var (field, _, _) = Front(units: 0);
            using var f = field;
            var cart = field.SpawnSupplyCart(0, new float2(60, 0));
            field.Spawn(UnitCatalog.Worker, 1, new float2(63, 0));
            Run(field, 1f);
            if (field.IsAlive(cart)) Assert.That(field.TargetOf(cart), Is.EqualTo(Entity.Null));
        }
    }
}
