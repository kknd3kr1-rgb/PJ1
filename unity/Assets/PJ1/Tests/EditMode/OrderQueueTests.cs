using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 명령 예약·집결 지점 (사용자 결정 2026-12-27, docs/game-design.md 13-20): Shift 명령은 차례 끝에 붙고 Shift 없는 명령이 차례를 지운다.
    /// 인원 절반 넘게 마치면 다음 단계, 병영의 집결 지점을 거쳐 부대로, 저장·불러오기에 차례가 남는다.
    /// </summary>
    public class OrderQueueTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        static List<Entity> Group(Battlefield field, float2 at, int count = 4)
        {
            var list = new List<Entity>();
            for (int i = 0; i < count; i++) list.Add(field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i * 1.2f, 0)));
            return list;
        }

        static float2 Center(Battlefield field, IEnumerable<Entity> units)
        {
            var alive = units.Where(field.IsAlive).ToList();
            var c = float2.zero;
            foreach (var u in alive) c += field.PositionOf(u);
            return c / alive.Count;
        }

        static QueuedOrder Move(float x, float y) => new QueuedOrder { Kind = QueuedOrderKind.Move, At = new float2(x, y) };

        [Test]
        public void 세_단계를_차례로_간다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Group(field, new float2(-20, -20));
            Assert.IsTrue(field.QueueOrder(0, units, Move(10, -20)));
            Assert.IsTrue(field.QueueOrder(0, units, Move(10, 10)));
            Assert.IsTrue(field.QueueOrder(0, units, Move(-20, 10)));
            Assert.That(field.QueueOf(units[0]).Index, Is.EqualTo(0), "놀던 무리는 첫 단계를 바로 시작한다");
            Assert.That(field.QueueOf(units[0]).Steps.Count, Is.EqualTo(3));

            bool sawFirst = false, sawSecond = false;
            for (int i = 0; i < 120 && field.QueueOf(units[0]) != null; i++)
            {
                Run(field, 0.5f);
                var c = Center(field, units);
                if (math.distance(c, new float2(10, -20)) < 6f) sawFirst = true;
                if (sawFirst && math.distance(c, new float2(10, 10)) < 6f) sawSecond = true;
            }
            Assert.IsTrue(sawFirst && sawSecond, "첫째·둘째 지점을 차례로 거친다");
            Assert.That(field.QueueOf(units[0]), Is.Null, "마지막 단계를 마치면 차례가 사라진다");
            Assert.That(math.distance(Center(field, units), new float2(-20, 10)), Is.LessThan(6f), "셋째 지점에 선다");
        }

        [Test]
        public void Shift_없는_명령은_차례를_지운다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Group(field, new float2(-20, -20));
            field.QueueOrder(0, units, Move(10, -20));
            field.QueueOrder(0, units, Move(10, 10));
            Assert.That(field.QueueOf(units[0]), Is.Not.Null);
            field.IssueMove(units, new float2(-30, -30));
            foreach (var u in units) Assert.That(field.QueueOf(u), Is.Null);
            Run(field, 15f);
            Assert.That(math.distance(Center(field, units), new float2(-30, -30)), Is.LessThan(6f), "새 명령만 따른다");
        }

        [Test]
        public void 차례는_여덟_단계까지()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Group(field, new float2(0, 0));
            field.IssueMove(units, new float2(30, 0));   // 바쁜 무리: 지금 명령 뒤에 쌓인다
            for (int i = 0; i < Battlefield.MaxQueuedOrders; i++) Assert.IsTrue(field.QueueOrder(0, units, Move(i, 10)));
            Assert.IsFalse(field.QueueOrder(0, units, Move(0, 20)), "아홉째는 받지 않는다");
        }

        [Test]
        public void 절반_넘게_마치면_늦은_유닛을_기다리지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(150, 100, 2f));
            var near = Group(field, new float2(0, 0), 3);
            var far = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-120, 0));
            var all = near.Append(far).ToList();
            field.IssueMove(all, new float2(10, 0));   // 셋은 금방, 하나는 한참 걸린다
            Assert.IsTrue(field.QueueOrder(0, all, Move(10, 80)));
            Assert.That(field.QueueOf(far).Index, Is.EqualTo(-1), "하던 명령을 마치는 중");
            Run(field, 10f);
            Assert.That(math.distance(field.PositionOf(far), new float2(10, 0)), Is.GreaterThan(30f), "늦은 유닛은 아직 멀다");
            Assert.That(field.QueueOf(far).Index, Is.EqualTo(0), "셋(4명 중 절반 넘게)이 닿았으니 다음 단계로");
            Assert.That(field.OrderOf(near[0]).Kind, Is.EqualTo(OrderKind.Move), "다음 지점으로 간다");
        }

        [Test]
        public void 공격_예약은_대상이_쓰러지면_다음_단계로()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var units = Group(field, new float2(0, 0));
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(6, 0));
            field.IssueMove(units, new float2(0, 2));
            Assert.IsTrue(field.QueueOrder(0, units, new QueuedOrder { Kind = QueuedOrderKind.Attack, Target = enemy }));
            Assert.IsTrue(field.QueueOrder(0, units, Move(-20, 20)));
            for (int i = 0; i < 80 && field.IsAlive(enemy); i++) Run(field, 0.5f);
            Assert.IsFalse(field.IsAlive(enemy), "넷이 함께 친다");
            Run(field, 20f);
            Assert.That(math.distance(Center(field, units), new float2(-20, 20)), Is.LessThan(6f), "그다음 지점으로 간다");
        }

        [Test]
        public void 새_병력은_집결_지점을_거쳐_부대로_간다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, 1000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 14));
            var veteran = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, -60));   // 먼저 있던 부대원 (집결 지점과 반대쪽)
            field.SquadsOf(0).EnlistNew(veteran, s => s.Index == 0);
            field.SetRallySquad(barracks, 0);
            var rally = new float2(50, 40);
            field.SetRallyPoint(barracks, rally);
            Assert.That(field.RallyPointOf(barracks), Is.Not.Null);

            Assert.That(field.Train(barracks, UnitCatalog.Swordsman), Is.EqualTo(TrainResult.Ok));
            List<Entity> recruits = null;
            for (int i = 0; i < 120 && recruits == null; i++)
            {
                Run(field, 0.25f);
                var fresh = field.SquadsOf(0).Squads[0].Units.Where(u => u != veteran && field.IsAlive(u)).ToList();
                if (fresh.Count > 0) recruits = fresh;
            }
            Assert.That(recruits, Is.Not.Null, "훈련이 끝나 부대에 든다");
            Assert.IsTrue(recruits.All(field.IsGoingToRally), "먼저 집결 지점으로 간다");

            bool reachedRally = false;
            for (int i = 0; i < 200; i++)
            {
                Run(field, 0.5f);
                if (math.distance(Center(field, recruits), rally) < SquadRules.JoinRadius) reachedRally = true;
                if (reachedRally && math.distance(Center(field, recruits), field.PositionOf(veteran)) < SquadRules.JoinRadius + 4f) break;
            }
            Assert.IsTrue(reachedRally, "집결 지점에 닿는다");
            Assert.IsFalse(recruits.Any(field.IsGoingToRally));
            Assert.That(math.distance(Center(field, recruits), field.PositionOf(veteran)), Is.LessThan(SquadRules.JoinRadius + 4f), "그다음 부대로 간다");
        }

        [Test]
        public void 차례와_집결_지점은_저장_뒤에도_남는다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 160 });
            var field = session.Battlefield;
            var home = session.StartOf(0);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, home + new float2(-30, 0));
            field.SetRallyPoint(barracks, home + new float2(-30, 30));
            var units = Group(field, home + new float2(20, -20));
            field.QueueOrder(0, units, Move(home.x + 40, home.y - 20));
            field.QueueOrder(0, units, Move(home.x + 40, home.y + 10));
            for (int i = 0; i < 60; i++) session.Tick();

            var saved = SaveGame.Save(session);
            using var loaded = SaveGame.Load(saved);
            var lf = loaded.Battlefield;
            var queued = lf.UnitsOf(0).Where(u => lf.QueueOf(u) != null).ToList();
            Assert.That(queued.Count, Is.EqualTo(units.Count), "묶음 번호가 남는다");
            var queue = lf.QueueOf(queued[0]);
            Assert.That(queue.Steps.Count, Is.EqualTo(2));
            Assert.That(queue.Index, Is.EqualTo(0));
            Assert.IsTrue(lf.AllBuildingEntities().Any(b => lf.RallyPointOf(b) != null), "집결 지점이 남는다");
            CollectionAssert.AreEqual(saved, SaveGame.Save(loaded), "다시 저장하면 같은 바이트");
        }
    }
}
