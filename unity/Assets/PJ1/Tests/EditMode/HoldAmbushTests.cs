using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>자리 지키기·숲 매복 (사용자 결정 2026-12-29, unity/Logs/hold-ambush-plan.md).</summary>
    public class HoldAmbushTests
    {
        // ── 자리 지키기 ─────────────────────────────────────

        [Test]
        public void 지키는_궁병은_사거리_밖의_적에게_가지_않고_사거리_안의_적은_쏜다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var bow = field.Spawn(UnitCatalog.Archer, 0, float2.zero);
            var free = field.Spawn(UnitCatalog.Archer, 0, new float2(0, -40));
            field.HoldPosition(new[] { bow });
            Assert.That(field.OrderOf(bow).Hold, Is.True);
            float range = UnitCatalog.Archer.Stats.AttackRange;
            // 궁병 시야(16m) 안이면서 사거리(14m + 반경) 밖: 지키지 않는 궁병만 다가가 쏜다 (앞 판은 20m 에 두어 둘 다 못 봤다)
            var far = field.Spawn(UnitCatalog.Swordsman, 1, new float2(range + 1.5f, 0));
            var farOfFree = field.Spawn(UnitCatalog.Swordsman, 1, new float2(range + 1.5f, -40));
            field.Stop(new[] { far, farOfFree });
            ScoutHelpers.Run(field, 3f);
            Assert.That(math.length(field.PositionOf(bow)), Is.LessThan(0.3f), "지키는 궁병은 제자리");
            Assert.That(field.HealthOf(far), Is.EqualTo(UnitCatalog.Swordsman.Stats.MaxHp), "닿지 않는 적은 치지 않음");
            Assert.That(field.HealthOf(farOfFree), Is.LessThan(UnitCatalog.Swordsman.Stats.MaxHp), "지키지 않는 궁병은 다가가 쏨");

            var near = field.Spawn(UnitCatalog.Swordsman, 1, new float2(range - 3f, 4f));
            field.Stop(new[] { near });
            ScoutHelpers.Run(field, 2f);
            Assert.That(field.HealthOf(near), Is.LessThan(UnitCatalog.Swordsman.Stats.MaxHp), "닿는 적은 쏨");
            Assert.That(math.length(field.PositionOf(bow)), Is.LessThan(0.3f));
        }

        [Test]
        public void 지키는_검병은_멀리서_맞아도_움직이지_않고_새_명령에_풀린다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            field.HoldPosition(new[] { sword });
            var bow = field.Spawn(UnitCatalog.Archer, 1, new float2(12f, 0));
            field.IssueAttack(new[] { bow }, sword);
            ScoutHelpers.Run(field, 3f);
            Assert.That(field.HealthOf(sword), Is.LessThan(UnitCatalog.Swordsman.Stats.MaxHp), "맞았다");
            Assert.That(math.length(field.PositionOf(sword)), Is.LessThan(0.3f), "그래도 제자리");
            Assert.That(field.OrderOf(sword).Hold, Is.True);

            field.Stop(new[] { sword });
            Assert.That(field.OrderOf(sword).Hold, Is.False, "정지로 풀림");
            field.HoldPosition(new[] { sword });
            field.IssueMove(new[] { sword }, new float2(-20, 0));
            Assert.That(field.OrderOf(sword).Hold, Is.False, "이동으로 풀림");
        }

        [Test]
        public void 예약한_지키기는_늦게_닿은_유닛도_끝까지_가서_켠다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var fast = field.Spawn(UnitCatalog.Scout, 0, new float2(-40, 0));
            var slow = Enumerable.Range(0, 3).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60 - i * 4f, 0))).ToList();
            var all = slow.Append(fast).ToList();
            field.IssueMove(all, new float2(20, 0));
            Assert.That(field.QueueOrder(0, all, new QueuedOrder { Kind = QueuedOrderKind.Hold }), Is.True);
            ScoutHelpers.Run(field, 40f);
            foreach (var u in all)
            {
                Assert.That(field.OrderOf(u).Hold, Is.True, "제자리에 닿아 지킴");
                Assert.That(field.OrderOf(u).HoldOnArrival, Is.False);
                Assert.That(field.PositionOf(u).x, Is.GreaterThan(10f), "도중에 멈추지 않음");
            }
        }

        [Test]
        public void 새_필드는_빈_바이트에_들어가_옛_저장도_읽는다()
        {
            // 크기가 그대로면 옛 파일(형식 16)은 그 자리를 0 으로 저장했으므로 LegacyHash 로 읽는다
            Assert.That(UnsafeUtility.SizeOf<UnitOrder>(), Is.EqualTo(76));
            Assert.That(UnsafeUtility.SizeOf<Projectile>(), Is.EqualTo(64));
            Assert.That(UnsafeUtility.SizeOf<DamageEvent>(), Is.EqualTo(36));
            Assert.That(UnsafeUtility.SizeOf<UnitStealth>(), Is.EqualTo(20), "매복 측정 칸(AmbushLeft)도 빈 바이트에");
            Assert.That(SaveGame.CanRead(16), Is.True);
            Assert.That(SaveGame.CanRead(SaveGame.Version), Is.True);
        }

        [Test]
        public void 지키기는_저장하고_불러와도_남는다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, UnitsPerTeam = 20, MapCells = 160 });
            var field = session.Battlefield;
            var units = field.UnitsOf(0).Take(5).ToList();
            field.HoldPosition(units);
            var saved = SaveGame.Save(session);
            using var loaded = SaveGame.Load(saved);
            var lf = loaded.Battlefield;
            Assert.That(lf.UnitsOf(0).Count(u => lf.OrderOf(u).Hold), Is.EqualTo(units.Count));
        }

        [Test]
        public void 어려움_AI_궁병_부대는_높은_대기_자리에_닿으면_지킨다([Values(AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty)
        {
            TeamAi.KeepsHomeGuard = false;
            try
            {
                var home = new float2(-120, 0);
                float holdX = home.x + BuildingCatalog.CommandCenter.SupplyRadius + TeamAi.FrontStandOff;
                var map = new TerrainMap(200, 100, 2f);
                var hill = new float2(holdX, 20f);
                var c = map.CellOf(hill);
                map.Fill(c.x - 5, c.y - 5, c.x + 5, c.y + 5, TerrainType.Mountain);
                for (int y = c.y - 5; y <= c.y + 5; y++) for (int x = c.x - 5; x <= c.x + 5; x++) map.SetMountainLevel(x, y, 2);
                using var field = new Battlefield(map);
                field.StartEconomy(0, food: 500f, wood: 500f);
                field.SpawnBuilding(BuildingKind.CommandCenter, 0, home);
                field.SpawnBuilding(BuildingKind.Farm, 0, home + new float2(-20, 20));
                field.SpawnBuilding(BuildingKind.Farm, 0, home + new float2(-20, -20));
                field.Spawn(UnitCatalog.Worker, 0, home + new float2(8, 0));
                // 궁병 20기가 이미 언덕 위에 있다 (단계 전진 대기 자리 = 언덕)
                var army = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Archer, 0, hill + new float2(i % 5 * 1.5f - 3f, i / 5 * 1.5f - 3f))).ToList();
                for (int i = 0; i < army.Count; i++)
                {
                    int squad = i / 10;
                    field.SquadsOf(0).EnlistNew(army[i], s => s.Index == squad);
                }
                for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(150f, i * 1.5f - 4f));
                for (float x = -160; x <= 110f; x += 15f) field.Spawn(UnitCatalog.Worker, 0, new float2(x, -8));
                field.Stop(field.UnitsOf(0).ToList());
                ScoutHelpers.Run(field, 0.5f);

                var ai = new TeamAi(field, 0) { AllowSentries = false, Difficulty = difficulty };
                ai.Think();
                int holding = army.Count(u => field.OrderOf(u).Hold);
                if (difficulty == AiDifficulty.Hard)
                {
                    Assert.That(ai.HoldsSet, Is.GreaterThan(0));
                    Assert.That(holding, Is.EqualTo(army.Count(u => !field.StrategyOf(u).HasGarrison)), "본대는 모두 지킴");
                    ai.Think();
                    Assert.That(army.Count(u => field.OrderOf(u).Hold), Is.EqualTo(holding), "다시 명령해 풀지 않음");
                }
                else Assert.That(holding, Is.EqualTo(0), "보통은 쓰지 않음");
            }
            finally { TeamAi.KeepsHomeGuard = true; }
        }

        // ── 숲 매복 ───────────────────────────────────────


        static Battlefield ForestField()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(40, 40, 60, 60, TerrainType.Forest);   // 가운데 숲 (-20~20m)
            return new Battlefield(map);
        }

        static Entity Hidden(Battlefield field, UnitType type, float2 at)
        {
            var u = field.Spawn(type, 0, at);
            field.Stop(new[] { u });
            ScoutHelpers.Run(field, ForestStealth.InfantryConcealDelay + 0.5f);
            return u;
        }

        [Test]
        public void 보병은_숲에서_3초_멈추면_숨고_기병은_숨지_않는다()
        {
            using var field = ForestField();
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, float2.zero);
            var bow = field.Spawn(UnitCatalog.Archer, 0, new float2(4, 0));
            var rider = field.Spawn(UnitCatalog.SwordCavalry, 0, new float2(-4, 0));
            var worker = field.Spawn(UnitCatalog.Worker, 0, new float2(0, 4));
            field.Stop(new[] { sword, bow, rider, worker });
            ScoutHelpers.Run(field, 2f);
            Assert.That(field.StealthOf(sword).Concealed, Is.False, "3초 전");
            ScoutHelpers.Run(field, 1.5f);
            Assert.That(field.StealthOf(sword).Concealed, Is.True);
            Assert.That(field.StealthOf(bow).Concealed, Is.True);
            Assert.That(field.StealthOf(rider).Concealed, Is.False, "기병");
            Assert.That(field.StealthOf(worker).Concealed, Is.False, "일꾼");
        }

        [Test]
        public void 숨은_보병은_여느_적에게_12m_정찰대에게_18m_안에서_보인다()
        {
            using var field = ForestField();
            var hidden = Hidden(field, UnitCatalog.Swordsman, float2.zero);
            Assert.That(field.StealthOf(hidden).Concealed, Is.True);
            // 적은 숲 밖 남쪽 (y < -20 은 숲 밖이 아니므로 x 로 떨어뜨린다: 숲은 -20~20)
            var far = field.Spawn(UnitCatalog.Swordsman, 1, new float2(0, -(ForestStealth.InfantryRevealRange + 1f)));
            field.Stop(new[] { far });
            ScoutHelpers.Run(field, 0.5f);
            Assert.That(field.IsHiddenFrom(hidden, 1), Is.True, "13m: 안 보임");
            field.AddDamage(hidden, far, 1e5f);   // 치운다 (숨은 쪽 공격으로 치지 않는다: 직접 넣은 피해)
            var near = field.Spawn(UnitCatalog.Hammerman, 2, new float2(0, -(ForestStealth.InfantryRevealRange - 1f)));
            var scout = field.Spawn(UnitCatalog.Scout, 3, new float2(0, ForestStealth.InfantryScoutRevealRange - 1f));
            field.Stop(new[] { near, scout });
            ScoutHelpers.Run(field, 0.2f);
            Assert.That(field.IsHiddenFrom(hidden, 2), Is.False, "11m: 보임");
            Assert.That(field.IsHiddenFrom(hidden, 3), Is.False, "정찰대는 17m 에서 봄");
        }

        [Test]
        public void 숨은_보병은_12m_안에_온_적을_덮치지만_적_정찰대에게는_나서지_않는다()
        {
            using (var field = ForestField())
            {
                var hidden = Hidden(field, UnitCatalog.Swordsman, float2.zero);
                var scout = field.Spawn(UnitCatalog.Scout, 1, new float2(8, 0));
                field.Stop(new[] { scout });
                ScoutHelpers.Run(field, 1f);
                Assert.That(field.TargetOf(hidden), Is.EqualTo(Entity.Null), "정찰대에게는 나서지 않음");
            }
            using (var field = ForestField())
            {
                var hidden = Hidden(field, UnitCatalog.Swordsman, float2.zero);
                var troop = field.Spawn(UnitCatalog.Spearman, 1, new float2(ForestStealth.AmbushRange - 2f, 0));
                field.Stop(new[] { troop });
                ScoutHelpers.Run(field, 0.5f);
                Assert.That(field.TargetOf(hidden), Is.EqualTo(troop), "덮침");
            }
        }

        [Test]
        public void 숨어_있다_덮친_피해는_드러난_뒤_3초까지만_매복_피해로_센다()
        {
            using var field = ForestField();
            var hidden = Hidden(field, UnitCatalog.Swordsman, float2.zero);
            var troop = field.Spawn(UnitCatalog.Spearman, 1, new float2(ForestStealth.AmbushRange - 2f, 0));
            field.Stop(new[] { troop });
            ScoutHelpers.Run(field, 12f);
            var dealt = field.TerrainDamageOf(0);
            Assert.That(dealt.DealtAmount(TerrainEdge.Ambush), Is.GreaterThan(0f), "덮친 첫 피해");
            Assert.That(dealt.DealtAmount(TerrainEdge.Ambush), Is.LessThan(dealt.Dealt[0]), "3초가 지난 뒤의 피해는 매복이 아님");
            Assert.That(field.TerrainDamageOf(1).DealtAmount(TerrainEdge.Ambush), Is.EqualTo(0f), "숨지 않았던 쪽");
        }

        [Test]
        public void 쏜_궁병은_5초_안에_다시_숨지_않는다()
        {
            using var field = ForestField();
            var bow = Hidden(field, UnitCatalog.Archer, float2.zero);
            Assert.That(field.StealthOf(bow).Concealed, Is.True);
            var troop = field.Spawn(UnitCatalog.Spearman, 1, new float2(10, 0));
            field.Stop(new[] { troop });
            for (int i = 0; i < 120 && field.CombatOf(bow).TimeSinceAttack > 0.5f; i++) field.Tick();   // 첫 화살
            field.AddDamage(troop, troop, 1e5f);   // 치운다

            ScoutHelpers.Run(field, ForestStealth.InfantryQuietSeconds - 1f);
            Assert.That(field.StealthOf(bow).Concealed, Is.False, "5초 전");
            ScoutHelpers.Run(field, 2f);
            Assert.That(field.StealthOf(bow).Concealed, Is.True, "조용히 5초 지나면 다시 숨음");
        }

        [Test]
        public void 숨은_보병_부대의_깃발은_적에게_세지_않는다()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(40, 40, 60, 60, TerrainType.Forest);
            using var field = new Battlefield(map);
            using var vision = new VisionMap(map, 1) { RevealAll = true };
            var hidden = Hidden(field, UnitCatalog.Spearman, float2.zero);
            Assert.That(field.StealthOf(hidden).Concealed, Is.True);
            Assert.That(SquadBanners.Seen(field, hidden, 1, vision), Is.False);
        }
    }
}
