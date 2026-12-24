using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>팀별 시야: 미탐색 → 보임 → 탐색됨 (core VisionTests).</summary>
    public class VisionTests
    {
        [Test]
        public void 처음에는_자기_유닛_시야만_보이고_나머지는_미탐색()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, 0));
            field.Spawn(UnitCatalog.Swordsman, 1, new float2(60, 0));
            var vision = field.VisionOf(0);

            Assert.That(vision.At(new float2(-60, 0)), Is.EqualTo(Visibility.Visible));
            Assert.That(vision.At(new float2(-60 + 13, 0)), Is.EqualTo(Visibility.Visible));      // 시야 14m 안
            Assert.That(vision.At(new float2(-60 + 20, 0)), Is.EqualTo(Visibility.Unexplored));   // 시야 밖
            Assert.That(vision.At(new float2(60, 0)), Is.EqualTo(Visibility.Unexplored));         // 적 진영
        }

        [Test]
        public void 지나간_곳은_탐색됨으로_남는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var scout = field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(-80, 0));
            var vision = field.VisionOf(0);
            field.IssueMove(new[] { scout }, new float2(80, 0));
            for (int i = 0; i < 30 * 60 && (field.MotionOf(scout).IsMoving || i < 2); i++) field.Tick();
            for (int i = 0; i < Battlefield.VisionIntervalTicks; i++) field.Tick();   // 마지막 위치로 시야 갱신

            Assert.That(vision.At(new float2(-80, 0)), Is.EqualTo(Visibility.Explored));     // 출발점: 지금은 시야 밖
            Assert.That(vision.At(new float2(0, 0)), Is.EqualTo(Visibility.Explored));       // 지나간 길
            Assert.That(vision.At(field.PositionOf(scout)), Is.EqualTo(Visibility.Visible));
            Assert.That(vision.At(new float2(0, 90)), Is.EqualTo(Visibility.Unexplored));    // 시야(32m)가 닿지 않은 곳
            Assert.That(vision.Version, Is.GreaterThan(1));
        }

        [Test]
        public void 높은_산에서는_시야가_더_멀리_닿는다()
        {
            var map = new TerrainMap(100, 100, 2f);
            var c = map.CellOf(float2.zero);
            map[c.x, c.y] = TerrainType.Mountain;
            map.SetMountainLevel(c.x, c.y, 5);
            using var field = new Battlefield(map);
            field.Spawn(UnitCatalog.Swordsman, 0, map.CenterOf(c.x, c.y));
            // 시야 14m × 1.5 = 21m
            Assert.That(field.VisionOf(0).At(map.CenterOf(c.x, c.y) + new float2(19, 0)), Is.EqualTo(Visibility.Visible));
        }

        [Test]
        public void 겹친_시야도_원을_하나씩_칠한_것과_같다()
        {
            var map = new TerrainMap(60, 50, 2f);
            using var field = new Battlefield(map);
            var random = new Unity.Mathematics.Random(7);
            var units = new List<(Entity Unit, UnitType Type)>();
            for (int i = 0; i < 40; i++)   // 가장자리에 걸친 원도 섞이게
            {
                var type = i % 3 == 0 ? UnitCatalog.Scout : UnitCatalog.Swordsman;
                units.Add((field.Spawn(type, 0, random.NextFloat2(new float2(-59, -49), new float2(59, 49)) * (i % 2 == 0 ? 1f : 0.4f)), type));
            }
            var vision = field.VisionOf(0);
            var seen = new HashSet<int>();
            for (int round = 0; round < 18; round++)
            {
                var expected = new HashSet<int>();
                foreach (var (unit, type) in units)
                {
                    var p = field.PositionOf(unit);
                    var c = map.CellOf(p);
                    int r = math.max(1, (int)math.ceil(CombatRules.UnitSight(type.Stats, map.InfoAt(p), 0f) / map.CellSize));
                    for (int y = 0; y < map.Height; y++)
                        for (int x = 0; x < map.Width; x++)
                            if (math.abs(y - c.y) <= r && math.abs(x - c.x) <= (int)math.sqrt((float)(r * r - (y - c.y) * (y - c.y)))) expected.Add(y * map.Width + x);
                }
                seen.UnionWith(expected);   // 이동 중에 본 칸도 들어가게 시야 갱신마다 비교한다
                for (int i = 0; i < map.Width * map.Height; i++)
                    Assert.That((Visibility)vision.States[i], Is.EqualTo(expected.Contains(i) ? Visibility.Visible : seen.Contains(i) ? Visibility.Explored : Visibility.Unexplored), $"{round}번째 {i}번 칸");
                if (round % 6 == 0) field.IssueMove(units.Select(u => u.Unit), new float2(round / 6 * 20f - 10f, 0));
                do field.Tick(); while (field.TickNumber % Battlefield.VisionIntervalTicks != 1);
            }
        }

        [Test]
        public void 전체_공개면_모두_보인다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var vision = field.VisionOf(0);
            vision.RevealAll = true;
            Assert.That(vision.At(new float2(90, 90)), Is.EqualTo(Visibility.Visible));
        }
    }

    /// <summary>부대 카드: 프리셋·편입·미지정·최대 200기 (core SquadTests).</summary>
    public class SquadTests
    {
        static List<Entity> SpawnMany(Battlefield field, UnitType type, int count, byte team = 0)
            => Enumerable.Range(0, count).Select(i => field.Spawn(type, team, new float2(i % 20 - 10, i / 20 - 30))).ToList();

        static readonly SquadPreset SwordArcher = SquadPreset.Of(new SquadSlot("swordsman", 100), new SquadSlot("archer", 100));

        static Battlefield NewField() => new Battlefield(new TerrainMap(80, 80, 2f));

        [Test]
        public void 프리셋이_없으면_모두_미지정()
        {
            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            foreach (var u in SpawnMany(field, UnitCatalog.Swordsman, 5)) Assert.IsFalse(roster.Enlist(u));
            Assert.That(roster.UnassignedCount, Is.EqualTo(5));
            Assert.IsTrue(roster.Squads.All(s => s.Count == 0));
        }

        [Test]
        public void 프리셋을_불러오면_미지정_유닛이_병종별_수만큼_편입된다()
        {
            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            SpawnMany(field, UnitCatalog.Swordsman, 130);
            SpawnMany(field, UnitCatalog.Archer, 40);
            SpawnMany(field, UnitCatalog.Spearman, 10);

            roster.SetPreset(0, SwordArcher);

            var squad = roster.Squads[0];
            Assert.That(squad.Count, Is.EqualTo(140));   // 검병 100 + 궁병 40
            Assert.That(squad.Units.Count(u => field.TypeOf(u) == UnitCatalog.Swordsman), Is.EqualTo(100));
            Assert.That(roster.UnassignedCount, Is.EqualTo(40));   // 남은 검병 30 + 창병 10
        }

        [Test]
        public void 새로_생긴_유닛은_앞_부대부터_빈자리에_들어가고_넘치면_미지정()
        {
            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 2)));
            roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 1), new SquadSlot("archer", 1)));

            var swords = SpawnMany(field, UnitCatalog.Swordsman, 4);
            var results = swords.Select(u => roster.Enlist(u)).ToList();

            Assert.That(results, Is.EqualTo(new[] { true, true, true, false }));
            Assert.That(roster.SquadOf(swords[0]), Is.EqualTo(0));
            Assert.That(roster.SquadOf(swords[1]), Is.EqualTo(0));
            Assert.That(roster.SquadOf(swords[2]), Is.EqualTo(1));
            Assert.That(roster.SquadOf(swords[3]), Is.Null);
        }

        [Test]
        public void 부대는_최대_200기를_넘지_않는다()
        {
            Assert.That(SquadPreset.Of(new SquadSlot("swordsman", 150), new SquadSlot("archer", 51)).Validate(), Is.Not.Null);
            Assert.That(SquadPreset.Of(new SquadSlot("swordsman", 200)).Validate(), Is.Null);

            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            SpawnMany(field, UnitCatalog.Swordsman, 250);
            roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 200)));
            Assert.That(roster.Squads[0].Count, Is.EqualTo(200));
            Assert.Throws<ArgumentException>(() => roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 201))));
        }

        [Test]
        public void 프리셋을_바꾸면_자리가_없는_부대원은_다른_부대나_미지정으로_간다()
        {
            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            SpawnMany(field, UnitCatalog.Swordsman, 10);
            roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 3)));
            roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 5)));
            Assert.That(roster.Squads[1].Count, Is.EqualTo(3));
            Assert.That(roster.Squads[0].Count, Is.EqualTo(5));

            roster.SetPreset(1, null);   // 해제

            Assert.That(roster.Squads[1].Count, Is.EqualTo(0));
            Assert.That(roster.Squads[0].Count, Is.EqualTo(5));
            Assert.That(roster.UnassignedCount, Is.EqualTo(5));
        }

        [Test]
        public void 부대원이_죽으면_미지정_유닛으로_자리를_채운다()
        {
            using var field = NewField();
            var roster = new SquadRoster(field, 0);
            var member = field.Spawn(UnitCatalog.Dagger, 0, new float2(40, 40));    // 혼자 떨어진 부대원 (정찰 병종은 부대에 안 듦 → 단검병)
            var spare = field.Spawn(UnitCatalog.Dagger, 0, new float2(-60, -60));   // 미지정으로 남을 유닛
            roster.SetPreset(0, SquadPreset.Of(new SquadSlot("dagger", 1)));
            Assert.That(roster.Squads[0].Units, Is.EqualTo(new[] { member }));

            // 적 중갑기병 여럿이 부대원을 죽인다
            var memberPos = field.PositionOf(member);
            var enemies = Enumerable.Range(0, 6).Select(i => field.Spawn(UnitCatalog.HeavyCavalry, 1, memberPos + new float2(2 + i, 1))).ToList();
            field.IssueAttack(enemies, member);
            for (int i = 0; i < 60 * 60 && field.IsAlive(member); i++) field.Tick();
            Assert.IsFalse(field.IsAlive(member));

            roster.Prune();

            Assert.That(roster.Squads[0].Units, Is.EqualTo(new[] { spare }));
            Assert.That(roster.UnassignedCount, Is.EqualTo(0));
        }

        [Test]
        public void 프리셋_목록은_JSON_으로_저장하고_다시_읽는다()
        {
            var lib = SquadPresetLibrary.CreateDefault();
            lib.Save(new SquadPreset("내 부대", new[] { new SquadSlot("dagger", 50), new SquadSlot("crossbow", 150) }));

            var back = SquadPresetLibrary.FromJson(lib.ToJson());

            Assert.That(back.Presets.Select(p => p.Name), Is.EqualTo(lib.Presets.Select(p => p.Name)));
            Assert.That(back.Presets.Single(p => p.Name == "내 부대").CountFor("crossbow"), Is.EqualTo(150));
            Assert.That(SwordArcher.Name, Is.EqualTo("검병100+궁병100"));
        }

        [Test]
        public void 잘못된_프리셋은_불러올_때_건너뛴다()
        {
            // core 가 쓰던 맨 배열 형식
            var back = SquadPresetLibrary.FromJson("[{\"Name\":\"너무 많음\",\"Slots\":[{\"UnitKey\":\"swordsman\",\"Count\":500}]},{\"Name\":\"정상\",\"Slots\":[{\"UnitKey\":\"archer\",\"Count\":10}]}]");
            Assert.That(back.Presets.Select(p => p.Name), Is.EqualTo(new[] { "정상" }));
        }
    }
}
