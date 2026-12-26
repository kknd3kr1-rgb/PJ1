using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>전투 판단: 1:1 결투 상성, 자동 교전, 반격·아군 반응, 공격 이동·순찰, 포기 (core CombatTests·OrderTests).</summary>
    public class BattlefieldCombatTests
    {
        static Battlefield OpenField() => new Battlefield(new TerrainMap(60, 60, 2f));

        static void Run(Battlefield field, float seconds, System.Func<bool> until = null)
        {
            int ticks = (int)math.round(seconds / SimTime.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                if (until != null && until()) return;
                field.Tick();
            }
        }

        /// <summary>들판에서 1:1 로 싸워 이긴 쪽의 키를 돌려준다.</summary>
        static string Duel(UnitType a, UnitType b, float distance)
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var ua = field.Spawn(a, 0, new float2(-distance / 2, 0));
            var ub = field.Spawn(b, 1, new float2(distance / 2, 0));
            field.IssueAttack(new[] { ua }, ub);
            field.IssueAttack(new[] { ub }, ua);

            Run(field, 120f, () => !field.IsAlive(ua) || !field.IsAlive(ub));

            Assert.IsTrue(!field.IsAlive(ua) || !field.IsAlive(ub), "120초 안에 승부가 나지 않음");
            return field.IsAlive(ua) ? a.Key : b.Key;
        }

        [TestCase("spearman", "lancer", "spearman", 3f)]
        [TestCase("spearman", "horse_archer", "spearman", 3f)]
        [TestCase("swordsman", "spearman", "swordsman", 3f)]
        [TestCase("hammer", "heavy_cav", "hammer", 3f)]
        [TestCase("heavy_cav", "swordsman", "heavy_cav", 3f)]
        [TestCase("heavy_cav", "dagger", "heavy_cav", 3f)]
        [TestCase("dagger", "archer", "dagger", 12f)]
        [TestCase("sword_cav", "archer", "sword_cav", 12f)]
        [TestCase("sword_cav", "longbow", "sword_cav", 18f)]
        public void 상성대로_승패가_난다(string a, string b, string expected, float distance)
            => Assert.That(Duel(UnitCatalog.ByKey(a), UnitCatalog.ByKey(b), distance), Is.EqualTo(expected));

        [Test]
        public void 정지한_유닛은_시야_안의_적을_자동으로_공격한다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, new float2(8, 0));
            field.Tick();
            Assert.That(field.TargetOf(a), Is.EqualTo(b));
            Assert.That(field.TargetOf(b), Is.EqualTo(a));
        }

        [Test]
        public void 이동_명령_중에는_적을_무시한다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-10, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(0, 5));
            field.IssueMove(new[] { a }, new float2(10, 0));
            Run(field, 0.5f);
            Assert.That(field.TargetOf(a), Is.EqualTo(Entity.Null));
            Assert.IsTrue(field.MotionOf(a).IsMoving);
        }

        [Test]
        public void 싸운_유닛은_시야_밖에_남은_적에게도_다가간다()
        {
            using var field = OpenField();
            var hero = field.Spawn(UnitCatalog.HeavyCavalry, 0, new float2(0, 0));
            var weak = field.Spawn(UnitCatalog.Archer, 1, new float2(3, 0));
            var far = field.Spawn(UnitCatalog.Archer, 1, new float2(25, 0));   // 시야(14m) 밖, 알아채는 거리(28m) 안
            field.IssueAttack(new[] { hero }, weak);

            Run(field, 30f, () => !field.IsAlive(weak));
            Assert.IsFalse(field.IsAlive(weak));
            Run(field, 1f);

            Assert.That(field.TargetOf(hero), Is.EqualTo(far));
        }

        [Test]
        public void 싸운_유닛도_알아채는_거리_28m_밖의_적은_찾지_않는다()
        {
            // 사용자 결정 2026-12-26 "싸운 부대가 온 맵으로 쫓아감 → 28m 제한" (이전: 온 맵)
            using var field = OpenField();
            var hero = field.Spawn(UnitCatalog.HeavyCavalry, 0, new float2(0, 0));
            var weak = field.Spawn(UnitCatalog.Archer, 1, new float2(3, 0));
            field.Spawn(UnitCatalog.Archer, 1, new float2(SquadRules.NoticeRange + 15f, 0));
            field.IssueAttack(new[] { hero }, weak);

            Run(field, 30f, () => !field.IsAlive(weak));
            Assert.IsFalse(field.IsAlive(weak));
            Run(field, 1f);

            Assert.That(field.TargetOf(hero), Is.EqualTo(Entity.Null));
        }

        [Test]
        public void 싸운_적_없는_유닛은_시야_밖_적을_쫓지_않는다()
        {
            using var field = OpenField();
            var idle = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(40, 0));
            Run(field, 1f);
            Assert.That(field.TargetOf(idle), Is.EqualTo(Entity.Null));
        }

        [Test]
        public void 지정_대상을_쫓다가_사거리_안의_적에게_맞으면_그_적부터_반격한다()
        {
            using var field = OpenField();
            var chaser = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var farTarget = field.Spawn(UnitCatalog.Archer, 1, new float2(30, 0));
            var ambusher = field.Spawn(UnitCatalog.Dagger, 1, new float2(1.5f, 0.5f));
            field.IssueAttack(new[] { chaser }, farTarget);
            field.IssueAttack(new[] { ambusher }, chaser);

            Run(field, 2f, () => field.TargetOf(chaser) == ambusher);

            Assert.That(field.TargetOf(chaser), Is.EqualTo(ambusher));
        }

        [Test]
        public void 맞으면_근처에서_쉬던_아군도_반응한다()
        {
            using var field = OpenField();
            var victim = field.Spawn(UnitCatalog.Spearman, 0, new float2(0, 0));
            var buddy = field.Spawn(UnitCatalog.Spearman, 0, new float2(6, 0));
            var archer = field.Spawn(UnitCatalog.Longbowman, 1, new float2(-19, 0));   // 창병 시야(14m) 밖에서 사격

            Run(field, 5f, () => field.TargetOf(buddy) != Entity.Null);

            Assert.That(field.TargetOf(buddy), Is.EqualTo(archer));
            Assert.That(field.TargetOf(victim), Is.EqualTo(archer));
        }

        [Test]
        public void 공격_이동은_가는_길의_적과_싸운다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-30, 0));
            var enemy = field.Spawn(UnitCatalog.Archer, 1, new float2(0, 4));
            field.IssueAttackMove(new[] { unit }, new float2(30, 0));
            Run(field, 15f, () => field.TargetOf(unit) == enemy);
            Assert.That(field.TargetOf(unit), Is.EqualTo(enemy));
        }

        [Test]
        public void 공격_이동은_적을_잡은_뒤_목표_지점까지_간다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.HeavyCavalry, 0, new float2(-30, 0));
            var enemy = field.Spawn(UnitCatalog.Archer, 1, new float2(0, 4));
            var destination = new float2(30, 0);
            field.IssueAttackMove(new[] { unit }, destination);

            Run(field, 40f, () => !field.IsAlive(enemy) && !field.MotionOf(unit).IsMoving && math.distance(field.PositionOf(unit), destination) < 0.5f);

            Assert.IsFalse(field.IsAlive(enemy));
            Assert.That(math.distance(field.PositionOf(unit), destination), Is.LessThan(0.5f), $"목표에 도착하지 않음: {field.PositionOf(unit)}");
        }

        [Test]
        public void 일반_이동은_적을_무시하고_지나간다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-30, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(0, 6));
            field.IssueMove(new[] { unit }, new float2(30, 0));
            Run(field, 8f);
            Assert.That(field.TargetOf(unit), Is.EqualTo(Entity.Null));
        }

        [Test]
        public void 정지_명령은_교전_상태를_초기화한다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(2, 0));
            Run(field, 1f);
            Assert.That(field.TargetOf(unit), Is.EqualTo(enemy));

            field.Stop(new[] { unit });

            Assert.That(field.TargetOf(unit), Is.EqualTo(Entity.Null));
            Assert.IsFalse(field.CombatOf(unit).HasEngaged);
        }

        [Test]
        public void 막힌_슬롯은_근처에서_진척이_없으면_도착으로_처리한다()
        {
            // 폭 1칸 막다른 통로. 끝 칸에 아군이 서 있어 비킬 곳이 없다.
            var map = new TerrainMap(20, 20, 2f, TerrainType.Cliff);
            map.Fill(2, 10, 15, 10, TerrainType.Field);
            using var field = new Battlefield(map);
            var end = map.CenterOf(15, 10);
            field.Spawn(UnitCatalog.Swordsman, 0, end);
            var mover = field.Spawn(UnitCatalog.Swordsman, 0, map.CenterOf(3, 10));
            field.IssueMove(new[] { mover }, end);

            Run(field, 20f);

            Assert.IsFalse(field.MotionOf(mover).IsMoving, "막힌 슬롯 앞에서 멈춰야 함");
            Assert.That(field.OrderOf(mover).Kind, Is.EqualTo(OrderKind.None));
            Assert.That(math.distance(field.PositionOf(mover), end), Is.LessThan(3f));
        }

        [Test]
        public void 닿을_수_없는_적은_포기하고_다른_적을_공격한다()
        {
            // 적 A 는 절벽에 완전히 둘러싸인 칸에 있다. 적 B 는 들판에 있다.
            var map = new TerrainMap(40, 40, 2f);
            map.Fill(24, 18, 28, 22, TerrainType.Cliff);
            map[26, 20] = TerrainType.Field;
            using var field = new Battlefield(map);
            var rider = field.Spawn(UnitCatalog.SwordCavalry, 0, map.CenterOf(18, 20));
            var trapped = field.Spawn(UnitCatalog.Archer, 1, map.CenterOf(26, 20));
            var reachable = field.Spawn(UnitCatalog.Archer, 1, map.CenterOf(18, 27));

            field.IssueAttack(new[] { rider }, trapped);
            Run(field, 6f, () => field.TargetOf(rider) == reachable || !field.IsAlive(reachable));

            Assert.IsTrue(field.TargetOf(rider) == reachable || !field.IsAlive(reachable), "닿을 수 없는 적을 포기하고 닿는 적을 노려야 함");
            Assert.IsTrue(field.IsAlive(trapped));
            Assert.That(field.ChaseBuilds, Is.GreaterThan(0), "막힌 대상은 추격 흐름장으로 판단");
        }

        [Test]
        public void 닿을_수_없는_적_둘을_번갈아_쫓지_않고_공격_이동을_이어_간다()
        {
            // 길 양쪽(시야 안)에 절벽에 갇힌 적 둘. 한 명만 기억하면 A→B→A 를 끝없이 번갈아 쫓는다.
            var map = new TerrainMap(60, 60, 2f);
            map.Fill(18, 33, 22, 37, TerrainType.Cliff);
            map[20, 35] = TerrainType.Field;
            map.Fill(18, 23, 22, 27, TerrainType.Cliff);
            map[20, 25] = TerrainType.Field;
            using var field = new Battlefield(map);
            var rider = field.Spawn(UnitCatalog.SwordCavalry, 0, map.CenterOf(5, 30));
            var a = field.Spawn(UnitCatalog.Swordsman, 1, map.CenterOf(20, 35));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, map.CenterOf(20, 25));
            var destination = map.CenterOf(55, 30);
            field.IssueAttackMove(new[] { rider }, destination);

            Run(field, 40f, () => math.distance(field.PositionOf(rider), destination) < 2f);

            Assert.That(math.distance(field.PositionOf(rider), destination), Is.LessThan(2f), $"목표에 닿지 못함: {field.PositionOf(rider)}");
            Assert.IsTrue(field.IsAlive(a) && field.IsAlive(b));
        }

        [Test]
        public void 순찰은_두_지점을_오가고_정지하면_끝난다()
        {
            using var field = OpenField();
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20, 2));
            field.IssuePatrol(new[] { a, b }, new float2(20, 0));
            Assert.IsTrue(field.IsPatrolling(a));

            float maxX = float.MinValue;
            for (int i = 0; i < 20 * 60; i++) { field.Tick(); maxX = math.max(maxX, field.PositionOf(a).x); }
            Assert.That(maxX, Is.GreaterThan(15f), "목표 쪽 끝에 닿아야 함");

            float minXAfter = float.MaxValue;
            for (int i = 0; i < 20 * 60; i++) { field.Tick(); minXAfter = math.min(minXAfter, field.PositionOf(a).x); }
            Assert.That(minXAfter, Is.LessThan(-15f), "출발점 쪽으로 돌아와야 함");
            Assert.IsTrue(field.IsPatrolling(a));

            field.Stop(new[] { a, b });
            Assert.IsFalse(field.IsPatrolling(a));
        }

        [Test]
        public void 순찰_중_적을_만나면_싸운다()
        {
            using var field = OpenField();
            var guard = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-20, 0));
            var enemy = field.Spawn(UnitCatalog.Dagger, 1, new float2(10, 0));
            field.IssuePatrol(new[] { guard }, new float2(20, 0));
            Run(field, 30f, () => !field.IsAlive(enemy));
            Assert.IsTrue(!field.IsAlive(enemy) || field.HealthOf(enemy) < UnitCatalog.Dagger.Stats.MaxHp, "순찰 경로의 적과 싸워야 함");
        }

        [Test]
        public void 같은_전투를_두_번_돌리면_결과가_같다()
        {
            string Play()
            {
                using var field = OpenField();
                var a = new System.Collections.Generic.List<Entity>();
                var b = new System.Collections.Generic.List<Entity>();
                for (int i = 0; i < 60; i++)
                {
                    a.Add(field.Spawn(i % 3 == 0 ? UnitCatalog.Archer : UnitCatalog.Spearman, 0, new float2(-20 + (i % 6), -5 + i / 6)));
                    b.Add(field.Spawn(i % 3 == 0 ? UnitCatalog.Crossbowman : UnitCatalog.Swordsman, 1, new float2(20 - (i % 6), -5 + i / 6)));
                }
                field.IssueAttackMove(a, new float2(20, 0));
                field.IssueAttackMove(b, new float2(-20, 0));
                field.Run(15f);
                var sb = new System.Text.StringBuilder();
                foreach (var u in a) sb.Append(field.IsAlive(u) ? $"{field.PositionOf(u).x:R},{field.HealthOf(u):R};" : "x;");
                foreach (var u in b) sb.Append(field.IsAlive(u) ? $"{field.PositionOf(u).x:R},{field.HealthOf(u):R};" : "x;");
                return sb.ToString();
            }

            string first = Play();
            Assert.That(first, Does.Contain("x;"), "15초 안에 누군가 죽어야 실제 전투를 비교한 것");
            Assert.That(Play(), Is.EqualTo(first));
        }
    }
}
