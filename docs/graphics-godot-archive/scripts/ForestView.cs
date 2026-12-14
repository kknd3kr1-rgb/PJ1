using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 숲 칸에 나무를 빽빽하게 세운다 (사용자 선택 "개선안 A. 자연스러운 회화풍").
/// 숲 칸마다 세 그루: 둥근 활엽수(잎 덩어리 세 개) 위주에 원뿔 침엽수를 조금 섞는다.
/// 위치·크기·종류는 칸 좌표로 정해지는 값이라 매번 같다.
/// 32×32칸 조각마다 MultiMesh 하나씩 만들어 화면 밖 조각은 그리지 않는다.
/// 나무는 조명 없이 면마다 미리 정한 명암으로 칠하고, 지형과 같은 안개 텍스처를 따른다.
/// </summary>
public partial class ForestView : Node3D
{
    private const int ChunkCells = 32;

    /// <summary>나무 높이 (m). 유닛(약 0.9m)보다 조금 높게 해 숲인 걸 알아보되 유닛을 많이 가리지 않게.</summary>
    private const float TreeHeight = 1.35f;

    // 정점 색은 선형 색으로 (sRGB 그대로 넣으면 하얗게 바랜다)
    private static readonly Color LeafColor = new Color("#3f7530").SrgbToLinear();
    private static readonly Color LeafDark = new Color("#2f5a24").SrgbToLinear();
    private static readonly Color LeafLight = new Color("#5d9440").SrgbToLinear();
    private const int TreesPerCell = 3;
    private const float ConiferChance = 0.25f;
    private static readonly Color TrunkColor = new Color("#6b4a2f").SrgbToLinear();
    private static readonly Vector3 LightDir = new Vector3(-0.45f, 0.8f, -0.4f).Normalized();

    private const string TreeShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
uniform sampler2D fog : filter_linear;
uniform vec2 map_half;
varying float fog_v;
" + TerrainView.NoiseGlsl + TerrainView.SoftFogGlsl + @"
// 나무 한 그루는 밑동 위치의 안개 하나로 (정점에서 한 번 계산해 싸고, 나무가 반쯤 잘려 보이지 않는다)
void vertex() { fog_v = soft_fog((MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xz); }
void fragment() {
    vec3 c = COLOR.rgb;
    float f = fog_v;   // 0 미탐색, 0.5 탐색됨, 1 보임
    vec3 explored = vec3(dot(c, vec3(0.3, 0.59, 0.11)) * 0.55);
    vec3 dark = mix(vec3(0.0), explored, clamp(f * 2.0, 0.0, 1.0));
    ALBEDO = mix(dark, c, clamp(f * 2.0 - 1.0, 0.0, 1.0));
}";

    /// <summary>세운 나무 수 (자동 테스트 기록용).</summary>
    public int TreeCount { get; private set; }

    public void Init(TerrainMap map, TerrainView terrain, Texture2D fog)
    {
        // 성능 비교용: --no-trees 면 나무를 세우지 않는다
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-trees") >= 0) return;
        var broadleaf = BuildBroadleafMesh();
        var conifer = BuildTreeMesh();
        var material = new ShaderMaterial { Shader = new Shader { Code = TreeShader } };
        material.SetShaderParameter("fog", fog);
        material.SetShaderParameter("map_half", new Vector2(map.HalfWidth, map.HalfHeight));

        var transforms = new List<Transform3D>();
        var conifers = new List<Transform3D>();
        for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
        {
            for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
            {
                transforms.Clear();
                conifers.Clear();
                for (int y = y0; y < Math.Min(y0 + ChunkCells, map.Height); y++)
                {
                    for (int x = x0; x < Math.Min(x0 + ChunkCells, map.Width); x++)
                    {
                        if (map[x, y] != TerrainType.Forest) continue;
                        var c = map.CenterOf(x, y);
                        for (int t = 0; t < TreesPerCell; t++)
                        {
                            uint hash = Hash(x * TreesPerCell + t, y);
                            // 칸을 세 구역으로 나눠 고르게 흩되 구역 안에서는 무작위
                            float ang = Mathf.Tau * (t + ((hash >> 24) & 0xff) / 255f * 0.6f) / TreesPerCell;
                            float rad = (0.18f + (hash & 0xff) / 255f * 0.2f) * map.CellSize;
                            float s = 0.8f + ((hash >> 16) & 0xff) / 255f * 0.4f;
                            var p = new NVec2(c.X + MathF.Cos(ang) * rad, c.Y + MathF.Sin(ang) * rad);
                            float yaw = ((hash >> 8) & 0xff) / 255f * Mathf.Tau;
                            var basis = new Basis(Vector3.Up, yaw).Scaled(new Vector3(s, s, s));
                            var xf = new Transform3D(basis, new Vector3(p.X, terrain.HeightAt(p), p.Y));
                            if (((hash >> 4) & 0xff) / 255f < ConiferChance) conifers.Add(xf);
                            else transforms.Add(xf);
                        }
                    }
                }
                AddTrees($"Trees_{x0 / ChunkCells}_{y0 / ChunkCells}", broadleaf, transforms, material);
                AddTrees($"Pines_{x0 / ChunkCells}_{y0 / ChunkCells}", conifer, conifers, material);
            }
        }
    }

    private void AddTrees(string name, Mesh mesh, List<Transform3D> transforms, Material material)
    {
        if (transforms.Count == 0) return;
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = mesh,
            InstanceCount = transforms.Count,
        };
        for (int i = 0; i < transforms.Count; i++) mm.SetInstanceTransform(i, transforms[i]);
        AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        TreeCount += transforms.Count;
    }

