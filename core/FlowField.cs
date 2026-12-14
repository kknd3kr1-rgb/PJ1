using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 흐름장: 목표 지점에서 거꾸로 모든 칸까지의 이동 비용을 한 번 계산해 두고,
/// 각 유닛은 "지금 칸에서 비용이 가장 낮은 이웃 칸" 으로만 가면 목표에 닿는다.
/// 수천 유닛이 같은 명령을 받아도 길찾기는 한 번(보병용·기병용 각각)만 한다.
/// </summary>
public sealed class FlowField
{
    private static readonly (int Dx, int Dy, float Cost)[] Neighbors =
    {
        (1, 0, 1f), (-1, 0, 1f), (0, 1, 1f), (0, -1, 1f),
        (1, 1, 1.41421f), (1, -1, 1.41421f), (-1, 1, 1.41421f), (-1, -1, 1.41421f),
    };

    private readonly TerrainMap _map;
    private readonly float[] _cost;
    private readonly int _goalX, _goalY;

    private FlowField(TerrainMap map, Vector2 goal, bool mounted, float[] cost, int goalX, int goalY, bool complete)
    {
        Complete = complete;
        _map = map;
        Goal = goal;
        Mounted = mounted;
        _cost = cost;
        _goalX = goalX;
        _goalY = goalY;
    }

    public Vector2 Goal { get; }
    public bool Mounted { get; }

    /// <summary>
    /// 탐색 한도 없이 끝까지 계산했는지. false 면 한도 밖 칸은 "갈 수 없음" 이 아니라 "계산 안 함" 이다.
    /// </summary>
    public bool Complete { get; }

    /// <param name="maxCost">이 비용(1m 기준 거리 × 지형 비용)을 넘는 칸은 계산하지 않는다. 추격처럼 가까운 곳만 필요할 때.</param>
    public static FlowField Build(TerrainMap map, Vector2 goal, bool mounted, float maxCost = float.PositiveInfinity)
    {
        bool complete = true;
        goal = map.NearestPassable(goal, mounted);
        var (gx, gy) = map.CellOf(goal);
        int w = map.Width, h = map.Height;
        var cellCost = map.CostGrid(mounted);   // 칸별 1m 비용 (통행 불가 = +∞)
        var cost = new float[w * h];
        Array.Fill(cost, float.PositiveInfinity);

        var open = new PriorityQueue<int, float>(w * 4);
        cost[gy * w + gx] = 0;
        open.Enqueue(gy * w + gx, 0);
        float cs = map.CellSize;

        // 이웃 8칸: 칸 번호 차이와 1m 기준 이동 거리 (반복문 안에서 튜플을 풀지 않게 미리 계산)
        Span<int> nOff = stackalloc int[8];
        Span<float> nStep = stackalloc float[8];
        for (int k = 0; k < 8; k++)
        {
            nOff[k] = Neighbors[k].Dy * w + Neighbors[k].Dx;
            nStep[k] = Neighbors[k].Cost * cs;
        }

        while (open.TryDequeue(out int index, out float c))
        {
            if (c > cost[index]) continue;
            int y = index / w, x = index - y * w;
            // 이웃에서 이 칸으로 들어오는 비용 = 이 칸의 지형 비용
            float enterCost = cellCost[index];
            bool interior = x > 0 && y > 0 && x < w - 1 && y < h - 1;

            for (int k = 0; k < 8; k++)
            {
                int dx = Neighbors[k].Dx, dy = Neighbors[k].Dy;
                if (!interior && ((uint)(x + dx) >= (uint)w || (uint)(y + dy) >= (uint)h)) continue;
                int ni = index + nOff[k];
                if (float.IsPositiveInfinity(cellCost[ni])) continue;
                // 대각선은 양옆 두 칸이 모두 통행 가능할 때만 (모서리 끼임 방지)
                if (k >= 4 && (float.IsPositiveInfinity(cellCost[index + dx]) || float.IsPositiveInfinity(cellCost[index + dy * w]))) continue;

                float next = c + nStep[k] * enterCost;
                if (next >= cost[ni]) continue;
                if (next > maxCost)
                {
                    complete = false;
                    continue;
                }
                cost[ni] = next;
                open.Enqueue(ni, next);
            }
        }

        return new FlowField(map, goal, mounted, cost, gx, gy, complete);
    }

    /// <summary>
    /// pos 에서 다음으로 향할 지점. 목표 칸이면 목표 지점, 갈 수 없는 칸이면 목표 지점을 돌려준다.
    /// </summary>
    public Vector2 NextWaypoint(Vector2 pos)
    {
        var (x, y) = _map.CellOf(pos);
        if ((x == _goalX && y == _goalY) || !_map.InBounds(x, y)) return Goal;

        int w = _map.Width;
        float here = _cost[y * w + x];
        if (float.IsPositiveInfinity(here)) return Goal;

        // 비용이 가장 낮은 이웃 칸. 비용이 같으면 칸 중심이 목표에 더 가까운 쪽 — 이웃 목록 순서(+x 먼저 등)에
        // 따라 고르면 방향에 따라 길이 달라져 좌우 대칭 전투가 한쪽으로 기운다.
        int bestX = x, bestY = y;
        float best = here, bestGoalDist = float.PositiveInfinity;
        foreach (var (dx, dy, _) in Neighbors)
        {
            int nx = x + dx, ny = y + dy;
            if (!_map.InBounds(nx, ny)) continue;
            if (dx != 0 && dy != 0 && (!_map.IsPassable(x + dx, y, Mounted) || !_map.IsPassable(x, y + dy, Mounted))) continue;
            float c = _cost[ny * w + nx];
            if (c > best) continue;
            float goalDist = Vector2.DistanceSquared(_map.CenterOf(nx, ny), Goal);
            if (c < best || goalDist < bestGoalDist)
            {
                best = c;
                bestGoalDist = goalDist;
                bestX = nx;
                bestY = ny;
            }
        }

        if (bestX == _goalX && bestY == _goalY) return Goal;
        return _map.CenterOf(bestX, bestY);
    }

    /// <summary>이 위치에서 목표까지 남은 비용 (갈 수 없거나 계산 범위 밖이면 +∞). 돌아가는 길의 진척 판단용.</summary>
    public float CostAt(Vector2 pos)
    {
        var (x, y) = _map.CellOf(pos);
        return _map.InBounds(x, y) ? _cost[y * _map.Width + x] : float.PositiveInfinity;
    }

    /// <summary>이 칸에서 목표까지 갈 수 있는지.</summary>
    public bool Reachable(Vector2 pos)
    {
        var (x, y) = _map.CellOf(pos);
        return _map.InBounds(x, y) && !float.IsPositiveInfinity(_cost[y * _map.Width + x]);
    }
}
