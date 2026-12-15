using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 격자 A* 길찾기 (core/Pathfinder.cs 명세). 지형별 이동 속도를 비용으로 써서 느린 지형을 돌아가고,
    /// 통행 불가 지형(절벽)은 피한다. 결과는 직선으로 이어도 되는 지점만 남겨 다듬는다.
    /// 지금은 맵 생성(도로)에 쓴다. 유닛 이동은 흐름장을 옮길 때 다시 정한다.
    /// </summary>
    public static class Pathfinder
    {
        private static readonly (int Dx, int Dy, float Cost)[] Neighbors =
        {
            (1, 0, 1f), (-1, 0, 1f), (0, 1, 1f), (0, -1, 1f),
            (1, 1, 1.41421f), (1, -1, 1.41421f), (-1, 1, 1.41421f), (-1, -1, 1.41421f),
        };

        /// <summary>
        /// from → to 경로의 경유점 목록 (출발점 제외, 마지막이 도착점).
        /// 도착점이 통행 불가면 가장 가까운 통행 가능 지점으로 바꾼다. 갈 수 없으면 빈 목록.
        /// </summary>
        public static List<float2> FindPath(TerrainMap map, float2 from, float2 to, bool mounted, int maxExpansions = int.MaxValue)
        {
            to = map.NearestPassable(to, mounted);
            var start = map.CellOf(from);
            var goal = map.CellOf(to);

            if (start.Equals(goal) || LineIsClear(map, from, to, mounted, CellCost(map, start.x, start.y, mounted)))
                return new List<float2> { to };

            int w = map.Width;
            var buf = Buffers.For(map.Width * map.Height);
            int gen = buf.NextGeneration();
            var open = buf.Open;
            open.Clear();
            float minCostPerMeter = 1f / (mounted ? TerrainTable.MaxCavalrySpeed : TerrainTable.MaxInfantrySpeed);
            float Heuristic(int x, int y) => MathF.Sqrt((x - goal.x) * (x - goal.x) + (y - goal.y) * (y - goal.y)) * map.CellSize * minCostPerMeter;

            int startIndex = start.y * w + start.x;
            if (!map.InBounds(start.x, start.y)) return new List<float2>();
            var cellCost = map.CostGrid(mounted);   // 칸별 1m 비용 (통행 불가 = +∞)
            int h = map.Height;
            buf.Visit(startIndex, gen, 0f, -1);
            open.Enqueue(start.x, start.y, 0f);

            bool found = false;
            int expansions = 0;
            int bestIndex = startIndex;                       // 탐색 한도에 걸리면 목표에 가장 가까웠던 칸까지 간다
            float bestH = Heuristic(start.x, start.y);

            while (open.TryDequeue(out int cx, out int cy))
            {
                int ci = cy * w + cx;
                if (buf.Closed[ci] == gen) continue;
                buf.Closed[ci] = gen;
                if (cx == goal.x && cy == goal.y)
                {
                    found = true;
                    bestIndex = ci;
                    break;
                }

                float hHere = Heuristic(cx, cy);
                if (hHere < bestH)
                {
                    bestH = hHere;
                    bestIndex = ci;
                }
                if (++expansions > maxExpansions) break;

                foreach (var (dx, dy, stepCost) in Neighbors)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int ni = ny * w + nx;
                    if (float.IsPositiveInfinity(cellCost[ni])) continue;
                    // 대각선 이동 시 모서리 끼임 방지
                    if (dx != 0 && dy != 0
                        && (float.IsPositiveInfinity(cellCost[cy * w + nx]) || float.IsPositiveInfinity(cellCost[ny * w + cx])))
                        continue;

                    if (buf.Closed[ni] == gen) continue;

                    float g = buf.G[ci] + stepCost * map.CellSize * cellCost[ni];
                    if (buf.Seen[ni] == gen && buf.G[ni] <= g) continue;

                    buf.Visit(ni, gen, g, ci);
                    open.Enqueue(nx, ny, g + Heuristic(nx, ny));
                }
            }

            if (!found && bestIndex == startIndex) return new List<float2>();

            // 역추적 (도착 칸 → 출발 칸 직전)
            var raw = new List<float2>();
            int cur = bestIndex;
            while (cur != startIndex)
            {
                raw.Add(map.CenterOf(cur % w, cur / w));
                cur = buf.CameFrom[cur];
            }
            raw.Reverse();
            if (found) raw[raw.Count - 1] = to;
            return Smooth(map, from, raw, mounted);
        }

        /// <summary>a→b 직선이 (mounted 기준) 통행 가능한 칸만 지나는지. 지형 속도는 따지지 않는다.</summary>
        public static bool IsLinePassable(TerrainMap map, float2 a, float2 b, bool mounted)
        {
            float length = math.distance(a, b);
            int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.5f)));
            for (int s = 0; s <= samples; s++)
                if (!map.IsPassable(Lerp(a, b, s / (float)samples), mounted)) return false;
            return true;
        }

        /// <summary>
        /// a→b 를 그냥 직선으로 가도 되는지: 통행 가능하고, 출발 칸보다 느린 지형을 지나지 않는다.
        /// (평지에서 출발하면 숲·산을 가로지르지 않고 돌아가게 된다)
        /// </summary>
        public static bool IsDirectRouteOk(TerrainMap map, float2 a, float2 b, bool mounted)
            => LineIsClear(map, a, b, mounted, CostAt(map, a, mounted));

        /// <summary>System.Numerics.Vector2.Lerp 와 같은 계산 순서 (맵 생성 결과를 core 와 같게).</summary>
        internal static float2 Lerp(float2 a, float2 b, float t) => a + (b - a) * t;

        /// <summary>
        /// 경로 다듬기: 기준점에서 직선으로 갈 수 있는 가장 먼 경유점까지 건너뛴다.
        /// 직선 구간이 원래 경로보다 느린 지형을 지나면 건너뛰지 않는다.
        /// </summary>
        private static List<float2> Smooth(TerrainMap map, float2 from, List<float2> raw, bool mounted)
        {
            var result = new List<float2>();
            var anchor = from;
            int i = 0;
            while (i < raw.Count)
            {
                int best = i;
                float maxCost = CostAt(map, raw[i], mounted);
                for (int j = i + 1; j < raw.Count; j++)
                {
                    maxCost = MathF.Max(maxCost, CostAt(map, raw[j], mounted));
                    if (LineIsClear(map, anchor, raw[j], mounted, maxCost)) best = j;
                }
                result.Add(raw[best]);
                anchor = raw[best];
                i = best + 1;
            }
            return result;
        }

        /// <summary>a→b 직선이 통행 가능하고, 지나는 칸의 비용이 모두 maxCost 이하인지.</summary>
        private static bool LineIsClear(TerrainMap map, float2 a, float2 b, bool mounted, float maxCost)
        {
            float length = math.distance(a, b);
            int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.25f)));
            // 비용표 = 1/속도, 통행 불가·맵 밖 = +∞ 이므로 "통행 가능하고 비용 ≤ 한도" 를 표 한 번 보기로 확인한다
            var cost = map.CostGrid(mounted);
            float limit = maxCost + 1e-4f;
            int w = map.Width;
            for (int s = 0; s <= samples; s++)
            {
                var c = map.CellOf(Lerp(a, b, s / (float)samples));
                if (!map.InBounds(c.x, c.y) || !(cost[c.y * w + c.x] <= limit)) return false;
            }
            return true;
        }

        private static float CostAt(TerrainMap map, float2 p, bool mounted)
        {
            var c = map.CellOf(p);
            return CellCost(map, c.x, c.y, mounted);
        }

        /// <summary>1m 이동 비용 = 1 / 속도 배율.</summary>
        private static float CellCost(TerrainMap map, int x, int y, bool mounted)
        {
            float speed = map.InfoAt(x, y).SpeedFor(mounted);
            return speed > 0 ? 1f / speed : float.PositiveInfinity;
        }

        /// <summary>A* 용 재사용 배열. 단일 스레드에서만 쓴다.</summary>
        private sealed class Buffers
        {
            [ThreadStatic] private static Buffers _instance;

            public float[] G = Array.Empty<float>();
            public int[] CameFrom = Array.Empty<int>();
            public int[] Seen = Array.Empty<int>();
            public int[] Closed = Array.Empty<int>();
            public readonly CellHeap Open = new CellHeap();
            private int _generation;

            public static Buffers For(int size)
            {
                var b = _instance ??= new Buffers();
                if (b.G.Length != size)
                {
                    b.G = new float[size];
                    b.CameFrom = new int[size];
                    b.Seen = new int[size];
                    b.Closed = new int[size];
                    b._generation = 0;
                }
                return b;
            }

            public int NextGeneration()
            {
                if (++_generation == int.MaxValue)
                {
                    Array.Clear(Seen, 0, Seen.Length);
                    Array.Clear(Closed, 0, Closed.Length);
                    _generation = 1;
                }
                return _generation;
            }

            public void Visit(int index, int gen, float g, int cameFrom)
            {
                Seen[index] = gen;
                G[index] = g;
                CameFrom[index] = cameFrom;
            }
        }

        /// <summary>
        /// 칸 우선순위 큐: .NET PriorityQueue 와 같은 4갈래 최소 힙.
        /// 우선순위가 같은 칸이 나오는 순서까지 core 와 같아야 같은 시드의 맵(도로 경로)이 똑같이 나온다.
        /// </summary>
        private sealed class CellHeap
        {
            private struct Node
            {
                public int X, Y;
                public float Priority;
            }

            private Node[] _nodes = new Node[256];
            private int _size;

            public void Clear() => _size = 0;

            public void Enqueue(int x, int y, float priority)
            {
                if (_size == _nodes.Length) Array.Resize(ref _nodes, _nodes.Length * 2);
                var node = new Node { X = x, Y = y, Priority = priority };
                int index = _size++;
                while (index > 0)
                {
                    int parent = (index - 1) >> 2;
                    if (node.Priority < _nodes[parent].Priority)
                    {
                        _nodes[index] = _nodes[parent];
                        index = parent;
                    }
                    else break;
                }
                _nodes[index] = node;
            }

            public bool TryDequeue(out int x, out int y)
            {
                if (_size == 0)
                {
                    x = y = 0;
                    return false;
                }
                x = _nodes[0].X;
                y = _nodes[0].Y;
                int last = --_size;
                if (last > 0) MoveDown(_nodes[last]);
                return true;
            }

            private void MoveDown(Node node)
            {
                int index = 0, child;
                while ((child = (index << 2) + 1) < _size)
                {
                    var min = _nodes[child];
                    int minIndex = child;
                    int bound = Math.Min(child + 4, _size);
                    while (++child < bound)
                        if (_nodes[child].Priority < min.Priority)
                        {
                            min = _nodes[child];
                            minIndex = child;
                        }
                    if (node.Priority <= min.Priority) break;
                    _nodes[index] = min;
                    index = minIndex;
                }
                _nodes[index] = node;
            }
        }
    }
}
