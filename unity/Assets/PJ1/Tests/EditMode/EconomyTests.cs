using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>자원·건물 1차: 건물 자리·건설·밭·저장소·훈련·보급·굶주림 (docs/game-design.md 10장).</summary>
    public class EconomyTests
    {
        [Test]
        public void 유닛_목록은_같은_틱에는_고치지_않고_다음_틱에_다시_쓴다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            var first = field.Units();
            field.IssueMove(new[] { a }, new float2(20f, 0));
            var second = field.Units();
            Assert.That(second, Is.Not.SameAs(first), "명령 뒤에는 새 목록");
            Assert.That(first[0].HasMoveOrder, Is.False, "돌고 있던 목록은 그대로");
            Assert.That(second[0].HasMoveOrder, Is.True);
            field.Tick();
            var third = field.Units();
            Assert.That(ReferenceEquals(third, first) || ReferenceEquals(third, second), Is.True, "지난 틱의 메모리를 다시 쓴다");
            Assert.That(third.Count, Is.EqualTo(1));
            Assert.That(third[0].Position.x, Is.EqualTo(field.PositionOf(a).x));
        }

        [Test]
        public void 자리_찾기_묶음_안에서도_자리_확인_결과가_같다()
        {
            using var field = new Battlefield(new TerrainMap(120, 40, 2f));   // 240m: 사령부 시야 80m 밖에 탐색 안 된 곳이 남는다
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(24f, 6f));
            for (int i = 0; i < 30; i++) field.Tick();
            var kinds = new[] { BuildingKind.Farm, BuildingKind.Barracks, BuildingKind.PlainFort };
            var seen = new HashSet<PlaceResult>();
            for (float x = -100f; x <= 100f; x += 4f)
                foreach (var kind in kinds)
                {
                    var alone = field.CanPlace(0, kind, new float2(x, 6f));
                    seen.Add(alone);
                    using (field.BeginSiteSearch())
                        Assert.That(field.CanPlace(0, kind, new float2(x, 6f)), Is.EqualTo(alone), $"{kind} x={x}");
                }
            Assert.That(seen, Is.SupersetOf(new[] { PlaceResult.Ok, PlaceResult.Overlap, PlaceResult.Unexplored }), "되는 자리와 안 되는 자리를 모두 견줬다");
            var spot = new float2(-13f, 0);   // 사령부 시야(80m) 안
            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, spot, out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, spot), Is.EqualTo(PlaceResult.Overlap), "묶음이 끝나면 새 건물을 본다");
        }

        static Battlefield Open() => new Battlefield(new TerrainMap(100, 100, 2f));   // 200m 들판

        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        // ── 자리 ─────────────────────────────────────────────

        [Test]
        public void 경제를_시작하지_않았거나_탐색하지_않은_곳에는_못_짓는다()
        {
            using var field = Open();
            field.Spawn(UnitCatalog.Worker, 0, float2.zero);
            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, new float2(5, 0), out _), Is.EqualTo(PlaceResult.NoEconomy));

            field.StartEconomy(0);
            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, new float2(80, 80), out _), Is.EqualTo(PlaceResult.Unexplored));
            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, new float2(5, 0), out var farm), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.IsBuilding(farm), Is.True);
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(EconomyRules.StartFood - BuildingCatalog.Farm.FoodCost));
        }

        [Test]
        public void 겹치거나_산_위이거나_식량이_모자라면_못_짓는다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(55, 45, 60, 55, TerrainType.Mountain);   // x 10~20m 산
            using var field = new Battlefield(map);
            field.Spawn(UnitCatalog.Worker, 0, float2.zero);
            field.StartEconomy(0, food: 100);

            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, new float2(-6, 0), out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(-6, 3)), Is.EqualTo(PlaceResult.Overlap));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(14, 0)), Is.EqualTo(PlaceResult.BadTerrain));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(0, -8)), Is.EqualTo(PlaceResult.NotEnoughFood));   // 남은 40 < 60
        }

        // ── 건설 ─────────────────────────────────────────────

        [Test]
        public void 건물은_일꾼_없이_시간이_지나면_완성된다()
        {
            using var field = Open();
            field.StartEconomy(0);
            var farm = field.SpawnBuilding(BuildingKind.Farm, 0, new float2(10, 0), complete: false);
            Assert.That(field.IsBeingBuilt(farm), Is.True);
            Run(field, BuildingCatalog.Farm.BuildSeconds - 2f);
            Assert.That(field.BuildingOf(farm).Complete, Is.False);
            Run(field, 3f);
            Assert.That(field.BuildingOf(farm).Complete, Is.True);
        }

        [Test]
        public void 숙소_수만큼만_동시에_짓고_나머지는_차례를_기다린다()
        {
            using var field = Open();
            field.StartEconomy(0);
            Assert.That(field.BuildSlotsOf(0), Is.EqualTo(1), "숙소가 없어도 한 곳");
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-60, i * 12));
            Assert.That(field.BuildSlotsOf(0), Is.EqualTo(2));
            var farms = Enumerable.Range(0, 3).Select(i => field.SpawnBuilding(BuildingKind.Farm, 0, new float2(i * 12, 0), complete: false)).ToList();
            var other = field.SpawnBuilding(BuildingKind.Farm, 1, new float2(0, 40), complete: false);   // 다른 팀은 따로 센다
            Assert.That(farms.Select(field.IsBeingBuilt), Is.EqualTo(new[] { true, true, false }));
            Run(field, BuildingCatalog.Farm.BuildSeconds + 1f);
            Assert.That(farms.Select(f => field.BuildingOf(f).Complete), Is.EqualTo(new[] { true, true, false }));
            Assert.That(field.BuildingOf(other).Complete, Is.True);
            Assert.That(field.IsBeingBuilt(farms[2]), Is.True, "앞이 끝나면 다음 차례");
            Run(field, BuildingCatalog.Farm.BuildSeconds + 1f);
            Assert.That(field.BuildingOf(farms[2]).Complete, Is.True);
        }

        [Test]
        public void 일꾼_숙소는_3개까지()
        {
            using var field = Open();
            field.StartEconomy(0, 5000f, 5000f, 5000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            Run(field, 0.2f);
            for (int i = 0; i < EconomyRules.MaxLodges; i++) field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-60, i * 12), complete: i < 2);
            Assert.That(EconomyRules.MaxLodges, Is.EqualTo(3));
            Assert.That(field.CanPlace(0, BuildingKind.Lodge, new float2(14, 0)), Is.EqualTo(PlaceResult.TooMany), "짓는 중인 것도 센다");
        }

        // ── 나무·돌 인컴 ──────────────────────────────────────

        [Test]
        public void 벌목장과_채석장은_숲과_산_가까이에만_짓고_저절로_나무와_돌이_쌓인다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(58, 48, 62, 52, TerrainType.Forest);     // x 16~26m
            map.Fill(36, 48, 40, 52, TerrainType.Mountain);   // x -28~-18m
            using var field = new Battlefield(map);
            var economy = field.StartEconomy(0, 1000f, 500f, 500f);
            field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            Run(field, 0.2f);
            var byForest = new float2(16f - BuildingCatalog.Of(BuildingKind.LumberCamp).Radius - 3f, 0);
            var byRock = new float2(-18f + BuildingCatalog.Of(BuildingKind.Quarry).Radius + 3f, 0);
            Assert.That(field.CanPlace(0, BuildingKind.LumberCamp, new float2(0, -20)), Is.EqualTo(PlaceResult.NoResourceNear));
            Assert.That(field.CanPlace(0, BuildingKind.Quarry, new float2(0, -20)), Is.EqualTo(PlaceResult.NoResourceNear));
            Assert.That(field.CanPlace(0, BuildingKind.LumberCamp, byForest), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Quarry, byRock), Is.EqualTo(PlaceResult.Ok));

            field.SpawnBuilding(BuildingKind.LumberCamp, 0, byForest);
            field.SpawnBuilding(BuildingKind.Quarry, 0, byRock);
            var income = field.IncomeOf(0);
            Assert.That(income.Wood, Is.EqualTo(BuildingCatalog.Of(BuildingKind.LumberCamp).WoodPerSecond));
            Assert.That(income.Stone, Is.EqualTo(BuildingCatalog.Of(BuildingKind.Quarry).StonePerSecond));
            float wood = economy.Wood, stone = economy.Stone;
            Run(field, 20f);
            Assert.That(economy.Wood - wood, Is.EqualTo(income.Wood * 20f).Within(0.3f));
            Assert.That(economy.Stone - stone, Is.EqualTo(income.Stone * 20f).Within(0.3f));
        }

        // ── 식량 ─────────────────────────────────────────────

        [Test]
        public void 밭은_저절로_식량을_쌓고_최대_보유량에서_멈추며_저장소가_보유량을_늘린다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 480);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-30, 0));
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(0, 0));
            Assert.That(economy.Capacity, Is.EqualTo(BuildingCatalog.CommandCenter.Capacity));

            Run(field, 10f / BuildingCatalog.Farm.FoodPerSecond);   // 밭 생산 속도가 바뀌어도 식량 10 만큼
            Assert.That(economy.Food, Is.EqualTo(490f).Within(0.5f));
            Run(field, 20f);
            Assert.That(economy.Food, Is.EqualTo(500f).Within(0.01f));   // 최대 보유량

            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(30, 0));
            Assert.That(economy.Capacity, Is.EqualTo(1000f));
            Run(field, 10f / BuildingCatalog.Farm.FoodPerSecond);
            Assert.That(economy.Food, Is.EqualTo(510f).Within(0.5f));
        }

        // ── 훈련 ─────────────────────────────────────────────

        [Test]
        public void 병영에서_병력을_만들면_식량을_내고_시간이_지나면_나온다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 0));
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));   // 보급 범위 안에서 기다리게

            Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            Assert.That(economy.Food, Is.EqualTo(EconomyRules.StartFood - EconomyRules.BatchPrice(UnitCatalog.Spearman).Food));   // 묶음 값
            float seconds = EconomyRules.UnitCost(UnitCatalog.Spearman).Seconds;
            Run(field, seconds - 1f);
            Assert.That(field.CountAlive(0), Is.EqualTo(0));
            Run(field, 1.5f);
            Assert.That(field.CountAlive(0), Is.EqualTo(EconomyRules.BatchSize), "한 번에 4기 묶음");
            var unit = field.UnitsOf(0)[0];
            Assert.That(field.TypeOf(unit).Id, Is.EqualTo(UnitCatalog.Spearman.Id));
            Assert.That(math.distance(field.PositionOf(unit), float2.zero), Is.LessThan(10f));
        }

        [Test]
        public void 맞지_않는_건물_미완성_대기열_가득_식량_부족이면_못_만든다()
        {
            using var field = Open();
            field.StartEconomy(0, food: EconomyRules.MaxQueue * EconomyRules.BatchPrice(UnitCatalog.Dagger).Food + 100f);   // 대기열을 다 채울 만큼
            var center = field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 0));
            var unfinished = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(30, 0), complete: false);

            Assert.That(field.Train(center, UnitCatalog.Spearman), Is.EqualTo(TrainResult.WrongBuilding));
            Assert.That(field.Train(barracks, UnitCatalog.Worker), Is.EqualTo(TrainResult.WrongBuilding));
            Assert.That(field.Train(center, UnitCatalog.Worker), Is.EqualTo(TrainResult.WrongBuilding), "일꾼은 만들 수 없음");
            Assert.That(field.Train(unfinished, UnitCatalog.Spearman), Is.EqualTo(TrainResult.NotComplete));
            for (int i = 0; i < EconomyRules.MaxQueue; i++) Assert.That(field.Train(barracks, UnitCatalog.Dagger), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.Train(barracks, UnitCatalog.Dagger), Is.EqualTo(TrainResult.QueueFull));

            field.StartEconomy(0, food: 10f);
            var second = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 30));
            Assert.That(field.Train(second, UnitCatalog.Dagger), Is.EqualTo(TrainResult.NotEnoughFood));
        }

        // ── 보급 ─────────────────────────────────────────────

        [Test]
        public void 보급_범위_안은_식량을_쓰지_않고_밖은_쓴다()
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 100);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(0, 0));
            var inside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(10, 0));
            var outside = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(80, -10 + i * 2))).ToList();

            Run(field, 3f);   // 보급 판정 0.5초마다 6번

            Assert.That(field.StrategyOf(inside).OutOfSupply, Is.False);
            Assert.That(field.StrategyOf(outside[0]).OutOfSupply, Is.True);
            Assert.That(economy.OutOfSupplyUnits, Is.EqualTo(10));
            Assert.That(economy.Consumed, Is.EqualTo(10 * EconomyRules.SupplyFoodPerSecond * 3f).Within(1e-3f));
            Assert.That(field.StrategyOf(outside[0]).Starving, Is.False);
        }

        [Test]
        public void 저장소를_앞에_짓거나_요충지에_주둔하면_보급된다()
        {
            using var field = Open();
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-80, 0));
            var front = field.Spawn(UnitCatalog.Swordsman, 0, new float2(60, 0));
            var held = Enumerable.Range(0, StrategicPoints.HoldMinUnits)
                .Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 60 + i * 1.5f))).ToList();
            field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.HighGround, new float2(0, 62), 2) });
            Run(field, 1f);
            Assert.That(field.StrategyOf(front).OutOfSupply, Is.True);
            Assert.That(field.StrategyOf(held[0]).OutOfSupply, Is.False);   // 주둔한 요충지

            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(70, 10));
            Run(field, 1f);
            Assert.That(field.StrategyOf(front).OutOfSupply, Is.True, "사령부와 보급망이 끊긴 저장소는 보급하지 않음 (2026-12-22)");

            // 사령부(반경 40)에서 저장소(반경 30)를 반경이 겹치게 이어 지으면 보급된다
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-15, -20));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(42, -20));
            Run(field, 1f);
            Assert.That(field.StrategyOf(front).OutOfSupply, Is.False);
        }

        [Test]
        public void 식량이_떨어지면_보급_범위_밖_유닛은_굶주리지만_이동_속도는_그대로()
        {
            using var field = Open();
            field.StartEconomy(0, food: 0f);
            var hungry = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-50, -20));
            var fed = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-50, 20));   // 팀 1 은 경제 없음 → 보급 영향 없음
            Run(field, 1f);
            Assert.That(field.StrategyOf(hungry).Starving, Is.True);
            Assert.That(field.StrategyOf(fed).OutOfSupply, Is.False);
            Assert.That(field.EconomyOf(0).StarvingUnits, Is.EqualTo(1));

            float h0 = field.MotionOf(hungry).DistanceTravelled, f0 = field.MotionOf(fed).DistanceTravelled;
            field.IssueMove(new[] { hungry }, new float2(50, -20));
            field.IssueMove(new[] { fed }, new float2(50, 20));
            Run(field, 3f);
            float hungryDist = field.MotionOf(hungry).DistanceTravelled - h0, fedDist = field.MotionOf(fed).DistanceTravelled - f0;
            Assert.That(hungryDist / fedDist, Is.EqualTo(1f).Within(0.03f), "굶주림 단계는 이동 속도를 줄이지 않는다");
            Assert.That(field.StrategyOf(hungry).StarvationStage, Is.EqualTo(1));
        }

        [Test]
        public void 굶주림이_60초_이어지면_2단계_식량을_채우면_바로_풀린다()
        {
            using var field = Open();
            field.StartEconomy(0, food: 0f);
            var hungry = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-50, -20));
            field.Stop(new[] { hungry });
            Run(field, 1f);
            Assert.That(field.StrategyOf(hungry).StarvationStage, Is.EqualTo(1));
            Assert.That(field.EconomyOf(0).StarvationStage, Is.EqualTo(1));
            Run(field, EconomyRules.StarvingStage2Seconds - 5f);
            Assert.That(field.StrategyOf(hungry).StarvationStage, Is.EqualTo(1), "60초 전은 1단계");
            Run(field, 8f);
            Assert.That(field.StrategyOf(hungry).StarvationStage, Is.EqualTo(2), "60초가 지나면 2단계");

            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-50, 5));   // 보급 범위 안으로 (저장소만으로는 보급망이 없음)
            Run(field, 1f);
            Assert.That(field.StrategyOf(hungry).StarvationStage, Is.EqualTo(0));
            Assert.That(field.StrategyOf(hungry).Starving, Is.False);
        }

        [Test]
        public void 굶주린_유닛은_공격_간격이_길어지고_피해는_그대로()
        {
            (float Damage, int Interval) Hits(bool starving)
            {
                using var field = Open();
                field.StartEconomy(0, food: starving ? 0f : 1000f);
                var attacker = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-1.2f, 0));
                var victim = field.Spawn(UnitCatalog.Swordsman, 1, new float2(0.2f, 0));
                field.Stop(new[] { attacker, victim });
                Run(field, 0.6f);   // 보급 판정 한 번
                Assert.That(field.StrategyOf(attacker).Starving, Is.EqualTo(starving));
                field.IssueAttack(new[] { attacker }, victim);
                float before = field.HealthOf(victim);
                for (int i = 0; i < 120 && field.HealthOf(victim) == before; i++) field.Tick();
                float first = before - field.HealthOf(victim), mid = field.HealthOf(victim);
                int ticks = 0;
                for (; ticks < 200 && field.HealthOf(victim) == mid; ticks++) field.Tick();
                return (first, ticks);
            }
            var normal = Hits(false);
            var weak = Hits(true);
            Assert.That(normal.Damage, Is.GreaterThan(0f));
            Assert.That(weak.Damage, Is.EqualTo(normal.Damage).Within(0.01f), "피해는 그대로");
            Assert.That((float)weak.Interval / normal.Interval, Is.EqualTo(1f / EconomyRules.StarvingAttackSpeed1).Within(0.08f), "1단계 공격 간격 ÷0.9");
        }

        // ── 길 ───────────────────────────────────────────────

        [Test]
        public void 흙길은_칸당_비용을_내고_한_칸씩_지어져_지형이_바뀐다()
        {
            using var field = Open();
            field.Spawn(UnitCatalog.Scout, 0, new float2(0, 1));   // 탐색한 곳
            var economy = field.StartEconomy(0);
            Assert.That(field.PlaceRoad(0, TerrainType.DirtRoad, new float2(-6, 0.5f), new float2(6, 0.5f), out var site), Is.EqualTo(PlaceResult.Ok));
            Assert.That(site.Cells.Count, Is.EqualTo(7));   // 칸 중심 x = -5 … 7
            float seconds = EconomyRules.RoadCellCost(TerrainType.DirtRoad).Seconds;
            Assert.That(economy.Food, Is.EqualTo(EconomyRules.StartFood - 7 * EconomyRules.RoadCellCost(TerrainType.DirtRoad).Food));

            Run(field, 6 * seconds + 1f);
            Assert.That(site.BuiltCells, Is.EqualTo(6));
            Assert.That(field.Terrain[field.Terrain.CellOf(new float2(-5, 1)).x, field.Terrain.CellOf(new float2(-5, 1)).y], Is.EqualTo(TerrainType.DirtRoad));
            Run(field, seconds + 1f);
            Assert.That(site.Complete, Is.True);
            Assert.That(field.RoadSites, Is.Empty);
        }

        [Test]
        public void 길은_산_위나_탐색하지_않은_곳에는_못_깔고_돌길은_흙길_위에_깐다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(55, 45, 60, 55, TerrainType.Mountain);   // x 10~22m 산
            map.Fill(45, 40, 55, 40, TerrainType.DirtRoad);   // y -19m 흙길
            using var field = new Battlefield(map);
            field.Spawn(UnitCatalog.Worker, 0, new float2(0, -10));
            field.StartEconomy(0, food: 1000);

            Assert.That(field.CanPlaceRoad(0, TerrainType.Forest, new float2(-4, 0), new float2(4, 0), out _), Is.EqualTo(PlaceResult.NotARoad));
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, new float2(0, 1), new float2(16, 1), out _), Is.EqualTo(PlaceResult.BadTerrain));
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, new float2(-60, 60), new float2(-40, 60), out _), Is.EqualTo(PlaceResult.Unexplored));
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, new float2(-8, -19), new float2(8, -19), out _), Is.EqualTo(PlaceResult.NothingToBuild));
            Assert.That(field.CanPlaceRoad(0, TerrainType.PavedRoad, new float2(-8, -19), new float2(8, -19), out var paved), Is.EqualTo(PlaceResult.Ok));
            Assert.That(paved.Count, Is.EqualTo(9));

            // 짓는 중인 칸은 다시 정하지 않는다
            Assert.That(field.PlaceRoad(0, TerrainType.DirtRoad, new float2(-4, -6), new float2(4, -6), out _), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, new float2(-4, -6), new float2(4, -6), out _), Is.EqualTo(PlaceResult.NothingToBuild));

            field.StartEconomy(0, food: 1f);
            Assert.That(field.CanPlaceRoad(0, TerrainType.PavedRoad, new float2(-8, -19), new float2(8, -19), out _), Is.EqualTo(PlaceResult.NotEnoughFood));
        }

        [Test]
        public void 직선이_산에_막히면_탐색한_들판으로_돌아가는_굽은_길을_정한다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(50, 44, 51, 55, TerrainType.Mountain);   // x 0~4m, y -12~12m 산줄기
            using var field = new Battlefield(map);
            field.Spawn(UnitCatalog.Scout, 0, new float2(2, 0));   // 시야 28m: 둘레를 모두 탐색
            field.StartEconomy(0, food: 1000);
            Run(field, 0.5f);

            var from = new float2(-11, 1);
            var to = new float2(15, 1);
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, from, to, out var cells), Is.EqualTo(PlaceResult.Ok), "산을 돌아가는 길");
            foreach (var c in cells)
                Assert.That(EconomyRules.RoadBuildable(field.Terrain[c.x, c.y], TerrainType.DirtRoad), Is.True, $"칸 {c} 은 길을 깔 수 있는 땅");
            Assert.That(cells[0], Is.EqualTo(field.Terrain.CellOf(from)));
            Assert.That(cells[cells.Count - 1], Is.EqualTo(field.Terrain.CellOf(to)));
            for (int i = 1; i < cells.Count; i++)
                Assert.That(math.abs(cells[i].x - cells[i - 1].x) <= 1 && math.abs(cells[i].y - cells[i - 1].y) <= 1, Is.True, "칸이 끊김 없이 이어짐");
            Assert.That(cells.Any(c => math.abs(field.Terrain.CenterOf(c.x, c.y).y) > 12f), Is.True, "산줄기 끝(y ±12m) 너머로 돌아감");
            Assert.That(cells.Count, Is.LessThan(40), "가까운 쪽 끝으로 돌아감");

            // 건물 바닥도 피한다
            field.Spawn(UnitCatalog.Scout, 0, new float2(-20, -30));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-20, -30));
            Run(field, 0.5f);
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, new float2(-30, -30), new float2(-10, -30), out var around), Is.EqualTo(PlaceResult.Ok));
            foreach (var c in around) Assert.That(field.Terrain.IsBlocked(c.x, c.y), Is.False, "건물 바닥에는 길을 깔지 않음");
            int row = field.Terrain.CellOf(new float2(-30, -30)).y;
            Assert.That(around.Any(c => c.y != row), Is.True, "저장소를 돌아감");
        }

        [Test]
        public void 경제가_있는_AI_는_병영을_짓고_나면_흙길을_정해_짓는다()
        {
            using var field = Open();
            field.StartEconomy(0, food: 3000, wood: 2000f, stone: 500f);
            var center = field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, -40));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-60, -40));
            field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(-20, -20));   // 맵 가운데 쪽을 탐색해 둔다
            var ai = new TeamAi(field, 0);
            int built = 0;
            for (int s = 0; s < 240 && built == 0; s++)
            {
                Run(field, 1f);
                ai.Think();
                var cells = field.Terrain;
                for (int y = 0; y < cells.Height; y++)
                    for (int x = 0; x < cells.Width; x++)
                        if (cells[x, y] == TerrainType.DirtRoad) built++;
            }
            Assert.That(ai.RoadsPlaced, Is.GreaterThanOrEqualTo(1), "AI 가 길을 정함");
            Assert.That(built, Is.GreaterThan(0), "길 칸이 지어짐");
        }

        [Test]
        public void 다_지은_돌길_위에서는_빨리_움직인다()
        {
            using var field = Open();
            field.StartEconomy(0, food: 1000);
            field.Spawn(UnitCatalog.Scout, 0, new float2(0, 6));   // 탐색한 곳
            field.PlaceRoad(0, TerrainType.PavedRoad, new float2(-10, 0.5f), new float2(10, 0.5f), out var site);
            Run(field, site.Cells.Count * EconomyRules.RoadCellCost(TerrainType.PavedRoad).Seconds + 2f);
            Assert.That(site.Complete, Is.True);

            var onRoad = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-9, 1));
            var onField = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-9, -30));
            field.IssueMove(new[] { onRoad }, new float2(10, 1));
            field.IssueMove(new[] { onField }, new float2(10, -30));
            Run(field, 2f);
            float ratio = field.MotionOf(onRoad).DistanceTravelled / field.MotionOf(onField).DistanceTravelled;
            Assert.That(ratio, Is.EqualTo(TerrainTable.Of(TerrainType.PavedRoad).InfantrySpeed).Within(0.05f));
        }

        // ── 건물 공격·파괴 ───────────────────────────────────

        [Test]
        public void 적_유닛이_없으면_근처_적_건물을_부순다()
        {
            using var field = Open();
            var farm = field.SpawnBuilding(BuildingKind.Farm, 1, new float2(0, 0));
            var hammer = field.Spawn(UnitCatalog.Hammerman, 0, new float2(-12, 0));
            field.Stop(new[] { hammer });

            Run(field, 2f);
            Assert.That(field.TargetOf(hammer), Is.EqualTo(farm));
            Run(field, 40f);
            Assert.That(field.IsBuilding(farm), Is.False);
            Assert.That(field.BuildingsOf(1), Is.Empty);
            Assert.That(field.BuildingsDestroyed, Is.EqualTo(1));
        }

        [Test]
        public void 적_유닛이_있으면_건물보다_유닛을_먼저_노린다()
        {
            using var field = Open();
            field.SpawnBuilding(BuildingKind.Farm, 1, new float2(0, 0));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(5, 0));
            var attacker = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-7, 0));   // 건물(가장자리 3m)이 시야 안 적 유닛(12m)보다 가깝다
            field.Stop(new[] { attacker, enemy });

            Run(field, 0.5f);
            Assert.That(field.TargetOf(attacker), Is.EqualTo(enemy));
        }

        [Test]
        public void 건물은_둔기에_약하고_화살에_강하다()
        {
            var building = EconomyRules.BuildingTargetStats(5f);
            var field = TerrainTable.Of(TerrainType.Field);
            float PerSecond(UnitType t)
                => CombatRules.ComputeDamage(t.Stats, building, field, field, false) / t.Stats.AttackCooldown;
            Assert.That(PerSecond(UnitCatalog.Hammerman), Is.GreaterThan(PerSecond(UnitCatalog.Swordsman)));
            Assert.That(PerSecond(UnitCatalog.Swordsman), Is.GreaterThan(PerSecond(UnitCatalog.Archer)));
        }

        [Test]
        public void 저장소가_부서지면_보유량이_줄어_넘치는_식량을_잃고_병영_대기열도_사라진다()
        {
            using var field = Open();
            var economy = field.StartEconomy(1, food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(40, 40));
            var store = field.SpawnBuilding(BuildingKind.Storehouse, 1, new float2(40, 20));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(20, 40));
            field.StartEconomy(1, food: 900f);
            economy = field.EconomyOf(1);
            Assert.That(economy.Capacity, Is.EqualTo(1000f));
            Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            var striker = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-80, -80));   // 피해를 준 쪽 (멀리)
            field.Stop(new[] { striker });

            field.AddDamage(striker, store, 10000f);
            field.AddDamage(striker, barracks, 10000f);
            field.Tick();

            Assert.That(field.IsBuilding(store), Is.False);
            Assert.That(field.IsBuilding(barracks), Is.False);
            Assert.That(economy.Capacity, Is.EqualTo(500f));
            Assert.That(economy.Food, Is.EqualTo(500f));
            Run(field, 20f);
            Assert.That(field.CountAlive(1), Is.EqualTo(0));   // 훈련 중이던 창병은 나오지 않는다
        }

        [Test]
        public void 공격_명령으로_건물을_칠_수_있다()
        {
            using var field = Open();
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(40, 0));
            var archers = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Archer, 0, new float2(-20, -3 + i * 2))).ToList();
            field.IssueAttack(archers, barracks);
            Run(field, 15f);
            Assert.That(field.HealthOf(barracks), Is.LessThan(BuildingCatalog.Barracks.MaxHp));
            Assert.That(field.TargetOf(archers[0]), Is.EqualTo(barracks));
        }

        // ── 건물 시야 ─────────────────────────────────────────

        [Test]
        public void 건물은_주변을_보고_짓는_중이면_좁게_보며_부서지면_시야가_사라진다()
        {
            using var field = Open();
            var center = field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(0, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-90, 0), complete: false);   // 사령부 시야 80m 밖
            var vision = field.VisionOf(0);
            Run(field, 0.2f);

            Assert.That(vision.IsVisible(new float2(16, 0)), Is.True);
            Assert.That(vision.IsVisible(new float2(76, 0)), Is.True);    // 사령부: 80m
            Assert.That(vision.IsVisible(new float2(86, 0)), Is.False);
            Assert.That(vision.IsVisible(new float2(-94, 0)), Is.True);   // 짓는 중: 6m
            Assert.That(vision.IsVisible(new float2(0, 90)), Is.False);
            Assert.That(field.VisionOf(1).IsVisible(new float2(16, 0)), Is.False);   // 다른 팀은 못 본다

            var striker = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-90, -90));
            field.Stop(new[] { striker });
            field.AddDamage(striker, center, 100000f);
            Run(field, 0.2f);
            Assert.That(vision.At(new float2(16, 0)), Is.EqualTo(Visibility.Explored));
        }

        // ── 한 판 시작 ───────────────────────────────────────

        [Test]
        public void 판_시작_때_식량_사령부_일꾼_숙소를_준비한다()
        {
            using var field = Open();
            var center = EconomySetup.StartTeam(field, 0, new float2(-40, 0), new float2(1, 0));
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(EconomyRules.StartFood));
            Assert.That(field.EconomyOf(0).Capacity, Is.EqualTo(BuildingCatalog.CommandCenter.Capacity));
            Assert.That(field.BuildingOf(center).Complete, Is.True);
            Assert.That(field.UnitsOf(0), Is.Empty, "일꾼은 없다");
            Assert.That(field.CountBuildings(0, BuildingKind.Lodge, completeOnly: true), Is.EqualTo(EconomySetup.StartLodges));
            Assert.That(field.BuildSlotsOf(0), Is.EqualTo(1));
        }

        [Test]
        public void 사령부_자리는_뒤쪽에서_지을_수_있는_가장_먼_곳()
        {
            var map = new TerrainMap(100, 100, 2f);
            Assert.That(EconomySetup.HomeBehind(map, float2.zero, new float2(1, 0), 30f), Is.EqualTo(new float2(-30, 0)));
            map.Fill(30, 0, 35, 99, TerrainType.Mountain);   // x -40~-28m 산
            var home = EconomySetup.HomeBehind(map, float2.zero, new float2(1, 0), 30f);
            Assert.That(home.x, Is.GreaterThan(-30f + 0.1f));
            Assert.That(home.x - BuildingCatalog.CommandCenter.Radius, Is.GreaterThanOrEqualTo(-28f));
        }

        // ── AI ───────────────────────────────────────────────

        [Test]
        public void 경제가_있는_AI_는_밭과_병영을_지어_병력을_만든다()
        {
            using var field = Open();
            field.StartEconomy(0, food: 1000, wood: 1000f);   // 숲이 없는 들판이라 나무를 넉넉히
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            // 둘레 탐색은 사령부 시야(80m)와 새로 지은 건물 시야로
            var ai = new TeamAi(field, 0);
            for (int s = 0; s < 180; s++)
            {
                Run(field, 1f);
                ai.Think();
            }

            var kinds = field.BuildingsOf(0).Select(b => field.BuildingOf(b)).ToList();
            Assert.That(kinds.Count(b => b.Kind == BuildingKind.Farm && b.Complete), Is.GreaterThanOrEqualTo(2));
            Assert.That(kinds.Count(b => b.Kind == BuildingKind.Barracks && b.Complete), Is.GreaterThanOrEqualTo(1));
            var units = field.UnitsOf(0);
            Assert.That(units.Any(u => field.TypeOf(u)?.Id == UnitCatalog.Worker.Id), Is.False);
            Assert.That(ai.UnitsTrained, Is.GreaterThan(0));
            // 훈련을 맡긴 묶음 − 아직 병영에서 훈련 중인 것 (병영·기마병영마다 하나), 묶음마다 1~4기
            Assert.That(units.Count(u => field.TypeOf(u) is UnitType t && t.Id != UnitCatalog.Worker.Id), Is.InRange(ai.UnitsTrained - TeamAi.MaxBarracks - TeamAi.MaxStables, ai.UnitsTrained * EconomyRules.BatchSize));
        }

        [Test]
        public void AI_는_숲과_산_곁에_벌목장과_채석장을_짓고_숙소를_늘린다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(58, 44, 64, 50, TerrainType.Forest);
            map.Fill(36, 44, 41, 50, TerrainType.Mountain);
            using var field = new Battlefield(map);
            var economy = field.StartEconomy(0, food: 2000, wood: 400f, stone: 100f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(0, 14));
            // 둘레 탐색: 사령부 남쪽과 북쪽. 한쪽만 보이면 숙소 차례가 오기 전에 탐색한 땅이 건물로 다 찬다 (2026-12-26)
            field.Stop(new[] { field.Spawn(UnitCatalog.Scout, 0, new float2(0, -10)), field.Spawn(UnitCatalog.Scout, 0, new float2(0, 30)) });
            var ai = new TeamAi(field, 0);
            // 처음 짓는 차례(2026-12-25)에서 채석장은 병영·밭 뒤, 둘째 숙소는 그 뒤라 동시 건설 1 로 300초 안에 오지 않는다 (진단: 270초에 밭 5/5)
            for (int s = 0; s < 480; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp, completeOnly: true), Is.GreaterThanOrEqualTo(1));
            Assert.That(field.CountBuildings(0, BuildingKind.Quarry, completeOnly: true), Is.GreaterThanOrEqualTo(1));
            Assert.That(field.BuildSlotsOf(0), Is.GreaterThanOrEqualTo(2));
            var income = field.IncomeOf(0);
            Assert.That(income.Wood * income.Stone * income.Food, Is.GreaterThan(0f));
        }

        [Test]
        public void AI_는_병영이_둘이면_기마병영을_짓고_기병을_뽑는다([Values(1, 2)] int barracks)   // 사용자 결정 2026-12-24
        {
            using var field = Open();
            // 병영 대기열(7칸)을 다 채우고도 기마병영이 완성된 뒤 기병 묶음을 살 만큼
            field.StartEconomy(0, food: 8000, wood: 4000, stone: 4000);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, -60));
            for (int i = 0; i < barracks; i++) field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-40, -60 + i * 16));
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-60 + i * 12, -40));
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-60 + i * 10, -80));
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-80, -60 + i * 12));   // 숲·산이 없는 들판: 숙소 2 다음 차례
            var ai = new TeamAi(field, 0) { Difficulty = AiDifficulty.Easy };   // 쉬움도 짓는다 (병영 상한은 모든 난이도 같음)

            ai.Think();
            Assert.That(field.CountBuildings(0, BuildingKind.Stable), Is.EqualTo(barracks >= TeamAi.BarracksBeforeStable ? 1 : 0));
            if (barracks < TeamAi.BarracksBeforeStable) return;

            for (int s = 0; s < BuildingCatalog.Stable.BuildSeconds + 2 * EconomyRules.UnitCost(UnitCatalog.SwordCavalry).Seconds + 6; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.CountBuildings(0, BuildingKind.Stable), Is.EqualTo(TeamAi.MaxStables));
            var types = field.UnitsOf(0).Select(u => field.TypeOf(u)).ToList();
            Assert.That(types.Count(t => t.Stats.Mounted), Is.GreaterThanOrEqualTo(EconomyRules.BatchSize), "기병이 나온다");
            Assert.That(types.Any(t => !t.Stats.Mounted), Is.True, "병영도 쉬지 않는다");
        }

        [Test]
        public void AI_는_다음_병영_나무를_훈련에_쓰지_않고_모아_둔다()   // 사용자 결정 2026-12-19
        {
            using var field = Open();
            var economy = field.StartEconomy(0, food: 600, wood: BuildingCatalog.Barracks.WoodCost - 1, stone: 1000);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, -60));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-40, -60));
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-60 + i * 12, -40));   // 저장소는 다 지음
            for (int i = 0; i < 5; i++) field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-60 + i * 10, -80));       // 병영 1 이면 밭 5 → 다음은 병영
            field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-80, -60));
            field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-80, -48));   // 숲·산이 없는 들판: 숙소 2 다음은 병영
            var ai = new TeamAi(field, 0);

            for (int i = 0; i < 4; i++) ai.Think();   // 판단마다 병영에 한 병종씩 시도 (나무 드는 창병은 건너뛰고 다음 차례)

            Assert.That(economy.Wood, Is.EqualTo(BuildingCatalog.Barracks.WoodCost - 1));   // 나무 드는 병종(창병·궁병)은 건너뜀
            Assert.That(ai.UnitsTrained, Is.GreaterThan(0));                                  // 나무 안 드는 병종은 훈련
            Assert.That(TeamAi.MaxBarracks, Is.EqualTo(10));
        }

        [Test]
        public void 경제가_있는_AI_는_본대가_모일_때까지_집에서_기다린다()
        {
            using var field = Open();
            field.StartEconomy(0, food: 0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, -60));
            var army = Enumerable.Range(0, TeamAi.AttackArmySize - 1).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60 + i * 1.5f, -45))).ToList();
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 60));
            var roster = field.SquadsOf(0);   // 사령부 근처 병력은 부대에 들어야 움직인다 (훈련하면 자동 편입)
            foreach (var u in army) roster.EnlistNew(u, _ => true);
            var ai = new TeamAi(field, 0);

            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(0));

            roster.EnlistNew(field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, -43)), _ => true);
            ai.Think();
            Assert.That(ai.UnitsOrdered, Is.EqualTo(TeamAi.AttackArmySize));
        }

        [Test]
        public void AI_는_아는_적_유닛이_없으면_적_건물을_치러_간다()
        {
            using var field = Open();
            var farm = field.SpawnBuilding(BuildingKind.Farm, 1, new float2(60, 60));
            var army = Enumerable.Range(0, 5).Select(i => field.Spawn(UnitCatalog.Hammerman, 0, new float2(-60 + i * 1.5f, -60))).ToList();
            var ai = new TeamAi(field, 0);

            ai.Think();
            Assert.That(ai.KnownEnemyBuildings, Is.EqualTo(1));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(5));
            Assert.That(field.OrderOf(army[0]).Kind, Is.EqualTo(OrderKind.AttackMove));
            Run(field, 120f);
            Assert.That(field.IsBuilding(farm), Is.False);
        }

        [Test]
        public void 안개_모드_AI_는_본_적_있는_건물만_기억한다()
        {
            using var field = Open();
            field.SpawnBuilding(BuildingKind.Farm, 1, new float2(60, 60));
            Enumerable.Range(0, 5).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60 + i * 1.5f, -60))).ToList();
            var ai = new TeamAi(field, 0) { UseFog = true };

            ai.Think();
            Assert.That(ai.KnownEnemyBuildings, Is.EqualTo(0));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(0));

            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(60, 40));
            field.Stop(new[] { scout });
            Run(field, 0.5f);
            ai.Think();
            Assert.That(ai.KnownEnemyBuildings, Is.EqualTo(1));
            Assert.That(ai.UnitsOrdered, Is.GreaterThanOrEqualTo(5));
        }

        [Test]
        public void AI_는_일꾼을_싸우러_보내지_않는다()
        {
            using var field = Open();
            var workers = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Worker, 0, new float2(-60 + i * 2, -60))).ToList();
            ScoutHelpers.Army(field, 0, new float2(-60, -50));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 60));
            var ai = new TeamAi(field, 0);

            ai.Think();

            Assert.That(ai.UnitsOrdered, Is.EqualTo(TeamAi.RecallArmySize));
            foreach (var w in workers) Assert.That(field.OrderOf(w).Kind, Is.EqualTo(OrderKind.None));
        }

        // ── 산성 ─────────────────────────────────────────────

        /// <summary>x·y -30~30m 가 산: 한가운데(반경 4m 안) 3단계, 나머지 2단계.</summary>
        static TerrainMap Hill(int half = 15)
        {
            var map = new TerrainMap(100, 100, 2f);
            int lo = 50 - half, hi = 49 + half;   // half=15: 칸 35~64 = -30~30m, half=30: -60~60m
            map.Fill(lo, lo, hi, hi, TerrainType.Mountain);
            for (int y = lo; y <= hi; y++)
                for (int x = lo; x <= hi; x++)
                    map.SetMountainLevel(x, y, math.length(map.CenterOf(x, y) - new float2(1, 1)) < 4f ? 3 : 2);
            return map;
        }

        [Test]
        public void 산성은_높은_산_꼭대기에만_짓고_비싸다()
        {
            using var field = new Battlefield(Hill());
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(1, 1));
            field.Stop(new[] { scout });
            field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            Run(field, 0.2f);

            Assert.That(field.CanPlace(0, BuildingKind.Fortress, new float2(1, 1)), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Fortress, new float2(-13, 1)), Is.EqualTo(PlaceResult.NotHighEnough));   // 한가운데가 2단계
            Assert.That(field.CanPlace(0, BuildingKind.Fortress, new float2(23, 1)), Is.Not.EqualTo(PlaceResult.Ok));           // 둘레 일부가 산 밖
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(1, 1)), Is.EqualTo(PlaceResult.BadTerrain));             // 평지 건물은 그대로 산 위 안 됨

            Assert.That(field.PlaceBuilding(0, BuildingKind.Fortress, new float2(1, 1), out var fort), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(2000f - BuildingCatalog.Fortress.FoodCost).Within(0.5f));   // 판정 사이 보급 밖 소비
            Assert.That(field.BuildingOf(fort).Radius, Is.EqualTo(BuildingCatalog.Fortress.Radius));
            Assert.That(BuildingCatalog.Fortress.FoodCost, Is.GreaterThan(BuildingCatalog.CommandCenter.FoodCost));
            Assert.That(BuildingCatalog.Fortress.BuildSeconds, Is.GreaterThan(BuildingCatalog.CommandCenter.BuildSeconds));

            field.StartEconomy(1, food: 100f);
            Assert.That(field.CanPlace(1, BuildingKind.Fortress, new float2(1, 1)), Is.Not.EqualTo(PlaceResult.Ok));
        }

        [Test]
        public void 산성_목책_안_아군은_받는_피해가_줄고_망루는_멀리_보며_부서지면_보너스가_사라진다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var inside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(6, 1));
            var outside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(1, -22));
            var enemyInside = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-6, 6));
            field.Stop(new[] { inside, outside, enemyInside });
            Run(field, 0.6f);

            Assert.That(field.StrategyOf(inside).DamageTakenMultiplier, Is.EqualTo(BuildingCatalog.Fortress.GarrisonDamageTaken).Within(1e-4f));
            Assert.That(field.StrategyOf(outside).DamageTakenMultiplier, Is.EqualTo(1f));
            Assert.That(field.StrategyOf(enemyInside).DamageTakenMultiplier, Is.EqualTo(1f));   // 남의 산성은 소용없다

            var vision = field.VisionOf(0);
            Assert.That(vision.IsVisible(new float2(-29, 1)), Is.True);    // 망루 32m
            Assert.That(vision.IsVisible(new float2(-40, 1)), Is.False);

            field.AddDamage(enemyInside, fort, 1e6f);
            Run(field, 0.6f);
            Assert.That(field.IsBuilding(fort), Is.False);
            Assert.That(field.StrategyOf(inside).DamageTakenMultiplier, Is.EqualTo(1f));
        }

        [Test]
        public void 목책은_닫힌_고리이고_성문으로만_드나든다()
        {
            var map = new TerrainMap(100, 100, 2f);
            var center = new float2(1, 1);
            foreach (float radius in new[] { 10f, 14f, 18f })
            {
                var wall = new System.Collections.Generic.HashSet<int2>(EconomyRules.PalisadeCells(map, center, radius));
                Assert.That(Escapes(wall), Is.True, $"{radius}m: 성문으로 나갈 수 있어야 함");
                // 성문 칸도 막으면 (대각선 포함) 밖으로 못 나간다
                var closed = new System.Collections.Generic.HashSet<int2>(wall);
                for (int y = 0; y < 100; y++)
                    for (int x = 0; x < 100; x++)
                        if (math.abs(math.length(map.CenterOf(x, y) - center) - radius) <= map.CellSize * EconomyRules.PalisadeHalfThickness) closed.Add(new int2(x, y));
                Assert.That(Escapes(closed), Is.False, $"{radius}m: 성문 말고는 새는 곳이 없어야 함");
                Assert.That(EconomyRules.GateCells(map, center, radius).Count, Is.InRange(4 * 2, 4 * 12), $"{radius}m: 성문 네 곳");

                bool Escapes(System.Collections.Generic.HashSet<int2> blocked)
                {
                    var start = map.CellOf(center);
                    var seen = new System.Collections.Generic.HashSet<int2> { start };
                    var queue = new System.Collections.Generic.Queue<int2>();
                    queue.Enqueue(start);
                    while (queue.Count > 0)
                    {
                        var c = queue.Dequeue();
                        if (math.length(map.CenterOf(c.x, c.y) - center) > radius + 3f) return true;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                var n = c + new int2(dx, dy);
                                if (!map.InBounds(n.x, n.y) || blocked.Contains(n) || !seen.Add(n)) continue;
                                queue.Enqueue(n);
                            }
                    }
                    return false;
                }
            }
        }

        [Test]
        public void 완성된_산성의_목책은_길을_막아_성문으로_돌아_들어가고_부서지면_풀린다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var diag = new float2(1, 1) + math.normalize(new float2(1, 1)) * BuildingCatalog.Fortress.Radius;   // 북동쪽 목책 (성문 사이)
            var onWall = field.Spawn(UnitCatalog.Swordsman, 0, diag);   // 목책 자리에 서 있음
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var wallCell = field.Terrain.CellOf(diag);
            var gateCells = new[] { new float2(1, -9), new float2(1, 11), new float2(11, 1), new float2(-9, 1) };   // 남·북·동·서 성문
            Assert.That(field.Terrain.IsPassable(wallCell.x, wallCell.y), Is.False);
            foreach (var g in gateCells) Assert.That(field.Terrain.IsPassable(g), Is.True, $"성문 {g}");
            Assert.That(field.Terrain.IsPassable(field.PositionOf(onWall)), Is.True, "목책 자리에 있던 유닛은 옆으로 밀려남");

            // 북동쪽 밖에서 한가운데로: 목책을 뚫지 못하고 북쪽이나 동쪽 성문으로 들어간다
            var start = new float2(1, 1) + math.normalize(new float2(1, 1)) * 18f;
            var walker = field.Spawn(UnitCatalog.Swordsman, 0, start);
            field.IssueMove(new[] { walker }, new float2(1, 1));
            bool viaGate = false;
            for (int i = 0; i < 60 * 40; i++)
            {
                field.Tick();
                var p = field.PositionOf(walker);
                Assert.That(field.Terrain.IsPassable(p), Is.True, "목책 칸을 지나가면 안 됨");
                var d = p - new float2(1, 1);
                if (math.abs(math.length(d) - BuildingCatalog.Fortress.Radius) < 1.5f && (math.abs(d.x) < 3f || math.abs(d.y) < 3f)) viaGate = true;
            }
            Assert.That(math.distance(field.PositionOf(walker), new float2(1, 1)), Is.LessThan(3f));
            Assert.That(viaGate, Is.True, "성문으로 들어감");

            var striker = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-25, -25));
            field.Stop(new[] { striker });
            field.AddDamage(striker, fort, 1e6f);
            Run(field, 0.2f);
            Assert.That(field.Terrain.IsPassable(wallCell.x, wallCell.y), Is.True);
        }

        [Test]
        public void 사령부_병영_저장소는_자리를_정하면_길을_막고_밭은_막지_않으며_부서지면_풀린다()
        {
            using var field = Open();
            field.StartEconomy(0);
            var standing = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));   // 병영 자리 한가운데 서 있음
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 0), complete: false);
            var farm = field.SpawnBuilding(BuildingKind.Farm, 0, new float2(40, 0));
            Assert.That(field.Terrain.IsPassable(new float2(0, 0)), Is.False, "짓는 중인 병영 바닥도 막힘");
            Assert.That(field.Terrain.IsPassable(new float2(BuildingCatalog.Barracks.Radius + 1f, 0)), Is.True, "둘레(반경 + 1m)는 지나감 — 일꾼·공격 유닛이 다가선다");
            Assert.That(field.Terrain.IsPassable(new float2(40, 0)), Is.True, "밭은 걸어 지나감");
            Assert.That(field.Terrain.IsPassable(field.PositionOf(standing)), Is.True, "자리에 서 있던 유닛은 옆으로 밀려남");

            // 서쪽에서 동쪽으로 병영을 가로지르는 이동: 바닥을 밟지 않고 돌아간다
            var walker = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20, 0));
            field.SquadsOf(0).EnlistNew(walker, s => s.Index == 1);   // 따로 둔다: 미지정이면 도착한 뒤 standing 의 부대로 편입되어 되돌아간다
            field.IssueMove(new[] { walker }, new float2(20, 0));
            for (int i = 0; i < 60 * 20; i++)
            {
                field.Tick();
                Assert.That(field.Terrain.IsPassable(field.PositionOf(walker)), Is.True, "병영 바닥을 지나가면 안 됨");
            }
            Assert.That(math.distance(field.PositionOf(walker), new float2(20, 0)), Is.LessThan(1f), "돌아서 목표에 닿음");

            var striker = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-60, -60));
            field.Stop(new[] { striker });
            field.AddDamage(striker, barracks, 1e6f);
            Run(field, 0.2f);
            Assert.That(field.Terrain.IsPassable(new float2(0, 0)), Is.True, "부서지면 바닥이 풀림");
        }

        [Test]
        public void 산성은_산이_크면_증설해_넓어지고_주둔_수와_식량_보유량이_는다()
        {
            // 작은 산: 2단계로 넓히면 둘레가 산 밖
            using (var small = new Battlefield(Hill(7)))   // -14~14m: 1단계(10m)는 되지만 2단계(14m)는 둘레가 산 밖
            {
                small.StartEconomy(0, food: 5000f, wood: 5000f, stone: 5000f);
                var f = small.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
                var s = small.Spawn(UnitCatalog.Scout, 0, new float2(1, 1));
                small.Stop(new[] { s });
                Run(small, 0.2f);
                Assert.That(small.CanUpgrade(f), Is.EqualTo(PlaceResult.BadTerrain));
            }

            using var field = new Battlefield(Hill(30));
            field.StartEconomy(0, food: 5000f, wood: 5000f, stone: 5000f);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(1, 1));
            field.Stop(new[] { scout });
            Run(field, 0.2f);
            Assert.That(EconomyRules.StockCapacityOf(field.BuildingOf(fort)), Is.EqualTo(EconomyRules.Fortress(1).Capacity));
            Assert.That(field.EconomyOf(0).Capacity, Is.EqualTo(0f), "산성 창고는 팀 보유량이 아님");

            float food = field.EconomyOf(0).Food;
            Assert.That(field.Upgrade(fort), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(food - EconomyRules.Fortress(2).UpgradeFood).Within(0.5f));
            Assert.That(field.CanUpgrade(fort), Is.EqualTo(PlaceResult.NothingToBuild), "증설 중에는 또 못 함");

            Run(field, 5f);
            Assert.That(field.BuildingOf(fort).Progress, Is.GreaterThan(0f), "일꾼 없이 저절로 진행 (13-18)");
            Run(field, EconomyRules.Fortress(2).UpgradeSeconds + 1f);

            var b = field.BuildingOf(fort);
            Assert.That(b.Level, Is.EqualTo(2));
            Assert.That(b.Upgrading, Is.False);
            Assert.That(b.Radius, Is.EqualTo(EconomyRules.Fortress(2).Radius));
            Assert.That(EconomyRules.StockCapacityOf(b), Is.EqualTo(EconomyRules.Fortress(2).Capacity));
            var dir = math.normalize(new float2(1, 1));   // 성문 사이 북동쪽
            var oldWall = field.Terrain.CellOf(new float2(1, 1) + dir * EconomyRules.Fortress(1).Radius);
            var newWall = field.Terrain.CellOf(new float2(1, 1) + dir * EconomyRules.Fortress(2).Radius);
            Assert.That(field.Terrain.IsPassable(oldWall.x, oldWall.y), Is.True, "옛 목책은 걷힘");
            Assert.That(field.Terrain.IsPassable(newWall.x, newWall.y), Is.False, "넓어진 목책");

            Assert.That(field.Upgrade(fort), Is.EqualTo(PlaceResult.Ok));
            Run(field, EconomyRules.Fortress(3).UpgradeSeconds + 1f);
            Assert.That(field.BuildingOf(fort).Level, Is.EqualTo(EconomyRules.MaxFortressLevel));
            Assert.That(field.CanUpgrade(fort), Is.EqualTo(PlaceResult.NothingToBuild), "최고 단계");
        }

        [Test]
        public void 산성_주둔_수를_넘는_유닛은_목책_보너스를_받지_않는다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            int cap = EconomyRules.Fortress(1).Garrison;
            var units = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < cap + 10; i++)
                units.Add(field.Spawn(UnitCatalog.Spearman, 0, new float2(-5 + (i % 10) * 1.2f, -4 + (i / 10) * 1.2f)));
            field.Stop(units);
            Run(field, 0.6f);
            int bonus = units.Count(u => field.StrategyOf(u).DamageTakenMultiplier < 1f);
            Assert.That(bonus, Is.EqualTo(cap));
            Assert.That(field.GarrisonCount(fort), Is.EqualTo(cap));
        }

        [Test]
        public void 닫힌_성문은_주인_팀만_지나고_성문_칸에_갇힌_적은_빠져나올_수_있다()
        {
            var map = new TerrainMap(20, 20, 2f);
            map.SetGate(10, 10, 1);   // 0팀 산성의 닫힌 성문
            var grid = TerrainGrid.From(map, Allocator.Temp);
            try
            {
                var stats = UnitCatalog.Swordsman.Stats;
                float2 Step(byte team, float2 from, float2 to)
                {
                    var p = from;
                    var facing = new float2(1, 0);
                    var motion = default(UnitMotion);
                    UnitMovement.MoveToward(ref p, ref facing, ref motion, stats, grid, to, 0.1f, 0f, team);
                    return p;
                }
                var outside = map.CenterOf(9, 10) + new float2(0.9f, 0);   // 성문 칸 바로 옆
                var gate = map.CenterOf(10, 10);
                Assert.That(math.all(Step(1, outside, gate) == outside), Is.True, "적은 못 들어감");
                Assert.That(math.all(Step(0, outside, gate) == outside), Is.False, "주인 팀은 지나감");
                Assert.That(math.all(Step(1, gate, map.CenterOf(9, 10)) == gate), Is.False, "성문 칸에 있던 적은 나갈 수 있음");
            }
            finally { grid.Dispose(); }
        }

        [Test]
        public void 방어_병력이_있으면_성문이_닫히고_없으면_열린다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var gate = EconomyRules.GateCells(field.Terrain, new float2(1, 1), BuildingCatalog.Fortress.Radius)[0];
            Run(field, 0.6f);
            Assert.That(field.GateOpen(fort), Is.True, "아무도 없으면 열림");
            Assert.That(field.Terrain.GateAt(gate.x, gate.y), Is.EqualTo(0));

            var defender = field.Spawn(UnitCatalog.Spearman, 0, new float2(1, 4));
            field.Stop(new[] { defender });
            Run(field, 0.6f);
            Assert.That(field.GateOpen(fort), Is.False, "방어 병력이 있으면 닫힘");
            Assert.That(field.Terrain.GateAt(gate.x, gate.y), Is.EqualTo(1), "0팀만 지나감");
        }

        [Test]
        public void 방어_병력이_없으면_안에_들어온_적이_시간이_지나_산성을_점령한다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            field.StartEconomy(1);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            Run(field, 0.2f);

            var raider = field.Spawn(UnitCatalog.Spearman, 1, new float2(1, 4));
            field.Stop(new[] { raider });
            Run(field, EconomyRules.CaptureSeconds / 2f);
            Assert.That(field.TeamOf(fort), Is.EqualTo(0));
            Assert.That(field.CaptureProgress(fort), Is.GreaterThan(0.3f));

            Run(field, EconomyRules.CaptureSeconds / 2f + 1f);
            Assert.That(field.TeamOf(fort), Is.EqualTo(1), "점령됨");
            Assert.That(field.FortressesCaptured, Is.EqualTo(1));
            Assert.That(field.BuildingOf(fort).Stock, Is.GreaterThan(0f), "창고 식량도 새 주인에게");
            Assert.That(field.GateOpen(fort), Is.False, "새 주인 병력이 안에 있어 닫힘");
            var gate = EconomyRules.GateCells(field.Terrain, new float2(1, 1), BuildingCatalog.Fortress.Radius)[0];
            Assert.That(field.Terrain.GateAt(gate.x, gate.y), Is.EqualTo(2), "1팀만 지나감");
        }

        [Test]
        public void 방어_병력이_돌아오면_점령이_멈춘다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var raider = field.Spawn(UnitCatalog.Worker, 1, new float2(1, 4));
            field.Stop(new[] { raider });
            Run(field, EconomyRules.CaptureSeconds / 2f);
            Assert.That(field.CaptureProgress(fort), Is.GreaterThan(0f));

            var defender = field.Spawn(UnitCatalog.Worker, 0, new float2(-6, 6));
            field.Stop(new[] { defender });
            Run(field, 0.6f);
            Assert.That(field.CaptureProgress(fort), Is.EqualTo(0f));
            Assert.That(field.TeamOf(fort), Is.EqualTo(0));
        }

        [Test]
        public void 경제가_있는_AI_는_가까운_높은_산에_산성을_짓고_병력을_남겨_지킨다()
        {
            // 들판 한가운데 동쪽 x 20~60m 에 산 (한가운데 40,1 근처 3단계)
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(60, 35, 79, 64, TerrainType.Mountain);
            for (int y = 35; y <= 64; y++)
                for (int x = 60; x <= 79; x++)
                    map.SetMountainLevel(x, y, math.length(map.CenterOf(x, y) - new float2(41, 1)) < 4f ? 3 : 2);
            using var field = new Battlefield(map);
            field.StartEconomy(0, food: 3000f, wood: 2000f, stone: 2000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-40, 20));
            var lookout = field.Spawn(UnitCatalog.Scout, 0, new float2(41, 1));   // 산을 탐색해 둔다
            field.Stop(new[] { lookout });
            for (int i = 0; i < 4; i++) field.Spawn(UnitCatalog.Worker, 0, new float2(-30, -6 + i * 2));
            var army = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < 16; i++) army.Add(field.Spawn(UnitCatalog.Spearman, 0, new float2(-30 + (i % 4) * 1.5f, 10 + (i / 4) * 1.5f)));
            field.Stop(army);
            Run(field, 0.2f);

            var ai = new TeamAi(field, 0);
            for (int s = 0; s < 200; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(ai.FortressesPlaced, Is.EqualTo(1));
            var fort = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.Fortress);
            Assert.That(field.BuildingOf(fort).Complete, Is.True);
            Assert.That(math.distance(field.PositionOf(fort), new float2(41, 1)), Is.LessThan(4f));
            float r = field.BuildingOf(fort).Radius;
            int inside = field.UnitsOf(0).Count(u => field.TypeOf(u)?.Id == UnitCatalog.Spearman.Id && math.distance(field.PositionOf(u), field.PositionOf(fort)) < r);
            Assert.That(inside, Is.GreaterThanOrEqualTo(TeamAi.FortressGarrison - 2), "목책 안에 지키는 병력");
            Assert.That(field.GateOpen(fort), Is.False, "지키는 병력이 있어 성문이 닫힘");
        }

        [Test]
        public void AI_는_성_안에_주둔_수만_남기고_나머지는_공격에_쓴다()   // 2026-12-25: 전에는 성 안에 선 본대가 통째로 묶였다
        {
            using var field = new Battlefield(Hill());
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(75, 0));   // 공격할 목표
            var army = Enumerable.Range(0, 25).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(-2f + i % 5 * 1.5f, -2f + i / 5 * 1.5f))).ToList();
            field.Stop(army);
            Run(field, 0.2f);
            float r = field.BuildingOf(fort).Radius - 1f;
            Assert.That(army.All(u => math.distance(field.PositionOf(u), field.PositionOf(fort)) <= r), Is.True, "모두 성 안에서 시작");

            new TeamAi(field, 0).Think();
            Assert.That(army.Count(u => field.OrderOf(u).Kind == OrderKind.None), Is.EqualTo(TeamAi.FortressGarrison), "지키는 병력");
            Assert.That(army.Count(u => field.OrderOf(u).Kind != OrderKind.None), Is.EqualTo(25 - TeamAi.FortressGarrison), "나머지는 공격");
        }

        [Test]
        public void AI_는_방어_병력_없는_적_산성에_들어가_점령한다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            var raiders = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < 10; i++) raiders.Add(field.Spawn(UnitCatalog.Spearman, 1, new float2(-4 + (i % 5) * 2f, -26 + (i / 5) * 2f)));
            field.Stop(raiders);
            var ai = new TeamAi(field, 1);
            for (int s = 0; s < 60 && field.TeamOf(fort) != 1; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.TeamOf(fort), Is.EqualTo(1), "점령");
            Assert.That(ai.CaptureUnitsSent, Is.GreaterThan(0));
            Assert.That(ai.KnownEnemyBuildings, Is.EqualTo(0), "우리 것이 된 산성은 적 건물 기억에서 지움");
        }
    }
}
