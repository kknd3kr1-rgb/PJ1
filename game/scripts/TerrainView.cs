using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 지형 격자를 단색 블록으로 그린다 (테스트 버전 최소 디자인).
/// 높이가 다른 칸 사이에는 옆면 벽을 세운다.
/// </summary>
public partial class TerrainView : MeshInstance3D
{
    private TerrainMap _map = null!;

    /// <summary>산 1단계당 화면 높이 (m). 5단계 = 6m.</summary>
    public const float MountainStepHeight = 1.2f;

    /// <summary>화면에 그리는 지형의 최고 높이 (m, 절벽).</summary>
    public const float MaxHeight = 7f;

    /// <summary>칸의 화면 높이 (m). 산은 단계 × 1.2m, 절벽은 가장 높은 산보다 높게.</summary>
    public static float HeightOf(TerrainMap map, int x, int y) => map[x, y] switch
    {
        TerrainType.Mountain => map.MountainLevelAt(x, y) * MountainStepHeight,
        TerrainType.Cliff => MaxHeight,
        TerrainType.Valley => -1.2f,
        TerrainType.Canyon => -1.2f,
        _ => 0f,
    };

    /// <summary>칸의 색. 산은 높을수록 밝게 (4단계부터는 기병 통행 불가라 더 밝은 회색).</summary>
    public static Color ColorOf(TerrainMap map, int x, int y)
    {
        var type = map[x, y];
        if (type != TerrainType.Mountain) return ColorOf(type);
        int level = map.MountainLevelAt(x, y);
        var color = ColorOf(type).Lightened((level - 1) * 0.08f);
        return level > TerrainInfo.MaxCavalryMountainLevel ? color.Lerp(new Color(0.82f, 0.82f, 0.82f), 0.35f) : color;
    }

    public static Color ColorOf(TerrainType type) => type switch
    {
        TerrainType.Field => new Color(0.55f, 0.63f, 0.42f),
        TerrainType.DirtRoad => new Color(0.62f, 0.5f, 0.34f),
        TerrainType.PavedRoad => new Color(0.66f, 0.65f, 0.62f),
        TerrainType.Forest => new Color(0.22f, 0.4f, 0.2f),
        TerrainType.Mountain => new Color(0.52f, 0.47f, 0.41f),
        TerrainType.Cliff => new Color(0.33f, 0.3f, 0.28f),
        TerrainType.Valley => new Color(0.47f, 0.6f, 0.45f),
        TerrainType.Canyon => new Color(0.6f, 0.45f, 0.33f),
        _ => Colors.Magenta,
    };

    public void Init(TerrainMap map)
    {
        _map = map;
        Mesh = BuildMesh();
        MaterialOverride = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,   // 조명 없이 지정한 색 그대로
        };
    }

    /// <summary>지면 좌표의 화면 높이.</summary>
    public float HeightAt(NVec2 p)
    {
        var (x, y) = _map.CellOf(p);
        return HeightOf(_map, x, y);
    }

    /// <summary>3D 좌표 (x, z) 위치의 화면 높이.</summary>
    public float HeightAt(Vector3 p) => HeightAt(new NVec2(p.X, p.Z));

    private ArrayMesh BuildMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float cs = _map.CellSize;
        const float bottom = -3f;   // 맵 가장자리 옆면이 내려가는 깊이

        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                float h = HeightOf(_map, x, y);
                var color = ColorOf(_map, x, y);
                float x0 = x * cs - _map.HalfWidth, x1 = x0 + cs;
                float z0 = y * cs - _map.HalfHeight, z1 = z0 + cs;

                // 윗면
                Quad(st, new Vector3(x0, h, z0), new Vector3(x1, h, z0), new Vector3(x1, h, z1), new Vector3(x0, h, z1), Vector3.Up, color);

                // 옆면: 이웃이 더 낮은 쪽에만
                var wall = color.Darkened(0.35f);
                Side(st, x, y - 1, h, bottom, wall, new Vector3(x0, 0, z0), new Vector3(x1, 0, z0), Vector3.Forward);
                Side(st, x, y + 1, h, bottom, wall, new Vector3(x1, 0, z1), new Vector3(x0, 0, z1), Vector3.Back);
                Side(st, x - 1, y, h, bottom, wall, new Vector3(x0, 0, z1), new Vector3(x0, 0, z0), Vector3.Left);
                Side(st, x + 1, y, h, bottom, wall, new Vector3(x1, 0, z0), new Vector3(x1, 0, z1), Vector3.Right);
            }
        }

        return st.Commit();
    }

    private void Side(SurfaceTool st, int nx, int ny, float h, float bottom, Color color, Vector3 a, Vector3 b, Vector3 normal)
    {
        float hn = _map.InBounds(nx, ny) ? HeightOf(_map, nx, ny) : bottom;
        if (hn >= h) return;
        Quad(st, new Vector3(a.X, h, a.Z), new Vector3(b.X, h, b.Z), new Vector3(b.X, hn, b.Z), new Vector3(a.X, hn, a.Z), normal, color);
    }

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color)
    {
        foreach (var v in new[] { a, b, c, a, c, d })
        {
            st.SetColor(color);
            st.SetNormal(normal);
            st.AddVertex(v);
        }
    }
}
