using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>부대 단위 운용 1차: 부대 위치와 상관없이 자동 편입, 부대 식량, 산성 창고 충전 (docs/game-design.md 9장·6장).</summary>
    public class SquadSupplyTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>사령부(0,0)·병영(0,14) 이 있는 들판 (cells × 2m, 기본 200m).</summary>
        static (Battlefield Field, Entity Barracks) Home(float food = 1000f, int cells = 100)
        {
            var field = new Battlefield(new TerrainMap(cells, cells, 2f));
            field.StartEconomy(0, food, wood: 1000f, stone: 1000f);   // 묶음 생산(4기) 값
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
            Assert.That(squads[0].Count, Is.EqualTo(2 * EconomyRules.BatchSize), "첫 빈 부대(F1)로 (묶음 2번 = 8기)");
            Assert.That(squads[1].Count, Is.EqualTo(0));
            Assert.That(squads[0].Food, Is.EqualTo(2 * EconomyRules.BatchSize * SquadRules.FoodPerMember).Within(0.01f));
        }

        [Test]
        public void 병영이_지정한_부대로_들어간다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            field.SetRallySquad(barracks, 3);
            TrainAndWait(field, barracks, UnitCatalog.Archer, 1);
            Assert.That(field.SquadsOf(0).Squads[3].Count, Is.EqualTo(EconomyRules.BatchSize));
            Assert.That(field.SquadsOf(0).Squads[0].Count, Is.EqualTo(0));
        }

        /// <summary>F1 부대 (검병 n 기)를 at 근처에 세운다.</summary>
        static Entity[] Squad(Battlefield field, int index, float2 at, int n)
        {
            var units = Enumerable.Range(0, n).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i * 1.5f, 0f))).ToArray();
            foreach (var u in units) field.SquadsOf(0).EnlistNew(u, s => s.Index == index);
            field.Stop(units);
            return units;
        }

        [Test]
        public void 멀리_나간_부대에도_편입되어_걸어가_합류한다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            var squad = field.SquadsOf(0).Squads[0];
            var front = Squad(field, 0, new float2(70, 70), 4);
            TrainAndWait(field, barracks, UnitCatalog.Swordsman, 1);
            Assert.That(squad.Count, Is.EqualTo(4 + EconomyRules.BatchSize), "멀리 있는 F1 이 받음");
            var recruits = squad.Units.Skip(4).ToList();
            Assert.That(recruits.All(field.IsJoining), Is.True, "가는 중");
            Assert.That(math.distance(field.SquadCenter(squad).Value, new float2(72, 70)), Is.LessThan(3f), "부대 중심은 먼저 있던 부대원 자리");

            Run(field, 90f);
            Assert.That(recruits.Any(field.IsJoining), Is.False, "합류를 마침");
            foreach (var u in recruits)
                Assert.That(math.distance(field.PositionOf(u), new float2(72, 70)), Is.LessThan(SquadRules.JoinRadius + 3f));
            foreach (var u in front) Assert.That(math.distance(field.PositionOf(u), new float2(72, 70)), Is.LessThan(8f), "앞 부대는 자리를 지킴");
        }

        [Test]
        public void 부대_명령은_모인_부대원만_받고_합류한_병력은_닿은_뒤_따른다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            var squad = field.SquadsOf(0).Squads[0];
            var front = Squad(field, 0, new float2(60, 0), 4);
            TrainAndWait(field, barracks, UnitCatalog.Swordsman, 1);
            var recruit = squad.Units[4];
            field.IssueMoveKeepingFormation(0, squad.Units.ToList(), new float2(60, 60));
            Assert.That(front.All(u => field.OrderOf(u).Kind == OrderKind.Move), Is.True);
            Assert.That(field.IsJoining(recruit), Is.True, "새 병력은 계속 부대로 감");
            Assert.That(math.distance(field.OrderOf(front[0]).Slot, new float2(60, 60)), Is.LessThan(6f));

            Run(field, 120f);
            Assert.That(field.IsJoining(recruit), Is.False);
            Assert.That(math.distance(field.PositionOf(recruit), new float2(60, 60)), Is.LessThan(SquadRules.JoinRadius + 3f), "옮겨 간 부대를 따라가 합류");
        }

        [Test]
        public void 닿은_병력은_부대의_지금_명령을_이어받는다()
        {
            var (field, _) = Home();
            using var __ = field;
            var squad = field.SquadsOf(0).Squads[0];
            Squad(field, 0, new float2(-60, -40), 4);
            var late = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, -46));   // 부대 가까이에서 기다리던 병력
            field.IssueAttackMove(squad.Units.ToList(), new float2(60, -40));
            Run(field, 1f);
            Assert.That(field.SquadsOf(0).SquadOf(late), Is.EqualTo(0));
            Assert.That(field.IsJoining(late), Is.False);
            var order = field.OrderOf(late);
            Assert.That(order.Kind, Is.EqualTo(OrderKind.AttackMove));
            Assert.That(math.distance(order.Slot, new float2(60, -40)), Is.LessThan(SquadRules.JoinRadius + 3f));
        }

        /// <summary>
        /// 새 병력이 (0,-80) 부대로 가는 발자취와, 가는 동안 적과 가장 가까웠던 거리. enemy 면 길 옆 13m 줄을 따라 적이 마주 지나간다
        /// (이동 명령이라 덤비지 않고, 앞 부대의 시야에는 들지 않는다).
        /// </summary>
        static (List<float2> Path, float Closest) JoinPath(bool enemy)
        {
            var (field, barracks) = Home();
            using var _ = field;
            var squad = field.SquadsOf(0).Squads[0];
            Squad(field, 0, new float2(0, -80), 4);
            TrainAndWait(field, barracks, UnitCatalog.Swordsman, 1);
            var recruits = squad.Units.Skip(4).ToList();
            var foe = enemy ? field.Spawn(UnitCatalog.Hammerman, 1, new float2(13, -50)) : Entity.Null;
            if (enemy) field.IssueMove(new[] { foe }, new float2(13, 95));
            var path = new List<float2>();
            float closest = float.MaxValue;
            for (int i = 0; i < 60 * 60 && recruits.Any(field.IsJoining); i++)
            {
                field.Tick();
                foreach (var u in recruits)
                {
                    path.Add(field.PositionOf(u));
                    if (enemy) closest = math.min(closest, math.distance(field.PositionOf(u), field.PositionOf(foe)));
                }
            }
            Assert.That(recruits.Any(field.IsJoining), Is.False, "부대에 닿음");
            return (path, closest);
        }

        [Test]
        public void 합류하는_길에_닿지_않는_적은_쫓지_않는다()
        {
            var (calm, _) = JoinPath(enemy: false);
            var (passed, closest) = JoinPath(enemy: true);
            Assert.That(closest, Is.LessThan(UnitCatalog.Swordsman.Stats.SightRange), "적이 시야 안을 지나감");
            Assert.That(passed.Count, Is.EqualTo(calm.Count), "적이 없을 때와 같은 때에 닿음");
            float off = 0f;
            for (int i = 0; i < calm.Count; i++) off = math.max(off, math.distance(calm[i], passed[i]));
            Assert.That(off, Is.LessThan(0.5f), "적이 없을 때와 같은 길로 감");
        }

        [Test]
        public void 부대가_모두_가득_차면_미지정으로_기다렸다가_자리가_나면_편입된다()
        {
            var (field, barracks) = Home(food: 20000f);
            using var _ = field;
            var roster = field.SquadsOf(0);
            for (int i = 0; i < roster.Squads.Count; i++)   // 창병 자리가 없는 프리셋으로 모든 부대를 막는다
                roster.SetPreset(i, SquadPreset.Of(new SquadSlot("swordsman", 100)));
            TrainAndWait(field, barracks, UnitCatalog.Spearman, 1);
            var waiting = roster.Unassigned.ToList();
            Assert.That(waiting.Count, Is.EqualTo(EconomyRules.BatchSize), "미지정으로 대기");

            Squad(field, 4, new float2(70, 70), 1);
            roster.SetPreset(4, SquadPreset.Of(new SquadSlot("swordsman", 100), new SquadSlot("spearman", 100)));   // 멀리 있는 F5 에 자리가 남
            Run(field, 1f);
            foreach (var u in waiting)
            {
                Assert.That(roster.SquadOf(u), Is.EqualTo(4));
                Assert.That(field.IsJoining(u), Is.True, "멀리 있는 부대로 걸어감");
                Assert.That(field.OrderOf(u).Kind, Is.EqualTo(OrderKind.AttackMove));
            }
        }

        [Test]
        public void AI_의_앞_부대는_새_병력이_오는_중이어도_공격_명령을_받는다()
        {
            var (field, barracks) = Home();
            using var _ = field;
            var squad = field.SquadsOf(0).Squads[0];
            var front = Squad(field, 0, new float2(60, 60), 4);
            var recruits = Enumerable.Range(0, TeamAi.AttackArmySize - 4).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-12 + i * 1.5f, 24))).ToList();
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(90, -60));
            Run(field, 1f);
            Assert.That(recruits.All(field.IsJoining), Is.True, "기다리던 병력이 앞 부대로 감 (가는 병력이 더 많음)");

            new TeamAi(field, 0).Think();
            Assert.That(front.All(u => field.OrderOf(u).Kind == OrderKind.AttackMove), Is.True, "앞 부대가 묶이지 않음");
            Assert.That(recruits.All(field.IsJoining), Is.True, "가는 병력은 계속 부대로 감");
        }

        [Test]
        public void 보급_밖_부대는_부대_식량을_쓰고_다_떨어지면_굶주리며_돌아오면_팀_식량으로_채운다()
        {
            const float teamFood = SupplyCartRules.KeepFood;   // 본진 몫뿐이라 보급 수레가 나오지 않는다
            var (field, _) = Home(teamFood);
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
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(teamFood).Within(0.01f), "팀 식량은 그대로");
            Assert.That(field.StrategyOf(units[0]).Starving, Is.False);

            Run(field, 300f);
            Assert.That(squad.Food, Is.EqualTo(0f));
            Assert.That(field.StrategyOf(units[0]).Starving, Is.True, "부대 식량이 떨어지면 굶주림");

            field.IssueMove(units, new float2(5, -10));   // 사령부 보급 범위로 돌아옴
            Run(field, 60f);
            Assert.That(squad.Food, Is.EqualTo(squad.FoodCapacity).Within(0.01f), "팀 식량으로 채움");
            Assert.That(field.EconomyOf(0).Food, Is.LessThan(teamFood));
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

        [Test]
        public void AI_는_대기_부대를_부대째로_한_번에_보내고_대부분_바쁜_부대는_건드리지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(200, 200, 2f));
            var roster = field.SquadsOf(0);
            var ready = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150 + i * 2f, 0))).ToList();
            var busy = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150 + i * 2f, -100))).ToList();
            foreach (var u in ready) roster.EnlistNew(u, s => s.Index == 0);
            foreach (var u in busy) roster.EnlistNew(u, s => s.Index == 1);
            field.IssueMove(new[] { ready[0] }, new float2(-150, 60));            // F1: 1기만 바쁨 → 부대째 대기
            field.IssueMove(busy.Take(3).ToList(), new float2(-150, -160));     // F2: 3기가 바쁨 → 건드리지 않음
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(150, 0));

            var ai = new TeamAi(field, 0);
            ai.Think();

            Assert.That(ai.OrdersIssued, Is.EqualTo(1), "부대마다 한 번");
            Assert.That(ai.UnitsOrdered, Is.EqualTo(4), "F1 전체 (바쁘던 1기 포함)");
            foreach (var u in ready) Assert.That(ScoutHelpers.MoveTarget(field, u).Value.x, Is.GreaterThan(100));
            Assert.That(TeamAi.IsIdle(field, busy[3]), Is.True, "F2 의 대기 1기는 혼자 가지 않음");
        }

        [Test]
        public void AI_는_사령부_근처에서_편입을_기다리는_미지정_병력을_보내지_않는다()
        {
            var (field, _) = Home(cells: 200);   // 적이 본진 방어 거리(150m) 밖에 서도록 넓은 맵
            using var __ = field;
            var roster = field.SquadsOf(0);
            for (int i = 0; i < roster.Squads.Count; i++)   // 모든 부대가 멀리 나가 싸우는 중
            {
                var u = field.Spawn(UnitCatalog.Swordsman, 0, new float2(80, -80 + i * 4));
                roster.EnlistNew(u, s => s.Index == i);
                field.IssueMove(new[] { u }, new float2(90, -80 + i * 4));
            }
            var waiting = field.Spawn(UnitCatalog.Spearman, 0, new float2(5, -10));
            var foe = field.Spawn(UnitCatalog.Swordsman, 1, new float2(150, 150));
            Assert.That(math.length(field.PositionOf(foe)), Is.GreaterThan(TeamAi.HomeDefendRadius));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(TeamAi.IsIdle(field, waiting), Is.True);
        }
    }
}
