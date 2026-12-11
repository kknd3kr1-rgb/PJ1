using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 격자 지형. 맵은 원점을 중심으로 하며, 칸 (0,0) 이 (-폭/2, -높이/2) 모서리다.
/// 맵 밖은 통행 불가(절벽)로 취급한다.
/// 산 칸은 1~<see cref="MaxMountainLevel"/> 높이 단계를 따로 가진다.
/// </summary>
public sealed class TerrainMap
{
    /// <summary>산의 최대 높이 단계.</summary>
    public const int MaxMountainLevel = 5;

    private readonly TerrainType[] _cells;
    private readonly byte[] _levels;
    private int _version;
    private float[]? _infantryCost, _cavalryCost;
    private int _costVersion = -1;

    public TerrainMap(int width, int height, float cellSize, TerrainType fill = TerrainType.Field)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        _cells = new TerrainType[width * height];
        _levels = new byte[width * height];
        Array.Fill(_cells, fill);
    }

    public int Width { get; }
    public int Height { get; }
    public float CellSize { get; }

    /// <summary>원점에서 맵 가장자리까지 거리 (X 방향, m).</summary>
    public float HalfWidth => Width * CellSize / 2f;

    /// <summary>원점에서 맵 가장자리까지 거리 (Y 방향, m).</summary>
    public float HalfHeight => Height * CellSize / 2f;

    public TerrainType this[int x, int y]
    {
        get => InBounds(x, y) ? _cells[y * Width + x] : TerrainType.Cliff;
        set
        {
            if (InBounds(x, y))
            {
                _cells[y * Width + x] = value;
                _version++;
            }
        }
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public (int X, int Y) CellOf(Vector2 p)
        => ((int)MathF.Floor((p.X + HalfWidth) / CellSize), (int)MathF.Floor((p.Y + HalfHeight) / CellSize));

    public Vector2 CenterOf(int x, int y)
        => new((x + 0.5f) * CellSize - HalfWidth, (y + 0.5f) * CellSize - HalfHeight);

    public TerrainType TypeAt(Vector2 p)
    {
        var (x, y) = CellOf(p);
        return this[x, y];
    }

    /// <summary>산의 높이 단계 (1~5). 산이 아니면 0.</summary>
    public int MountainLevelAt(int x, int y)
        => this[x, y] == TerrainType.Mountain ? Math.Clamp((int)_levels[y * Width + x], 1, MaxMountainLevel) : 0;

    /// <summary>산의 높이 단계를 정한다 (1~5). 산이 아닌 칸에는 효과가 없다.</summary>
    public void SetMountainLevel(int x, int y, int level)
    {
        if (InBounds(x, y))
        {
            _levels[y * Width + x] = (byte)Math.Clamp(level, 1, MaxMountainLevel);
            _version++;
        }
    }

    /// <summary>칸의 지형 효과. 산은 높이 단계가 반영된다.</summary>
    public TerrainInfo InfoAt(int x, int y)
    {
        var type = this[x, y];
        return type == TerrainType.Mountain ? TerrainInfo.Mountain(MountainLevelAt(x, y)) : TerrainInfo.Of(type);
    }

    public TerrainInfo InfoAt(Vector2 p)
    {
        var (x, y) = CellOf(p);
        return InfoAt(x, y);
    }

    /// <summary>
    /// 칸별 1m 이동 비용 (= 1 / 속도 배율, 통행 불가면 +∞). 인덱스는 y * Width + x.
    /// 길찾기·흐름장이 칸마다 지형표를 찾지 않도록 한 번 계산해 두고, 지형이 바뀌면 다시 만든다.
    /// </summary>
    public float[] CostGrid(bool mounted)
    {
        if (_costVersion != _version || _infantryCost is null || _cavalryCost is null)
        {
            _infantryCost = new float[_cells.Length];
            _cavalryCost = new float[_cells.Length];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    var info = InfoAt(x, y);
                    int i = y * Width + x;
                    _infantryCost[i] = info.PassableFor(false) && info.InfantrySpeed > 0 ? 1f / info.InfantrySpeed : float.PositiveInfinity;
                    _cavalryCost[i] = info.PassableFor(true) ? 1f / info.CavalrySpeed : float.PositiveInfinity;
                }
            _costVersion = _version;
        }
        return mounted ? _cavalryCost : _infantryCost;
    }

    /// <summary>높이 단계 (계곡 -1, 평지 0, 산 1~5).</summary>
    public int ElevationAt(int x, int y) => InfoAt(x, y).Elevation;

    /// <summary>통행 가능 여부. mounted 면 기병 기준 (높은 산은 못 올라간다).</summary>
    public bool IsPassable(Vector2 p, bool mounted = false) => InfoAt(p).PassableFor(mounted);

    public bool IsPassable(int x, int y, bool mounted = false) => InfoAt(x, y).PassableFor(mounted);

    /// <summary>사각형 영역(양 끝 포함)을 한 지형으로 채운다.</summary>
    public void Fill(int x0, int y0, int x1, int y1, TerrainType type)
    {
        for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
            for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++)
                this[x, y] = type;
    }

    /// <summary>p 가 (mounted 기준) 통행 불가 칸이면 가장 가까운 통행 가능 칸의 중심을, 아니면 p 를 그대로 돌려준다.</summary>
    public Vector2 NearestPassable(Vector2 p, bool mounted = false)
    {
        if (IsPassable(p, mounted)) return p;
        var (cx, cy) = CellOf(p);
        for (int r = 1; r < Math.Max(Width, Height); r++)
        {
            Vector2? best = null;
            float bestDist = float.MaxValue;
            for (int y = cy - r; y <= cy + r; y++)
            {
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) != r) continue;
                    if (!InBounds(x, y) || !IsPassable(x, y, mounted)) continue;
                    var c = CenterOf(x, y);
                    float d = Vector2.DistanceSquared(c, p);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = c;
                    }
                }
            }
            if (best is { } found) return found;
        }
        return p;
    }
}
