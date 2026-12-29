using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>지형 효과·산 단계·기병 통행·길찾기 (core MountainTests·PathfinderTests 의 지형 부분).</summary>
    public class TerrainTests
    {
        /// <summary>
        /// 지형 사본은 지형 내용이 바뀔 때만 다시 만든다 (저장 멈춤 줄이기): 칸 종류(길 깔기·숲 베기)·산 단계·막힘·성문·물줄기·다리 모두
        /// <see cref="TerrainMap.ContentVersion"/> 을 올리고, 그때마다 RefreshTerrain 이 사본을 다시 만들어 새 값이 사본에 들어간다.
        /// </summary>
        [Test]
        public void 지형이_바뀔_때만_사본을_다시_만든다()
        {
            var map = new TerrainMap(40, 20, 2f);
            for (int x = 0; x < 40; x++) map[x, 10] = TerrainType.Valley;
            map[5, 5] = TerrainType.Forest;
            var field = new Battlefield(map);
            try
            {
                int rebuilds = field.TerrainRebuilds;
                Assert.That(rebuilds, Is.EqualTo(0), "처음 사본은 생성자에서 만들고 세지 않는다");
                field.RefreshTerrain();
                field.RefreshTerrain();
                Assert.That(field.TerrainRebuilds, Is.EqualTo(rebuilds), "그대로면 다시 만들지 않는다");

                var changes = new (string Name, System.Action Change)[]
                {
                    ("길 깔기", () => map[3, 3] = TerrainType.DirtRoad),
                    ("숲 베기", () => map[5, 5] = TerrainType.Field),
                    ("산 단계", () => { map[7, 7] = TerrainType.Mountain; map.SetMountainLevel(7, 7, 3); }),
                    ("막기", () => map.Block(9, 9, true)),
                    ("성문", () => map.SetGate(11, 11, 2)),
                    ("물줄기", () => map.SetWater(13, 10, WaterKind.Stream)),
                    ("다리", () => map.SetBridge(13, 10, true)),
                };
                foreach (var (name, change) in changes)
                {
                    int before = map.ContentVersion;
                    change();
                    Assert.That(map.ContentVersion, Is.GreaterThan(before), name + ": 내용 번호가 오른다");
                    field.RefreshTerrain();
                    Assert.That(field.TerrainRebuilds, Is.EqualTo(++rebuilds), name + ": 사본을 다시 만든다");
                }
                Assert.That(field.Terrain.ContentVersion, Is.EqualTo(map.ContentVersion));
            }
            finally { field.Dispose(); }
        }

        /// <summary>지형 사본(TerrainGrid.From)은 칸별 읽기 함수와 같은 값이다 (배열로 한 번에 채우게 바꾼 것 확인).</summary>
        [Test]
        public void 지형_사본은_칸별_읽기와_같다()
        {
            var map = new TerrainMap(12, 9, 2f);
            map[1, 1] = TerrainType.Mountain;
            map.SetMountainLevel(1, 1, 4);
            map[2, 1] = TerrainType.Mountain;   // 단계 없음 → 1
            map[3, 3] = TerrainType.Forest;
            for (int x = 0; x < 12; x++) map[x, 5] = TerrainType.Valley;
            map.SetWater(4, 5, WaterKind.Stream);
            map.SetWater(5, 5, WaterKind.Ford);
            map.SetWater(6, 5, WaterKind.Stream);
            map.SetBridge(6, 5, true);
            map.SetWater(7, 2, WaterKind.Stream);   // 계곡이 아닌 칸의 물은 없음
            map.Block(8, 8, true);
            map.Block(8, 8, true);                  // 겹쳐 막아도 1
            map.SetGate(9, 7, 3);

            using var grid = TerrainGrid.From(map, Allocator.Temp);
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int i = y * map.Width + x;
                    string at = $"({x},{y})";
                    Assert.That(grid.Types[i], Is.EqualTo((byte)map[x, y]), "종류 " + at);
                    Assert.That(grid.Levels[i], Is.EqualTo((byte)map.MountainLevelAt(x, y)), "산 단계 " + at);
                    Assert.That(grid.Blocked[i], Is.EqualTo((byte)(map.IsBlocked(x, y) ? 1 : 0)), "막힘 " + at);
                    Assert.That(grid.Gates[i], Is.EqualTo(map.GateAt(x, y)), "성문 " + at);
                    Assert.That(grid.Water[i], Is.EqualTo((byte)map.WaterAt(x, y)), "물 " + at);
                }
            Assert.That(grid.Water[5 * 12 + 6], Is.EqualTo((byte)WaterKind.Bridge));
            Assert.That(grid.Blocked[8 * 12 + 8], Is.EqualTo(1));
        }

        [Test]
        public void 산_단계별_높이와_기병_통행()
        {
            var map = new TerrainMap(10, 10, 2f);
            map[1, 1] = TerrainType.Mountain;   // 단계를 정하지 않으면 1단계
            Assert.That(map.ElevationAt(1, 1), Is.EqualTo(1));

            for (int level = 1; level <= 5; level++)
            {
                map.SetMountainLevel(1, 1, level);
                var info = map.InfoAt(1, 1);
                Assert.That(info.Elevation, Is.EqualTo(level));
                Assert.That(map.IsPassable(1, 1, false), "보병은 모든 단계의 산을 오른다");
                Assert.That(map.IsPassable(1, 1, true), Is.EqualTo(level <= 3));
                Assert.That(info.CavalrySpeed, Is.EqualTo(level <= 3 ? 0.5f : 0f));
            }

            map.SetMountainLevel(1, 1, 9);
            Assert.That(map.ElevationAt(1, 1), Is.EqualTo(5));   // 최대 5단계
            Assert.That(map.MountainLevelAt(2, 2), Is.EqualTo(0));   // 산이 아닌 칸은 0
            Assert.That(map[-1, 0], Is.EqualTo(TerrainType.Cliff));   // 맵 밖은 절벽
        }

        [Test]
        public void 가장_빠른_지형_속도_상수가_효과표와_맞다()
        {
            float inf = 0f, cav = 0f;
            foreach (TerrainType t in System.Enum.GetValues(typeof(TerrainType)))
            {
                inf = math.max(inf, TerrainTable.Of(t).InfantrySpeed);
                cav = math.max(cav, TerrainTable.Of(t).CavalrySpeed);
            }
            Assert.That(TerrainTable.MaxInfantrySpeed, Is.EqualTo(inf));
            Assert.That(TerrainTable.MaxCavalrySpeed, Is.EqualTo(cav));
        }

        [Test]
        public void 잡용_지형_사본은_원본과_같은_효과를_준다()
        {
            var map = TestMaps.Skirmish();
            map.SetMountainLevel(40, 10, 4);
            using var grid = TerrainGrid.From(map, Allocator.Temp);
            for (int y = -1; y <= map.Height; y++)
                for (int x = -1; x <= map.Width; x++)
                {
                    var a = map.InfoAt(x, y);
                    var b = grid.InfoAt(new int2(x, y));
                    Assert.That(b.Type, Is.EqualTo(a.Type), $"({x},{y})");
                    Assert.That(b.Elevation, Is.EqualTo(a.Elevation), $"({x},{y})");
                }
            var p = new float2(13.3f, -7.9f);
            Assert.That(grid.CellOf(p), Is.EqualTo(map.CellOf(p)));
            Assert.That(grid.CenterOf(new int2(3, 4)), Is.EqualTo(map.CenterOf(3, 4)));
        }

        [Test]
        public void 이름과_설명이_있다()
        {
            Assert.That(TerrainTable.Name(TerrainTable.Mountain(4)), Is.EqualTo("산 4단계"));
            StringAssert.Contains("기병은 오르지 못함", string.Join("\n", TerrainTable.Effects(TerrainTable.Mountain(4))));
            StringAssert.Contains("기병 50%", string.Join("\n", TerrainTable.Effects(TerrainTable.Mountain(3))));
        }

        // ── 길찾기 ──────────────────────────────────────────────

        static void AssertPathPassable(TerrainMap map, float2 from, List<float2> path, bool mounted = false)
        {
            var prev = from;
            foreach (var p in path)
            {
                for (int s = 0; s <= 20; s++)
                {
                    var q = math.lerp(prev, p, s / 20f);
                    Assert.That(map.IsPassable(q, mounted), $"통행 불가 지점을 지남: {q}");
                }
                prev = p;
            }
        }

        static float PathLength(float2 from, List<float2> path)
        {
            float length = 0;
            var prev = from;
            foreach (var p in path)
            {
                length += math.distance(prev, p);
                prev = p;
            }
            return length;
        }

        [Test]
        public void 막힘이_없으면_직선_한_구간()
        {
            var map = new TerrainMap(20, 20, 2f);
            var path = Pathfinder.FindPath(map, new float2(-10, -10), new float2(10, 8), false);
            Assert.That(path.Count, Is.EqualTo(1));
            Assert.That(path[0], Is.EqualTo(new float2(10, 8)));
        }

        [Test]
        public void 절벽_능선은_협곡이나_우회로로_지나간다()
        {
            var map = TestMaps.Skirmish();
            var from = map.CenterOf(18, 30);
            var to = map.CenterOf(30, 44);

            var path = Pathfinder.FindPath(map, from, to, false);

            Assert.That(path, Is.Not.Empty);
            AssertPathPassable(map, from, path);
            Assert.That(PathLength(from, path), Is.GreaterThan(math.distance(from, to)));
            Assert.That(path[path.Count - 1], Is.EqualTo(to));
        }

        [Test]
        public void 기병은_숲을_돌아간다()
        {
            var map = new TerrainMap(30, 30, 2f);
            map.Fill(10, 10, 19, 19, TerrainType.Forest);
            var from = map.CenterOf(5, 15);
            var to = map.CenterOf(24, 15);

            var path = Pathfinder.FindPath(map, from, to, true);

            var prev = from;
            foreach (var p in path)
            {
                for (int s = 0; s <= 20; s++)
                    Assert.That(map.TypeAt(math.lerp(prev, p, s / 20f)), Is.Not.EqualTo(TerrainType.Forest));
                prev = p;
            }
        }

        [Test]
        public void 목표가_절벽이면_가장_가까운_통행_가능_지점으로_간다()
        {
            var map = TestMaps.Skirmish();
            var cliff = map.CenterOf(20, 36);
            Assert.That(map.IsPassable(cliff), Is.False);

            var path = Pathfinder.FindPath(map, map.CenterOf(20, 28), cliff, false);

            Assert.That(path, Is.Not.Empty);
            Assert.That(map.IsPassable(path[path.Count - 1]));
        }

        [Test]
        public void 탐색_한도에_걸리면_목표에_가장_가까운_곳까지의_경로를_준다()
        {
            var map = new TerrainMap(120, 120, 2f);
            map.Fill(100, 100, 110, 110, TerrainType.Cliff);
            map.Fill(103, 103, 107, 107, TerrainType.Field);
            var from = map.CenterOf(5, 5);
            var to = map.CenterOf(105, 105);

            var path = Pathfinder.FindPath(map, from, to, false, maxExpansions: 200);

            Assert.That(path, Is.Not.Empty);
            Assert.That(math.distance(path[path.Count - 1], to), Is.LessThan(math.distance(from, to)), "목표 쪽으로 다가가는 경로여야 함");
            AssertPathPassable(map, from, path);
        }

        /// <summary>가운데 열(x = 14~15)을 높이 level 산으로 막고, 아래쪽 gapRows 줄만 들판으로 남긴 30×30 맵.</summary>
        static TerrainMap WallMap(int level, int gapRows)
        {
            var map = new TerrainMap(30, 30, 2f);
            for (int y = 0; y < 30 - gapRows; y++)
                for (int x = 14; x <= 15; x++)
                {
                    map[x, y] = TerrainType.Mountain;
                    map.SetMountainLevel(x, y, level);
                }
            return map;
        }

        [Test]
        public void 기병_길찾기는_4단계_산을_돌아가고_보병은_넘어간다()
        {
            var map = WallMap(4, 3);
            var from = new float2(-20, -20);
            var to = new float2(20, -20);

            var cavalry = Pathfinder.FindPath(map, from, to, true);
            Assert.That(cavalry, Is.Not.Empty);
            AssertPathPassable(map, from, cavalry, mounted: true);
            Assert.That(cavalry.Max(p => p.y), Is.GreaterThan(20f), "기병은 아래쪽 틈으로 돌아가야 함");

            var infantry = Pathfinder.FindPath(map, from, to, false);
            Assert.That(infantry.Max(p => p.y), Is.LessThan(0f), "보병은 산을 넘어 바로 간다");
        }
    }
}
