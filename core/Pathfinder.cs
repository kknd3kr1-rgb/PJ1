using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 격자 A* 길찾기. 지형별 이동 속도를 비용으로 써서 느린 지형을 돌아가고,
/// 통행 불가 지형(절벽)은 피한다. 결과는 직선으로 이어도 되는 지점만 남겨 다듬는다.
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
    public static List<Vector2> FindPath(TerrainMap map, Vector2 from, Vector2 to, bool mounted, int maxExpansions = int.MaxValue)
    {
        to = map.NearestPassable(to, mounted);
        var start = map.CellOf(from);
        var goal = map.CellOf(to);

        if (start == goal || LineIsClear(map, from, to, mounted, CellCost(map, start.X, start.Y, mounted)))
            return new List<Vector2> { to };

        int w = map.Width;
        int Index(int x, int y) => y * w + x;

        // 맵 크기 배열을 매번 만들지 않고 재사용한다 (세대 번호로 초기화를 대신)
        var buf = Buffers.For(map.Width * map.Height);
        int gen = buf.NextGeneration();
        var open = buf.Open;
        open.Clear();
        float minCostPerMeter = 1f / MaxSpeedMultiplier(mounted);
        float Heuristic(int x, int y) => MathF.Sqrt((x - goal.X) * (x - goal.X) + (y - goal.Y) * (y - goal.Y)) * map.CellSize * minCostPerMeter;

        int startIndex = Index(start.X, start.Y);
        if (!map.InBounds(start.X, start.Y)) return new List<Vector2>();
        var cellCost = map.CostGrid(mounted);   // 칸별 1m 비용 (통행 불가 = +∞)
        int h = map.Height;
        buf.Visit(startIndex, gen, 0f, -1);
        open.Enqueue((start.X, start.Y), 0f);

        bool found = false;
        int expansions = 0;
        int bestIndex = startIndex;                       // 탐색 한도에 걸리면 목표에 가장 가까웠던 칸까지 간다
        float bestH = Heuristic(start.X, start.Y);

        while (open.TryDequeue(out var cell, out _))
        {
            int ci = Index(cell.X, cell.Y);
            if (buf.Closed[ci] == gen) continue;
            buf.Closed[ci] = gen;
            if (cell == goal)
            {
                found = true;
                bestIndex = ci;
                break;
            }

            float hHere = Heuristic(cell.X, cell.Y);
            if (hHere < bestH)
            {
                bestH = hHere;
                bestIndex = ci;
            }
            if (++expansions > maxExpansions) break;

            foreach (var (dx, dy, stepCost) in Neighbors)
            {
                int nx = cell.X + dx, ny = cell.Y + dy;
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int ni = Index(nx, ny);
                if (float.IsPositiveInfinity(cellCost[ni])) continue;
                // 대각선 이동 시 모서리 끼임 방지
                if (dx != 0 && dy != 0
                    && (float.IsPositiveInfinity(cellCost[Index(nx, cell.Y)]) || float.IsPositiveInfinity(cellCost[Index(cell.X, ny)])))
                    continue;

                if (buf.Closed[ni] == gen) continue;

                float g = buf.G[ci] + stepCost * map.CellSize * cellCost[ni];
                if (buf.Seen[ni] == gen && buf.G[ni] <= g) continue;

                buf.Visit(ni, gen, g, ci);
                open.Enqueue((nx, ny), g + Heuristic(nx, ny));
            }
        }

        TotalExpansions += expansions;
        if (!found && bestIndex == startIndex) return new List<Vector2>();

        // 역추적 (도착 칸 → 출발 칸 직전)
        var cells = new List<(int X, int Y)>();
        int cur = bestIndex;
        while (cur != startIndex)
        {
            cells.Add((cur % w, cur / w));
            cur = buf.CameFrom[cur];
        }
        cells.Reverse();

        var raw = cells.Select(c => map.CenterOf(c.X, c.Y)).ToList();
        if (found) raw[^1] = to;
        return Smooth(map, from, raw, mounted);
    }

    /// <summary>지금까지 A* 가 펼친 칸 수 합계 (성능 확인용).</summary>
    public static long TotalExpansions { get; set; }

    /// <summary>a→b 직선이 (mounted 기준) 통행 가능한 칸만 지나는지. 지형 속도는 따지지 않는다.</summary>
    public static bool IsLinePassable(TerrainMap map, Vector2 a, Vector2 b, bool mounted)
    {
        float length = Vector2.Distance(a, b);
        int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.5f)));
        for (int s = 0; s <= samples; s++)
            if (!map.IsPassable(Vector2.Lerp(a, b, s / (float)samples), mounted)) return false;
        return true;
    }

    /// <summary>A* 용 재사용 배열. 단일 스레드에서만 쓴다.</summary>
    private sealed class Buffers
    {
        [ThreadStatic] private static Buffers? _instance;

        public float[] G = Array.Empty<float>();
        public int[] CameFrom = Array.Empty<int>();
        public int[] Seen = Array.Empty<int>();
        public int[] Closed = Array.Empty<int>();
        public readonly PriorityQueue<(int X, int Y), float> Open = new();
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
                Array.Clear(Seen);
                Array.Clear(Closed);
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
    /// 경로 다듬기: 기준점에서 직선으로 갈 수 있는 가장 먼 경유점까지 건너뛴다.
    /// 직선 구간이 원래 경로보다 느린 지형을 지나면 건너뛰지 않는다.
    /// </summary>
    private static List<Vector2> Smooth(TerrainMap map, Vector2 from, List<Vector2> raw, bool mounted)
    {
        var result = new List<Vector2>();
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

    /// <summary>
    /// a→b 를 그냥 직선으로 가도 되는지: 통행 가능하고, 출발 칸보다 느린 지형을 지나지 않는다.
    /// (평지에서 출발하면 숲·산을 가로지르지 않고 돌아가게 된다)
    /// </summary>
    public static bool IsDirectRouteOk(TerrainMap map, Vector2 a, Vector2 b, bool mounted)
        => LineIsClear(map, a, b, mounted, CostAt(map, a, mounted));

    /// <summary>a→b 직선이 통행 가능하고, 지나는 칸의 비용이 모두 maxCost 이하인지.</summary>
    private static bool LineIsClear(TerrainMap map, Vector2 a, Vector2 b, bool mounted, float maxCost)
    {
        float length = Vector2.Distance(a, b);
        int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.25f)));
        // 비용표 = 1/속도, 통행 불가·맵 밖 = +∞ 이므로 "통행 가능하고 비용 ≤ 한도" 를 표 한 번 보기로 확인한다
        var cost = map.CostGrid(mounted);
        float limit = maxCost + 1e-4f;
        int w = map.Width;
        for (int s = 0; s <= samples; s++)
        {
            var (x, y) = map.CellOf(Vector2.Lerp(a, b, s / (float)samples));
            if (!map.InBounds(x, y) || !(cost[y * w + x] <= limit)) return false;
        }
        return true;
    }

    private static float CostAt(TerrainMap map, Vector2 p, bool mounted)
    {
        var (x, y) = map.CellOf(p);
        return CellCost(map, x, y, mounted);
    }

    /// <summary>1m 이동 비용 = 1 / 속도 배율.</summary>
    private static float CellCost(TerrainMap map, int x, int y, bool mounted)
    {
        float speed = map.InfoAt(x, y).SpeedFor(mounted);
        return speed > 0 ? 1f / speed : float.PositiveInfinity;
    }

    private static readonly float MaxInfantrySpeed = Enum.GetValues<TerrainType>().Select(t => TerrainInfo.Of(t).SpeedFor(false)).Max();
    private static readonly float MaxCavalrySpeed = Enum.GetValues<TerrainType>().Select(t => TerrainInfo.Of(t).SpeedFor(true)).Max();

    private static float MaxSpeedMultiplier(bool mounted) => mounted ? MaxCavalrySpeed : MaxInfantrySpeed;
}
