using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 숲 칸에 각진 로우폴리 나무(원뿔 두 겹 + 줄기)를 세운다 (사용자 선택 스타일: 지형은 등고선, 숲은 로우폴리).
/// 숲 칸마다 한 그루, 위치·크기는 칸 좌표로 정해지는 값이라 매번 같다.
/// 32×32칸 조각마다 MultiMesh 하나씩 만들어 화면 밖 조각은 그리지 않는다.
/// 나무는 조명 없이 면마다 미리 정한 명암으로 칠하고, 지형과 같은 안개 텍스처를 따른다.
/// </summary>
public partial class ForestView : Node3D
{
    private const int ChunkCells = 32;

    /// <summary>나무 높이 (m). 유닛(약 0.9m)보다 조금 높게 해 숲인 걸 알아보되 유닛을 많이 가리지 않게.</summary>
    private const float TreeHeight = 1.35f;

    // 정점 색은 선형 색으로 (sRGB 그대로 넣으면 하얗게 바랜다)
    private static readonly Color LeafColor = new Color("#3f7d3a").SrgbToLinear();
    private static readonly Color TrunkColor = new Color("#6b4a2f").SrgbToLinear();
    private static readonly Vector3 LightDir = new Vector3(-0.45f, 0.8f, -0.4f).Normalized();

    private const string TreeShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
uniform sampler2D fog : filter_linear;
uniform vec2 map_half;
varying vec3 world_pos;
void vertex() { world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
void fragment() {
    vec3 c = COLOR.rgb;
    float f = texture(fog, (world_pos.xz + map_half) / (map_half * 2.0)).r;   // 0 미탐색, 0.5 탐색됨, 1 보임
    vec3 explored = vec3(dot(c, vec3(0.3, 0.59, 0.11)) * 0.55);
    vec3 dark = mix(vec3(0.0), explored, clamp(f * 2.0, 0.0, 1.0));
    ALBEDO = mix(dark, c, clamp(f * 2.0 - 1.0, 0.0, 1.0));
}";

    /// <summary>세운 나무 수 (자동 테스트 기록용).</summary>
    public int TreeCount { get; private set; }

    public void Init(TerrainMap map, TerrainView terrain, Texture2D fog)
    {
        var mesh = BuildTreeMesh();
        var material = new ShaderMaterial { Shader = new Shader { Code = TreeShader } };
        material.SetShaderParameter("fog", fog);
        material.SetShaderParameter("map_half", new Vector2(map.HalfWidth, map.HalfHeight));

        var transforms = new List<Transform3D>();
        for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
        {
            for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
            {
                transforms.Clear();
                for (int y = y0; y < Math.Min(y0 + ChunkCells, map.Height); y++)
                {
                    for (int x = x0; x < Math.Min(x0 + ChunkCells, map.Width); x++)
                    {
                        if (map[x, y] != TerrainType.Forest) continue;
                        uint hash = Hash(x, y);
                        float jx = ((hash & 0xff) / 255f - 0.5f) * 0.45f * map.CellSize;
                        float jz = (((hash >> 8) & 0xff) / 255f - 0.5f) * 0.45f * map.CellSize;
                        float s = 0.85f + ((hash >> 16) & 0xff) / 255f * 0.3f;
                        var c = map.CenterOf(x, y);
                        var p = new NVec2(c.X + jx, c.Y + jz);
                        var basis = new Basis(new Vector3(s, 0, 0), new Vector3(0, s, 0), new Vector3(0, 0, s));
                        transforms.Add(new Transform3D(basis, new Vector3(p.X, terrain.HeightAt(p), p.Y)));
                    }
                }
                if (transforms.Count == 0) continue;

                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = mesh,
                    InstanceCount = transforms.Count,
                };
                for (int i = 0; i < transforms.Count; i++) mm.SetInstanceTransform(i, transforms[i]);
                AddChild(new MultiMeshInstance3D
                {
                    Name = $"Trees_{x0 / ChunkCells}_{y0 / ChunkCells}",
                    Multimesh = mm,
                    MaterialOverride = material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                TreeCount += transforms.Count;
            }
        }
    }

    /// <summary>칸 좌표로 정해지는 32비트 난수.</summary>
    private static uint Hash(int x, int y)
    {
        uint h = (uint)x * 374761393u + (uint)y * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    /// <summary>나무 한 그루 메시: 가는 줄기 + 원뿔 두 겹 (7각, 면마다 명암을 정점 색에 미리 넣음).</summary>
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
