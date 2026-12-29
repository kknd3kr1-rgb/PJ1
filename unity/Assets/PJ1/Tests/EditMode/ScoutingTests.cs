using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>정찰·AI 테스트 공용 도우미.</summary>
    static class ScoutHelpers
    {
        public const float Dt = SimTime.TickSeconds;

        public static void Run(Battlefield field, float seconds, Action each = null)
        {
            int ticks = (int)(seconds * 60);
            for (int i = 0; i < ticks; i++)
            {
                each?.Invoke();
                field.Tick();
            }
        }

        /// <summary>이동·공격 이동 목표 (core 의 MoveTarget). 명령이 없으면 null.</summary>
        public static float2? MoveTarget(Battlefield field, Entity unit)
        {
            var order = field.OrderOf(unit);
            return order.Kind != OrderKind.None ? order.Slot : (float2?)null;
        }

        public static bool AutoExplore(Battlefield field, Entity unit) => field.StrategyOf(unit).AutoExplore;

        public static List<Entity> Army(Battlefield field, byte team, float2 at, int count = TeamAi.RecallArmySize)
        {
            var list = new List<Entity>();
            for (int i = 0; i < count; i++)
                list.Add(field.Spawn(UnitCatalog.Swordsman, team, at + new float2(i % 5 * 1.5f, i / 5 * 1.5f)));
            return list;
        }
    }

    /// <summary>정찰대 (보병 정찰병·기병 정찰대) 규칙 (core ScoutTests).</summary>
    public class ScoutTests
    {
        static IEnumerable<UnitStats> Of(UnitClass c) => UnitCatalog.All.Select(t => t.Stats).Where(s => s.Class == c);

        [Test]
        public void 정찰병은_보병_중_가장_빠르고_어떤_기병보다도_느리다()
        {
            float scout = UnitCatalog.Scout.Stats.MoveSpeed;
            foreach (var s in Of(UnitClass.Infantry).Where(s => !s.IsScout)) Assert.That(scout, Is.GreaterThan(s.MoveSpeed));
            foreach (var s in Of(UnitClass.Cavalry)) Assert.That(scout, Is.LessThan(s.MoveSpeed));
        }

        [Test]
        public void 기병_정찰대는_모든_병종_중_가장_빠르다()
        {
            foreach (var t in UnitCatalog.All.Where(t => t.Id != UnitCatalog.ScoutCavalry.Id))
                Assert.That(UnitCatalog.ScoutCavalry.Stats.MoveSpeed, Is.GreaterThan(t.Stats.MoveSpeed), t.Key);
        }

        [Test]
        public void 정찰대의_시야가_가장_넓다()
        {
            float bestOther = UnitCatalog.All.Where(t => !t.Stats.IsScout).Max(t => t.Stats.SightRange);
            Assert.That(UnitCatalog.Scout.Stats.SightRange, Is.GreaterThan(bestOther));
            Assert.That(UnitCatalog.ScoutCavalry.Stats.SightRange, Is.GreaterThan(UnitCatalog.Scout.Stats.SightRange));
        }

        [Test]
        public void 정찰병은_숲에서_일반_보병보다_덜_느려진다()
        {
            float Crossed(UnitType type)
            {
                using var field = new Battlefield(new TerrainMap(40, 40, 2f, TerrainType.Forest));
                var u = field.Spawn(type, 0, new float2(-20, 0));
                field.IssueMove(new[] { u }, new float2(20, 0));
                for (int i = 0; i < 60; i++) field.Tick();
                return field.PositionOf(u).x + 20;
            }
            float scout = Crossed(UnitCatalog.Scout), dagger = Crossed(UnitCatalog.Dagger);
            Assert.That(scout, Is.EqualTo(UnitCatalog.Scout.Stats.MoveSpeed * 0.85f).Within(0.05f));
            float daggerExpected = UnitCatalog.Dagger.Stats.MoveSpeed * TerrainTable.Of(TerrainType.Forest).InfantrySpeed;
            Assert.That(dagger, Is.EqualTo(daggerExpected).Within(0.05f));
        }

        [Test]
        public void 정찰대는_가까운_일반_병사보다_적_정찰대를_먼저_노린다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, float2.zero);
            var nearSoldier = field.Spawn(UnitCatalog.Swordsman, 1, new float2(5, 0));
            var farScout = field.Spawn(UnitCatalog.Scout, 1, new float2(-20, 0));
            field.Tick();
            Assert.That(field.TargetOf(scout), Is.EqualTo(farScout));
            Assert.That(field.TargetOf(scout), Is.Not.EqualTo(nearSoldier));
        }
    }

    /// <summary>팀 AI (core TeamAiTests).</summary>
    public class TeamAiTests
    {
        static Battlefield Field() => new Battlefield(new TerrainMap(200, 200, 2f));

        [Test]
        public void 흩어진_대기_유닛을_한_명령으로_가장_가까운_적_무리에_보낸다()
        {
            using var field = Field();
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150, -150));
            var b = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150, 150));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(120, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(124, 0));

            var ai = new TeamAi(field, 0);
            ai.Think();

            Assert.That(ai.OrdersIssued, Is.EqualTo(1));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(2));
            Assert.That(TeamAi.IsIdle(field, a), Is.False);
            Assert.That(TeamAi.IsIdle(field, b), Is.False);
            Assert.That(ScoutHelpers.MoveTarget(field, a).Value.x, Is.GreaterThan(100));
            Assert.That(ScoutHelpers.MoveTarget(field, b).Value.x, Is.GreaterThan(100));
        }

        [Test]
        public void 무리마다_더_가까운_적을_노린다()
        {
            using var field = Field();
            var left = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150, 0));
            var right = field.Spawn(UnitCatalog.Swordsman, 0, new float2(150, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(-150, 120));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(150, 120));

            var ai = new TeamAi(field, 0);
            ai.Think();

            Assert.That(ai.OrdersIssued, Is.EqualTo(2));
            Assert.That(ScoutHelpers.MoveTarget(field, left).Value.x, Is.LessThan(0));
            Assert.That(ScoutHelpers.MoveTarget(field, right).Value.x, Is.GreaterThan(0));
        }

        [Test]
        public void 명령을_수행_중인_유닛과_적이_없을_때는_건드리지_않는다()
        {
            using var field = Field();
            var busy = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150, 0));
            field.IssueMove(new[] { busy }, new float2(-150, -100));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.OrdersIssued, Is.EqualTo(0));   // 적이 없음

            field.Spawn(UnitCatalog.Swordsman, 1, new float2(150, 0));
            ai.Think();
            Assert.That(ai.OrdersIssued, Is.EqualTo(0));   // 유일한 아군은 이동 중
            Assert.That(ScoutHelpers.MoveTarget(field, busy), Is.EqualTo((float2?)new float2(-150, -100)));
        }

        [Test]
        public void AI_끼리_싸우면_시간_안에_한_팀이_남는다()
        {
            using var field = Field();
            for (int i = 0; i < 20; i++)
            {
                field.Spawn(UnitCatalog.Swordsman, 0, new float2(-150 + i % 5 * 2, -150 + i / 5 * 2));
                field.Spawn(UnitCatalog.Swordsman, 1, new float2(150 - i % 5 * 2, 150 - i / 5 * 2));
            }
            var ais = new[] { new TeamAi(field, 0), new TeamAi(field, 1) };
            for (int tick = 0; tick < 60 * 180 && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; tick++)
            {
                foreach (var ai in ais) ai.Update(ScoutHelpers.Dt);
                field.Tick();
            }
            Assert.That(field.CountAlive(0) == 0 || field.CountAlive(1) == 0, Is.True,
                $"남은 수 {field.CountAlive(0)} 대 {field.CountAlive(1)}");
            foreach (var ai in ais) Assert.That(ai.OrdersIssued, Is.GreaterThan(0));
        }

        [Test]
        public void 주기마다_한_번만_판단한다()
        {
            using var field = Field();
            field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            var ai = new TeamAi(field, 0, interval: 5f);
            for (int i = 0; i < 60 * 11; i++) ai.Update(ScoutHelpers.Dt);   // 처음 0.5초 + 5초마다 → 0.5, 5.5, 10.5
            Assert.That(ai.Thinks, Is.EqualTo(3));
        }
    }

    /// <summary>정찰대 자동 탐색 (core ScoutExplorerTests + 미탐색 우선·적 본대 회피).</summary>
    public class ScoutExplorerTests
    {
        // 120m × 120m 열린 맵 → 32m 구역 4×4 = 16개
        static Battlefield OpenField() => new Battlefield(new TerrainMap(60, 60, 2f));

        static void Run(Battlefield field, ScoutExplorer explorer, float seconds, TeamAi ai = null)
            => ScoutHelpers.Run(field, seconds, () =>
            {
                explorer.Update(ScoutHelpers.Dt);
                ai?.Update(ScoutHelpers.Dt);
            });

        [Test]
        public void 자동_탐색_정찰병은_시간이_지나면_맵의_모든_구역을_들른다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-50, -50));
            field.SetAutoExplore(scout, true);

            Run(field, explorer, 150);

            Assert.That(explorer.VisitedRegions, Is.EqualTo(explorer.RegionCount));
            Assert.That(explorer.Trips, Is.GreaterThanOrEqualTo(3));
            Assert.That(field.MotionOf(scout).DistanceTravelled, Is.GreaterThan(150f));
        }

        [Test]
        public void 정찰대가_아니거나_스킬이_꺼져_있으면_움직이지_않는다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            field.SetAutoExplore(sword, true);   // 정찰대가 아니므로 무시
            var idleScout = field.Spawn(UnitCatalog.Scout, 0, new float2(10, 0));

            Run(field, explorer, 5);

            Assert.That(explorer.Trips, Is.EqualTo(0));
            Assert.That(field.MotionOf(sword).DistanceTravelled, Is.EqualTo(0f).Within(0.5f));
            Assert.That(field.MotionOf(idleScout).DistanceTravelled, Is.EqualTo(0f).Within(0.5f));
        }

        [Test]
        public void 여러_정찰대는_서로_다른_구역으로_흩어진다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scouts = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(i * 1.5f, 0))).ToList();
            foreach (var s in scouts) field.SetAutoExplore(s, true);

            Run(field, explorer, 1);

            var targets = scouts.Select(s => explorer.TargetOf(s)).ToList();
            foreach (var t in targets) Assert.That(t.HasValue, Is.True);
            Assert.That(targets.Select(t => t.Value).Distinct().Count(), Is.EqualTo(3));
        }

        [Test]
        public void 한꺼번에_많이_켜도_판단마다_몇_기씩만_출발한다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scouts = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Scout, 0, new float2(i * 1.2f - 6, 0))).ToList();
            foreach (var s in scouts) field.SetAutoExplore(s, true);

            explorer.Update(0.01f);   // 첫 판단
            Assert.That(explorer.Trips, Is.EqualTo(ScoutExplorer.MaxDispatchPerThink));

            Run(field, explorer, 2);   // 판단 4번 더 → 모두 출발
            Assert.That(scouts.Count(s => explorer.TargetOf(s).HasValue), Is.EqualTo(10));
        }

        [Test]
        public void 스킬을_끄면_새_탐색_이동을_받지_않는다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-50, -50));
            field.SetAutoExplore(scout, true);
            Run(field, explorer, 1);
            Assert.That(explorer.Trips, Is.EqualTo(1));

            field.SetAutoExplore(scout, false);
            field.Stop(new[] { scout });
            Run(field, explorer, 20);

            Assert.That(explorer.Trips, Is.EqualTo(1));
            Assert.That(explorer.TargetOf(scout).HasValue, Is.False);
        }

        [Test]
        public void 적_정찰대가_쫓아오면_돌아서서_맞서_싸운다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(-50, -50));
            field.SetAutoExplore(scout, true);
            Run(field, explorer, 1);   // 탐색 출발
            var chaser = field.Spawn(UnitCatalog.ScoutCavalry, 1, field.PositionOf(scout) - new float2(6, 0));
            field.IssueAttack(new[] { chaser }, scout);

            Run(field, explorer, 1);

            Assert.That(field.TargetOf(scout), Is.EqualTo(chaser));
            Assert.That(explorer.Duels, Is.EqualTo(1));
        }

        [Test]
        public void 팀_AI_는_자동_탐색_정찰대에게_공격_명령을_내리지_않는다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var ai = new TeamAi(field, 0);
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-50, -50));
            field.SetAutoExplore(scout, true);
            ScoutHelpers.Army(field, 0, new float2(-55, -45));   // 본대가 있어야 AI 가 정찰을 계속시킨다
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(55, 55));

            Run(field, explorer, 12, ai);

            Assert.That(ScoutHelpers.AutoExplore(field, scout), Is.True);
            Assert.That(TeamAi.IsIdle(field, scout), Is.False);
            Assert.That(ai.UnitsOrdered, Is.EqualTo(TeamAi.RecallArmySize));   // 본대만
        }

        [Test]
        public void 자동_탐색은_적_본대가_보이는_구역을_피한다()
        {
            using var field = OpenField();
            var explorer = new ScoutExplorer(field, 0);
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(-45, -45));
            field.SetAutoExplore(scout, true);
            var enemies = Enumerable.Range(0, ScoutExplorer.DangerUnits)
                .Select(i => field.Spawn(UnitCatalog.Spearman, 1, new float2(-20 + i * 1.5f, -45))).ToList();
            field.Stop(enemies);
            field.VisionOf(0);

            explorer.Update(0.01f);

            var target = explorer.TargetOf(scout);
            Assert.That(target.HasValue, Is.True);
            Assert.That(math.distance(target.Value, field.PositionOf(enemies[0])), Is.GreaterThan(32f), $"목표 {target}");
        }

        [Test]
        public void 자동_탐색은_팀이_이미_본_곳보다_미탐색_구역을_먼저_간다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));   // 200m
            var explorer = new ScoutExplorer(field, 0);
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-80, -80));
            field.SetAutoExplore(scout, true);
            for (int i = 0; i < 5; i++) field.Spawn(UnitCatalog.Spearman, 0, new float2(-40 + i * 1.5f, -80));   // 바로 옆은 본대가 본다
            field.VisionOf(0);

            explorer.Update(0.01f);

            var target = explorer.TargetOf(scout).Value;
            Assert.That(field.VisionOf(0).At(target), Is.EqualTo(Visibility.Unexplored));
        }
    }

    /// <summary>요충지 찾기·발견·주둔 보너스, 적 마지막 목격, AI 정찰 운용·사냥·안개 모드·요충지 확보 (core ScoutingTests·ScoutRefineTests).</summary>
    public class StrategicAndAiTests
    {
        /// <summary>240m 맵: 왼쪽 위 3단계 산(고지), 가운데 가로 2단계 산줄기와 폭 6칸 틈(협로), 오른쪽 위 협곡 띠.</summary>
        static TerrainMap StrategicMap()
        {
            var map = new TerrainMap(120, 120, 2f);
            for (int y = 15; y <= 40; y++)
                for (int x = 15; x <= 40; x++)
                    Mountain(map, x, y, 3);
            for (int y = 80; y <= 86; y++)
                for (int x = 0; x < 120; x++)
                    if (x < 58 || x > 63) Mountain(map, x, y, 2);
            map.Fill(90, 20, 115, 24, TerrainType.Canyon);
            return map;
        }

        static void Mountain(TerrainMap map, int x, int y, int level)
        {
            map[x, y] = TerrainType.Mountain;
            map.SetMountainLevel(x, y, level);
        }

        /// <summary>240m 맵, 왼쪽 위 3단계 고지 하나.</summary>
        static (Battlefield Field, StrategicPoint High) HighGroundField()
        {
            var map = new TerrainMap(120, 120, 2f);
            for (int y = 15; y <= 40; y++)
                for (int x = 15; x <= 40; x++)
                    Mountain(map, x, y, 3);
            var field = new Battlefield(map) { Strategic = StrategicPoints.Find(map) };
            return (field, field.Strategic.Points.Single(p => p.Kind == StrategicKind.HighGround));
        }

        static StrategicPoint HighestHigh(StrategicPoints s)
            => s.Points.Where(p => p.Kind == StrategicKind.HighGround).OrderByDescending(p => p.Value).First();

        // ── 요충지 ──────────────────────────────────────────

        [Test]
        public void 고지_협로_협곡을_찾는다()
        {
            var map = StrategicMap();
            var points = StrategicPoints.Find(map).Points;

            var high = HighestHigh(StrategicPoints.Find(map));   // 산줄기 양쪽도 2단계 고지로 잡힌다
            Assert.That(high.Value, Is.EqualTo(3));
            Assert.That(math.distance(high.Position, map.CenterOf(28, 28)), Is.LessThan(6f), $"고지 위치 {high.Position}");

            var pass = points.Single(p => p.Kind == StrategicKind.Pass);
            var pc = map.CellOf(pass.Position);
            Assert.That(pc.x, Is.InRange(58, 63));
            Assert.That(pc.y, Is.InRange(80, 86));
            Assert.That(pass.Value, Is.InRange(10, 14));   // 6칸 × 2m

            var canyon = points.Single(p => p.Kind == StrategicKind.Canyon);
            var cc = map.CellOf(canyon.Position);
            Assert.That(cc.x, Is.InRange(90, 115));
            Assert.That(cc.y, Is.InRange(20, 24));
        }

        [Test]
        public void 평지만_있으면_요충지가_없다()
        {
            Assert.That(StrategicPoints.Find(new TerrainMap(100, 100, 2f)).Points, Is.Empty);
        }

        [Test]
        public void 본_적_있는_요충지만_발견한_것으로_친다()
        {
            var map = StrategicMap();
            using var field = new Battlefield(map);
            var strategic = StrategicPoints.Find(map);
            var high = HighestHigh(strategic);
            field.Spawn(UnitCatalog.Scout, 0, high.Position + new float2(10, 0));

            var vision = field.VisionOf(0);
            Assert.That(StrategicPoints.IsDiscovered(vision, high), Is.True);
            Assert.That(strategic.DiscoveredCount(vision), Is.EqualTo(1));
        }

        [Test]
        public void 요충지에_충분히_모인_팀이_주둔한_것으로_나온다()
        {
            var map = StrategicMap();
            using var field = new Battlefield(map);
            var strategic = StrategicPoints.Find(map);
            var high = HighestHigh(strategic);
            var pass = strategic.Points.Single(p => p.Kind == StrategicKind.Pass);
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Spearman, 1, high.Position + new float2(i * 1.5f, 0));
            for (int i = 0; i < 3; i++) field.Spawn(UnitCatalog.Spearman, 0, pass.Position + new float2(i * 1.5f, 0));

            var holders = strategic.Holders(field.Units());
            Assert.That(holders[high.Index], Is.EqualTo(1));
            Assert.That(holders[pass.Index], Is.EqualTo(-1));   // 3기는 주둔으로 치지 않음
        }

        [Test]
        public void 고지에_주둔하면_시야가_늘고_표시_문구에_능력치가_나온다()
        {
            var (field, high) = HighGroundField();
            using (field)
            {
                var units = Enumerable.Range(0, StrategicPoints.HoldMinUnits)
                    .Select(i => field.Spawn(UnitCatalog.Spearman, 0, high.Position + new float2(i * 1.5f, 0))).ToList();
                field.Stop(units);

                ScoutHelpers.Run(field, 1f);

                foreach (var u in units) Assert.That(field.StrategyOf(u).HeldPoint, Is.EqualTo(high.Index));
                Assert.That(field.StrategicHolders[high.Index], Is.EqualTo(0));
                var stats = UnitCatalog.Spearman.Stats;
                var terrain = field.Terrain.InfoAt(field.PositionOf(units[0]));
                Assert.That(CombatRules.UnitSight(stats, terrain, field.StrategyOf(units[0]).SightBonus),
                    Is.EqualTo(CombatRules.EffectiveSight(stats, terrain) * (1f + StrategicPoints.HighGroundSightBonus)).Within(1e-3f));
                Assert.That(high.BonusLabel, Is.EqualTo("주둔 시 시야 +15%"));
            }
        }

        [Test]
        public void 주둔_인원이_모자라면_보너스가_없다()
        {
            var (field, high) = HighGroundField();
            using (field)
            {
                var units = Enumerable.Range(0, StrategicPoints.HoldMinUnits - 1)
                    .Select(i => field.Spawn(UnitCatalog.Spearman, 0, high.Position + new float2(i * 1.5f, 0))).ToList();
                field.Stop(units);

                ScoutHelpers.Run(field, 1f);

                foreach (var u in units) Assert.That(field.StrategyOf(u).HeldPoint, Is.EqualTo(-1));
            }
        }

        [Test]
        public void 협로에_주둔하면_받는_피해가_줄어든다()
        {
            var pass = new StrategicPoint(0, StrategicKind.Pass, float2.zero, 12);
            Assert.That(pass.DamageTakenMultiplier, Is.EqualTo(1f - StrategicPoints.PassDamageReduction).Within(1e-3f));
            Assert.That(pass.BonusLabel, Is.EqualTo("주둔 시 받는 피해 -10%"));

            float DamageTaken(bool held)
            {
                using var field = new Battlefield(new TerrainMap(60, 60, 2f));
                if (held) field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.Pass, float2.zero, 12) });
                var garrison = Enumerable.Range(0, StrategicPoints.HoldMinUnits)
                    .Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(0, i * 1.5f))).ToList();
                field.Stop(garrison);
                for (int i = 0; i < 60; i++) field.Tick();   // 주둔 판정
                var victim = garrison[0];
                Assert.That(field.StrategyOf(victim).HeldPoint >= 0, Is.EqualTo(held));
                var attacker = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-1.5f, 0));
                field.IssueAttack(new[] { attacker }, victim);
                float before = field.HealthOf(victim);
                for (int i = 0; i < 120 && field.HealthOf(victim) == before; i++) field.Tick();
                return before - field.HealthOf(victim);
            }
            float normal = DamageTaken(false), reduced = DamageTaken(true);
            Assert.That(normal, Is.GreaterThan(0f));
            Assert.That(reduced, Is.EqualTo(normal * (1f - StrategicPoints.PassDamageReduction)).Within(0.01f));
        }

        // ── 적 마지막 목격 ──────────────────────────────────

        [Test]
        public void 시야에서_사라진_적은_마지막_목격으로_남고_다시_봤을_때_없으면_지워진다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, float2.zero);
            var enemies = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Archer, 1, new float2(20 + i * 1.5f, 0))).ToList();
            field.Stop(enemies);
            var sightings = new EnemySightings(field, field.VisionOf(0));
            void Run(float seconds) => ScoutHelpers.Run(field, seconds, () => sightings.Update(ScoutHelpers.Dt));

            // 궁병 시야(16m) 밖, 정찰대 시야(32m) 안 — 서로 싸우지 않게 정찰대는 바로 이동 명령으로 떠난다
            sightings.Refresh();
            var seen = sightings.All.Single();
            Assert.That(seen.Team, Is.EqualTo(1));
            Assert.That(seen.Count, Is.EqualTo(4));
            Assert.That(sightings.StaleCount, Is.EqualTo(0));

            // 정찰대가 멀리 떠나면 기록은 남고 낡는다
            field.IssueMove(new[] { scout }, new float2(-130, -10));
            Run(20f);
            var stale = sightings.All.Single();
            Assert.That(sightings.StaleCount, Is.EqualTo(1));
            Assert.That(sightings.AgeOf(stale), Is.GreaterThan(5f));
            Assert.That(stale.Count, Is.InRange(1, 4));

            // 적이 떠난 뒤 정찰대가 돌아와 그 자리를 보면 지운다
            field.IssueMove(enemies, new float2(130, 130));
            Run(40f);
            field.IssueMove(new[] { scout }, new float2(5, 0));
            Run(25f);
            Assert.That(sightings.All, Is.Empty);
        }

        // ── AI 정찰 운용·사냥 ───────────────────────────────

        [Test]
        public void AI_는_대기_정찰대를_자동_탐색에_보낸다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-50, -50));
            ScoutHelpers.Army(field, 0, new float2(-60, -50));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 60));
            var ai = new TeamAi(field, 0);

            ai.Think();

            Assert.That(ScoutHelpers.AutoExplore(field, scout), Is.True);
            Assert.That(ai.ScoutsSent, Is.EqualTo(1));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(TeamAi.RecallArmySize));   // 본대만 공격 이동
        }

        [Test]
        public void AI_는_정찰대를_정해진_수까지만_탐색에_보내고_나머지는_싸우게_한다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var scouts = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Scout, 0, new float2(-50 + i * 1.5f, -50))).ToList();
            ScoutHelpers.Army(field, 0, new float2(-50, -60));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 60));
            var ai = new TeamAi(field, 0);

            ai.Think();

            Assert.That(scouts.Count(s => ScoutHelpers.AutoExplore(field, s)), Is.EqualTo(TeamAi.MaxExplorers));
            Assert.That(ai.UnitsOrdered, Is.EqualTo(10 - TeamAi.MaxExplorers + TeamAi.RecallArmySize));
        }

        [Test]
        public void AI_는_본대를_잃으면_정찰을_그만두고_정찰대도_싸우러_보낸다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(-50, -50));
            field.SetAutoExplore(scout, true);
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 60));
            var ai = new TeamAi(field, 0);

            ai.Think();   // 본대가 없으므로 탐색을 끈다
            Assert.That(ScoutHelpers.AutoExplore(field, scout), Is.False);
            ai.Think();   // 이제 대기 유닛이라 적에게 보낸다
            Assert.That(ai.UnitsOrdered, Is.EqualTo(1));
        }

        [Test]
        public void AI_본대는_적_정찰대가_아니라_적_본대를_노린다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            field.Spawn(UnitCatalog.ScoutCavalry, 1, new float2(60, 0));   // 가까운 적 정찰대
            field.Spawn(UnitCatalog.Spearman, 1, new float2(-120, 0));     // 먼 적 본대
            var ai = new TeamAi(field, 0);

            ai.Think();

            Assert.That(ScoutHelpers.MoveTarget(field, sword).Value.x, Is.LessThan(-100));
        }

        [Test]
        public void AI_는_자기_군대_근처의_적_정찰대에_가장_빠른_유닛을_붙인다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(i * 2f, 0));
            var cavalry = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(0, 8));
            var near = field.Spawn(UnitCatalog.Scout, 1, new float2(30, 0));
            var far = field.Spawn(UnitCatalog.Scout, 1, new float2(130, 130));
            var ai = new TeamAi(field, 0);

            ai.HuntScouts();

            Assert.That(ai.HuntersSent, Is.EqualTo(TeamAi.HuntersPerScout));
            var hunters = field.UnitsOf(0).Where(u => field.TargetOf(u) == near).ToList();
            Assert.That(hunters.Count, Is.EqualTo(TeamAi.HuntersPerScout));
            Assert.That(hunters, Does.Contain(cavalry));   // 기병이 가장 빨리 닿는다
            Assert.That(field.UnitsOf(0).Any(u => field.TargetOf(u) == far), Is.False);

            ai.HuntScouts();   // 이미 사냥 중인 정찰대에는 더 붙이지 않는다
            Assert.That(ai.HuntersSent, Is.EqualTo(TeamAi.HuntersPerScout));
        }

        [Test]
        public void AI_정찰대는_통째로_적_정찰대를_쫓는다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            for (int i = 0; i < 4; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(i * 2f, 0));   // 근처 자기 군대
            var roster = field.ScoutsOf(0);
            var team = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(10 + i * 2f, 4))).ToList();
            foreach (var u in team) Assert.That(roster.Enlist(u), Is.Not.Null);
            var enemy = field.Spawn(UnitCatalog.Scout, 1, new float2(30, 0));
            var ai = new TeamAi(field, 0);

            ai.HuntScouts();

            Assert.That(field.UnitsOf(0).Where(u => field.TargetOf(u) == enemy), Is.EquivalentTo(team), "정찰대 전원만 쫓음");
        }

        // ── AI 안개 모드·요충지 확보 ─────────────────────────

        [Test]
        public void 안개_모드_AI_는_못_본_적을_공격하지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            ScoutHelpers.Army(field, 0, new float2(-120, -120));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(120, 120));
            var fogAi = new TeamAi(field, 0) { UseFog = true };
            fogAi.Think();
            Assert.That(fogAi.UnitsOrdered, Is.EqualTo(0));
            Assert.That(fogAi.KnownEnemyGroups, Is.EqualTo(0));

            var seeAll = new TeamAi(field, 0);   // 시뮬레이터 AI 는 맵 전체를 안다
            seeAll.Think();
            Assert.That(seeAll.UnitsOrdered, Is.EqualTo(TeamAi.RecallArmySize));
        }

        [Test]
        public void 안개_모드_AI_는_정찰로_본_적의_마지막_위치로_간다()
        {
            using var field = new Battlefield(new TerrainMap(150, 150, 2f));
            var army = ScoutHelpers.Army(field, 0, new float2(-120, -120));
            var enemy = field.Spawn(UnitCatalog.Archer, 1, new float2(100, 100));
            field.Stop(new[] { enemy });
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(75, 100));   // 궁병 시야 밖, 정찰대 시야 안
            var ai = new TeamAi(field, 0) { UseFog = true };
            field.Stop(army);
            ai.Sightings.Refresh();   // 정찰대가 봤다
            field.IssueMove(new[] { scout }, new float2(-100, 100));   // 떠난다
            ScoutHelpers.Run(field, 5f, () => ai.Sightings.Update(ScoutHelpers.Dt));

            ai.Think();

            Assert.That(ai.KnownEnemyGroups, Is.EqualTo(1));
            var enemyPos = field.PositionOf(enemy);
            Assert.That(army.Any(u => ScoutHelpers.MoveTarget(field, u) is float2 t && math.distance(t, enemyPos) < 40f), Is.True);
        }

        [Test]
        public void 실제_게임_AI_는_아는_요충지에_주둔_병력을_보내고_그_자리_병력은_남긴다()
        {
            var (field, high) = HighGroundField();
            using (field)
            {
                var army = Enumerable.Range(0, 60)
                    .Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(60 + i % 10 * 1.5f, 60 + i / 10 * 1.5f))).ToList();
                field.Spawn(UnitCatalog.ScoutCavalry, 0, high.Position + new float2(20, 0));   // 고지를 본 정찰대
                field.Spawn(UnitCatalog.Swordsman, 1, new float2(-100, 110));
                var ai = new TeamAi(field, 0) { UseFog = true, SeizeStrategicPoints = true };
                Assert.That(StrategicPoints.IsDiscovered(field.VisionOf(0), high), Is.True);

                ai.Think();

                Assert.That(ai.GarrisonUnitsSent, Is.EqualTo(TeamAi.GarrisonSize));
                var sent = army.Where(u => ScoutHelpers.MoveTarget(field, u) is float2 t
                                           && math.distance(t, high.Position) < StrategicPoints.HoldRadius).ToList();
                Assert.That(sent.Count, Is.EqualTo(TeamAi.GarrisonSize));
                foreach (var u in sent)
                {
                    var s = field.StrategyOf(u);   // 주둔 병력 표시 (싸운 뒤에도 멀리 쫓지 않음)
                    Assert.That(s.HasGarrison, Is.True);
                    Assert.That(s.GarrisonPoint, Is.EqualTo(high.Position));
                }

                // 도착해 대기하면 그 자리에 남고, 더 보내지 않는다
                ScoutHelpers.Run(field, 90f);
                ai.Think();
                Assert.That(ai.GarrisonUnitsSent, Is.EqualTo(TeamAi.GarrisonSize));
                Assert.That(sent.Count(u => math.distance(field.PositionOf(u), high.Position) <= StrategicPoints.HoldRadius),
                    Is.GreaterThanOrEqualTo(StrategicPoints.HoldMinUnits));
            }
        }

        [Test]
        public void 시뮬레이터_AI_는_요충지를_확보하지_않는다()
        {
            var (field, _) = HighGroundField();
            using (field)
            {
                for (int i = 0; i < 60; i++) field.Spawn(UnitCatalog.Spearman, 0, new float2(60 + i % 10 * 1.5f, 60 + i / 10 * 1.5f));
                field.Spawn(UnitCatalog.Swordsman, 1, new float2(-100, 110));
                var ai = new TeamAi(field, 0);
                ai.Think();
                Assert.That(ai.GarrisonUnitsSent, Is.EqualTo(0));
            }
        }
    }

    /// <summary>숲 은신 (core ScoutRefineTests 의 은신 부분).</summary>
    public class ForestStealthTests
    {
        static Battlefield ForestField()
        {
            var map = new TerrainMap(80, 80, 2f);
            map.Fill(30, 30, 50, 50, TerrainType.Forest);   // 가운데 숲 (-20~20m)
            return new Battlefield(map);
        }

        [Test]
        public void 숲에서_멈춘_정찰대는_숨고_멀리_있는_적은_보지도_공격하지도_못한다()
        {
            using var field = ForestField();
            var hidden = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            field.Stop(new[] { hidden });
            ScoutHelpers.Run(field, 3f);
            Assert.That(field.StealthOf(hidden).Concealed, Is.True);

            var watcher = field.Spawn(UnitCatalog.Archer, 1, new float2(12, 0));
            field.Stop(new[] { watcher });
            ScoutHelpers.Run(field, 3f);
            Assert.That(field.IsHiddenFrom(hidden, 1), Is.True);
            Assert.That(field.TargetOf(watcher), Is.EqualTo(Entity.Null));
            Assert.That(field.HealthOf(hidden), Is.EqualTo(UnitCatalog.Scout.Stats.MaxHp));
            var ai = new TeamAi(field, 1) { UseFog = true };
            Assert.That(ai.Knows(hidden), Is.False);
            Assert.That(field.IsHiddenFrom(hidden, 0), Is.False);   // 아군에게는 보인다
        }

        [Test]
        public void 숨은_정찰대도_적이_가까이_오면_보인다()
        {
            using var field = ForestField();
            var hidden = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            field.Stop(new[] { hidden });
            ScoutHelpers.Run(field, 3f);
            var close = field.Spawn(UnitCatalog.Spearman, 1, new float2(ForestStealth.RevealRange - 1.5f, 0));
            field.Stop(new[] { close });

            ScoutHelpers.Run(field, 0.5f);

            Assert.That(field.IsHiddenFrom(hidden, 1), Is.False);
        }

        [Test]
        public void 숨은_정찰대도_공격하면_바로_드러난다()
        {
            using var field = ForestField();
            var hidden = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            field.Stop(new[] { hidden });
            ScoutHelpers.Run(field, 3f);
            Assert.That(field.StealthOf(hidden).Concealed, Is.True);
            var enemy = field.Spawn(UnitCatalog.Spearman, 1, new float2(1.2f, 0));
            field.Stop(new[] { enemy });
            field.IssueAttack(new[] { hidden }, enemy);

            for (int i = 0; i < 30 && field.StealthOf(hidden).Concealed; i++) field.Tick();

            Assert.That(field.StealthOf(hidden).Concealed, Is.False);
        }

        [Test]
        public void 숲_밖이거나_움직이는_정찰대와_기병은_숨지_않는다()
        {
            using var field = ForestField();
            var outside = field.Spawn(UnitCatalog.Scout, 0, new float2(-60, -60));
            var spear = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(5, 5));   // 보병은 숲 매복으로 숨는다 (HoldAmbushTests)

            var moving = field.Spawn(UnitCatalog.Scout, 0, new float2(-15, 0));
            field.Stop(new[] { outside, spear });
            field.IssuePatrol(new[] { moving }, new float2(15, 0));

            ScoutHelpers.Run(field, 3f);

            Assert.That(field.StealthOf(outside).Concealed, Is.False);
            Assert.That(field.StealthOf(spear).Concealed, Is.False);
            Assert.That(field.StealthOf(moving).Concealed, Is.False);
        }
    }
}
