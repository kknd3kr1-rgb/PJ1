using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>경고 알림 (사용자 결정 2026-12-23, docs/game-design.md 13-15).</summary>
    public class TeamAlertsTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        static Battlefield Field()
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, 1000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            return field;
        }

        [Test]
        public void 같은_종류_같은_구역은_15초에_한_번()
        {
            using var field = Field();
            using var alerts = new TeamAlerts(field, 0);
            Assert.IsTrue(alerts.Raise(AlertKind.BuildingAttacked, new float2(5, 5), "가"));
            Assert.IsFalse(alerts.Raise(AlertKind.BuildingAttacked, new float2(20, 20), "나"), "같은 32m 구역");
            Assert.IsTrue(alerts.Raise(AlertKind.BuildingAttacked, new float2(40, 5), "다"), "다른 구역");
            Assert.IsTrue(alerts.Raise(AlertKind.BuildingDone, new float2(5, 5), "라"), "다른 종류");
            Run(field, 15.1f);
            Assert.IsTrue(alerts.Raise(AlertKind.BuildingAttacked, new float2(5, 5), "마"));
        }

        [Test]
        public void 최근_다섯_개를_새것부터_돌아가며_이동한다()
        {
            using var field = Field();
            using var alerts = new TeamAlerts(field, 0);
            Assert.IsNull(alerts.NextJump());
            for (int i = 0; i < 6; i++) alerts.Raise(AlertKind.SquadEngaged, new float2(i * 40f, 0), i.ToString());
            var order = Enumerable.Range(0, 6).Select(_ => alerts.NextJump().Value.Text).ToArray();
            Assert.That(order, Is.EqualTo(new[] { "5", "4", "3", "2", "1", "5" }));
            alerts.Raise(AlertKind.BuildingDone, float2.zero, "새것");
            Assert.That(alerts.NextJump().Value.Text, Is.EqualTo("새것"), "새 경고가 나면 그것부터");
        }

        [Test]
        public void 맞은_자리에_따라_본진_건물_부대로_나눠_알리고_남의_팀은_알리지_않는다()
        {
            using var field = Field();
            field.StartEconomy(1);
            var farm = field.SpawnBuilding(BuildingKind.Farm, 0, new float2(120, 0));
            var home = field.Spawn(UnitCatalog.Swordsman, 0, new float2(15, 0));
            var member = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-120, 0));
            field.SquadsOf(0).EnlistNew(member, s => s.Index == 2);
            var foe = field.Spawn(UnitCatalog.Swordsman, 1, new float2(-120, 100));
            using var alerts = new TeamAlerts(field, 0);
            var raised = new List<TeamAlert>();
            alerts.Raised += raised.Add;
            void HitAll()
            {
                foreach (var e in new[] { home, farm, member }) field.AddDamage(foe, e, 1f);
                field.AddDamage(home, foe, 1f);
                Run(field, 1f);
            }
            HitAll();
            Assert.That(raised.Select(a => a.Kind), Is.EquivalentTo(new[] { AlertKind.BaseAttacked, AlertKind.BuildingAttacked, AlertKind.SquadEngaged }));
            Assert.That(raised.Single(a => a.Kind == AlertKind.SquadEngaged).Text, Does.StartWith("F3"));
            HitAll();
            Assert.That(raised.Count, Is.EqualTo(3), "이어지는 싸움은 다시 알리지 않음");
        }

        [Test]
        public void 완성과_보급망_끊김을_알리고_처음부터_있던_것은_알리지_않는다()
        {
            using var field = Field();
            var middle = field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(60, 0));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(110, 0));
            var site = field.SpawnBuilding(BuildingKind.Farm, 0, new float2(0, 30), complete: false);
            using var alerts = new TeamAlerts(field, 0);
            Run(field, 1f);
            Assert.That(alerts.Recent.Count, Is.EqualTo(0));

            var b = field.BuildingOf(site);
            b.Complete = true;
            b.Progress = 1f;
            field.EntityManager.SetComponentData(site, b);
            field.EntityManager.SetComponentData(middle, new Health { Value = 0f });
            Run(field, 1f);
            Assert.That(alerts.Recent.Select(a => a.Kind), Is.EquivalentTo(new[] { AlertKind.BuildingDone, AlertKind.SupplyCut }));
            Assert.That(alerts.Recent.Single(a => a.Kind == AlertKind.SupplyCut).Position.x, Is.EqualTo(110f));
        }
    }
}
