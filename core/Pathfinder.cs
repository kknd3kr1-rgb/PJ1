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
    public static List<Vector2> FindPath(TerrainMap map, Vector2 from, Vector2 to, bool mounted)
    {
        to = map.NearestPassable(to);
        var start = map.CellOf(from);
        var goal = map.CellOf(to);

        if (start == goal || LineIsClear(map, from, to, mounted, CellCost(map, start.X, start.Y, mounted)))
            return new List<Vector2> { to };

        int w = map.Width;
        int Index(int x, int y) => y * w + x;

        var gScore = new Dictionary<int, float> { [Index(start.X, start.Y)] = 0f };
        var cameFrom = new Dictionary<int, int>();
        var open = new PriorityQueue<(int X, int Y), float>();
        var closed = new HashSet<int>();
        float minCostPerMeter = 1f / MaxSpeedMultiplier(mounted);

        open.Enqueue(start, 0f);
        bool found = false;

        while (open.TryDequeue(out var cell, out _))
        {
            int ci = Index(cell.X, cell.Y);
            if (!closed.Add(ci)) continue;
            if (cell == goal)
            {
                found = true;
                break;
            }

            foreach (var (dx, dy, stepCost) in Neighbors)
            {
                int nx = cell.X + dx, ny = cell.Y + dy;
                if (!map.InBounds(nx, ny) || !map.IsPassable(nx, ny)) continue;
                // 대각선 이동 시 모서리 끼임 방지
                if (dx != 0 && dy != 0 && (!map.IsPassable(cell.X + dx, cell.Y) || !map.IsPassable(cell.X, cell.Y + dy)))
                    continue;

                int ni = Index(nx, ny);
                if (closed.Contains(ni)) continue;

                float g = gScore[ci] + stepCost * map.CellSize * CellCost(map, nx, ny, mounted);
                if (gScore.TryGetValue(ni, out float old) && old <= g) continue;

                gScore[ni] = g;
                cameFrom[ni] = ci;
                float h = MathF.Sqrt((nx - goal.X) * (nx - goal.X) + (ny - goal.Y) * (ny - goal.Y)) * map.CellSize * minCostPerMeter;
                open.Enqueue((nx, ny), g + h);
            }
        }

        if (!found) return new List<Vector2>();

        // 역추적 (도착 칸 → 출발 칸 직전)
        var cells = new List<(int X, int Y)>();
        int cur = Index(goal.X, goal.Y);
        int startIndex = Index(start.X, start.Y);
        while (cur != startIndex)
        {
            cells.Add((cur % w, cur / w));
            cur = cameFrom[cur];
        }
        cells.Reverse();

        var raw = cells.Select(c => map.CenterOf(c.X, c.Y)).ToList();
        raw[^1] = to;
        return Smooth(map, from, raw, mounted);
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

    /// <summary>a→b 직선이 통행 가능하고, 지나는 칸의 비용이 모두 maxCost 이하인지.</summary>
    private static bool LineIsClear(TerrainMap map, Vector2 a, Vector2 b, bool mounted, float maxCost)
    {
        float length = Vector2.Distance(a, b);
        int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.25f)));
        for (int s = 0; s <= samples; s++)
        {
            var p = Vector2.Lerp(a, b, s / (float)samples);
            if (!map.IsPassable(p)) return false;
            if (CostAt(map, p, mounted) > maxCost + 1e-4f) return false;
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
        float speed = TerrainInfo.Of(map[x, y]).SpeedFor(mounted);
        return speed > 0 ? 1f / speed : float.PositiveInfinity;
    }

    private static float MaxSpeedMultiplier(bool mounted)
        => Enum.GetValues<TerrainType>().Select(t => TerrainInfo.Of(t).SpeedFor(mounted)).Max();
}
