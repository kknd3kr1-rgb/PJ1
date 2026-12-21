using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>규칙 시뮬레이션(Battlefield)의 이동 명령·대열·지형 속도·밀어내기·투사체·피해.</summary>
    public class BattlefieldMoveTests
    {
        static Battlefield OpenField() => new Battlefield(new TerrainMap(60, 60, 2f));

        // ── 그룹 이동 (core GroupMoveTests) ──

        [Test]
        public void 함께_이동하면_빠른_기병도_가장_느린_망치병_속도로_간다()
        {
            using var field = OpenField();
            var cavalry = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-40, 0));
            var hammer = field.Spawn(UnitCatalog.Hammerman, 0, new float2(-40, 3));
            field.IssueMove(new[] { cavalry, hammer }, new float2(40, 1.5f));

            field.Run(4f);

            float slowest = UnitCatalog.Hammerman.Stats.MoveSpeed * 4f;
            float cav = field.MotionOf(cavalry).DistanceTravelled, ham = field.MotionOf(hammer).DistanceTravelled;
            Assert.That(cav, Is.LessThanOrEqualTo(slowest * 1.05f), $"기병 {cav:F1}m");
            Assert.That(ham, Is.GreaterThanOrEqualTo(slowest * 0.8f), $"망치병 {ham:F1}m");
            Assert.That(cav - ham, Is.InRange(-1.5f, 1.5f));
        }

        [Test]
        public void 뛰기면_각자_속도로_가고_명령은_그대로다()
        {
            using var field = OpenField();
            var cavalry = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-40, 0));
            var hammer = field.Spawn(UnitCatalog.Hammerman, 0, new float2(-40, 3));
            field.IssueMove(new[] { cavalry, hammer }, new float2(40, 1.5f));
            var slot = field.OrderOf(cavalry).Slot;
            field.Sprint(new[] { cavalry, hammer });

            field.Run(4f);

            float slowest = UnitCatalog.Hammerman.Stats.MoveSpeed * 4f;
            float cav = field.MotionOf(cavalry).DistanceTravelled;
            Assert.That(cav, Is.GreaterThan(slowest * 1.5f), $"기병 {cav:F1}m (함께 가면 {slowest:F1}m)");
            Assert.That(field.OrderOf(cavalry).Kind, Is.EqualTo(OrderKind.Move));
            Assert.That(field.OrderOf(cavalry).Slot, Is.EqualTo(slot), "진형 자리는 그대로");
        }

        [Test]
        public void 병종마다_이동_속도가_모두_다르다()
        {
            var speeds = UnitCatalog.All.Select(t => t.Stats.MoveSpeed).ToList();
            Assert.That(speeds.Distinct().Count(), Is.EqualTo(speeds.Count), string.Join(", ", UnitCatalog.All.Select(t => $"{t.Key} {t.Stats.MoveSpeed}")));
            // 무기가 가벼울수록 빠르다: 단검 > 검 > 창 > 망치
            Assert.That(UnitCatalog.Dagger.Stats.MoveSpeed, Is.GreaterThan(UnitCatalog.Swordsman.Stats.MoveSpeed));
            Assert.That(UnitCatalog.Swordsman.Stats.MoveSpeed, Is.GreaterThan(UnitCatalog.Spearman.Stats.MoveSpeed));
            Assert.That(UnitCatalog.Spearman.Stats.MoveSpeed, Is.GreaterThan(UnitCatalog.Hammerman.Stats.MoveSpeed));
            // 기병은 어떤 보병보다 빠르다
            float fastestFoot = UnitCatalog.All.Where(t => !t.Stats.Mounted).Max(t => t.Stats.MoveSpeed);
            foreach (var t in UnitCatalog.All.Where(t => t.Stats.Mounted))
                Assert.That(t.Stats.MoveSpeed, Is.GreaterThan(fastestFoot), t.Key);
        }

        [Test]
        public void 단일_병종은_제_속도로_가고_섞인_부대는_가장_느린_병종을_따른다()
        {
            using var field = OpenField();
            var daggers = new[] { field.Spawn(UnitCatalog.Dagger, 0, new float2(-40, 10)), field.Spawn(UnitCatalog.Dagger, 0, new float2(-40, 12)) };
            field.IssueMove(daggers, new float2(40, 11));
            var mixed = new[] { field.Spawn(UnitCatalog.Dagger, 0, new float2(-40, -10)), field.Spawn(UnitCatalog.Spearman, 0, new float2(-40, -12)) };
            field.IssueMove(mixed, new float2(40, -11));

            field.Run(4f);

            float dagger = UnitCatalog.Dagger.Stats.MoveSpeed * 4f, spear = UnitCatalog.Spearman.Stats.MoveSpeed * 4f;
            Assert.That(field.MotionOf(daggers[0]).DistanceTravelled, Is.GreaterThan(spear * 1.15f), "단검병끼리는 단검병 속도");
            Assert.That(field.MotionOf(mixed[0]).DistanceTravelled, Is.LessThanOrEqualTo(spear * 1.05f), "섞인 부대의 단검병은 창병 속도");
            Assert.That(field.MotionOf(mixed[1]).DistanceTravelled, Is.GreaterThanOrEqualTo(spear * 0.8f));
            Assert.That(field.MotionOf(daggers[0]).DistanceTravelled, Is.LessThanOrEqualTo(dagger * 1.05f));
        }

        [Test]
        public void 혼자_이동하는_기병은_제_속도로_간다()
        {
            using var field = OpenField();
            var cavalry = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-40, 0));
            field.IssueMove(new[] { cavalry }, new float2(40, 0));

            field.Run(4f);

            Assert.That(field.MotionOf(cavalry).DistanceTravelled, Is.GreaterThan(UnitCatalog.Hammerman.Stats.MoveSpeed * 4f * 1.5f));
        }

        [Test]
        public void 다음_명령을_혼자_받으면_그룹_속도_제한이_풀린다()
        {
            using var field = OpenField();
            var cavalry = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-40, 0));
            var hammer = field.Spawn(UnitCatalog.Hammerman, 0, new float2(-40, 3));
            field.IssueMove(new[] { cavalry, hammer }, new float2(40, 1.5f));
            field.Run(1f);

            field.IssueMove(new[] { cavalry }, new float2(40, -20));
            float before = field.MotionOf(cavalry).DistanceTravelled;
            field.Run(3f);

            Assert.That(field.MotionOf(cavalry).DistanceTravelled - before, Is.GreaterThan(UnitCatalog.Hammerman.Stats.MoveSpeed * 3f * 1.5f));
        }

        [Test]
        public void 무리가_목표에_도착해_대열로_서고_명령이_끝난다()
        {
            using var field = OpenField();
            var units = new List<Entity>();
            for (int i = 0; i < 16; i++)
                units.Add(field.Spawn(UnitCatalog.Swordsman, 0, new float2(-30 + (i % 4) * 1.2f, -30 + (i / 4) * 1.2f)));
            var target = new float2(20, 20);
            field.IssueMove(units, target);

            field.Run(30f);

            foreach (var u in units)
            {
                Assert.That(field.OrderOf(u).Kind, Is.EqualTo(OrderKind.None), "명령이 끝나야 함");
                Assert.That(math.distance(field.PositionOf(u), target), Is.LessThan(6f));
            }
            // 대열 간격(반경×2.4)으로 서서 거의 겹치지 않는다
            float minGap = float.MaxValue;
            for (int i = 0; i < units.Count; i++)
                for (int j = i + 1; j < units.Count; j++)
                    minGap = math.min(minGap, math.distance(field.PositionOf(units[i]), field.PositionOf(units[j])));
            Assert.That(minGap, Is.GreaterThan(UnitCatalog.Swordsman.Stats.Radius * 2f * 0.9f));
        }

        [Test]
        public void 벽을_흐름장으로_돌아가_목표에_닿는다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(15, 0, 15, 16, TerrainType.Cliff);   // y 4m 위로만 틈 (돌아가는 동안에도 목표와 계속 가까워지는 배치)
            using var field = new Battlefield(map);
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-10, -6));
            var target = new float2(10, -6);
            field.IssueMove(new[] { unit }, target);

            field.Run(30f);

            Assert.That(math.distance(field.PositionOf(unit), target), Is.LessThan(0.5f));
            Assert.That(field.FlowBuilds, Is.EqualTo(1));
        }

        [Test]
        public void 목표에서_8초_넘게_멀어지는_큰_우회도_멈추지_않고_목표에_닿는다()
        {
            // 가운데 절벽 벽은 맨 위쪽 10m 만 트여 있다: 목표 바로 옆에서 시작하지만 50m 넘게 멀어졌다가 돌아와야 한다
            var map = new TerrainMap(60, 60, 2f);
            map.Fill(30, 0, 30, 54, TerrainType.Cliff);
            using var field = new Battlefield(map);
            var start = map.CenterOf(26, 6);
            var target = map.CenterOf(34, 6);
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, start);
            field.IssueMove(new[] { unit }, target);

            field.Run(15f);
            Assert.That(field.OrderOf(unit).Kind, Is.Not.EqualTo(OrderKind.None), "우회하느라 멀어지는 중에도 명령이 이어진다");

            field.Run(60f);
            Assert.That(math.distance(field.PositionOf(unit), target), Is.LessThan(1f), "벽 위쪽 틈을 돌아 목표에 닿음");
        }

        [Test]
        public void 흐름장은_명령_후_정해진_틱이_지나야_붙는다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 0));
            field.IssueMove(new[] { unit }, new float2(40, 0));
            int slot = field.OrderOf(unit).FlowSlot;

            for (int i = 0; i < Battlefield.FlowApplyDelayTicks - 1; i++) field.Tick();
            var context = field.EntityManager.CreateEntityQuery(typeof(BattleContext)).GetSingleton<BattleContext>();
            Assert.IsFalse(context.Flows.IsReady(slot));

            field.Tick();
            context = field.EntityManager.CreateEntityQuery(typeof(BattleContext)).GetSingleton<BattleContext>();
            Assert.IsTrue(context.Flows.IsReady(slot));
        }

        [Test]
        public void 숲에서는_느리고_도로에서는_빠르다()
        {
            var map = new TerrainMap(60, 60, 2f);
            map.Fill(0, 0, 59, 19, TerrainType.Forest);
            map.Fill(0, 40, 59, 59, TerrainType.PavedRoad);
            using var field = new Battlefield(map);
            var inForest = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, -40));
            var onRoad = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 40));
            var onField = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 0));
            field.IssueMove(new[] { inForest }, new float2(40, -40));
            field.IssueMove(new[] { onRoad }, new float2(40, 40));
            field.IssueMove(new[] { onField }, new float2(40, 0));

            field.Run(3f);

            float forest = field.MotionOf(inForest).DistanceTravelled;
            float road = field.MotionOf(onRoad).DistanceTravelled;
            float plain = field.MotionOf(onField).DistanceTravelled;
            Assert.That(forest, Is.LessThan(plain));
            Assert.That(road, Is.GreaterThan(plain));
            Assert.That(plain, Is.EqualTo(UnitCatalog.Swordsman.Stats.MoveSpeed * 3f).Within(0.1f));
        }

        [Test]
        public void 정지_명령을_받으면_그_자리에_선다()
        {
            using var field = OpenField();
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-40, 0));
            field.IssueMove(new[] { unit }, new float2(40, 0));
            field.Run(1f);
            field.Stop(new[] { unit });
            var stopped = field.PositionOf(unit);
            field.Run(1f);
            Assert.That(math.distance(field.PositionOf(unit), stopped), Is.LessThan(1e-4f));
            Assert.IsFalse(field.MotionOf(unit).IsMoving);
        }

        // ── 밀어내기 ──

        [Test]
        public void 같은_자리_같은_방향으로_겹쳐_나온_같은_팀_유닛은_서로_떨어진다()
        {
            // 같은 건물에서 훈련돼 같은 자리·같은 방향으로 나온 경우: 예전에는 둘이 같은 쪽으로 같이 밀려 영영 겹쳐 있었다
            using var field = OpenField();
            var a = field.Spawn(UnitCatalog.Worker, 0, new float2(0, 0), new float2(0, -1));
            var b = field.Spawn(UnitCatalog.Worker, 0, new float2(0, 0), new float2(0, -1));
            field.Tick();
            float r = UnitCatalog.Worker.Stats.Radius;
            Assert.That(math.distance(field.PositionOf(a), field.PositionOf(b)), Is.EqualTo(r * 2f).Within(1e-3f), "한 틱 만에 딱 붙은 거리로 떨어짐");
        }

        [Test]
        public void 겹친_정지_유닛은_반씩_밀려_딱_붙는다()
        {
            using var field = OpenField();
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, new float2(0.2f, 0));
            field.Tick();
            float r = UnitCatalog.Swordsman.Stats.Radius;
            Assert.That(math.distance(field.PositionOf(a), field.PositionOf(b)), Is.EqualTo(r * 2f).Within(1e-4f));
            Assert.That(field.PositionOf(a).x, Is.EqualTo(0.1f - r).Within(1e-4f), "둘이 같은 몫만큼 밀림");
        }

        [Test]
        public void 정지한_유닛이_움직이는_유닛보다_많이_비켜준다()
        {
            PushShareCheck(selfMoving: true, otherMoving: false, expected: 0.2f);
            PushShareCheck(selfMoving: false, otherMoving: true, expected: 0.8f);
            PushShareCheck(selfMoving: true, otherMoving: true, expected: 0.5f);
        }

        static void PushShareCheck(bool selfMoving, bool otherMoving, float expected)
            => Assert.That(UnitMovement.PushShare(selfMoving, otherMoving), Is.EqualTo(expected));

        [Test]
        public void 밀린_자리가_통행_불가면_밀리지_않는다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(0, 0, 14, 29, TerrainType.Cliff);   // x < 0 은 절벽
            using var field = new Battlefield(map);
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0.1f, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 0, new float2(0.3f, 0));
            field.Tick();
            Assert.That(field.PositionOf(a).x, Is.EqualTo(0.1f).Within(1e-5f), "절벽 쪽으로는 안 밀림");
            Assert.That(field.PositionOf(b).x, Is.GreaterThan(0.3f));
        }

        [Test]
        public void 같은_명령이면_같은_결과가_나온다()
        {
            string Play()
            {
                using var field = OpenField();
                var a = new List<Entity>();
                var b = new List<Entity>();
                for (int i = 0; i < 100; i++)
                {
                    a.Add(field.Spawn(UnitCatalog.Spearman, 0, new float2(-20 + (i % 10), -5 + i / 10)));
                    b.Add(field.Spawn(UnitCatalog.Swordsman, 1, new float2(20 - (i % 10), -5 + i / 10)));
                }
                field.IssueMove(a, new float2(10, 0));   // 서로를 향해 걸어 겹친다
                field.IssueMove(b, new float2(-10, 0));
                field.Run(10f);
                return string.Join(";", a.Concat(b).Select(u => { if (!field.IsAlive(u)) return "x"; var p = field.PositionOf(u); return $"{p.x:R},{p.y:R}"; }));   // 도착 뒤에는 서로 싸운다
            }

            Assert.That(Play(), Is.EqualTo(Play()));
        }

        // ── 투사체·피해 ──

        [Test]
        public void 투사체는_날아가_닿으면_피해를_주고_예약_피해를_돌려놓는다()
        {
            using var field = OpenField();
            var archer = field.Spawn(UnitCatalog.Archer, 0, new float2(0, 0));
            var target = field.Spawn(UnitCatalog.Swordsman, 0, new float2(10, 0));   // 같은 팀: 자동 교전 없이 투사체만 본다
            float hp = field.HealthOf(target);
            field.FireProjectile(archer, target, 7f);
            Assert.That(field.EntityManager.GetComponentData<IncomingDamage>(target).Value, Is.EqualTo(7f));

            float speed = UnitCatalog.Archer.Stats.ProjectileSpeed;
            int flightTicks = (int)math.ceil(10f / (speed * SimTime.TickSeconds));
            for (int i = 0; i < flightTicks - 2; i++) field.Tick();
            Assert.That(field.HealthOf(target), Is.EqualTo(hp), "아직 날아가는 중");

            for (int i = 0; i < 4; i++) field.Tick();
            Assert.That(field.HealthOf(target), Is.EqualTo(hp - 7f));
            Assert.That(field.EntityManager.GetComponentData<IncomingDamage>(target).Value, Is.EqualTo(0f));
            Assert.That(field.EntityManager.CreateEntityQuery(typeof(Projectile)).CalculateEntityCount(), Is.EqualTo(0));
        }

        [Test]
        public void 대상이_사라지면_투사체도_빗나가_사라진다()
        {
            using var field = OpenField();
            var archer = field.Spawn(UnitCatalog.Archer, 0, new float2(0, 0));
            var target = field.Spawn(UnitCatalog.Swordsman, 0, new float2(20, 0));
            field.FireProjectile(archer, target, 5f);
            field.AddDamage(archer, target, 10000f);   // 다음 틱에 죽는다
            field.Tick();
            Assert.IsFalse(field.IsAlive(target));
            field.Tick();
            Assert.That(field.EntityManager.CreateEntityQuery(typeof(Projectile)).CalculateEntityCount(), Is.EqualTo(0));
        }

        [Test]
        public void 같은_틱의_피해는_모두_적용되고_체력이_0_이하면_사라진다()
        {
            using var field = OpenField();
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-5, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, new float2(5, 0));
            float hp = field.HealthOf(b);
            field.AddDamage(a, b, hp * 0.6f);
            field.AddDamage(a, b, hp * 0.6f);
            field.AddDamage(b, a, 1f);   // 같은 틱에 서로 때리면 둘 다 받는다
            field.Tick();
            Assert.IsFalse(field.IsAlive(b));
            Assert.That(field.HealthOf(a), Is.EqualTo(UnitCatalog.Swordsman.Stats.MaxHp - 1f));
            Assert.That(field.CountAlive(1), Is.EqualTo(0));
            Assert.That(field.CountAlive(0), Is.EqualTo(1));
        }
    }
}
