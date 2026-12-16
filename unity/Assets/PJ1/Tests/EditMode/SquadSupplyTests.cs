using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>부대 단위 운용 1차: 사령부 근처 부대로 자동 편입, 부대 식량, 산성 창고 충전 (docs/game-design.md 9장·6장).</summary>
    public class SquadSupplyTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>사령부(0,0)·병영(0,14) 이 있는 200m 들판.</summary>
        static (Battlefield Field, Entity Barracks) Home(float food = 1000f)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 14));
            return (field, barracks);
        }

        static void TrainAndWait(Battlefield field, Entity barracks, UnitType type, int count)
        {
            for (int i = 0; i < count; i++) Assert.That(field.Train(barracks, type), Is.EqualTo(TrainResult.Ok));
            Run(field, EconomyRules.UnitCost(type).Seconds * count + 2f);
        }

        [Test]
        public void 새_병력은_빈_부대에_들고_같은_부대로_모이며_제_몫_식량을_가져온다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            TrainAndWait(field, barracks, UnitCatalog.Spearman, 2);
            var squads = field.SquadsOf(0).Squads;
            Assert.That(squads[0].Count, Is.EqualTo(2), "첫 빈 부대(F1)로");
            Assert.That(squads[1].Count, Is.EqualTo(0));
            Assert.That(squads[0].Food, Is.EqualTo(2 * SquadRules.FoodPerMember).Within(0.01f));
        }

        [Test]
        public void 병영이_지정한_부대로_들어간다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            field.SetRallySquad(barracks, 3);
            TrainAndWait(field, barracks, UnitCatalog.Archer, 1);
            Assert.That(field.SquadsOf(0).Squads[3].Count, Is.EqualTo(1));
            Assert.That(field.SquadsOf(0).Squads[0].Count, Is.EqualTo(0));
        }

        [Test]
        public void 멀리_나간_부대로는_편입되지_않고_사령부_근처_부대로_간다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            var roster = field.SquadsOf(0);
            var away = field.Spawn(UnitCatalog.Swordsman, 0, new float2(80, 80));   // F1 부대는 멀리 나가 있다
            roster.EnlistNew(away, s => s.Index == 0);
            field.Stop(new[] { away });
            TrainAndWait(field, barracks, UnitCatalog.Swordsman, 1);
            Assert.That(roster.Squads[0].Count, Is.EqualTo(1), "멀리 있는 F1 은 안 받음");
            Assert.That(roster.Squads[1].Count, Is.EqualTo(1), "사령부 근처(빈) F2 로");
        }

        [Test]
        public void 받을_부대가_없으면_미지정으로_기다렸다가_부대가_돌아오면_편입된다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            var roster = field.SquadsOf(0);
            for (int i = 0; i < roster.Squads.Count; i++)   // 모든 부대를 멀리 내보냄
            {
                var u = field.Spawn(UnitCatalog.Swordsman, 0, new float2(80, -80 + i * 4));
                roster.EnlistNew(u, s => s.Index == i);
                field.Stop(new[] { u });
            }
            TrainAndWait(field, barracks, UnitCatalog.Spearman, 1);
            var waiting = roster.Unassigned.Where(u => field.TypeOf(u).Id == UnitCatalog.Spearman.Id).ToList();
            Assert.That(waiting.Count, Is.EqualTo(1), "미지정으로 대기");

            var f4 = roster.Squads[4].Units[0];
            field.IssueMove(new[] { f4 }, new float2(10, -10));   // F5 부대가 돌아옴
            Run(field, 40f);
            Assert.That(roster.SquadOf(waiting[0]), Is.EqualTo(4));
        }

        [Test]
        public void 보급_밖_부대는_부대_식량을_쓰고_다_떨어지면_굶주리며_돌아오면_팀_식량으로_채운다()
        {
            var (field, _) = Home(food: 1000f);
            using var __ = field;
            var roster = field.SquadsOf(0);
            var units = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(80 + i * 1.5f, 80))).ToList();
            foreach (var u in units) roster.EnlistNew(u, s => s.Index == 0);
            field.Stop(units);
            var squad = roster.Squads[0];
            float full = squad.Food;
            Assert.That(full, Is.EqualTo(4 * SquadRules.FoodPerMember).Within(0.01f));

            Run(field, 60f);
            Assert.That(squad.Food, Is.LessThan(full).And.GreaterThan(0f));
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(1000f).Within(0.01f), "팀 식량은 그대로");
            Assert.That(field.StrategyOf(units[0]).Starving, Is.False);

            Run(field, 300f);
            Assert.That(squad.Food, Is.EqualTo(0f));
            Assert.That(field.StrategyOf(units[0]).Starving, Is.True, "부대 식량이 떨어지면 굶주림");

            field.IssueMove(units, new float2(5, -10));   // 사령부 보급 범위로 돌아옴
            Run(field, 60f);
            Assert.That(squad.Food, Is.EqualTo(squad.FoodCapacity).Within(0.01f), "팀 식량으로 채움");
            Assert.That(field.EconomyOf(0).Food, Is.LessThan(1000f));
            Assert.That(field.StrategyOf(units[0]).Starving, Is.False);
        }

        static TerrainMap Hill()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(35, 35, 64, 64, TerrainType.Mountain);
            for (int y = 35; y <= 64; y++)
                for (int x = 35; x <= 64; x++)
                    map.SetMountainLevel(x, y, math.length(map.CenterOf(x, y) - new float2(1, 1)) < 4f ? 3 : 2);
            return map;
        }

        [Test]
        public void 산성_주변_부대는_산성_창고로_식량을_채우고_창고는_포위되지_않으면_팀_식량으로_찬다()
        {
            using var field = new Battlefield(Hill());
            field.StartEconomy(0, food: 1000f);
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 0, new float2(1, 1));
            Run(field, 30f);   // 초당 2 → 약 60
            float stock = field.BuildingOf(fort).Stock;
            Assert.That(stock, Is.GreaterThan(0f), "팀 식량에서 창고로");
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(1000f - stock).Within(0.5f));

            var roster = field.SquadsOf(0);
            var units = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(-3 + i * 2f, 4))).ToList();
            foreach (var u in units) roster.EnlistNew(u, s => s.Index == 0);
            field.Stop(units);
            var squad = roster.Squads[0];
            squad.SetFood(0f);
            float teamBefore = field.EconomyOf(0).Food;
            Run(field, 0.6f);
            Assert.That(squad.Food, Is.EqualTo(squad.FoodCapacity).Within(0.01f), "산성 창고로 채움");
            Assert.That(field.BuildingOf(fort).Stock, Is.LessThan(stock + 1.5f));

            // 포위: 목책 밖 가까이에 적이 있으면 창고가 더 차지 않는다
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(1, -20));
            field.Stop(new[] { enemy });
            Run(field, 0.6f);
            float sieged = field.BuildingOf(fort).Stock;
            Run(field, 5f);
            Assert.That(field.BuildingOf(fort).Stock, Is.LessThanOrEqualTo(sieged + 0.01f), "포위되면 창고 보급이 끊김 (주둔 부대가 쓰는 만큼 줄기만 함)");
        }
    }
}
