using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>진형(방진·횡진·직진·추행진·학익진·어린진·원진)·역할 배치·부대 진형 이동·혼성 시작 부대.</summary>
    public class FormationTests
    {
        static readonly float2 North = new float2(0, 1);

        [Test]
        public void 모든_진형은_수만큼_겹치지_않는_자리를_만든다([Values(1, 7, 50, 200)] int count)
        {
            foreach (var kind in Formation.All)
            {
                var slots = Formation.Slots(kind, count, 1f, North);
                Assert.AreEqual(count, slots.Count, $"{kind}");
                for (int i = 0; i < slots.Count; i++)
                    for (int j = i + 1; j < slots.Count; j++)
                        Assert.Greater(math.distance(slots[i], slots[j]), 0.6f, $"{kind} {count}: {i}·{j} 겹침");
            }
        }

        [Test]
        public void 진형_모양이_맞다()
        {
            // 횡진은 넓고 얕고, 직진은 좁고 길다
            var line = Formation.HalfExtent(Formation.Slots(FormationKind.Line, 200, 1f, North), North);
            var column = Formation.HalfExtent(Formation.Slots(FormationKind.Column, 200, 1f, North), North);
            Assert.Greater(line.x, line.y * 4f, "횡진");
            Assert.Greater(column.y, column.x * 4f, "직진");
            // 추행진: 맨 앞은 한 명, 가운데
            var wedge = Formation.Slots(FormationKind.Wedge, 49, 1f, North);
            float front = wedge.Max(p => p.y);
            var tip = wedge.Where(p => p.y > front - 0.1f).ToList();
            Assert.AreEqual(1, tip.Count);
            Assert.That(tip[0].x, Is.InRange(-0.01f, 0.01f));
            // 학익진: 날개 끝이 가운데보다 앞
            var crane = Formation.Slots(FormationKind.Crane, 60, 1f, North);
            var wingTip = crane.OrderByDescending(p => math.abs(p.x)).First();
            var middle = crane.OrderBy(p => math.abs(p.x)).First();
            Assert.Greater(wingTip.y, middle.y + 3f, "학익진 날개");
            // 원진: 가운데가 비지 않고 둥글다 (가로세로 폭이 비슷)
            var circle = Formation.HalfExtent(Formation.Slots(FormationKind.Circle, 100, 1f, North), North);
            Assert.That(circle.x / circle.y, Is.InRange(0.8f, 1.25f));
        }

        [Test]
        public void 진형은_진행_방향으로_돈다()
        {
            var east = new float2(1, 0);
            var wedge = Formation.Slots(FormationKind.Wedge, 16, 1f, east);
            var tip = wedge.OrderByDescending(p => p.x).First();
            Assert.That(tip.y, Is.InRange(-0.01f, 0.01f), "쐐기 끝이 동쪽");
        }

        static List<FormationRole> MixedRoles(int melee, int ranged, int cavalry)
            => Enumerable.Repeat(FormationRole.Melee, melee).Concat(Enumerable.Repeat(FormationRole.Ranged, ranged)).Concat(Enumerable.Repeat(FormationRole.Cavalry, cavalry)).ToList();

        static int[] AssignFor(FormationKind kind, List<FormationRole> roles)
        {
            var slots = Formation.Slots(kind, roles.Count, 1f, North);
            var rel = Enumerable.Range(0, roles.Count).Select(i => new float2(i % 10, -i / 10)).ToList();
            var pick = Formation.Assign(kind, slots, roles, rel, North, 1f);
            CollectionAssert.AllItemsAreUnique(pick, $"{kind}: 자리 하나에 한 명");
            return pick;
        }

        static float Avg(List<FormationRole> roles, int[] pick, List<float2> slots, FormationRole role, System.Func<float2, float> f)
            => Enumerable.Range(0, roles.Count).Where(i => roles[i] == role).Average(i => f(slots[pick[i]]));

        [Test]
        public void 방진_횡진_학익진은_근접_앞_궁병_뒤_기병_양옆()
        {
            var roles = MixedRoles(80, 60, 40);
            foreach (var kind in new[] { FormationKind.Box, FormationKind.Line, FormationKind.Crane })
            {
                var slots = Formation.Slots(kind, roles.Count, 1f, North);
                var pick = AssignFor(kind, roles);
                Assert.Greater(Avg(roles, pick, slots, FormationRole.Melee, p => p.y), Avg(roles, pick, slots, FormationRole.Ranged, p => p.y), $"{kind}: 근접이 궁병보다 앞");
                Assert.Greater(Avg(roles, pick, slots, FormationRole.Cavalry, p => math.abs(p.x)), Avg(roles, pick, slots, FormationRole.Ranged, p => math.abs(p.x)), $"{kind}: 기병이 더 바깥 날개");
            }
        }

        [Test]
        public void 추행진은_기병이_맨_앞_원진은_궁병이_가운데()
        {
            var roles = MixedRoles(50, 30, 20);
            var wedge = Formation.Slots(FormationKind.Wedge, roles.Count, 1f, North);
            var pw = AssignFor(FormationKind.Wedge, roles);
            int tip = Enumerable.Range(0, wedge.Count).OrderByDescending(s => wedge[s].y).First();
            Assert.AreEqual(FormationRole.Cavalry, roles[System.Array.IndexOf(pw, tip)], "쐐기 끝은 기병");

            var circle = Formation.Slots(FormationKind.Circle, roles.Count, 1f, North);
            var pc = AssignFor(FormationKind.Circle, roles);
            Assert.Less(Avg(roles, pc, circle, FormationRole.Ranged, math.length), Avg(roles, pc, circle, FormationRole.Melee, math.length), "원진: 궁병이 안쪽");
        }

        // ── 전장 명령 ──

        static Battlefield OpenField() => new Battlefield(new TerrainMap(80, 80, 2f));

        static float2 SlotOf(Battlefield f, Entity u) => f.EntityManager.GetComponentData<UnitOrder>(u).Slot;

        [Test]
        public void 부대_여럿을_횡진으로_놓으면_전군_진형을_기억하고_덩어리로_선다()
        {
            using var field = OpenField();
            var roster = field.SquadsOf(0);
            var a = Enumerable.Range(0, 30).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(-10 + i % 6, -20 - i / 6))).ToList();
            var b = Enumerable.Range(0, 30).Select(i => field.Spawn(UnitCatalog.Archer, 0, new float2(5 + i % 6, -20 - i / 6))).ToList();
            foreach (var u in a) roster.EnlistNew(u, _ => true, 0);
            foreach (var u in b) roster.EnlistNew(u, _ => true, 1);
            Assert.AreEqual(30, roster.Squads[0].Count);

            field.ApplyFormation(0, a.Concat(b), FormationKind.Line);   // 부대 둘 → 전군 횡진으로 기억
            Assert.AreEqual(FormationKind.Line, roster.ArmyFormation);
            field.IssueMoveKeepingFormation(0, a.Concat(b), new float2(0, 30));

            float2 ca = a.Aggregate(float2.zero, (s, u) => s + SlotOf(field, u)) / a.Count;
            float2 cb = b.Aggregate(float2.zero, (s, u) => s + SlotOf(field, u)) / b.Count;
            Assert.Greater(ca.y, cb.y + 6f, $"창병 부대 앞줄, 궁병 부대 뒷줄 ({ca} / {cb})");
            Assert.Less(math.abs(ca.x - cb.x), 2f, "궁병 부대는 앞줄 바로 뒤");
            var all = a.Concat(b).Select(u => SlotOf(field, u)).ToList();
            Assert.AreEqual(all.Count, all.Distinct().Count(), "자리가 겹치지 않음");
        }

        [Test]
        public void 전군_횡진에서_궁병_부대는_앞줄_뒤에_따로_선다()
        {
            using var field = OpenField();
            var roster = field.SquadsOf(0);
            var spear1 = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(-20 + i % 5, -20 - i / 5))).ToList();
            var archers = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Archer, 0, new float2(-5 + i % 5, -20 - i / 5))).ToList();
            var spear2 = Enumerable.Range(0, 20).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(10 + i % 5, -20 - i / 5))).ToList();
            foreach (var u in spear1) roster.EnlistNew(u, _ => true, 0);
            foreach (var u in archers) roster.EnlistNew(u, _ => true, 1);
            foreach (var u in spear2) roster.EnlistNew(u, _ => true, 2);
            var all = spear1.Concat(archers).Concat(spear2).ToList();

            field.ApplyFormation(0, all, FormationKind.Line);
            field.IssueMoveKeepingFormation(0, all, new float2(0, 30));   // 북쪽으로
            float Y(List<Entity> g) => g.Average(u => SlotOf(field, u).y);
            float X(List<Entity> g) => g.Average(u => SlotOf(field, u).x);
            Assert.Less(Y(archers), Y(spear1) - 4f, "궁병 부대가 앞줄보다 뒤");
            Assert.Less(Y(archers), Y(spear2) - 4f, "궁병 부대가 앞줄보다 뒤");
            Assert.That(math.abs(Y(spear1) - Y(spear2)), Is.LessThan(1f), "근접 부대 둘은 같은 앞줄");
            Assert.Greater(math.abs(X(spear1) - X(spear2)), 6f, "근접 부대 둘은 옆으로 나란히");
        }

        [Test]
        public void 부대_하나에_진형을_정하면_기억하고_다음_이동에도_지킨다()
        {
            using var field = OpenField();
            var roster = field.SquadsOf(0);
            var units = new List<Entity>();
            for (int i = 0; i < 20; i++) units.Add(field.Spawn(UnitCatalog.Spearman, 0, new float2(i % 5, i / 5)));
            for (int i = 0; i < 5; i++) units.Add(field.Spawn(UnitCatalog.Lancer, 0, new float2(i, -2)));
            foreach (var u in units) roster.EnlistNew(u, _ => true, 0);

            field.ApplyFormation(0, units, FormationKind.Wedge);
            Assert.AreEqual(FormationKind.Wedge, roster.Squads[0].Formation);
            field.IssueMoveKeepingFormation(0, units, new float2(0, 40));
            var slots = units.Select(u => (u, SlotOf(field, u))).ToList();
            var tip = slots.OrderByDescending(s => s.Item2.y).First().u;
            Assert.AreEqual(UnitCatalog.Lancer.Id, field.TypeOf(tip).Id, "쐐기 끝은 창기병");
        }

        [Test]
        public void 부대_단위가_아니면_전처럼_격자_이동()
        {
            using var field = OpenField();
            var roster = field.SquadsOf(0);
            var units = Enumerable.Range(0, 10).Select(i => field.Spawn(UnitCatalog.Spearman, 0, new float2(i, 0))).ToList();
            foreach (var u in units) roster.EnlistNew(u, _ => true, 0);
            var (squads, rest) = field.SplitBySquad(0, units.Take(4));
            Assert.AreEqual(0, squads.Count);
            Assert.AreEqual(4, rest.Count);
            field.IssueMoveKeepingFormation(0, units.Take(4), new float2(0, 20));
            Assert.AreEqual(OrderKind.Move, field.EntityManager.GetComponentData<UnitOrder>(units[0]).Kind);
        }

        // ── 혼성 시작 부대 ──

        [Test]
        public void 시작_부대는_병종이_섞이고_모든_팀이_같다()
        {
            int total = 0;
            for (int s = 0; s < 10; s++)
            {
                var units = PlaySession.StartSquadUnits(s, SquadRoster.MaxSquadSize);
                Assert.AreEqual(SquadRoster.MaxSquadSize, units.Count);
                Assert.GreaterOrEqual(units.Select(u => u.Key).Distinct().Count(), 4, $"F{s + 1} 혼성");
                total += units.Count;
            }
            Assert.AreEqual(2000, total);
            var small = PlaySession.StartSquadUnits(0, 37);
            Assert.AreEqual(37, small.Count);
            Assert.GreaterOrEqual(small.Select(u => u.Key).Distinct().Count(), 3, "작은 부대도 섞임");
        }

        [Test]
        public void 게임_시작_부대에_혼성_구성과_프리셋이_들어간다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 7, Teams = 2, UnitsPerTeam = 500, Economy = false, RealGame = false });
            var roster = session.Battlefield.SquadsOf(0);
            Assert.AreEqual(200, roster.Squads[0].Count);
            Assert.AreEqual(100, roster.Squads[2].Count);
            Assert.GreaterOrEqual(roster.Squads[0].CountsByType.Count, 4);
            Assert.IsNotNull(roster.Squads[0].Preset);
            Assert.AreEqual(roster.Squads[0].Count, roster.Squads[0].Preset.Total);
            // 2팀도 같은 구성
            var other = session.Battlefield.SquadsOf(1);
            CollectionAssert.AreEquivalent(roster.Squads[1].CountsByType, other.Squads[1].CountsByType);
        }
    }
}
