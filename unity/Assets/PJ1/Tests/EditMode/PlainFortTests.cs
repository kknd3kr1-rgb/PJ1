using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>평야 성채 (2026-12-17 사용자 결정, docs/game-design.md 6장): 들판 자리, 목책 안 밭, 밭 생산 +50%, 산성 규칙 재사용, 짓는 시간 1.5배.</summary>
    public class PlainFortTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>200m 들판, 가운데 정찰병으로 탐색, 자원 넉넉히.</summary>
        static Battlefield Open(TerrainMap map = null, float food = 5000f)
        {
            var field = new Battlefield(map ?? new TerrainMap(100, 100, 2f));
            var scout = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            field.Stop(new[] { scout });
            field.StartEconomy(0, food: food, wood: 5000f, stone: 5000f);
            Run(field, 0.2f);
            return field;
        }

        [Test]
        public void 수치는_산성과_같고_짓는_시간만_1_5배다()
        {
            var plain = BuildingCatalog.PlainFort;
            var mountain = BuildingCatalog.Fortress;
            Assert.That(plain.Cost.Food, Is.EqualTo(mountain.Cost.Food));
            Assert.That(plain.Cost.Wood, Is.EqualTo(mountain.Cost.Wood));
            Assert.That(plain.Cost.Stone, Is.EqualTo(mountain.Cost.Stone));
            Assert.That(plain.Radius, Is.EqualTo(mountain.Radius + 4f), "평야는 한 단계 크게 (14/18/22m)");
            Assert.That(EconomyRules.FortRadius(BuildingKind.PlainFort, 3), Is.EqualTo(22f));
            Assert.That(EconomyRules.FortRadius(BuildingKind.Fortress, 3), Is.EqualTo(18f));
            Assert.That(plain.GarrisonDamageTaken, Is.EqualTo(mountain.GarrisonDamageTaken));
            Assert.That(plain.BuildSeconds, Is.EqualTo(mountain.BuildSeconds * 1.5f).Within(1e-3f));
            Assert.That(EconomyRules.UpgradeSecondsOf(BuildingKind.PlainFort, 2), Is.EqualTo(EconomyRules.Fortress(2).UpgradeSeconds * 1.5f).Within(1e-3f));
            Assert.That(plain.MinMountainLevel, Is.EqualTo(0), "고지 조건 없음");
            Assert.That(EconomyRules.IsFort(BuildingKind.PlainFort) && EconomyRules.IsFort(BuildingKind.Fortress), Is.True);
        }

        [Test]
        public void 들판에_짓고_목책_둘레가_숲이나_산에_걸리면_못_짓는다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(60, 45, 70, 55, TerrainType.Forest);   // x 20~40m 숲
            map.Fill(45, 70, 55, 80, TerrainType.Mountain); // y 40~60m 산
            using var field = Open(map);

            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, float2.zero), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(12, 0)), Is.EqualTo(PlaceResult.BadTerrain), "목책 둘레가 숲");
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(0, 32)), Is.EqualTo(PlaceResult.BadTerrain), "목책 둘레가 산");
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(-80, -80)), Is.EqualTo(PlaceResult.Unexplored));
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(-95, 0)), Is.EqualTo(PlaceResult.BadTerrain), "맵 밖");
        }

        [Test]
        public void 밭은_통째로_목책_안이나_밖이면_되고_목책에_걸리면_안_된다()
        {
            using var field = Open();
            Assert.That(field.PlaceBuilding(0, BuildingKind.Farm, new float2(0, 5.2f), out _), Is.EqualTo(PlaceResult.Ok));   // 먼저 밭
            Assert.That(field.PlaceBuilding(0, BuildingKind.PlainFort, float2.zero, out var fort), Is.EqualTo(PlaceResult.Ok), "밭 둘레에 목책");

            // 목책 둘레(반경 14m)에 걸치는 밭은 안 됨, 완전히 밖·완전히 안은 됨 (1단계에 밭 여러 개)
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(14, 0)), Is.EqualTo(PlaceResult.Overlap));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(21, 0)), Is.EqualTo(PlaceResult.Ok));
            Assert.That(field.CanPlace(0, BuildingKind.Farm, new float2(4.5f, -2.6f)), Is.EqualTo(PlaceResult.Ok), "목책 안 둘째 밭 (1단계에 세 개까지)");

            // 이미 있는 밭에 목책이 걸리면 성채를 못 짓는다
            using var other = Open();
            other.PlaceBuilding(0, BuildingKind.Farm, new float2(13, 0), out _);
            Assert.That(other.CanPlace(0, BuildingKind.PlainFort, float2.zero), Is.EqualTo(PlaceResult.Overlap));

            // 산성은 예전처럼 원끼리 겹침 (성 안 건물 허용은 평야 성채만)
            Assert.That(field.CanPlace(0, BuildingKind.PlainFort, new float2(5, 0)), Is.EqualTo(PlaceResult.Overlap), "성채끼리는 원 겹침");
            Assert.That(field.BuildingOf(fort).Kind, Is.EqualTo(BuildingKind.PlainFort));
        }

        [Test]
        public void 완성된_성채_목책_안_밭은_생산이_50퍼센트_늘고_목책_안_아군은_피해가_준다()
        {
            using var field = Open(food: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, 60));   // 식량 보유량 500 (생산이 막히지 않게)
            var inner = field.SpawnBuilding(BuildingKind.Farm, 0, float2.zero);
            var outer = field.SpawnBuilding(BuildingKind.Farm, 0, new float2(30, 0));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero, complete: false);
            Assert.That(field.FarmInPlainFort(inner), Is.False, "짓는 중에는 보너스 없음");

            field.SpawnBuilding(BuildingKind.PlainFort, 0, new float2(-60, -60));   // 다른 곳 성채 (밭과 무관)
            var b = field.BuildingOf(fort);
            b.Progress = 1f;
            b.Complete = true;
            field.EntityManager.SetComponentData(fort, b);
            Run(field, 0.6f);
            Assert.That(field.FarmInPlainFort(inner), Is.True);
            Assert.That(field.FarmInPlainFort(outer), Is.False);

            // 생산량: 밭 2개 → 1 + 1.5 = 초당 2.5 (보유량 넉넉)
            var economy = field.EconomyOf(0);
            float before = economy.Produced;
            Run(field, 10f);
            Assert.That(economy.Produced - before, Is.EqualTo(10f * BuildingCatalog.Farm.FoodPerSecond * (1f + EconomyRules.PlainFortFarmBonus)).Within(0.6f));

            // 목책 안 아군 받는 피해 ×0.7 (산성 규칙 재사용), 고지 보정은 들판이라 없음
            var inside = field.Spawn(UnitCatalog.Swordsman, 0, new float2(6, 1));
            field.Stop(new[] { inside });
            Run(field, 0.6f);
            Assert.That(field.StrategyOf(inside).DamageTakenMultiplier, Is.EqualTo(BuildingCatalog.PlainFort.GarrisonDamageTaken).Within(1e-4f));
        }

        [Test]
        public void 목책이_길을_막고_증설은_산성보다_1_5배_오래_걸린다()
        {
            using var field = Open();
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var wall = field.Terrain.CellOf(math.normalize(new float2(1, 1)) * BuildingCatalog.PlainFort.Radius);   // 성문 사이
            Assert.That(field.Terrain.IsPassable(wall.x, wall.y), Is.False, "목책");
            Assert.That(EconomyRules.StockCapacityOf(field.BuildingOf(fort)), Is.EqualTo(EconomyRules.Fortress(1).Capacity));
            Assert.That(EconomyRules.GarrisonOf(field.BuildingOf(fort)), Is.EqualTo(EconomyRules.Fortress(1).Garrison));

            Assert.That(field.Upgrade(fort), Is.EqualTo(PlaceResult.Ok));
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(3, 0));
            field.Stop(new[] { worker });
            Run(field, EconomyRules.Fortress(2).UpgradeSeconds + 1f);
            Assert.That(field.BuildingOf(fort).Level, Is.EqualTo(1), "산성 증설 시간으로는 아직");
            Run(field, EconomyRules.Fortress(2).UpgradeSeconds * 0.5f + 1f);
            Assert.That(field.BuildingOf(fort).Level, Is.EqualTo(2));
            Assert.That(field.BuildingOf(fort).Radius, Is.EqualTo(EconomyRules.FortRadius(BuildingKind.PlainFort, 2)));
        }

        [Test]
        public void 경제가_있는_AI_는_완성된_밭을_둘러_평야_성채를_짓고_병력을_남겨_지킨다()
        {
            // 들판 (산 없음 → 산성 자리 없음), 본진 서쪽, 동쪽에 완성된 밭 3개
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 3000f, wood: 2000f, stone: 2000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-40, 20));
            var farms = new[] { new float2(20, -5), new float2(20, 5), new float2(28, 0) }
                .Select(p => field.SpawnBuilding(BuildingKind.Farm, 0, p)).ToList();
            var lookout = field.Spawn(UnitCatalog.Scout, 0, new float2(24, 0));   // 밭 둘레를 탐색해 둔다
            field.Stop(new[] { lookout });
            for (int i = 0; i < 4; i++) field.Spawn(UnitCatalog.Worker, 0, new float2(10, -20 + i * 2));
            var army = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < 16; i++) army.Add(field.Spawn(UnitCatalog.Spearman, 0, new float2(-10 + (i % 4) * 1.5f, 20 + (i / 4) * 1.5f)));
            field.Stop(army);
            Run(field, 0.2f);

            var ai = new TeamAi(field, 0);
            Entity fort = Entity.Null;
            for (int s = 0; s < 450; s++)
            {
                Run(field, 1f);
                ai.Think();
                if (fort == Entity.Null) fort = field.BuildingsOf(0).FirstOrDefault(b => field.BuildingOf(b).Kind == BuildingKind.PlainFort);
                else if (field.BuildingOf(fort).Complete && s % 10 == 0
                         && field.UnitsOf(0).Count(u => field.TypeOf(u)?.Id == UnitCatalog.Spearman.Id
                                                        && math.distance(field.PositionOf(u), field.PositionOf(fort)) < field.BuildingOf(fort).Radius) >= TeamAi.FortressGarrison - 2)
                    break;
            }
            Assert.That(ai.PlainFortsPlaced, Is.EqualTo(1));
            Assert.That(ai.FortressesPlaced, Is.EqualTo(0), "산이 없어 산성은 없음");
            Assert.That(fort, Is.Not.EqualTo(Entity.Null));
            Assert.That(field.BuildingOf(fort).Complete, Is.True);
            Assert.That(farms.Count(f => field.FarmInPlainFort(f)), Is.EqualTo(3), "밭 3개를 모두 목책 안에 둘러쌈");
            float r = field.BuildingOf(fort).Radius;
            int inside = field.UnitsOf(0).Count(u => field.TypeOf(u)?.Id == UnitCatalog.Spearman.Id && math.distance(field.PositionOf(u), field.PositionOf(fort)) < r);
            Assert.That(inside, Is.GreaterThanOrEqualTo(TeamAi.FortressGarrison - 2), "목책 안에 지키는 병력");
            Assert.That(field.GateOpen(fort), Is.False, "지키는 병력이 있어 성문이 닫힘");
        }

        [Test]
        public void AI_는_밭이_모자라면_평야_성채를_짓지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 3000f, wood: 2000f, stone: 2000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-40, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-40, 20));
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(20, 0));   // 완성된 밭 1개뿐
            field.Spawn(UnitCatalog.Worker, 0, new float2(10, -20));
            Run(field, 0.2f);
            var ai = new TeamAi(field, 0);
            Run(field, 1f);
            ai.Think();
            Assert.That(ai.PlainFortsPlaced, Is.EqualTo(0));
        }

        /// <summary>수비병이 안에 있어 성문이 닫힌 평야 성채를 20초 동안 치게 하고 (남은 체력 비율, 성이 서 있는 동안 공격 쪽이 안에 들어간 적이 있는지) 를 돌려준다.</summary>
        static (float Left, bool Entered) Siege(System.Func<Battlefield, System.Collections.Generic.List<Entity>> attackers)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            field.SpawnSupplyCart(0, float2.zero);   // 싸우지 않는 우리 편: 성문만 닫아 둔다
            Run(field, 1f);
            Assert.That(field.GateOpen(fort), Is.False, "성문이 닫힘");
            var units = attackers(field);
            field.IssueAttack(units, fort);
            float full = field.HealthOf(fort);
            bool entered = false;
            ScoutHelpers.Run(field, 20f, () => entered |= field.IsBuilding(fort) && units.Any(u => field.IsAlive(u) && math.length(field.PositionOf(u)) < BuildingCatalog.PlainFort.Radius - 2f));
            return (field.IsBuilding(fort) ? field.HealthOf(fort) / full : 0f, entered);
        }

        [Test]
        public void 검병은_성문이_닫힌_성채의_목책을_밖에서_친다()
        {
            var (left, entered) = Siege(f => Enumerable.Range(0, 10).Select(i => f.Spawn(UnitCatalog.Swordsman, 1, new float2(i * 1.2f - 6f, -26f))).ToList());
            Assert.That(left, Is.LessThan(0.98f).And.GreaterThan(0f), "목책을 쳐서 체력이 준다");
            Assert.That(entered, Is.False, "성문은 그대로 닫혀 있다");
        }

        [Test]
        public void 충차는_성문이_닫힌_성채의_목책을_밖에서_친다()
        {
            // 성문 정면과 목책 모서리 쪽, 두 방향에서
            foreach (var at in new[] { new float2(0, -26f), new float2(-19f, -19f) })
            {
                var (left, entered) = Siege(f => new System.Collections.Generic.List<Entity> { f.SpawnSiege(SiegeKind.Ram, 1, at) });
                float fiveHits = 5 * SiegeRules.Ram.Damage * SiegeRules.BuildingMultiplier / BuildingCatalog.PlainFort.MaxHp;
                Assert.That(left, Is.LessThan(1f - fiveHits), $"{at} 에서 온 충차가 다섯 번 넘게 친다");
                Assert.That(entered, Is.False);
            }
        }

        /// <summary>궁병 10기가 안에서 지키는 평야 성채 앞에 검병 20기를 세운다.</summary>
        static (Battlefield Field, Entity Fort, System.Collections.Generic.List<Entity> Guards, System.Collections.Generic.List<Entity> Men) Defended()
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var guards = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Archer, 0, new float2(i * 1.2f - 5f, -7f))).ToList();
            var men = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Swordsman, 1, new float2(i % 10 * 1.2f - 6f, -26f - i / 10 * 1.5f))).ToList();
            Run(field, 0.1f);
            return (field, fort, guards, men);
        }

        [Test]
        public void 공격_이동한_검병은_안의_궁병_대신_목책을_친다()
        {
            var (field, fort, _, men) = Defended();
            using var f = field;
            float full = field.HealthOf(fort);
            field.IssueAttackMove(men, float2.zero);
            Run(field, 15f);
            Assert.That(field.IsBuilding(fort) ? field.HealthOf(fort) : 0f, Is.LessThan(full * 0.98f), "안의 궁병만 노리면 전혀 줄지 않는다");
        }

        [Test]
        public void 직접_찍은_성_안의_적은_성으로_바꾸지_않는다()
        {
            var (field, _, guards, men) = Defended();
            using var f = field;
            field.IssueAttack(men, guards[0]);
            Run(field, 1f);
            foreach (var u in men.Where(field.IsAlive)) Assert.That(field.TargetOf(u), Is.EqualTo(guards[0]));
        }

        [Test]
        public void AI_는_방어_병력_없는_적_평야_성채에_들어가_점령한다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0);
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, new float2(1, 1));
            var raiders = new System.Collections.Generic.List<Entity>();
            for (int i = 0; i < 10; i++) raiders.Add(field.Spawn(UnitCatalog.Spearman, 1, new float2(-4 + (i % 5) * 2f, -30 + (i / 5) * 2f)));
            field.Stop(raiders);
            var ai = new TeamAi(field, 1);
            for (int s = 0; s < 60 && field.TeamOf(fort) != 1; s++)
            {
                Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.TeamOf(fort), Is.EqualTo(1), "점령");
            Assert.That(ai.CaptureUnitsSent, Is.GreaterThan(0));
        }
    }
}