    /// <summary>둥근 활엽수: 줄기 + 잎 덩어리 셋 (아래 둘은 어둡게, 위 하나는 밝게). 각진 구는 5각 × 3층.</summary>
    private static ArrayMesh BuildBroadleafMesh()
    {
        var verts = new List<Vector3>();
        var colors = new List<Color>();
        float k = TreeHeight / 1.35f;
        AddPrism(verts, colors, 4, 0.07f * k, 0f, 0.45f * k, TrunkColor);
        AddBlob(verts, colors, new Vector3(-0.18f, 0.72f, 0.08f) * k, 0.4f * k, LeafDark);
        AddBlob(verts, colors, new Vector3(0.2f, 0.68f, -0.06f) * k, 0.36f * k, LeafColor);
        AddBlob(verts, colors, new Vector3(-0.04f, 1.02f, -0.04f) * k, 0.33f * k, LeafLight);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>각진 구 (위아래 조금 눌림). 면마다 명암을 정점 색에 넣는다.</summary>
    private static void AddBlob(List<Vector3> verts, List<Color> colors, Vector3 center, float radius, Color color)
    {
        const int sides = 5, rings = 3;   // 나무가 수십만 그루라 면 수를 아낀다 (덩어리 하나 20면)
        Vector3 P(int i, int j)
        {
            float lat = Mathf.Pi * j / rings - Mathf.Pi / 2, lon = Mathf.Tau * i / sides;
            return center + new Vector3(MathF.Cos(lat) * MathF.Cos(lon) * radius, MathF.Sin(lat) * radius * 0.85f, MathF.Cos(lat) * MathF.Sin(lon) * radius);
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < sides; i++)
            {
                Vector3 a = P(i, j), b = P(i + 1, j), c = P(i + 1, j + 1), d = P(i, j + 1);
                var n = ((a + b + c + d) * 0.25f - center).Normalized();
                float lit = Math.Min(1.15f, 0.58f + 0.55f * Math.Max(0f, n.Dot(LightDir)));
                var col = new Color(color.R * lit, color.G * lit, color.B * lit);
                if (j > 0) AddTri(verts, colors, a, c, b, col);
                if (j < rings - 1) AddTri(verts, colors, a, d, c, col);
            }
    }

    /// <summary>칸 좌표로 정해지는 32비트 난수.</summary>
    private static uint Hash(int x, int y)
    {
        uint h = (uint)x * 374761393u + (uint)y * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    /// <summary>침엽수: 가는 줄기 + 원뿔 두 겹 (7각, 면마다 명암을 정점 색에 미리 넣음).</summary>
    private static ArrayMesh BuildTreeMesh()
    {
        var verts = new List<Vector3>();
        var colors = new List<Color>();
        float k = TreeHeight / 1.35f;

        // 줄기: 4각 기둥
        AddPrism(verts, colors, 4, 0.06f * k, 0f, 0.3f * k, TrunkColor);
        // 잎: 아래 원뿔(크고 낮게) + 위 원뿔(작고 높게)
        AddCone(verts, colors, 7, 0.5f * k, 0.22f * k, 1.0f * k, LeafColor);
        AddCone(verts, colors, 7, 0.36f * k, 0.55f * k, 1.35f * k, LeafColor);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static void AddTri(List<Vector3> verts, List<Color> colors, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        verts.Add(a); verts.Add(b); verts.Add(c);
        colors.Add(color); colors.Add(color); colors.Add(color);
    }

    private static Vector3 Ring(int i, int sides, float radius, float y)
    {
        float a = Mathf.Tau * i / sides;
        return new Vector3(MathF.Cos(a) * radius, y, MathF.Sin(a) * radius);
    }

    private static void AddCone(List<Vector3> verts, List<Color> colors, int sides, float radius, float baseY, float tipY, Color color)
    {
        var tip = new Vector3(0, tipY, 0);
        for (int i = 0; i < sides; i++)
        {
            var a = Ring(i, sides, radius, baseY);
            var b = Ring(i + 1, sides, radius, baseY);
            // 옆면 바깥쪽 법선 (원뿔 기울기만큼 위로 기욺)으로 명암
            var n = (a + b) * 0.5f;
            n = new Vector3(n.X, radius * radius / Math.Max(0.01f, tipY - baseY), n.Z).Normalized();
            float lit = Math.Min(1.12f, 0.62f + 0.5f * Math.Max(0f, n.Dot(LightDir)));
            AddTri(verts, colors, tip, a, b, new Color(color.R * lit, color.G * lit, color.B * lit));
        }
    }

    private static void AddPrism(List<Vector3> verts, List<Color> colors, int sides, float radius, float y0, float y1, Color color)
    {
        for (int i = 0; i < sides; i++)
        {
            var a0 = Ring(i, sides, radius, y0);
            var b0 = Ring(i + 1, sides, radius, y0);
            var a1 = Ring(i, sides, radius, y1);
            var b1 = Ring(i + 1, sides, radius, y1);
            var mid = (a0 + b0) * 0.5f;
            var n = new Vector3(mid.X, 0, mid.Z).Normalized();
            float lit = Math.Min(1.12f, 0.62f + 0.5f * Math.Max(0f, n.Dot(LightDir)));
            var c = new Color(color.R * lit, color.G * lit, color.B * lit);
            AddTri(verts, colors, a0, b0, b1, c);
            AddTri(verts, colors, a0, b1, a1, c);
        }
    }
}
