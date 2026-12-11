using System.Numerics;

namespace PJ1.Core;

/// <summary>칸의 탐색 상태 (팀마다 따로).</summary>
public enum Visibility : byte
{
    /// <summary>한 번도 본 적 없음 (검게 가림).</summary>
    Unexplored = 0,
    /// <summary>본 적은 있지만 지금은 시야 밖 (지형만 회색으로, 적은 안 보임).</summary>
    Explored = 1,
    /// <summary>지금 시야 안.</summary>
    Visible = 2,
}

/// <summary>
/// 한 팀의 시야 격자 (지형 칸 단위). 그 팀 유닛의 시야(높이 보정 포함) 원 안의 칸이 "보임",
/// 한 번이라도 보인 칸은 이후 "탐색됨" 으로 남는다.
/// 수천 기를 감당하도록 같은 칸에 선 유닛은 가장 넓은 시야 하나로만 칠한다.
/// </summary>
public sealed class VisionMap
{
    private readonly TerrainMap _map;
    private readonly byte[] _state;
    private readonly List<int> _visibleCells = new();
    private readonly int[] _cellRadius;      // 이번 갱신에서 칸별 가장 큰 시야 반경 (칸 수), 0 = 없음
    private readonly List<int> _sources = new();

    public VisionMap(TerrainMap map, int team)
    {
        _map = map;
        Team = team;
        _state = new byte[map.Width * map.Height];
        _cellRadius = new int[map.Width * map.Height];
    }

    public int Team { get; }

    /// <summary>갱신할 때마다 1 씩 는다 (화면 쪽이 다시 그릴지 판단).</summary>
    public int Version { get; private set; }

    /// <summary>모든 칸을 보임으로 (시뮬레이터·관전용). 이후 갱신해도 계속 보인다.</summary>
    public bool RevealAll { get; set; }

    public Visibility At(int x, int y)
        => RevealAll ? Visibility.Visible : _map.InBounds(x, y) ? (Visibility)_state[y * _map.Width + x] : Visibility.Unexplored;

    public Visibility At(Vector2 p)
    {
        var (x, y) = _map.CellOf(p);
        return At(x, y);
    }

    public bool IsVisible(Vector2 p) => At(p) == Visibility.Visible;

    /// <summary>칸 상태 배열 (행 우선, 화면 갱신용). RevealAll 이면 의미 없음.</summary>
    public ReadOnlySpan<byte> States => _state;

    /// <summary>이 팀 유닛들의 현재 위치·시야로 다시 계산한다.</summary>
    public void Update(IEnumerable<Unit> units)
    {
        int w = _map.Width;
        float cs = _map.CellSize;

        // 지난번 보이던 칸은 "탐색됨" 으로
        foreach (int c in _visibleCells) _state[c] = (byte)Visibility.Explored;
        _visibleCells.Clear();

        // 칸마다 가장 넓은 시야 하나만 남긴다
        foreach (int c in _sources) _cellRadius[c] = 0;
        _sources.Clear();
        foreach (var unit in units)
        {
            if (unit.Team != Team || unit.IsDead) continue;
            var (x, y) = _map.CellOf(unit.Position);
            if (!_map.InBounds(x, y)) continue;
            float sight = CombatRules.EffectiveSight(unit.Stats, _map.InfoAt(unit.Position));
            int r = Math.Max(1, (int)MathF.Ceiling(sight / cs));
            int c = y * w + x;
            if (_cellRadius[c] == 0) _sources.Add(c);
            if (r > _cellRadius[c]) _cellRadius[c] = r;
        }

        foreach (int c in _sources) Stamp(c % w, c / w, _cellRadius[c]);
        Version++;
    }

    private void Stamp(int cx, int cy, int r)
    {
        int w = _map.Width, h = _map.Height;
        int r2 = r * r;
        for (int dy = -r; dy <= r; dy++)
        {
            int y = cy + dy;
            if ((uint)y >= (uint)h) continue;
            int span = (int)MathF.Sqrt(r2 - dy * dy);
            int x0 = Math.Max(0, cx - span), x1 = Math.Min(w - 1, cx + span);
            int row = y * w;
            for (int x = x0; x <= x1; x++)
            {
                int c = row + x;
                if (_state[c] == (byte)Visibility.Visible) continue;
                _state[c] = (byte)Visibility.Visible;
                _visibleCells.Add(c);
            }
        }
    }
}
