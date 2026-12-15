using System;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>흐름장 길찾기와 대열 슬롯 계산.</summary>
    public class FlowFieldTests
    {
        /// <summary>흐름장 하나를 만들어 담는 시험용 묶음.</summary>
        sealed class Field : IDisposable
        {
            public TerrainGrid Grid;
            public FlowFieldSet Set;
            NativeArray<FlowFieldHeader> _headers;
            NativeArray<float> _costs;

            public Field(TerrainMap map, float2 goal, bool mounted, float maxCost = float.PositiveInfinity)
            {
                Grid = TerrainGrid.From(map, Allocator.Temp);
                _costs = new NativeArray<float>(map.Width * map.Height, Allocator.Temp);
                _headers = new NativeArray<FlowFieldHeader>(1, Allocator.Temp);
                _headers[0] = FlowFieldBuilder.Build(Grid, goal, mounted, maxCost, _costs);
                Set = new FlowFieldSet { Headers = _headers, Costs = _costs, CellCount = map.Width * map.Height };
            }

            public FlowFieldHeader Header => _headers[0];

            /// <summary>흐름장을 따라 걸어 목표에 닿는 걸음 수 (못 닿으면 -1).</summary>
            public int Walk(float2 from, int maxSteps = 500)
            {
                var pos = from;
                for (int i = 0; i < maxSteps; i++)
                {
                    var next = Set.NextWaypoint(0, Grid, pos);
                    if (math.all(next == Header.Goal)) return i;
                    Assert.IsTrue(Grid.IsPassable(next, Header.Mounted), $"통행 불가 경유점 {next}");
                    pos = next;
                }
                return -1;
            }

            public void Dispose()
            {
                Grid.Dispose();
                _costs.Dispose();
                _headers.Dispose();
            }
        }

        /// <summary>가운데 세로 절벽 벽 (위쪽 끝에 틈 하나).</summary>
        static TerrainMap WallMap()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(15, 0, 15, 26, TerrainType.Cliff);
            return map;
        }

        [Test]
        public void 목표_칸은_비용_0_이고_목표까지_따라가면_닿는다()
        {
            var map = new TerrainMap(30, 30, 2f);
            using var field = new Field(map, new float2(10, 10), mounted: false);
            Assert.That(field.Set.CostAt(0, field.Grid, new float2(10, 10)), Is.EqualTo(0f));
            Assert.IsTrue(field.Header.Complete);
            Assert.That(field.Walk(new float2(-25, -25)), Is.GreaterThan(0));
        }

        [Test]
        public void 벽이_있으면_틈으로_돌아가고_직선_거리보다_비용이_크다()
        {
            var map = WallMap();
            using var field = new Field(map, new float2(20, -20), mounted: false);
            var start = new float2(-20, -20);
            Assert.That(field.Walk(start), Is.GreaterThan(0));
            Assert.That(field.Set.CostAt(0, field.Grid, start), Is.GreaterThan(math.distance(start, new float2(20, -20)) * 1.5f));
        }

        [Test]
        public void 막힌_곳은_갈_수_없고_경유점은_목표다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(0, 14, 29, 14, TerrainType.Cliff);   // 가로로 완전히 막음
            using var field = new Field(map, new float2(0, 20), mounted: false);
            var other = new float2(0, -20);
            Assert.IsFalse(field.Set.Reachable(0, field.Grid, other));
            Assert.That(field.Set.NextWaypoint(0, field.Grid, other), Is.EqualTo(field.Header.Goal));
            Assert.IsTrue(field.Header.Complete);
        }

        [Test]
        public void 비용_한도를_두면_먼_칸은_계산하지_않고_미완성으로_표시한다()
        {
            var map = new TerrainMap(30, 30, 2f);
            using var field = new Field(map, new float2(0, 0), mounted: false, maxCost: 10f);
            Assert.IsFalse(field.Header.Complete);
            Assert.IsTrue(field.Set.Reachable(0, field.Grid, new float2(4, 0)));
            Assert.IsFalse(field.Set.Reachable(0, field.Grid, new float2(25, 25)));
        }

        [Test]
        public void 기병_흐름장은_4단계_산을_피하고_보병은_넘는다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(15, 0, 15, 26, TerrainType.Mountain);
            for (int y = 0; y < 27; y++) map.SetMountainLevel(15, y, 4);
            var start = new float2(-10, -20);
            var goal = new float2(10, -20);
            using var cavalry = new Field(map, goal, mounted: true);
            using var infantry = new Field(map, goal, mounted: false);
            Assert.IsFalse(cavalry.Grid.IsPassable(new float2(1, -20), mounted: true));
            Assert.That(cavalry.Walk(start), Is.GreaterThan(0));
            Assert.That(infantry.Set.CostAt(0, infantry.Grid, start), Is.LessThan(cavalry.Set.CostAt(0, cavalry.Grid, start)));
        }

        [Test]
        public void 목표가_통행_불가면_가장_가까운_통행_가능_지점이_목표가_된다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(10, 10, 12, 12, TerrainType.Cliff);
            using var field = new Field(map, map.CenterOf(11, 11), mounted: false);
            Assert.IsTrue(field.Grid.IsPassable(field.Header.Goal, false));
            Assert.That(math.distance(field.Header.Goal, map.CenterOf(11, 11)), Is.LessThanOrEqualTo(map.CellSize * 2.9f));
        }

        [Test]
        public void 좌우_대칭_출발점은_대칭_경유점을_받는다()
        {
            var map = new TerrainMap(30, 30, 2f);
            using var field = new Field(map, new float2(1, 1), mounted: false);   // 칸 (15,15) 중심
            var a = field.Set.NextWaypoint(0, field.Grid, new float2(1 - 12, 1 + 4));
            var b = field.Set.NextWaypoint(0, field.Grid, new float2(1 + 12, 1 + 4));
            Assert.That(a.x - 1, Is.EqualTo(-(b.x - 1)).Within(1e-4f));
            Assert.That(a.y, Is.EqualTo(b.y).Within(1e-4f));
        }

        // ── 대열 ──

        [Test]
        public void 대열은_정사각형에_가깝고_가운데_정렬된다()
        {
            var slots = Formation.Grid(9, 1f, new float2(0, 1));
            Assert.That(slots.Count, Is.EqualTo(9));
            var sum = float2.zero;
            foreach (var s in slots) sum += s;
            Assert.That(math.length(sum), Is.LessThan(1e-4f));
            Assert.That(slots[0].y, Is.EqualTo(1f).Within(1e-5f), "첫 줄이 진행 방향 앞쪽");
            Assert.That(slots[8].y, Is.EqualTo(-1f).Within(1e-5f));

            Assert.That(Formation.Grid(0, 1f, new float2(1, 0)).Count, Is.EqualTo(0));
        }

        [Test]
        public void 마지막_줄은_남은_인원만큼_가운데_정렬된다()
        {
            var slots = Formation.Grid(5, 2f, new float2(0, 1));   // 3열 2줄, 둘째 줄 2명
            Assert.That(slots[3].x + slots[4].x, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(math.abs(slots[4].x - slots[3].x), Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void 대열은_진행_방향으로_돌아간다()
        {
            var slots = Formation.Grid(4, 1f, new float2(3, 0));   // 동쪽으로
            Assert.That(slots[0].x, Is.GreaterThan(0f), "첫 줄이 동쪽 앞");
            Assert.That(slots[3].x, Is.LessThan(0f));
        }
    }
}
