using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 본진 방어·정찰 채우기·초반 짓는 차례 (2026-12-25, TeamAiDefense.cs·TeamAiEconomy.cs).</summary>
    public class AiDefenseTests
    {
        static readonly float2 Home = new float2(-120, 0);

        static Battlefield Base(TerrainMap map = null, float food = 0f, float wood = 0f)
        {
            var field = new Battlefield(map ?? new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: food, wood: wood);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            return field;
        }

        static List<Entity> Line(Battlefield field, byte team, int count, float2 at)
            => Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, team, at + new float2(i % 5 * 1.5f, i / 5 * 1.5f))).ToList();

        [Test]
        public void 사령부에_적이_오면_부대_밖_병력까지_모두_막으러_간다()
        {
            using var field = Base();
            var army = Line(field, 0, 26, Home + new float2(-30, 0));
            for (int i = 0; i < 16; i++) field.SquadsOf(0).EnlistNew(army[i], s => s.Index == 0);   // 나머지 10기는 편입 대기
            Line(field, 1, 20, Home + new float2(30, 0));
            field.Stop(field.UnitsOf(0).ToList());

            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(26));
            foreach (var u in army)
            {
                Assert.That(field.OrderOf(u).Kind, Is.EqualTo(OrderKind.AttackMove));
                Assert.That(math.distance(field.OrderOf(u).Slot, Home + new float2(33, 2)), Is.LessThan(25f), "적 쪽으로");
            }
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(26), "가는 중이면 다시 부르지 않는다");
        }

        [Test]
        public void 시야_밖에서_본진_건물을_때리는_적도_막으러_간다()
        {
            using var field = Base();
            // 사령부 시야 80m 밖(그러나 본진 방어 150m 안)의 밭을 시야 밖 적이 때린다
            var farm = field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(100, 0));
            var army = Line(field, 0, 10, Home + new float2(-30, -20));
            field.Stop(army);
            var archers = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Archer, 1, Home + new float2(126, i * 1.5f))).ToList();
            var ai = new TeamAi(field, 0) { UseFog = true };
            ai.Think();   // 사령부 자리를 알아 둔다
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(0), "아직 아무도 안 맞았고 적은 시야 밖");
            field.IssueAttack(archers, farm);
            for (int i = 0; i < (int)(12f / SimTime.TickSeconds) && ai.HomeDefendersSent == 0; i++)
            {
                ai.Update(SimTime.TickSeconds);
                field.Tick();
            }
            Assert.That(ai.HomeDefendersSent, Is.GreaterThanOrEqualTo(4 * TeamAi.HomeDefendRatio), "맞은 자리로 공격자를 알고 두 배를 부른다");
        }

        [Test]
        public void 본진_방어는_적_수의_두_배까지만_부르고_정찰은_막지_않는다()
        {
            using var field = Base();
            var army = Line(field, 0, 30, Home + new float2(-30, 0));   // 부대 밖이라 한 기씩 고른다
            Line(field, 1, 3, Home + new float2(30, 0));
            field.Stop(army);
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(3 * TeamAi.HomeDefendRatio));

            using var quiet = Base();
            quiet.Stop(Line(quiet, 0, 30, Home + new float2(-30, 0)));
            quiet.Spawn(UnitCatalog.Scout, 1, Home + new float2(30, 0));
            Line(quiet, 1, 5, Home + new float2(TeamAi.HomeDefendRadius + 20f, 0));
            var ai2 = new TeamAi(quiet, 0);
            ai2.Think();
            Assert.That(ai2.HomeDefendersSent, Is.EqualTo(0), "적 정찰과 먼 적에는 부르지 않는다");
        }

        [Test]
        public void 본진_둘레에_파수를_세우고_죽으면_채우고_병력이_적으면_세우지_않는다()
        {
            using var field = Base();
            var army = Line(field, 0, 20, Home + new float2(20, 0));
            for (int i = 0; i < army.Count; i++) field.SquadsOf(0).EnlistNew(army[i], s => s.Index == 0);
            field.Stop(army);
            var ai = new TeamAi(field, 0) { UseFog = true };
            ai.Think();
            var posts = TeamAi.SentryPosts(field.Terrain, Home).Where(p => p.HasValue).Select(p => p.Value).ToList();
            Assert.That(posts.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(ai.SentryUnits.Count, Is.EqualTo(posts.Count));
            for (int i = 0; i < (int)(70f / SimTime.TickSeconds); i++)
            {
                ai.Update(SimTime.TickSeconds);
                field.Tick();
            }
            foreach (var p in posts)
                Assert.That(ai.SentryUnits.Min(u => math.distance(field.PositionOf(u), p)), Is.LessThan(8f), "자리에 서 있다");
            Assert.That(army.Count(u => math.distance(field.PositionOf(u), Home) < 60f), Is.EqualTo(20 - posts.Count), "부대는 따라가지 않는다");

            var dead = ai.SentryUnits.First();
            field.AddDamage(dead, dead, 100000f);
            ScoutHelpers.Run(field, 0.1f);
            ai.Think();
            Assert.That(ai.SentryUnits.Count, Is.EqualTo(posts.Count), "다시 채운다");
            Assert.That(ai.SentryUnits, Has.No.Member(dead));

            using var few = Base();
            few.Stop(Line(few, 0, TeamAi.SentryMinArmy - 1, Home + new float2(20, 0)));
            var ai2 = new TeamAi(few, 0) { UseFog = true };
            ai2.Think();
            Assert.That(ai2.SentryUnits.Count, Is.EqualTo(0));
        }

        [Test]
        public void 구석_본진의_파수_자리는_맵_안에서_한가운데_쪽을_본다()
        {
            var map = new TerrainMap(200, 200, 2f);
            var home = new float2(154, -154);
            var posts = TeamAi.SentryPosts(map, home);
            Assert.That(posts.Length, Is.EqualTo(4));
            foreach (var p in posts)
            {
                Assert.That(p.HasValue, Is.True);
                Assert.That(math.distance(p.Value, home), Is.InRange(100f, 120f));
                Assert.That(math.dot(math.normalize(p.Value - home), math.normalize(-home)), Is.GreaterThan(0.69f));
            }
            // 가장자리를 따라 오는 길 두 줄 (본진과 같은 x, 같은 y) 에도 하나씩 선다
            Assert.That(posts.Min(p => math.distance(p.Value, home + new float2(-TeamAi.SentryDistance, 0))), Is.LessThan(5f));
            Assert.That(posts.Min(p => math.distance(p.Value, home + new float2(0, TeamAi.SentryDistance))), Is.LessThan(5f));
        }

        [Test]
        public void 본진_가까이에서_본_적은_시야에서_사라져도_잠시_센다()
        {
            using var field = Base();
            var watcher = field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(90, 0));   // 사령부 시야 80m 밖, 본진 방어 150m 안
            var foes = Line(field, 1, 4, Home + new float2(98, 0));
            ScoutHelpers.Run(field, 0.1f);
            var ai = new TeamAi(field, 0) { UseFog = true };
            ai.Think();
            Assert.That(ai.HomeThreat, Is.EqualTo(4), "보인다");
            field.AddDamage(watcher, watcher, 100000f);
            ScoutHelpers.Run(field, 0.1f);
            field.Stop(foes);
            ScoutHelpers.Run(field, 1f);
            Assert.That(foes.Any(ai.Knows), Is.False, "보던 병력이 죽어 시야 밖");
            void Pass(float seconds)
            {
                for (int i = 0; i < (int)(seconds / SimTime.TickSeconds); i++) ai.Update(SimTime.TickSeconds);
            }
            Pass(TeamAi.HomeSeenMemory - 3f);
            Assert.That(ai.HomeThreat, Is.EqualTo(4), "잠시 기억한다");
            Pass(6f);
            Assert.That(ai.HomeThreat, Is.EqualTo(0), "오래되면 잊는다");
        }

        [Test]
        public void 가까운_병력이_적보다_적으면_먼_병력도_부른다()
        {
            using var field = Base();
            var near = Line(field, 0, 4, Home + new float2(-20, 0));
            var far = Line(field, 0, 30, Home + new float2(TeamAi.HomeCallRadius + 80f, 0));
            field.Stop(near.Concat(far));
            Line(field, 1, 10, Home + new float2(30, 0));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(10 * TeamAi.HomeDefendRatio));
        }

        [Test]
        public void 탐색하던_정찰대_한_팀이_앞_정찰로_나가고_한_팀은_계속_탐색한다()
        {
            using var field = Base();
            var army = Line(field, 0, 20, Home + new float2(12, 0));
            for (int i = 0; i < army.Count; i++) field.SquadsOf(0).EnlistNew(army[i], s => s.Index == i / 10);
            Line(field, 1, 6, new float2(150, 0));
            var scouts = new List<Entity>();
            foreach (var type in new[] { UnitCatalog.Scout, UnitCatalog.ScoutCavalry })
                for (int i = 0; i < 3; i++) scouts.Add(field.Spawn(type, 0, Home + new float2(-10, i * 2f)));
            foreach (var s in scouts)
            {
                field.ScoutsOf(0).Enlist(s);
                field.SetAutoExplore(s, true);
            }
            field.Stop(army);

            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.AdvanceHolds, Is.GreaterThan(0));
            Assert.That(ai.ForwardScoutsSent, Is.EqualTo(3), "정찰대는 팀째로");
            Assert.That(scouts.Count(s => field.StrategyOf(s).AutoExplore), Is.EqualTo(3));
            ai.Think();
            Assert.That(ai.ForwardScoutsSent, Is.EqualTo(3));
            Assert.That(scouts.Count(s => field.StrategyOf(s).AutoExplore), Is.EqualTo(3), "다음 판단에서도 되돌리지 않는다");
        }

        [Test]
        public void 정찰을_잃으면_기마병영에서_정찰병을_채운다()
        {
            using var field = Base(food: 400f);
            var stable = field.SpawnBuilding(BuildingKind.Stable, 0, Home + new float2(0, 22));
            var ai = new TeamAi(field, 0);
            ai.Think();
            ScoutHelpers.Run(field, 0.1f);   // 훈련 명령은 대기열에 넣기만 하고, 훈련 시작은 다음 틱
            Assert.That(field.BuildingOf(stable).Training, Is.EqualTo(UnitCatalog.Scout.Id));

            using var enough = Base(food: 400f);
            for (int i = 0; i < TeamAi.MinScouts; i++) enough.Spawn(UnitCatalog.Scout, 0, Home + new float2(-10, i * 2f));
            var other = enough.SpawnBuilding(BuildingKind.Stable, 0, Home + new float2(0, 22));
            new TeamAi(enough, 0).Think();
            ScoutHelpers.Run(enough, 0.1f);
            Assert.That(enough.BuildingOf(other).Training, Is.Not.EqualTo(UnitCatalog.Scout.Id));
        }

        [Test]
        public void 초반에_벌목장_셋을_병영보다_먼저_짓는다()
        {
            var map = new TerrainMap(200, 100, 2f);
            map.Fill(30, 60, 60, 75, TerrainType.Forest);
            using var field = Base(map, 500f, 500f);
            // 숲 가장자리를 밝혀 둔다: 사령부 시야만으로는 벌목장 자리가 한 곳뿐이다 (진단 2026-12-25, 탐색 안 된 곳에는 지을 수 없음)
            field.Stop(new[] { field.Spawn(UnitCatalog.Scout, 0, Home + new float2(0, 12)) });
            var ai = new TeamAi(field, 0);
            for (int s = 0; s < 240 && field.CountBuildings(0, BuildingKind.Barracks) == 0; s++)
            {
                ScoutHelpers.Run(field, 1f);
                ai.Think();
            }
            Assert.That(field.CountBuildings(0, BuildingKind.Barracks), Is.EqualTo(1));
            Assert.That(field.CountBuildings(0, BuildingKind.LumberCamp), Is.EqualTo(3));
            Assert.That(field.CountBuildings(0, BuildingKind.Farm), Is.EqualTo(2));
        }
    }
}
