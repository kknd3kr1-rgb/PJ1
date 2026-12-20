using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>화면용 틱 기록: 이번 틱에 죽은 유닛(DeadThisTick)·피해를 받은 유닛(HitThisTick).</summary>
    public class DeathHitEventTests
    {
        [Test]
        public void 맞은_틱에_피해_대상이_기록되고_다음_틱에_비워진다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-1, 0));
            var b = field.Spawn(UnitCatalog.Swordsman, 1, new float2(1, 0));
            field.IssueAttack(new[] { a }, b);

            int hitTick = -1;
            for (int i = 0; i < 600 && hitTick < 0; i++)
            {
                field.Tick();
                if (field.HitThisTick.Contains(b)) hitTick = field.TickNumber;
            }
            Assert.That(hitTick, Is.GreaterThan(0), "10초 안에 b 가 맞지 않음");

            // 피해를 받지 않는 틱이 오면 목록이 비워진다 (이전 틱 기록이 남지 않음)
            bool cleared = false;
            for (int i = 0; i < 600 && !cleared; i++)
            {
                field.Tick();
                cleared = field.HitThisTick.Length == 0;
            }
            Assert.IsTrue(cleared, "피해 기록이 다음 틱에 비워지지 않음");
        }

        [Test]
        public void 죽은_틱에_위치_병종_팀_방향이_기록된다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-1, 0));
            var b = field.Spawn(UnitCatalog.Scout, 1, new float2(1, 0), new float2(0, 1));
            field.IssueAttack(new[] { a }, b);

            DeadUnit? dead = null;
            float2 lastPosition = 0, lastFacing = 0;
            for (int i = 0; i < 60 * 60 && dead == null; i++)
            {
                if (field.IsAlive(b))
                {
                    lastPosition = field.PositionOf(b);
                    lastFacing = field.EntityManager.GetComponentData<Facing>(b).Value;
                }
                field.Tick();
                foreach (var d in field.DeadThisTick) dead = d;
            }

            Assert.That(dead.HasValue, "60초 안에 죽지 않음");
            var u = dead.Value;
            Assert.That(field.IsAlive(b), Is.False);
            Assert.That(u.Entity, Is.EqualTo(b));
            Assert.That(u.Team, Is.EqualTo(1));
            Assert.That(u.TypeId, Is.EqualTo(UnitCatalog.Scout.Id));
            Assert.That(math.distance(u.Position, lastPosition), Is.LessThan(1f), "죽은 자리가 마지막 위치와 멂");
            Assert.That(math.length(u.Facing), Is.EqualTo(1f).Within(0.01f));
            Assert.That(math.length(lastFacing), Is.GreaterThan(0f));

            field.Tick();
            Assert.That(field.DeadThisTick.Length, Is.EqualTo(0), "죽은 기록이 다음 틱에 비워지지 않음");
        }

        [Test]
        public void Ticked_는_틱마다_기록이_채워진_뒤_불린다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            var a = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-1, 0));
            var b = field.Spawn(UnitCatalog.Scout, 1, new float2(1, 0));
            field.IssueAttack(new[] { a }, b);
            int calls = 0, hits = 0, deaths = 0;
            field.Ticked += () =>
            {
                calls++;
                hits += field.HitThisTick.Count(e => e == b);
                deaths += field.DeadThisTick.Length;
            };
            for (int i = 0; i < 60 * 60 && field.IsAlive(b); i++) field.Tick();
            Assert.That(calls, Is.EqualTo(field.TickNumber));
            Assert.That(hits, Is.GreaterThan(0));
            Assert.That(deaths, Is.EqualTo(1));
        }

        [Test]
        public void 여럿이_한_틱에_죽으면_Id_순이다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var east = new float2(1, 0);
            var A = Formation.Grid(40, 1.1f, east).Select(o => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-6, 0) + o, east)).ToList();
            var B = Formation.Grid(40, 1.1f, -east).Select(o => field.Spawn(UnitCatalog.Dagger, 1, new float2(6, 0) + o, -east)).ToList();
            field.IssueAttackMove(A, new float2(6, 0));
            field.IssueAttackMove(B, new float2(-6, 0));

            int total = 0;
            for (int i = 0; i < 60 * 90 && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; i++)
            {
                field.Tick();
                var ids = field.DeadThisTick.Select(d => d.Id).ToArray();
                Assert.That(ids, Is.Ordered, "죽은 유닛이 Id 순이 아님");
                total += ids.Length;
            }
            Assert.That(total, Is.EqualTo(80 - field.CountAlive(0) - field.CountAlive(1)), "죽은 기록 수가 실제로 죽은 수와 다름");
        }

        [Test]
        public void 체력이_0_인_건물은_다음_틱_부서진_건물_목록에_하나_들고_그다음_틱에_비워진다()
        {
            using var field = new Battlefield(new TerrainMap(40, 40, 2f));
            field.StartEconomy(1);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(6, -4));
            field.SpawnBuilding(BuildingKind.Farm, 1, new float2(-20, 20));   // 남는 건물
            field.Tick();
            Assert.That(field.DestroyedBuildingsThisTick.Count, Is.EqualTo(0));

            field.EntityManager.SetComponentData(barracks, new Health { Value = 0f });
            int seen = -1;
            field.Ticked += () => seen = field.DestroyedBuildingsThisTick.Count;
            field.Tick();
            Assert.That(seen, Is.EqualTo(1), "Ticked 때 채워져 있음");
            var d = field.DestroyedBuildingsThisTick.Single();
            Assert.That(d.Kind, Is.EqualTo(BuildingKind.Barracks));
            Assert.That(d.Team, Is.EqualTo(1));
            Assert.That(math.distance(d.Position, new float2(6, -4)), Is.LessThan(0.01f));
            Assert.That(d.Radius, Is.EqualTo(BuildingCatalog.Barracks.Radius));
            Assert.That(d.Complete, Is.True);
            Assert.That(field.IsBuilding(barracks), Is.False, "엔티티는 지워짐");

            field.Tick();
            Assert.That(field.DestroyedBuildingsThisTick.Count, Is.EqualTo(0), "다음 틱에 비움");
        }
    }
}
