using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 격자 지형. 맵은 원점을 중심으로 하며, 칸 (0,0) 이 (-폭/2, -높이/2) 모서리다.
/// 맵 밖은 통행 불가(절벽)로 취급한다.
/// </summary>
public sealed class TerrainMap
{
    private readonly TerrainType[] _cells;

    public TerrainMap(int width, int height, float cellSize, TerrainType fill = TerrainType.Field)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        _cells = new TerrainType[width * height];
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
            if (InBounds(x, y)) _cells[y * Width + x] = value;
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

    public TerrainInfo InfoAt(Vector2 p) => TerrainInfo.Of(TypeAt(p));

    public bool IsPassable(Vector2 p) => InfoAt(p).Passable;

    public bool IsPassable(int x, int y) => TerrainInfo.Of(this[x, y]).Passable;

    /// <summary>사각형 영역(양 끝 포함)을 한 지형으로 채운다.</summary>
    public void Fill(int x0, int y0, int x1, int y1, TerrainType type)
    {
        for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
            for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++)
                this[x, y] = type;
    }

    /// <summary>p 가 통행 불가 칸이면 가장 가까운 통행 가능 칸의 중심을, 아니면 p 를 그대로 돌려준다.</summary>
    public Vector2 NearestPassable(Vector2 p)
    {
        if (IsPassable(p)) return p;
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
                    if (!InBounds(x, y) || !IsPassable(x, y)) continue;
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
