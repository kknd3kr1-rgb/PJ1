using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>어려움 AI 지형 고르기 (TeamAiGround.cs, 기획 2026-12-29): 언덕에서 본진 방어, 땅에 따른 공격 문턱.</summary>
    public class AiGroundTests
    {
        static readonly float2 Home = new float2(-120, 0);

        static void Hill(TerrainMap map, float2 center, int half, int level)
        {
            var c = map.CellOf(center);
            map.Fill(c.x - half, c.y - half, c.x + half, c.y + half, TerrainType.Mountain);
            for (int y = c.y - half; y <= c.y + half; y++)
                for (int x = c.x - half; x <= c.x + half; x++) map.SetMountainLevel(x, y, level);
        }

        static void Water(TerrainMap map, float2 center, int halfX, int halfY, WaterKind kind)
        {
            var c = map.CellOf(center);
            map.Fill(c.x - halfX, c.y - halfY, c.x + halfX, c.y + halfY, TerrainType.Valley);
            for (int y = c.y - halfY; y <= c.y + halfY; y++)
                for (int x = c.x - halfX; x <= c.x + halfX; x++) map.SetWater(x, y, kind);
        }

        static List<Entity> Line(Battlefield field, UnitType type, byte team, int count, float2 at)
            => Enumerable.Range(0, count).Select(i => field.Spawn(type, team, at + new float2(i % 5 * 1.5f, i / 5 * 1.5f))).ToList();

        static void Enlist(Battlefield field, List<Entity> army)
        {
            foreach (var u in army) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
        }

        static float2 SlotCenter(Battlefield field, List<Entity> army)
        {
            var alive = army.Where(field.IsAlive).ToList();
            Assert.That(alive, Is.Not.Empty, "모두 죽음");
            var sum = float2.zero;
            foreach (var u in alive) sum += field.OrderOf(u).Kind == OrderKind.None ? field.PositionOf(u) : field.OrderOf(u).Slot;
            return sum / alive.Count;
        }

        // ── 언덕 고르기 ──

        [Test]
        public void 적이_오는_길_곁에서_가장_높은_언덕을_고른다()
        {
            var enemy = Home + new float2(130, 0);
            var map = new TerrainMap(200, 100, 2f);
            Assert.That(TeamAi.HomeHillSpot(map, Home, enemy, 24), Is.Null, "평지뿐");
            Hill(map, Home + new float2(35, 12), 2, 1);
            Hill(map, Home + new float2(62, -10), 2, 3);
            Assert.That(map.InfoAt(TeamAi.HomeHillSpot(map, Home, enemy, 24).Value).Elevation, Is.EqualTo(3));

            var wrong = new TerrainMap(200, 100, 2f);
            Hill(wrong, Home + new float2(-30, 0), 3, 3);
            Hill(wrong, enemy, 3, 3);
            Assert.That(TeamAi.HomeHillSpot(wrong, Home, enemy, 24), Is.Null, "사령부 뒤와 적이 선 언덕은 빼기");
            Assert.That(TeamAi.HomeHillSpot(map, Home, Home + new float2(40, 0), 24), Is.Null, "적이 이미 가까우면 자리를 잡지 않는다");
        }

        [Test]
        public void 언덕에서는_적_쪽_끝에_선다()
        {
            var map = new TerrainMap(200, 100, 2f);
            var center = Home + new float2(40, 0);
            Hill(map, center, 4, 2);   // x: 가운데 −8 ~ +10m
            var spot = TeamAi.HomeHillSpot(map, Home, Home + new float2(130, 0), 24).Value;
            Assert.That(spot.x, Is.InRange(center.x + 3f, center.x + 8f), "적 쪽 끝에서 무리 반지름만큼 안쪽");
            Assert.That(map.InfoAt(spot).Elevation, Is.EqualTo(2));
            Assert.That(map.InfoAt(spot + new float2(7, 0)).Elevation, Is.EqualTo(0), "바로 앞이 내리막");

            var peak = new TerrainMap(200, 100, 2f);
            Hill(peak, center, 4, 1);
            Hill(peak, center, 1, 3);   // 봉우리 6m
            var top = TeamAi.HomeHillSpot(peak, Home, Home + new float2(130, 0), 24).Value;
            Assert.That(peak.InfoAt(top).Elevation, Is.EqualTo(3), "좁은 봉우리에서도 가장 높은 곳에 선다");
        }

        // ── 본진 방어 ──

        static Battlefield Base(out List<Entity> army, out List<Entity> enemies, UnitType type, float2 enemyAt)
        {
            var map = new TerrainMap(200, 100, 2f);
            Hill(map, Home + new float2(40, 0), 4, 2);
            var field = new Battlefield(map);
            field.StartEconomy(0, food: 500f, wood: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            army = Line(field, type, 0, 24, Home + new float2(10, -4));
            Enlist(field, army);
            enemies = Line(field, UnitCatalog.Swordsman, 1, 12, enemyAt);
            field.Stop(field.UnitsOf(0).ToList());
            return field;
        }

        static void Run(Battlefield field, TeamAi ai, float seconds, System.Func<bool> until = null)
        {
            for (int i = 0; i < (int)(seconds / SimTime.TickSeconds) && !(until?.Invoke() ?? false); i++)
            {
                ai.Update(SimTime.TickSeconds);
                field.Tick();
            }
        }

        [Test]
        public void 어려움은_언덕에서_기다리고_보통은_바로_나간다([Values(AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty)
        {
            using var field = Base(out var army, out _, UnitCatalog.Swordsman, Home + new float2(125, 0));
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = difficulty };
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(24));
            var at = SlotCenter(field, army);
            if (difficulty == AiDifficulty.Normal)
            {
                Assert.That(at.x, Is.GreaterThan(Home.x + 100f), "적 쪽으로");
                Assert.That(ai.HillDefendersSent, Is.EqualTo(0));
                return;
            }
            Assert.That(math.distance(at, Home + new float2(40, 0)), Is.LessThan(15f), "언덕으로");
            Assert.That(ai.HillDefendersSent, Is.EqualTo(24));
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.EqualTo(24), "가는 중이면 다시 부르지 않는다");

            Run(field, ai, 25f, () => army.Count(field.IsHolding) >= 20);
            Assert.That(army.Count(field.IsHolding), Is.GreaterThanOrEqualTo(20), "닿으면 자리를 지킨다");
            Run(field, ai, TeamAi.HomeHillMaxWait + 5f, () => SlotCenter(field, army).x > Home.x + 90f);
            Assert.That(SlotCenter(field, army).x, Is.GreaterThan(Home.x + 90f), "오래 기다렸으면 나가서 친다");
        }

        [Test]
        public void 다가온_적은_언덕에서_내려친다()
        {
            using var field = Base(out var army, out var enemies, UnitCatalog.Swordsman, Home + new float2(100, 0));
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            Run(field, ai, 20f, () => army.Count(field.IsHolding) >= 20);
            field.IssueAttackMove(enemies, Home);
            Run(field, ai, 40f, () => !enemies.Any(field.IsAlive));   // 싸움이 끝난 뒤 잰다: 처음 1~2초는 언덕 끝에 올라선 적 앞줄과 같은 높이에서 싸운다
            Assert.That(field.TerrainDamageOf(0).Dealt[0], Is.GreaterThan(200f), "싸웠다");
            Assert.That(field.TerrainDamageOf(0).DealtPercent(TerrainEdge.High), Is.GreaterThan(20f), "높은 곳에서 친 피해가 다섯에 하나는 넘는다");
            Assert.That(army.Where(field.IsAlive).Count(field.IsHolding), Is.EqualTo(0), "근접 병력은 지키기를 풀고 내려친다");
        }

        [Test]
        public void 적이_본진_건물을_때리면_기다리지_않는다()
        {
            using var field = Base(out var army, out var enemies, UnitCatalog.Swordsman, Home + new float2(100, 20));
            var farm = field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(130, 20));
            field.HoldPosition(enemies);   // 명령 전에 스스로 밭을 치지 않게
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.HillDefendersSent, Is.EqualTo(24), "처음에는 언덕으로");
            Run(field, ai, 25f, () => army.Count(field.IsHolding) >= 20);
            Assert.That(army.Count(field.IsHolding), Is.GreaterThanOrEqualTo(20), "맞기 전에는 언덕에서 기다린다");
            field.IssueAttack(enemies, farm);
            Run(field, ai, 15f, () => SlotCenter(field, army).x > Home.x + 80f);
            Assert.That(SlotCenter(field, army).x, Is.GreaterThan(Home.x + 80f), "때리기 시작하면 바로 나간다");
        }

        [Test]
        public void 적이_적거나_떠나면_언덕을_쓰지_않는다()
        {
            using var few = Base(out _, out var gone, UnitCatalog.Archer, Home + new float2(125, 0));
            foreach (var e in gone.Skip(TeamAi.HomeHillMinThreat - 1).ToList()) few.EntityManager.DestroyEntity(e);
            var ai = new TeamAi(few, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.HomeDefendersSent, Is.GreaterThan(0));
            Assert.That(ai.HillDefendersSent, Is.EqualTo(0), "몇 기뿐이면 바로 친다");

            using var field = Base(out var army, out var enemies, UnitCatalog.Archer, Home + new float2(125, 0));
            var ai2 = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai2.Think();
            Run(field, ai2, 25f, () => army.Count(field.IsHolding) >= 20);
            Assert.That(army.Count(field.IsHolding), Is.GreaterThanOrEqualTo(20));
            foreach (var e in enemies) field.EntityManager.DestroyEntity(e);
            field.Tick();
            ai2.Think();
            Assert.That(army.Count(field.IsHolding), Is.EqualTo(0), "조용해지면 지키기를 푼다");
        }

        // ── 땅에 따른 문턱 ──

        [Test]
        public void 땅_판정()
        {
            var from = new float2(-60, 0);
            var enemy = new float2(20, 0);
            var map = new TerrainMap(200, 100, 2f);
            Assert.That(TeamAi.GroundFor(map, from, enemy, 0f, 0f), Is.EqualTo(AttackGround.Even));
            Assert.That(TeamAi.GroundFor(map, from, enemy, 1f, 0f), Is.EqualTo(AttackGround.Even), "한 단계는 괜찮다");
            Assert.That(TeamAi.GroundFor(map, from, enemy, 2f, 0f), Is.EqualTo(AttackGround.Bad), "두 단계 위");
            Water(map, new float2(0, 0), 2, 40, WaterKind.Stream);
            Assert.That(TeamAi.GroundFor(map, from, enemy, 0f, 0f), Is.EqualTo(AttackGround.Bad), "적 앞에 물줄기");
            Water(map, new float2(0, 0), 2, 40, WaterKind.Ford);
            Assert.That(TeamAi.GroundFor(map, from, enemy, 0f, 0f), Is.EqualTo(AttackGround.Even), "여울은 괜찮다");
            Assert.That(TeamAi.GroundFor(map, new float2(-20, 0), enemy, -1f, 0.6f), Is.EqualTo(AttackGround.Wet), "물속의 가까운 적");
            Assert.That(TeamAi.GroundFor(map, from, enemy, -1f, 0.6f), Is.EqualTo(AttackGround.Even), "멀면 닿기 전에 건넌다");
        }

        static readonly float2 Enemy = Home + new float2(172, 0);

        /// <summary>전선 저장소 끝에서 약 25m 앞에 적이 있는 판: 단계 전진 없이 바로 칠 수 있는 거리다.</summary>
        static Battlefield Front(TerrainMap map, int ours, int enemies, float ourX, out List<Entity> army)
        {
            var field = new Battlefield(map);
            field.StartEconomy(0, food: 500f, wood: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(65, 0));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(120, 0));
            army = Line(field, UnitCatalog.Swordsman, 0, ours, new float2(Home.x + ourX - 3f, 6f));
            Enlist(field, army);
            Line(field, UnitCatalog.Swordsman, 1, enemies, Enemy - new float2(3, 2));
            field.Stop(field.UnitsOf(0).ToList());
            return field;
        }

        static bool Attacks(Battlefield field, List<Entity> army) => math.distance(SlotCenter(field, army), Enemy) < 15f;

        [Test]
        public void 언덕_위의_적은_더_모일_때까지_기다린다()
        {
            var flat = new TerrainMap(200, 100, 2f);
            using var field = Front(flat, 14, 10, 110f, out var army);
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.HasAttacked, Is.True);
            Assert.That(Attacks(field, army), Is.True, "평지: 1.4배면 친다");

            // 같은 판에서 적이 선 곳만 언덕으로: 첫 공격 뒤의 문턱
            field.Stop(army);
            Hill(flat, Enemy, 4, 2);
            ai.Think();
            Assert.That(ai.GroundHolds, Is.EqualTo(1));
            Assert.That(Attacks(field, army), Is.False, "언덕: 1.4배로는 기다린다");

            var high = new TerrainMap(200, 100, 2f);
            Hill(high, Enemy, 4, 2);
            using var first = Front(high, 14, 10, 110f, out var army2);
            var ai2 = new TeamAi(first, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai2.Think();
            Assert.That(ai2.FirstAttackHolds, Is.EqualTo(1), "첫 공격도 같은 문턱");
            Assert.That(ai2.HasAttacked, Is.False);
            Assert.That(Attacks(first, army2), Is.False, "적이 선 언덕을 대기 자리로 고르지 않는다");

            using var normal = Front(high, 14, 10, 110f, out var army3);
            var ai3 = new TeamAi(normal, 0) { AllowSentries = false, Difficulty = AiDifficulty.Normal };
            ai3.Think();
            Assert.That(Attacks(normal, army3), Is.True, "보통은 땅을 보지 않는다");
        }

        [Test]
        public void 언덕_앞에서_영영_기다리지는_않는다()
        {
            var map = new TerrainMap(200, 100, 2f);
            using var field = Front(map, 14, 10, 110f, out var army);
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            field.Stop(army);
            Hill(map, Enemy, 4, 2);
            ai.Think();
            Assert.That(ai.GroundHolds, Is.EqualTo(1));
            Run(field, ai, TeamAi.GroundMaxWait + 10f, () => Attacks(field, army));
            Assert.That(Attacks(field, army), Is.True);
        }

        [Test]
        public void 가까운_적이_물속이면_모자라도_바로_친다()
        {
            var map = new TerrainMap(200, 100, 2f);
            Water(map, Enemy, 5, 30, WaterKind.Stream);
            using var field = Front(map, 12, 14, 130f, out var army);
            var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.WetStrikes, Is.EqualTo(1));
            Assert.That(Attacks(field, army), Is.True);

            using var dry = Front(new TerrainMap(200, 100, 2f), 12, 14, 130f, out var army2);
            var ai2 = new TeamAi(dry, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
            ai2.Think();
            Assert.That(ai2.HasAttacked, Is.False, "뭍의 적이면 기다린다");
        }

        [Test]
        public void 끄면_전과_같다()
        {
            TeamAi.UsesGround = false;
            try
            {
                using var field = Base(out var army, out _, UnitCatalog.Swordsman, Home + new float2(125, 0));
                var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = AiDifficulty.Hard };
                ai.Think();
                Assert.That(ai.HillDefendersSent, Is.EqualTo(0));
                Assert.That(SlotCenter(field, army).x, Is.GreaterThan(Home.x + 100f));
            }
            finally { TeamAi.UsesGround = true; }
        }
    }
}
