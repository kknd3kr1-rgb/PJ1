using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 유닛을 일정 크기 칸에 나눠 담아 "근처 유닛" 질의를 빠르게 하는 격자.
/// 수천 유닛에서 모든 쌍을 비교(O(n²))하지 않기 위해 쓴다. 매 틱 다시 채운다.
/// </summary>
internal sealed class SpatialGrid
{
    private readonly float _cellSize;
    private readonly float _halfWidth, _halfHeight;
    private readonly int _cols, _rows;
    private readonly List<Unit>[] _cells;

    /// <summary>칸별 팀 인원 (적 탐색 때 적이 없는 칸을 건너뛰는 데 쓴다).</summary>
    private const int MaxTeams = 8;
    private readonly int[] _teamCounts;

    public SpatialGrid(float halfWidth, float halfHeight, float cellSize)
    {
        _cellSize = cellSize;
        _halfWidth = halfWidth;
        _halfHeight = halfHeight;
        _cols = Math.Max(1, (int)MathF.Ceiling(halfWidth * 2 / cellSize));
        _rows = Math.Max(1, (int)MathF.Ceiling(halfHeight * 2 / cellSize));
        _cells = new List<Unit>[_cols * _rows];
        for (int i = 0; i < _cells.Length; i++) _cells[i] = new List<Unit>();
        _teamCounts = new int[_cells.Length * MaxTeams];
    }

    public float CellSize => _cellSize;

    /// <summary>위치 선택 함수로 모든 살아 있는 유닛을 다시 담는다.</summary>
    public void Rebuild(IReadOnlyList<Unit> units, Func<Unit, Vector2> position)
    {
        foreach (var cell in _cells) cell.Clear();
        Array.Clear(_teamCounts);
        foreach (var unit in units)
        {
            if (unit.IsDead) continue;
            var (cx, cy) = CellOf(position(unit));
            int c = cy * _cols + cx;
            _cells[c].Add(unit);
            if ((uint)unit.Team < MaxTeams) _teamCounts[c * MaxTeams + unit.Team]++;
        }
    }

    /// <summary>center 반경 radius 를 덮는 칸들의 유닛을 result 에 담는다 (거리 판정은 호출 쪽에서).</summary>
    public void Query(Vector2 center, float radius, List<Unit> result)
    {
        result.Clear();
        var (x0, y0) = CellOf(center - new Vector2(radius, radius));
        var (x1, y1) = CellOf(center + new Vector2(radius, radius));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                result.AddRange(_cells[y * _cols + x]);
    }

    /// <summary>
    /// 조건을 만족하는 가장 가까운 유닛. 거리 = 중심 거리 − 상대 반경.
    /// 동점이면 (팀 안 순번, 팀) 이 작은 쪽 — 탐색 순서와 무관한 결과.
    /// 가까운 칸부터 고리 모양으로 넓혀 가며 찾고, 더 볼 필요가 없으면 멈춘다.
    /// </summary>
    public Unit? FindNearest(Vector2 center, float maxRange, Func<Unit, bool> filter)
        => FindNearestCore(center, maxRange, filter, excludeTeam: -1);

    /// <summary>
    /// team 이 아닌 살아 있는 유닛 중 가장 가까운 것. <see cref="FindNearest"/> 과 결과가 같지만,
    /// 그 팀 유닛만 있는 칸은 들여다보지 않아 아군이 빽빽한 곳에서 빠르다.
    /// </summary>
    public Unit? FindNearestEnemy(Vector2 center, float maxRange, int team)
        => FindNearestCore(center, maxRange, null, excludeTeam: team);

    private Unit? FindNearestCore(Vector2 center, float maxRange, Func<Unit, bool>? filter, int excludeTeam)
    {
        bool skipCells = (uint)excludeTeam < MaxTeams;
        var (cx, cy) = CellOf(center);
        Unit? best = null;
        float bestDist = maxRange;
        int maxRing = Math.Max(_cols, _rows);
        const float maxUnitRadius = 1f;

        for (int ring = 0; ring <= maxRing; ring++)
        {
            // 이 고리의 칸까지 최소 거리가 현재 최선보다 멀면 끝
            float ringMinDist = (ring - 1) * _cellSize - maxUnitRadius;
            if (ringMinDist > bestDist) break;

            for (int y = cy - ring; y <= cy + ring; y++)
            {
                if (y < 0 || y >= _rows) continue;
                bool edgeRow = y == cy - ring || y == cy + ring;
                int step = edgeRow ? 1 : ring * 2;
                for (int x = cx - ring; x <= cx + ring; x += Math.Max(1, step))
                {
                    if (x < 0 || x >= _cols) continue;
                    int c = y * _cols + x;
                    var cell = _cells[c];
                    if (cell.Count == 0) continue;
                    if (skipCells && cell.Count == _teamCounts[c * MaxTeams + excludeTeam]) continue;
                    NearestChecks += cell.Count;
                    foreach (var unit in cell)
                    {
                        if (filter is not null ? !filter(unit) : (unit.Team == excludeTeam || unit.IsDead || unit.IsHiddenFrom(excludeTeam))) continue;
                        float d = Vector2.Distance(center, unit.TickStartPosition) - unit.Stats.Radius;
                        if (d < bestDist || (best is not null && d == bestDist && Prefer(unit, best)))
                        {
                            bestDist = d;
                            best = unit;
                        }
                    }
                }
            }
        }
        return best;
    }

    /// <summary>근접 탐색에서 거리 계산한 유닛 수 합계 (성능 확인용).</summary>
    public long NearestChecks { get; set; }

    private static bool Prefer(Unit candidate, Unit current)
        => candidate.TeamIndex != current.TeamIndex ? candidate.TeamIndex < current.TeamIndex : candidate.Team < current.Team;

    private (int X, int Y) CellOf(Vector2 p)
    {
        int x = (int)MathF.Floor((p.X + _halfWidth) / _cellSize);
        int y = (int)MathF.Floor((p.Y + _halfHeight) / _cellSize);
        return (Math.Clamp(x, 0, _cols - 1), Math.Clamp(y, 0, _rows - 1));
    }
}
