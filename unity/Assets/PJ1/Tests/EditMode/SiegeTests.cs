using System;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>공성 병기 (docs/game-design.md 13-11): 만들기, 충차·투석기의 대상과 피해, 세우기, 최소 사거리, 범위 피해, 산 제한, AI, 저장.</summary>
    public class SiegeTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        /// <summary>200m 들판에 우리 병영. 적 팀은 따로 놓는다.</summary>
        static (Battlefield Field, Entity Barracks) Base(float food = 5000f, float wood = 5000f, float stone = 5000f)
        {
            var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food, wood: wood, stone: stone);
            return (field, field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-60, 0)));
        }

        static Entity Barracks(Battlefield field, float2 at) => field.SpawnBuilding(BuildingKind.Barracks, 1, at);

        [Test]
        public void 병영에서_만들고_부대에_들지_않는다()
        {
            var (field, barracks) = Base();
            using var f = field;
            float wood = field.EconomyOf(0).Wood;
            Assert.That(field.TrainSiege(barracks, SiegeKind.Ram), Is.EqualTo(TrainResult.Ok));
            Assert.That(wood - field.EconomyOf(0).Wood, Is.EqualTo(SiegeRules.RamPrice.Wood).Within(1e-3f));
            Assert.That(field.QueuedName(0, SiegeRules.RamQueueId), Is.EqualTo("충차"));
            Run(field, SiegeRules.SecondsOf(SiegeKind.Ram) + 2f);
            var ram = field.SiegeUnitsOf(0).Single();
            Assert.That(field.SiegeOf(ram), Is.EqualTo(SiegeKind.Ram));
            Assert.That(field.SquadsOf(0).SquadOf(ram), Is.Null);
            Assert.That(field.SquadsOf(0).UnassignedCount, Is.EqualTo(0), "대기 병력으로 세지 않음");
        }

        [Test]
        public void 팀당_열_대까지이고_다른_건물과_모자란_자원은_거절한다()
        {
            var (field, barracks) = Base();
            using (field)
            {
                for (int i = 0; i < SiegeRules.MaxPerTeam - 1; i++) field.SpawnSiege(SiegeKind.Catapult, 0, new float2(-30, i * 3));
                Assert.That(field.TrainSiege(barracks, SiegeKind.Ram), Is.EqualTo(TrainResult.Ok));
                Assert.That(field.TrainSiege(barracks, SiegeKind.Ram), Is.EqualTo(TrainResult.QueueFull), "만드는 중인 것도 센다");
                Assert.That(field.TrainSiege(field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-60, 30)), SiegeKind.Ram), Is.EqualTo(TrainResult.WrongBuilding));
            }
            var (poor, b) = Base(stone: 10f);
            using (poor) Assert.That(poor.TrainSiege(b, SiegeKind.Catapult), Is.EqualTo(TrainResult.NotEnoughStone));
        }

        [Test]
        public void 충차는_옆의_적_유닛을_두고_건물을_네_배로_친다()
        {
            var (field, _) = Base();
            using var f = field;
            var target = Barracks(field, new float2(20, 0));
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(12, 0));
            var worker = field.Spawn(UnitCatalog.Worker, 1, new float2(12, 3));
            float hp = field.HealthOf(target);
            for (int i = 0; i < 600 && field.HealthOf(target) >= hp; i++) field.Tick();
            Assert.That(hp - field.HealthOf(target), Is.EqualTo(SiegeRules.Ram.Damage * SiegeRules.BuildingMultiplier).Within(0.01f), "방어구 상성 없이 ×4");
            field.IssueAttack(new[] { ram }, worker);
            Run(field, 4f);
            Assert.That(field.HealthOf(worker), Is.EqualTo(UnitCatalog.Worker.Stats.MaxHp), "유닛을 찍어도 치지 않는다");
        }

        [Test]
        public void 충차는_화살에_강하고_근접에_약하다()
        {
            var plain = SiegeRules.Ram;
            plain.Siege = SiegeKind.None;
            plain.RangedDefense = 1f;
            var ground = new TerrainMap(10, 10, 2f).InfoAt(float2.zero);
            float Hit(UnitType by, UnitStats to) => CombatRules.ComputeDamage(by.Stats, to, ground, ground, false);
            Assert.That(Hit(UnitCatalog.Archer, SiegeRules.Ram), Is.EqualTo(Hit(UnitCatalog.Archer, plain) * SiegeRules.RamRangedTaken).Within(1e-3f));
            Assert.That(Hit(UnitCatalog.Swordsman, SiegeRules.Ram), Is.EqualTo(Hit(UnitCatalog.Swordsman, plain) * SiegeRules.RamMeleeTaken).Within(1e-3f));
        }

        [Test]
        public void 충차는_산_이단계에_오르지_못한다()
        {
            var map = new TerrainMap(60, 60, 2f);
            map.Fill(30, 0, 59, 59, TerrainType.Mountain);
            for (int y = 0; y < 60; y++)
                for (int x = 30; x < 60; x++) map.SetMountainLevel(x, y, x < 34 ? 1 : 2);
            using var field = new Battlefield(map);
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(-10, 0));
            var soldier = field.Spawn(UnitCatalog.Swordsman, 0, new float2(-10, 10));
            field.IssueMove(new[] { ram }, new float2(30, 0));
            field.IssueMove(new[] { soldier }, new float2(30, 10));
            Run(field, 40f);
            Assert.That(field.Terrain.InfoAt(field.PositionOf(ram)).Elevation, Is.EqualTo(SiegeRules.RamMaxClimb), "1단계까지는 오른다");
            Assert.That(field.Terrain.InfoAt(field.PositionOf(soldier)).Elevation, Is.EqualTo(2), "보병은 오른다");
        }

        [Test]
        public void 투석기는_삼_초_세운_뒤에_쏘고_움직이면_다시_세운다()
        {
            var (field, _) = Base();
            using var f = field;
            var target = Barracks(field, new float2(30, 0));
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, new float2(5, 0));
            float hp = field.HealthOf(target);
            Run(field, SiegeRules.SetupSeconds - 0.3f);
            Assert.That(field.CombatOf(catapult).Setup, Is.GreaterThan(1.5f), "세우는 중");
            Assert.That(field.CombatOf(catapult).TimeSinceAttack, Is.GreaterThan(100f), "아직 쏘지 않음");
            Run(field, 3.5f);
            Assert.That(hp - field.HealthOf(target), Is.EqualTo(SiegeRules.Catapult.Damage * SiegeRules.BuildingMultiplier).Within(0.01f));
            field.IssueMove(new[] { catapult }, new float2(0, 0));
            Run(field, 0.5f);
            Assert.That(field.CombatOf(catapult).Setup, Is.EqualTo(0f));
        }

        [Test]
        public void 완성된_성만_보병에게_피해를_적게_받는다()
        {
            Building Of(BuildingKind kind, bool complete) => new Building { Kind = kind, Complete = complete };
            var sword = UnitCatalog.Swordsman.Stats;
            foreach (var kind in new[] { BuildingKind.Fortress, BuildingKind.PlainFort })
            {
                Assert.That(SiegeRules.AgainstBuilding(sword, Of(kind, true)), Is.EqualTo(SiegeRules.FortTakenFromUnits));
                Assert.That(SiegeRules.AgainstBuilding(sword, Of(kind, false)), Is.EqualTo(1f), "짓는 중에는 그대로");
                Assert.That(SiegeRules.AgainstBuilding(SiegeRules.Ram, Of(kind, true)), Is.EqualTo(SiegeRules.BuildingMultiplier));
            }
            Assert.That(SiegeRules.AgainstBuilding(sword, Of(BuildingKind.Barracks, true)), Is.EqualTo(1f));
        }

        /// <summary>사용자 결정 2026-12-29: 사령부 체력 10,000, 완성된 사령부는 병사에게 받는 피해 ×1/3. 다른 건물은 그대로.</summary>
        [Test]
        public void 완성된_사령부는_병사에게_피해를_3분의_1만_받는다()
        {
            Building Of(BuildingKind kind) => new Building { Kind = kind, Complete = true };
            Assert.That(BuildingCatalog.CommandCenter.MaxHp, Is.EqualTo(10000));
            Assert.That(SiegeRules.AgainstBuilding(UnitCatalog.Swordsman.Stats, Of(BuildingKind.CommandCenter)), Is.EqualTo(1f / 3f).Within(1e-6f));
            Assert.That(SiegeRules.AgainstBuilding(UnitCatalog.Archer.Stats, Of(BuildingKind.CommandCenter)), Is.EqualTo(1f / 3f).Within(1e-6f));
            Assert.That(SiegeRules.AgainstBuilding(UnitCatalog.Swordsman.Stats, Of(BuildingKind.Storehouse)), Is.EqualTo(1f), "다른 건물은 그대로");
        }

        [Test]
        public void 공성_병기는_사령부에도_그대로_피해를_준다()
        {
            foreach (var siege in new[] { SiegeRules.Ram, SiegeRules.Catapult })
                foreach (bool complete in new[] { true, false })
                    Assert.That(SiegeRules.AgainstBuilding(siege, new Building { Kind = BuildingKind.CommandCenter, Complete = complete }), Is.EqualTo(SiegeRules.BuildingMultiplier));
        }

        [Test]
        public void 짓는_중인_사령부는_피해가_줄지_않는다()
        {
            var building = new Building { Kind = BuildingKind.CommandCenter, Complete = false };
            Assert.That(SiegeRules.AgainstBuilding(UnitCatalog.Swordsman.Stats, building), Is.EqualTo(1f));
            Assert.That(SiegeRules.AgainstBuilding(UnitCatalog.Archer.Stats, building), Is.EqualTo(1f));
        }

        /// <summary>형식 15(사령부 최대 체력 2000 때)의 저장을 열면 사령부의 남은 체력이 5배가 된다. 다른 건물은 그대로 (기획 결정 2026-12-29).</summary>
        [Test]
        public void 옛_저장의_사령부는_체력이_5배로_열린다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, UnitsPerTeam = 0, MapCells = 160 });
            var field = session.Battlefield;
            var hq = field.BuildingsOf(0).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter);
            var other = field.BuildingsOf(1).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, field.PositionOf(hq) + new float2(30f, 0f));
            field.EntityManager.SetComponentData(hq, new Health { Value = 1500f });   // 옛 판: 2000 중 1500
            field.EntityManager.SetComponentData(other, new Health { Value = 2000f });   // 옛 판: 다치지 않음
            field.EntityManager.SetComponentData(barracks, new Health { Value = 700f });
            byte[] saved = SaveGame.Save(session);
            BitConverter.GetBytes(15).CopyTo(saved, 4);   // 앞머리 "PJ1S" 다음이 형식 번호
            using var loaded = SaveGame.Load(saved);
            var f = loaded.Battlefield;
            float HpOf(byte team, BuildingKind kind) => f.HealthOf(f.BuildingsOf(team).First(b => f.BuildingOf(b).Kind == kind));
            Assert.That(HpOf(0, BuildingKind.CommandCenter), Is.EqualTo(7500f));
            Assert.That(HpOf(1, BuildingKind.CommandCenter), Is.EqualTo(10000f));
            Assert.That(HpOf(0, BuildingKind.Barracks), Is.EqualTo(700f), "다른 건물은 그대로");
            Assert.That(SaveGame.CanRead(15) && SaveGame.CanRead(SaveGame.Version) && !SaveGame.CanRead(14) && !SaveGame.CanRead(SaveGame.Version + 1));
            using var again = SaveGame.Load(SaveGame.Save(session));   // 지금 형식은 그대로
            Assert.That(again.Battlefield.HealthOf(again.Battlefield.BuildingsOf(0).First(b => again.Battlefield.BuildingOf(b).Kind == BuildingKind.CommandCenter)), Is.EqualTo(1500f));
        }

        [Test]
        public void 투석기는_최소_사거리_안은_쏘지_않는다()
        {
            var (field, _) = Base();
            using var f = field;
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, float2.zero);
            field.Spawn(UnitCatalog.Worker, 1, new float2(5, 0));
            Run(field, 6f);
            Assert.That(field.TargetOf(catapult), Is.EqualTo(Entity.Null));
            Assert.That(field.CombatOf(catapult).TimeSinceAttack, Is.GreaterThan(100f));
            var far = field.Spawn(UnitCatalog.Worker, 1, new float2(14, 0));
            Run(field, 1f);
            Assert.That(field.TargetOf(catapult), Is.EqualTo(far), "먼 쪽을 고른다");
        }

        [Test]
        public void 돌은_떨어진_자리의_적만_다치게_하고_건물을_먼저_노린다()
        {
            var (field, _) = Base();
            using var f = field;
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, float2.zero);
            // 수레는 스스로 싸우거나 움직이지 않으므로 돌 피해만 잰다
            var stats = SupplyCartRules.Stats;
            Entity Cart(byte team, float2 at) => field.SpawnSupplyCart(team, at);
            var near = Cart(1, new float2(15, 0));
            var beside = Cart(1, new float2(15, 2));
            var outside = Cart(1, new float2(15, 8));
            var ally = Cart(0, new float2(15, -2));
            float full = stats.MaxHp, hurt = SiegeRules.SplashDamage * stats.RangedDefense;
            for (int i = 0; i < 480 && field.HealthOf(near) >= full; i++) field.Tick();
            Assert.That(full - field.HealthOf(near), Is.EqualTo(hurt).Within(0.01f));
            Assert.That(full - field.HealthOf(beside), Is.EqualTo(hurt).Within(0.01f));
            Assert.That(field.HealthOf(outside), Is.EqualTo(full), "반경 밖");
            Assert.That(field.HealthOf(ally), Is.EqualTo(full), "아군은 다치지 않는다");
            var building = Barracks(field, new float2(0, 28));
            Run(field, 1f);
            Assert.That(field.TargetOf(catapult), Is.EqualTo(building), "건물이 사거리에 들어오면 건물로 바꾼다");
        }

        [Test]
        public void 세우던_투석기를_저장했다_불러오면_이어진다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, UnitsPerTeam = 10, MapCells = 160 });
            var field = session.Battlefield;
            var at = field.PositionOf(field.BuildingsOf(1).First());
            field.SpawnSiege(SiegeKind.Catapult, 0, at + new float2(0, 24));
            for (int i = 0; i < 90; i++) session.Tick();
            float setup = field.CombatOf(field.SiegeUnitsOf(0).Single()).Setup;
            Assert.That(setup, Is.GreaterThan(0.5f), "세우는 중에 저장");
            var saved = SaveGame.Save(session);
            using var a = SaveGame.Load(saved);
            using var b = SaveGame.Load(saved);
            var loaded = a.Battlefield.SiegeUnitsOf(0).Single();
            Assert.That(a.Battlefield.SiegeOf(loaded), Is.EqualTo(SiegeKind.Catapult));
            Assert.That(a.Battlefield.CombatOf(loaded).Setup, Is.EqualTo(setup));
            for (int i = 0; i < 180; i++) { a.Tick(); b.Tick(); }   // 돌이 날아가는 중까지
            Assert.IsTrue(SaveGame.Save(a).SequenceEqual(SaveGame.Save(b)), "이어 간 두 판이 같다");
        }

        /// <summary>적 병영이 보이는 곳에 14기 부대가 선 AI 판. 우리 병영은 아직 없다.</summary>
        static Battlefield AiField()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, 2000f, wood: 2000f, stone: 2000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            foreach (var u in Enumerable.Range(0, 14).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, i * 1.5f - 10f))))
                field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            Barracks(field, new float2(10, 0));
            Run(field, 0.5f);
            return field;
        }

        /// <summary>첫 판단에서 적 건물을 기억하고, 그 뒤 생긴 (대기열이 빈) 병영에서 둘째 판단이 만든다.</summary>
        static void ThinkTwice(Battlefield field, TeamAi ai)
        {
            ai.Think();
            Assert.That(ai.KnownEnemyBuildings, Is.EqualTo(1));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-120, 22));
            ai.Think();
        }

        [Test]
        public void AI_는_본대가_모이고_적_건물을_알면_만들어_본대에게_보낸다()
        {
            using var field = AiField();
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(-60, 0));
            ThinkTwice(field, new TeamAi(field, 0));
            Assert.That(field.SiegeCount(0), Is.EqualTo(2), "있는 충차 1 + 만드는 중 1");
            // 공성 호위 (2026-12-29): 본대에서 25m 넘게 떨어진 충차는 혼자 건물로 가지 않고 본대에게 간다
            Assert.That(field.OrderOf(ram).Kind, Is.EqualTo(OrderKind.Move));
            Assert.That(field.OrderOf(ram).Slot.x, Is.GreaterThan(-20f), "본대 쪽으로");
        }

        [Test]
        public void AI_의_본대_곁_충차는_본대가_노리는_건물로_공격_이동한다()
        {
            using var field = AiField();
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(-12, 0));
            var ai = new TeamAi(field, 0);
            ThinkTwice(field, ai);
            Assert.That(field.OrderOf(ram).Kind, Is.EqualTo(OrderKind.AttackMove));
            Assert.That(ai.SiegeEscorted, Is.GreaterThan(0));
        }

        [Test]
        public void AI_의_충차는_호위할_부대가_없으면_가던_길을_멈추고_기다린다()
        {
            // 부대에 들지 않은 병력만 공격하러 간다: 호위가 아니다
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, 2000f, wood: 2000f, stone: 2000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            for (int i = 0; i < 14; i++) field.Spawn(UnitCatalog.Swordsman, 0, new float2(0, i * 1.5f - 10f));
            Barracks(field, new float2(10, 0));
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, new float2(-60, 0));
            field.IssueAttackMove(new[] { ram }, new float2(10, 0));
            Run(field, 0.5f);
            var ai = new TeamAi(field, 0);
            ai.Think();
            ai.Think();
            Assert.That(field.OrderOf(ram).Kind, Is.EqualTo(OrderKind.None));
            Assert.That(ai.SiegeWaited, Is.GreaterThan(0));
        }

        [Test]
        public void 공성_병기는_호위보다_앞서면_물리고_멀면_따라가고_곁이면_친다()
        {
            var escort = new float2(0, 0);
            var target = new float2(40, 0);
            Assert.That(TeamAi.SiegeStepOf(new float2(20, 0), escort, target, out var back), Is.EqualTo(TeamAi.SiegeStep.Back));
            Assert.That(back.x, Is.EqualTo(-TeamAi.SiegeBehindDistance).Within(1e-4f), "호위 뒤 6m");
            Assert.That(TeamAi.SiegeStepOf(new float2(-40, 0), escort, target, out var follow), Is.EqualTo(TeamAi.SiegeStep.Follow));
            Assert.That(math.all(follow == escort));
            Assert.That(TeamAi.SiegeStepOf(new float2(-5, 3), escort, target, out var hit), Is.EqualTo(TeamAi.SiegeStep.Attack));
            Assert.That(math.all(hit == target));
            Assert.That(TeamAi.SiegeStepOf(new float2(3, 0), escort, target, out _), Is.EqualTo(TeamAi.SiegeStep.Attack), "4m 까지는 앞서도 된다");
        }

        [Test]
        public void 쉬움_AI_는_공성_병기를_만들지_않는다()
        {
            using var field = AiField();
            ThinkTwice(field, new TeamAi(field, 0) { Difficulty = AiDifficulty.Easy });
            Assert.That(field.SiegeCount(0), Is.EqualTo(0));
        }
    }
}
