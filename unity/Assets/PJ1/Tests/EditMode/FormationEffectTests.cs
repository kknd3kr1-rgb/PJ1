using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>진형별 전투 효과 (사용자 결정 2026-12-22, docs/game-design.md 13-3): 방진 옆·어린진 앞 피해 감소, 원진 후방 없음·느림, 추행진 돌격.</summary>
    public class FormationEffectTests
    {
        static readonly float2 North = new float2(0, 1);

        [Test]
        public void 방향별_받는_피해_배율()
        {
            float2 v = float2.zero;
            float2 front = new float2(0, 2), side = new float2(2, 0), rear = new float2(0, -2);
            bool r;
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.Box, side, v, North, out r), Is.EqualTo(CombatRules.BoxSideDamageTaken));
            Assert.That(r, Is.False);
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.Box, front, v, North, out r), Is.EqualTo(1f));
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.Box, rear, v, North, out r), Is.EqualTo(CombatRules.RearDamageMultiplier));
            Assert.That(r, Is.True);

            Assert.That(CombatRules.FacingDamageTaken(FormationKind.Circle, rear, v, North, out r), Is.EqualTo(1f), "원진은 뒤가 없음");
            Assert.That(r, Is.False);
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.Circle, side, v, North, out r), Is.EqualTo(1f));

            Assert.That(CombatRules.FacingDamageTaken(FormationKind.FishScale, front, v, North, out r), Is.EqualTo(CombatRules.FishScaleFrontDamageTaken));
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.FishScale, side, v, North, out r), Is.EqualTo(1f));
            Assert.That(CombatRules.FacingDamageTaken(FormationKind.FishScale, rear, v, North, out r), Is.EqualTo(CombatRules.RearDamageMultiplier));

            foreach (var k in new[] { FormationKind.Line, FormationKind.Column, FormationKind.Wedge, FormationKind.Crane })
            {
                Assert.That(CombatRules.FacingDamageTaken(k, side, v, North, out _), Is.EqualTo(1f), $"{k} 옆");
                Assert.That(CombatRules.FacingDamageTaken(k, front, v, North, out _), Is.EqualTo(1f), $"{k} 앞");
                Assert.That(CombatRules.FacingDamageTaken(k, rear, v, North, out _), Is.EqualTo(CombatRules.RearDamageMultiplier), $"{k} 뒤");
            }
        }

        [Test]
        public void 원진만_느리고_추행진만_돌격이_세다()
        {
            Assert.That(CombatRules.FormationMoveSpeed(true, FormationKind.Circle), Is.EqualTo(CombatRules.CircleMoveSpeed));
            Assert.That(CombatRules.FormationMoveSpeed(false, FormationKind.Circle), Is.EqualTo(1f), "부대 밖");
            Assert.That(CombatRules.FormationMoveSpeed(true, FormationKind.Box), Is.EqualTo(1f));

            var sword = UnitCatalog.Swordsman.Stats;
            var spear = UnitCatalog.Spearman.Stats;
            var archer = UnitCatalog.Archer.Stats;
            var field = TerrainTable.Of(TerrainType.Field);
            Assert.That(CombatRules.FormationChargeMultiplier(true, FormationKind.Wedge, true, sword, sword, field, field), Is.EqualTo(CombatRules.WedgeChargeDamage), "보병도 받음");
            Assert.That(CombatRules.FormationChargeMultiplier(true, FormationKind.Wedge, false, sword, sword, field, field), Is.EqualTo(1f), "돌격 아님");
            Assert.That(CombatRules.FormationChargeMultiplier(true, FormationKind.Wedge, true, sword, spear, field, field), Is.EqualTo(1f), "창병이 막음");
            Assert.That(CombatRules.FormationChargeMultiplier(true, FormationKind.Wedge, true, archer, sword, field, field), Is.EqualTo(1f), "원거리");
            Assert.That(CombatRules.FormationChargeMultiplier(true, FormationKind.Box, true, sword, sword, field, field), Is.EqualTo(1f));
            Assert.That(CombatRules.FormationChargeMultiplier(false, FormationKind.Wedge, true, sword, sword, field, field), Is.EqualTo(1f), "부대 밖");
        }

        /// <summary>북쪽을 보는 kind 진형 부대의 병사 하나를 from 쪽 적 검병이 처음 친 피해.</summary>
        static float FirstHit(FormationKind kind, float2 from)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var victim = field.Spawn(UnitCatalog.Spearman, 0, float2.zero, North);
            field.SquadsOf(0).EnlistNew(victim, s => s.Index == 0);
            field.SquadsOf(0).Squads[0].Formation = kind;
            field.SetSquadFront(new[] { victim }, North);
            Assert.That(field.StrategyOf(victim).Formation, Is.EqualTo(kind), "부대 진형이 유닛에 적힘");
            var attacker = field.Spawn(UnitCatalog.Swordsman, 1, from, -from);
            field.Stop(new[] { victim, attacker });
            field.IssueAttack(new[] { attacker }, victim);
            float before = field.HealthOf(victim);
            for (int i = 0; i < 200 && field.HealthOf(victim) == before; i++) field.Tick();
            return before - field.HealthOf(victim);
        }

        [Test]
        public void 방진은_옆에서_맞는_피해가_줄고_원진은_뒤에서_맞아도_그대로()
        {
            var side = new float2(1.4f, 0);
            float lineSide = FirstHit(FormationKind.Line, side);
            Assert.That(lineSide, Is.GreaterThan(0f));
            Assert.That(FirstHit(FormationKind.Box, side), Is.EqualTo(lineSide * CombatRules.BoxSideDamageTaken).Within(0.02f));
            Assert.That(FirstHit(FormationKind.Circle, new float2(0, -1.4f)), Is.EqualTo(lineSide).Within(0.02f), "원진은 후방 배율 없음");
        }

        static float Travel(FormationKind kind)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var unit = field.Spawn(UnitCatalog.Spearman, 0, new float2(0, -40), North);
            field.SquadsOf(0).EnlistNew(unit, s => s.Index == 0);
            field.SquadsOf(0).Squads[0].Formation = kind;
            field.IssueMove(new[] { unit }, new float2(0, 40));
            for (int i = 0; i < 20; i++) field.Tick();
            return field.PositionOf(unit).y + 40f;
        }

        [Test]
        public void 원진_부대는_이동이_0_9배()
        {
            float box = Travel(FormationKind.Box);
            Assert.That(box, Is.GreaterThan(1f));
            Assert.That(Travel(FormationKind.Circle), Is.EqualTo(box * CombatRules.CircleMoveSpeed).Within(box * 0.03f));
        }
        [Test]
        public void 부대_앞은_목표_쪽으로_최대_각도만큼만_돈다()
        {
            float ten = math.radians(10f);
            var east = new float2(1, 0);
            var r = SquadRules.TurnFront(North, east, ten);
            Assert.That(math.degrees(math.acos(math.dot(r, North))), Is.EqualTo(10f).Within(0.01f));
            Assert.That(r.x, Is.GreaterThan(0f), "동쪽으로 돎");
            Assert.That(SquadRules.TurnFront(North, -east, ten).x, Is.LessThan(0f), "서쪽으로 돎");
            var near = new float2(math.sin(math.radians(5f)), math.cos(math.radians(5f)));
            Assert.That(math.distance(SquadRules.TurnFront(North, near * 3f, ten), near), Is.LessThan(1e-4f), "각도 안이면 바로 맞춤");
            Assert.That(SquadRules.TurnFront(North, float2.zero, ten), Is.EqualTo(North));
            Assert.That(SquadRules.TurnFront(North, new float2(0.001f, 1f), ten), Is.EqualTo(North), "1° 안은 그대로");
        }

        [Test]
        public void 교전하면_부대_앞이_적_쪽으로_천천히_돌아선다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var victim = field.Spawn(UnitCatalog.Spearman, 0, float2.zero, North);
            field.SquadsOf(0).EnlistNew(victim, s => s.Index == 0);
            field.SetSquadFront(new[] { victim }, North);
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(1.4f, 0), new float2(-1, 0));   // 동쪽 옆
            field.Stop(new[] { victim, enemy });

            for (int i = 0; i < 60; i++) field.Tick();   // 1초
            float after1 = math.degrees(math.acos(math.clamp(math.dot(field.StrategyOf(victim).Front, North), -1f, 1f)));
            Assert.That(after1, Is.GreaterThan(5f), "돌기 시작");
            Assert.That(after1, Is.LessThanOrEqualTo(SquadRules.FrontTurnDegreesPerSecond * 1.5f + 0.1f), "한 번에 돌지 않음");
            Assert.That(field.StrategyOf(victim).Front.x, Is.GreaterThan(0f), "적이 있는 동쪽으로");

            for (int i = 0; i < 300 && field.IsAlive(victim) && field.IsAlive(enemy); i++) field.Tick();   // 최대 5초 더
            if (field.IsAlive(victim) && field.IsAlive(enemy))
                Assert.That(field.StrategyOf(victim).Front.x, Is.GreaterThan(0.95f), "결국 적을 마주봄");
            Assert.That(field.SquadsOf(0).Squads[0].Front.Value.x, Is.GreaterThan(0f), "부대 앞도 같이 (새 부대원이 물려받음)");
        }

        [Test]
        public void 명령받은_적_없는_부대도_교전하면_앞을_돌린다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(0, -70f));
            var member = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            field.SquadsOf(0).EnlistNew(member, s => s.Index == 0);
            Assert.That(field.StrategyOf(member).Front.y, Is.GreaterThan(0.99f), "기본 앞 = 사령부에서 맵 가운데 쪽");
            var enemy = field.Spawn(UnitCatalog.Swordsman, 1, new float2(0, -3f));   // 사령부 쪽(뒤)에서 온 적
            foreach (var u in new[] { member, enemy }) field.EntityManager.SetComponentData(u, new Health { Value = 100000f });   // 다 돌 때까지 죽지 않게
            for (int i = 0; i < 12 * 60; i++) field.Tick();
            Assert.That(field.StrategyOf(member).Front.y, Is.LessThan(-0.9f), "뒤에서 온 적을 마주본다");
        }

        /// <summary>오래 버티는 유닛 (시험 동안 죽지 않게).</summary>
        static Unity.Entities.Entity Tough(Battlefield field, UnitType type, byte team, float2 at)
        {
            var u = field.Spawn(type, team, at);
            field.EntityManager.SetComponentData(u, new Health { Value = 100000f });
            return u;
        }

        [Test]
        public void 부대원이_싸우면_시야_밖에_서_있던_부대원도_함께_싸운다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fighter = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            var mate = Tough(field, UnitCatalog.Swordsman, 0, new float2(20f, 0));       // 적까지 약 20m: 시야 14m 밖, 2배 안
            var stranger = Tough(field, UnitCatalog.Swordsman, 0, new float2(-20f, 0));  // 같은 거리지만 부대 밖
            var far = Tough(field, UnitCatalog.Swordsman, 0, new float2(0, 60f));        // 같은 부대지만 2배보다 멂
            foreach (var u in new[] { fighter, mate, far }) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            var enemy = Tough(field, UnitCatalog.Swordsman, 1, new float2(0, -2f));
            for (int i = 0; i < 90; i++) field.Tick();
            Assert.That(field.TargetOf(fighter), Is.EqualTo(enemy));
            Assert.That(field.TargetOf(mate), Is.EqualTo(enemy), "같은 부대원은 함께 싸운다");
            Assert.That(field.TargetOf(stranger), Is.EqualTo(Unity.Entities.Entity.Null), "부대 밖 유닛은 자기 시야만");
            Assert.That(field.TargetOf(far), Is.EqualTo(Unity.Entities.Entity.Null), "너무 멀면 그대로 서 있는다");
        }

        [TestCase(true, 22f, false, true, TestName = "서_있는_부대는_시야_밖_28m_안의_적을_알아챈다")]
        [TestCase(true, 34f, false, false, TestName = "서_있는_부대도_28m_밖의_적은_모른다")]
        [TestCase(true, 22f, true, false, TestName = "서_있는_부대는_시야_밖_적_정찰대에_끌려_나가지_않는다")]
        [TestCase(false, 22f, false, false, TestName = "부대_밖_유닛은_시야_밖_적을_모른다")]
        public void 멀리서_알아채기(bool inSquad, float distance, bool scout, bool notices)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var guard = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            if (inSquad)
            {
                field.SquadsOf(0).EnlistNew(guard, s => s.Index == 0);
                field.SetSquadFront(new[] { guard }, North);
            }
            var stats = UnitCatalog.Swordsman.Stats;
            stats.IsScout = scout;
            stats.MoveSpeed = 0f;
            stats.SightRange = 1f;   // 먼저 다가오지 않게
            var enemy = field.Spawn(stats, 1, new float2(0, distance), -North);
            for (int i = 0; i < 60; i++) field.Tick();
            Assert.That(field.TargetOf(guard), Is.EqualTo(notices ? enemy : Unity.Entities.Entity.Null));
        }

        [Test]
        public void 성_안의_부대원은_성을_비우고_나가지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var archer = Tough(field, UnitCatalog.Archer, 0, new float2(0, -8f));
            var sword = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            foreach (var u in new[] { archer, sword }) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            Tough(field, UnitCatalog.Swordsman, 1, new float2(0, -26f));
            for (int i = 0; i < 180; i++) field.Tick();
            Assert.That(field.TargetOf(archer), Is.Not.EqualTo(Unity.Entities.Entity.Null), "궁병은 싸우는 중");
            Assert.That(field.StrategyOf(sword).SquadFighting, Is.True, "부대가 싸우는 줄은 안다");
            Assert.That(field.TargetOf(sword), Is.EqualTo(Unity.Entities.Entity.Null));
            Assert.That(math.length(field.PositionOf(sword)), Is.LessThan(3f), "제자리를 지킨다");
        }

        [Test]
        public void 한_번_싸운_성_안의_병력은_멀리_있는_적을_쫓아_나가지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var guard = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            var near = field.Spawn(UnitCatalog.Swordsman, 1, new float2(0, 3f), North);
            var far = Tough(field, UnitCatalog.Swordsman, 1, new float2(0, -70f));
            for (int i = 0; i < 1800; i++) field.Tick();
            Assert.That(field.IsAlive(near), Is.False, "들어온 적은 잡는다");
            Assert.That(math.length(field.PositionOf(guard)), Is.LessThan(10f), "성 안에 남는다");
            field.IssueAttack(new[] { guard }, far);
            for (int i = 0; i < 600; i++) field.Tick();
            Assert.That(math.length(field.PositionOf(guard)), Is.GreaterThan(12f), "직접 명령하면 나간다");
        }

        [Test]
        public void 성_안의_궁병은_목책_안에서_닿는_적만_쏜다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var archer = Tough(field, UnitCatalog.Archer, 0, new float2(0, 6f));
            var foe = Tough(field, UnitCatalog.Spearman, 1, new float2(6f, -17f));   // 반대편 목책 밖: 궁병 시야 16m 보다 멂
            for (int i = 0; i < 600; i++)
            {
                field.Tick();
                Assert.That(math.length(field.PositionOf(archer)), Is.LessThan(11f), "목책을 넘지 않는다");
            }
            Assert.That(field.HealthOf(foe), Is.LessThan(100000f), "반대편 목책 밖 적도 안에서 다가가 쏜다");
        }

        [Test]
        public void 성을_쏘는_투석기는_나가서_잡고_제자리로_돌아온다()
        {
            Assert.That(SquadRules.WorkerTypeId, Is.EqualTo(UnitCatalog.Worker.Id));
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var spots = new[] { new float2(-3f, 0), float2.zero, new float2(3f, 0) };
            var guards = System.Array.ConvertAll(spots, s => Tough(field, UnitCatalog.Swordsman, 0, s));
            var worker = Tough(field, UnitCatalog.Worker, 0, new float2(0, 5f));
            var bait = Tough(field, UnitCatalog.Swordsman, 1, new float2(70f, 0));   // 멀리 있는 적: 투석기를 잡은 뒤에도 쫓지 않는다
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 1, new float2(0, -40f));
            field.IssueAttack(new[] { catapult }, fort);
            float farthest = 0f;
            int killed = -1;
            for (int i = 0; i < 90 * 60; i++)
            {
                field.Tick();
                foreach (var g in guards) farthest = math.max(farthest, math.length(field.PositionOf(g)));
                Assert.That(math.length(field.PositionOf(worker)), Is.LessThan(10f), "일꾼은 나가지 않는다");
                if (killed < 0 && !field.IsAlive(catapult)) killed = i;
                if (killed >= 0 && i > killed + 30 * 60) break;
            }
            Assert.That(killed, Is.GreaterThanOrEqualTo(0), "투석기를 잡는다");
            Assert.That(farthest, Is.GreaterThan(20f), "성 밖으로 나간다");
            Assert.That(field.IsBuilding(fort), Is.True);
            for (int i = 0; i < guards.Length; i++)
            {
                Assert.That(math.distance(field.PositionOf(guards[i]), spots[i]), Is.LessThan(4f), "나온 자리로 돌아온다");
                Assert.That(field.OrderOf(guards[i]).Sally, Is.False);
            }
        }

        [Test]
        public void 성을_쏘지_않는_투석기에는_나가지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var guard = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            field.SpawnSiege(SiegeKind.Catapult, 1, new float2(0, -75f));   // 사거리 밖에 서 있음
            for (int i = 0; i < 600; i++) field.Tick();
            Assert.That(math.length(field.PositionOf(guard)), Is.LessThan(3f));
        }

        [Test]
        public void 투석기를_잡으러_나가다가도_새_명령을_받으면_그대로_따른다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fort = field.SpawnBuilding(BuildingKind.PlainFort, 0, float2.zero);
            var guard = Tough(field, UnitCatalog.Swordsman, 0, float2.zero);
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 1, new float2(0, -40f));
            field.IssueAttack(new[] { catapult }, fort);
            for (int i = 0; i < 1200 && !field.OrderOf(guard).Sally; i++) field.Tick();
            Assert.That(field.OrderOf(guard).Sally, Is.True, "나가는 중");
            field.IssueMove(new[] { guard }, new float2(0, 60f));
            Assert.That(field.OrderOf(guard).Sally, Is.False);
            for (int i = 0; i < 1800; i++) field.Tick();
            Assert.That(field.PositionOf(guard).y, Is.GreaterThan(50f));
        }

        [Test]
        public void 이동_명령으로_행군_중인_부대는_앞을_돌리지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var unit = field.Spawn(UnitCatalog.Spearman, 0, new float2(0, -40), North);
            field.SquadsOf(0).EnlistNew(unit, s => s.Index == 0);
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(3f, -38), North);   // 옆에 적
            field.IssueMove(new[] { unit }, new float2(0, 40));
            for (int i = 0; i < 90; i++) field.Tick();
            Assert.That(field.StrategyOf(unit).Front.y, Is.GreaterThan(0.99f), "앞 = 가는 방향 그대로");
        }
    }
}
