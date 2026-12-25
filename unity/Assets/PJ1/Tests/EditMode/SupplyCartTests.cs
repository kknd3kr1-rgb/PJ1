using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>보급 수레 (docs/game-design.md 13-2 2단계): ·13-18): 저절로 생김, 길 우선 경로, 따라가 채우기, 경유지, 돌아가 사라짐, 약탈.</summary>
    public class SupplyCartTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        static readonly float2 Home = new float2(-120, 0);

        /// <summary>사령부가 (-120,0) 에 있는 400m 들판. 보급 범위 밖 (20,0) 에 창병 부대(F1)를 세운다.</summary>
        static (Battlefield Field, Squad Squad) Front(float food = 1000f, int units = 20, TerrainMap map = null)
        {
            var field = new Battlefield(map ?? new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, food, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            for (int i = 0; i < 5; i++) field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(-20, -40 + i * 16));   // 식량 한도 (보급 범위는 앞으로 늘지 않게 뒤에)
            var squad = field.SquadsOf(0).Squads[0];
            for (int i = 0; i < units; i++)
            {
                var u = field.Spawn(UnitCatalog.Spearman, 0, new float2(20 + i % 5, i / 5));
                field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
                field.Stop(new[] { u });
            }
            return (field, squad);
        }

        [Test]
        public void 수레_수는_병력_100기마다_한_대_최대_2대()
        {
            Assert.That(new[] { 0, 1, 100, 101, 200 }.Select(SupplyCartRules.CartsFor), Is.EqualTo(new[] { 0, 1, 1, 2, 2 }));
        }

        [Test]
        public void 꺾은선을_앞뒤로_따라간다()
        {
            var path = new[] { new float2(0, 0), new float2(10, 0), new float2(10, 10) };
            Assert.That(SupplyCartRules.NextPoint(path, new float2(1, 1), back: false), Is.EqualTo(1));
            Assert.That(SupplyCartRules.NextPoint(path, new float2(9, 0), back: false), Is.EqualTo(2), "거의 닿으면 다음 점");
            Assert.That(SupplyCartRules.NextPoint(path, new float2(10, 9), back: false), Is.EqualTo(2), "끝에서는 끝점");
            Assert.That(SupplyCartRules.NextPoint(path, new float2(10, 9), back: true), Is.EqualTo(1));
            Assert.That(SupplyCartRules.NextPoint(path, new float2(8, 0), back: true), Is.EqualTo(0));
        }

        [Test]
        public void 보급_범위_안_부대에는_수레가_없고_밖으로_나가면_저절로_생긴다()
        {
            var (field, squad) = Front();
            using var f = field;
            field.IssueMove(squad.Units, Home + new float2(10, 0));
            foreach (var u in squad.Units) field.EntityManager.SetComponentData(u, new Position { Value = Home + new float2(12, 3) });   // 본진에서 시작
            Run(field, 3f);
            Assert.That(field.SupplyCartsOf(0), Is.Empty);
            float food = field.EconomyOf(0).Food;

            field.IssueMove(squad.Units, new float2(20, 0));
            for (int s = 0; s < 60 && field.SupplyCartsOf(0).Count == 0; s++) Run(field, 1f);
            var cart = field.SupplyCartsOf(0).Single();
            Assert.That(field.CartSquad(cart), Is.EqualTo(0));
            Assert.That(field.CartLoad(cart), Is.GreaterThan(SupplyCartRules.Capacity * 0.5f), "팀 식량을 싣고 나온다");
            Assert.That(field.EconomyOf(0).Food, Is.LessThan(food));
            Assert.That(field.SquadsOf(0).SquadOf(cart), Is.Null, "부대에 편입되지 않음");
            Assert.That(field.SquadsOf(0).UnassignedCount, Is.EqualTo(0), "대기 병력으로 세지 않음");
        }

        [Test]
        public void 수레가_식량을_날라_부대가_굶지_않고_돌아오면_사라진다()
        {
            var (field, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity * 0.3f);
            bool delivered = false;
            for (int s = 0; s < 90 && !delivered; s++)
            {
                Run(field, 1f);
                delivered = squad.Food > squad.FoodCapacity * 0.6f;
            }
            Assert.That(delivered, Is.True, "수레가 도착해 채움");

            field.IssueMove(squad.Units, Home + new float2(14, 0));
            for (int s = 0; s < 120 && field.SupplyCartsOf(0).Count > 0; s++) Run(field, 1f);
            Assert.That(field.SupplyCartsOf(0), Is.Empty, "부대가 보급 범위로 돌아오면 수레는 보급원에서 사라짐");
            Assert.That(field.SupplyRouteOf(0, 0), Is.Null);
        }

        [Test]
        public void 수레는_본진_몫의_식량을_남기고_싣는다([Values(110f, 250f)] float food)
        {
            var (field, _) = Front(food, units: 150);   // 수레 2대 몫의 병력
            using var f = field;
            Run(field, 5f);
            Assert.That(field.SupplyCartsOf(0).Count, Is.EqualTo(food < SupplyCartRules.KeepFood + SupplyCartRules.MinLoad ? 0 : 2));
            Assert.That(field.EconomyOf(0).Food, Is.InRange(SupplyCartRules.KeepFood - 5f, food));
        }

        [Test]
        public void 식량이_넉넉한_부대에는_내리지_않고_곁에_머문다()
        {
            var (field, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity);
            var cart = field.SpawnSupplyCart(0, new float2(-10, 0), SupplyCartRules.Capacity, squad: 0);
            Run(field, 12f);
            Assert.That(field.CartLoad(cart), Is.EqualTo(SupplyCartRules.Capacity));
            Assert.That(math.distance(field.PositionOf(cart), field.SquadCenter(squad).Value), Is.LessThan(SupplyCartRules.DeliverRange));
        }

        [Test]
        public void 빈_수레는_보급망으로_돌아가_다시_싣는다()
        {
            var (field, squad) = Front();
            using var f = field;
            squad.SetFood(squad.FoodCapacity);
            float radius = field.SupplySourcesOf(0)[0].Radius;
            var cart = field.SpawnSupplyCart(0, Home + new float2(radius + 12f, 0), 0f, squad: 0);
            Run(field, 20f);
            Assert.That(field.CartLoad(cart), Is.GreaterThan(0f));
        }

        [Test]
        public void 수레를_잃으면_30초_뒤에_새로_생긴다()
        {
            var (field, squad) = Front();
            using var f = field;
            Run(field, 3f);
            var cart = field.SupplyCartsOf(0).Single();
            field.EntityManager.SetComponentData(cart, new Health { Value = 0f });
            Run(field, SupplyCartRules.ReplaceSeconds - 5f);
            Assert.That(field.SupplyCartsOf(0), Is.Empty);
            Run(field, 8f);
            Assert.That(field.SupplyCartsOf(0).Count, Is.EqualTo(1));
        }

        [Test]
        public void 경로는_돌아가더라도_길을_우선으로_잡고_길이_없으면_들판으로_간다()
        {
            float OffLine(TerrainMap map)
            {
                var (field, _) = Front(map: map);
                using var f = field;
                Run(field, 2f);
                return field.SupplyRouteOf(0, 0).Path.Max(p => math.abs(p.y));
            }
            Assert.That(OffLine(null), Is.LessThan(12f), "길이 없으면 거의 곧장");
            // 사령부 옆에서 북쪽 30m 로 올라가 동쪽으로 뻗었다 내려오는 흙길
            var road = new TerrainMap(200, 200, 2f);
            road.Fill(45, 100, 45, 115, TerrainType.DirtRoad);    // x -110m
            road.Fill(45, 115, 107, 115, TerrainType.DirtRoad);   // y +31m
            road.Fill(107, 103, 107, 115, TerrainType.DirtRoad);  // x +15m
            Assert.That(OffLine(road), Is.GreaterThan(26f), "길을 따라 돌아간다");
        }

        [Test]
        public void 플레이어가_정한_경유지로_다니고_지우면_자동으로_돌아간다()
        {
            var (field, squad) = Front();
            using var f = field;
            var via = new float2(-40, -60);
            field.SetSupplyWaypoints(0, 0, new[] { via });
            Run(field, 2f);
            Assert.That(field.SupplyRouteOf(0, 0).Path.Min(p => math.distance(p, via)), Is.LessThan(3f));
            var cart = field.SupplyCartsOf(0).Single();
            float nearest = float.MaxValue;
            ScoutHelpers.Run(field, 60f, () => { if (field.IsAlive(cart)) nearest = math.min(nearest, math.distance(field.PositionOf(cart), via)); });
            Assert.That(nearest, Is.LessThan(6f), "수레가 경유지를 지나감");

            field.SetSupplyWaypoints(0, 0, Enumerable.Range(0, 9).Select(i => new float2(i, 0)));
            Assert.That(squad.SupplyWaypoints.Count, Is.EqualTo(SupplyCartRules.MaxWaypoints));
            field.SetSupplyWaypoints(0, 0, null);
            Run(field, 2f);
            Assert.That(squad.SupplyWaypoints, Is.Empty);
            Assert.That(field.SupplyRouteOf(0, 0).Path.All(p => math.abs(p.y) < 12f), Is.True);
        }

        [Test]
        public void 저장하고_불러와도_수레와_경로가_이어진다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 200 });
            var field = session.Battlefield;
            var home = field.PositionOf(field.BuildingsOf(0)[0]);
            var out_ = field.Terrain.NearestPassable(-home * 0.3f);   // 맵 가운데 너머
            for (int i = 0; i < 10; i++)
            {
                var u = field.Spawn(UnitCatalog.Spearman, 0, out_ + new float2(i % 5, i / 5));
                field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            }
            field.SetSupplyWaypoints(0, 0, new[] { float2.zero });
            for (int i = 0; i < 180; i++) session.Tick();
            Assert.That(field.SupplyRouteOf(0, 0), Is.Not.Null);
            using var loaded = SaveGame.Load(SaveGame.Save(session));
            var copy = loaded.Battlefield;
            Assert.That(copy.SquadsOf(0).Squads[0].SupplyWaypoints, Is.EqualTo(field.SquadsOf(0).Squads[0].SupplyWaypoints));
            Assert.That(copy.SupplyRouteOf(0, 0).Path, Is.EqualTo(field.SupplyRouteOf(0, 0).Path));
            for (int i = 0; i < 300; i++) { session.Tick(); loaded.Tick(); }
            Assert.That(copy.SupplyCartsOf(0).Select(copy.PositionOf), Is.EqualTo(field.SupplyCartsOf(0).Select(field.PositionOf)), "불러온 판도 똑같이 흘러감");
        }

        [Test]
        public void 적이_부수면_실은_식량의_절반을_빼앗는다()
        {
            var (field, _) = Front(units: 0);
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
            var (field, _) = Front(units: 0);
            using var f = field;
            var cart = field.SpawnSupplyCart(0, new float2(60, 0));
            field.Spawn(UnitCatalog.Worker, 1, new float2(63, 0));
            Run(field, 1f);
            if (field.IsAlive(cart)) Assert.That(field.TargetOf(cart), Is.EqualTo(Entity.Null));
        }
    }
}
