using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>AI 보급망 넓히기 (사용자 결정 2026-12-23, docs/game-design.md 13-14 A).</summary>
    public class AiSupplyTests
    {
        static readonly float2 Home = new float2(-120, 0);

        /// <summary>밭 2·병영 1 이 있는 팀 0 과 armyX 에 선 부대 하나. 맵은 모두 풀밭이고 가로줄은 탐색한 곳.</summary>
        static Battlefield Setup(float armyX, float wood = 500f)
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 500f, wood: wood);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, 20));
            field.SpawnBuilding(BuildingKind.Farm, 0, Home + new float2(-20, -20));
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 22));
            field.Spawn(UnitCatalog.Worker, 0, Home + new float2(8, 0));
            var squad = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(armyX, i * 1.5f - 7f))).ToList();
            foreach (var u in squad) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            for (float x = -160; x <= 180; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));   // 줄을 따라 밝힌다
            field.Stop(field.UnitsOf(0).ToList());
            ScoutHelpers.Run(field, 0.5f);
            return field;
        }

        static List<float2> Stores(Battlefield field)
            => field.BuildingsOf(0).Where(b => field.BuildingOf(b).Kind == BuildingKind.Storehouse).Select(b => field.PositionOf(b)).ToList();

        [Test]
        public void 주력이_보급_밖이면_보급망_끝에서_주력_쪽으로_짓는다()
        {
            using var field = Setup(60f);
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(1));
            var p = Stores(field).Single();
            float d = math.distance(p, Home);
            Assert.That(d, Is.LessThanOrEqualTo(70f), "사령부 40 + 저장소 30: 보급망에 이어짐");
            Assert.That(p.x, Is.GreaterThan(Home.x + 40f), "주력 쪽으로 보급 범위 밖까지");
            ai.Think();
            Assert.That(Stores(field).Count, Is.EqualTo(1), "짓는 동안은 하나만");
        }

        [Test]
        public void 주력이_보급_안이거나_쉬움처럼_끄면_짓지_않는다()
        {
            using (var near = Setup(Home.x + 25f))
            {
                var ai = new TeamAi(near, 0);
                ai.Think();
                Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(0));
            }
            using var far = Setup(60f);
            var easy = new TeamAi(far, 0) { AllowFrontStorehouses = false };
            easy.Think();
            Assert.That(easy.FrontStorehousesPlaced, Is.EqualTo(0));
        }

        [Test]
        public void 끊긴_저장소가_있으면_그_사이를_먼저_잇는다()
        {
            using var field = Setup(Home.x + 25f);   // 주력은 보급 안이라 넓힐 일은 없다
            field.SpawnBuilding(BuildingKind.Storehouse, 0, new float2(-20, 0));   // 사령부와 100 > 70
            Assert.That(field.SupplySourcesOf(0).Count, Is.EqualTo(1));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(1));
            var p = Stores(field).OrderBy(s => math.distance(s, Home)).First();
            Assert.That(math.distance(p, Home), Is.LessThanOrEqualTo(70f));
            Assert.That(math.distance(p, new float2(-20, 0)), Is.LessThanOrEqualTo(60f), "이 저장소가 서면 둘 다 이어진다");
        }

        /// <summary>한 부대에서 일부만 요충지를 지켜도 앞에 나간 본대를 따라 저장소를 짓는다. 부대가 모두 요충지에 있으면 짓지 않는다 (2026-12-27).</summary>
        [Test]
        public void 일부만_요충지를_지켜도_본대_쪽으로_짓는다()
        {
            using (var field = Setup(60f))
            {
                var point = new float2(0, 70);
                field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.Pass, point, 12) });
                var guards = Enumerable.Range(0, 8).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, point + new float2(i * 1.5f - 5f, 0))).ToList();
                foreach (var u in guards) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
                field.Stop(guards);
                ScoutHelpers.Run(field, 1f);
                Assert.That(field.SquadsOf(0).Squads[0].Units.Count(u => field.StrategyOf(u).HeldPoint >= 0), Is.EqualTo(8), "같은 부대의 8기만 요충지에 있다");
                Assert.That(TeamAi.MainBody(field, field.SquadsOf(0).Squads[0]) is (float2 center, int count) && count == 10 && math.abs(center.x - 60f) < 3f && math.abs(center.y) < 3f,
                    "본대의 가운데는 주둔 병력에 끌려가지 않는다");
                var ai = new TeamAi(field, 0);
                ai.Think();
                Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(1));
            }
            using var held = Setup(60f);
            held.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.Pass, new float2(60, 0), 12) });
            ScoutHelpers.Run(held, 1f);
            var all = new TeamAi(held, 0);
            all.Think();
            Assert.That(all.FrontStorehousesPlaced, Is.EqualTo(0), "요충지에 선 병력은 보급 안");
        }

        [Test]
        public void 저장소_상한은_6개다()
        {
            using var field = Setup(150f);
            for (int i = 0; i < TeamAi.MaxAllStorehouses; i++) field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(-25 + i * 12, -32));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(0));
            Assert.That(Stores(field).Count, Is.EqualTo(TeamAi.MaxAllStorehouses));
        }

        [Test]
        public void 적이_있는_자리에는_짓지_않고_나무가_모자라면_기다린다()
        {
            using (var field = Setup(60f))
            {
                for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(-75 + i * 8, 0));
                var ai = new TeamAi(field, 0);
                ai.Think();
                Assert.That(ai.FrontStorehousesPlaced, Is.EqualTo(0), "적 앞");
            }
            using var poor = Setup(60f, wood: 0f);
            var waiting = new TeamAi(poor, 0);
            waiting.Think();
            Assert.That(waiting.FrontStorehousesPlaced, Is.EqualTo(0));
        }
    }
}
