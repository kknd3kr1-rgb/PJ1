using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 지형을 클래식 쿼터뷰 RTS 풍 회화 스타일로 그린다 (사용자 선택 "개선안 A. 자연스러운 회화풍").
/// 칸 중심은 그 칸의 높이 그대로, 칸 모서리는 이웃 4칸의 평균 높이라서 단계 사이가 경사로 이어진다.
/// 셰이더가 잡음으로 풀빛 얼룩·흙 자국·잔결을 넣고, 비탈은 바위색, 높이는 햇빛 음영으로 보인다.
/// 칸 색은 칸 하나 = 한 픽셀인 텍스처로 넘겨, 잡음으로 흔든 좌표에서 부드럽게 읽는다 (칸 경계가 자연스럽게 번지고 삼각형 무늬가 생기지 않음).
/// 텍스처 알파 = 얼룩 세기 (들판 1, 길·절벽 0). 정점 색 알파 0 = 가장자리 단면 (정점 색 그대로).
/// 넓은 맵을 화면 밖에서 잘라낼 수 있게 32×32칸 조각 메시로 나눈다. 숲 나무는 <see cref="ForestView"/>.
/// </summary>
public partial class TerrainView : MeshInstance3D
{
    private TerrainMap _map = null!;

    /// <summary>조각 메시 한 변의 칸 수.</summary>
    private const int ChunkCells = 32;

    /// <summary>맵 가장자리 단면이 내려가는 깊이 (m).</summary>
    private const float EdgeBottom = -3f;

    private float[] _center = Array.Empty<float>();       // 칸 중심 높이 (W×H)
    private float[] _corner = Array.Empty<float>();       // 칸 모서리 높이 ((W+1)×(H+1)), 이웃 칸 평균
    private Color[] _cellColor = Array.Empty<Color>();
    private Color[] _cornerColor = Array.Empty<Color>();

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

    /// <summary>산 단계별 색 (1~5). 높을수록 풀 언덕 → 마른 풀 → 흙 → 바위, 4단계부터(기병 통행 불가) 회색빛.</summary>
    private static readonly Color[] MountainColors =
    {
        new("#8fa953"), new("#a7a35e"), new("#b08f62"), new("#9c8a74"), new("#bdb3a3"),
    };

    /// <summary>셰이더가 섞는 흙·바위 색 (sRGB).</summary>
    private static readonly Color DirtColor = new("#a88f5f");
    private static readonly Color RockColor = new("#8f8475");
    private static readonly Color RockDarkColor = new("#6e6458");

    /// <summary>칸 종류별 얼룩 세기 (정점 색 알파). 풀밭일수록 얼룩·흙 자국이 많다.</summary>
    private static float DetailOf(TerrainMap map, int x, int y) => map[x, y] switch
    {
        TerrainType.Field => 1f,
        TerrainType.Valley => 1f,
        TerrainType.Forest => 0.4f,
        TerrainType.Mountain => map.MountainLevelAt(x, y) <= 2 ? 0.6f : 0.3f,
        TerrainType.Canyon => 0.3f,
        _ => 0f,
    };

    /// <summary>칸의 색 (미니맵도 같은 색을 쓴다).</summary>
    public static Color ColorOf(TerrainMap map, int x, int y)
    {
        var type = map[x, y];
        if (type != TerrainType.Mountain) return ColorOf(type);
        return MountainColors[Math.Clamp(map.MountainLevelAt(x, y), 1, MountainColors.Length) - 1];
    }

    public static Color ColorOf(TerrainType type) => type switch
    {
        TerrainType.Field => new Color("#7fa84e"),
        TerrainType.DirtRoad => new Color("#b39a68"),
        TerrainType.PavedRoad => new Color("#b5b0a6"),
        TerrainType.Forest => new Color("#56803a"),
        TerrainType.Mountain => MountainColors[0],
        TerrainType.Cliff => new Color("#8f8475"),
        TerrainType.Valley => new Color("#6f9a46"),
        TerrainType.Canyon => new Color("#b08f62"),
        _ => Colors.Magenta,
    };

    public void Init(TerrainMap map)
    {
        _map = map;
        BuildHeights();
        // 조명 없이 지정한 색 그대로. 전장의 안개: 미탐색 검정, 탐색됨 회색 음영, 보임 원래 색 (fog 텍스처 한 칸 = 지형 한 칸)
        _fogImage = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.L8);
        _fogImage.Fill(Colors.White);
        _fogTexture = ImageTexture.CreateFromImage(_fogImage);
        _material = new ShaderMaterial { Shader = new Shader { Code = FogShader } };
        _material.SetShaderParameter("fog", _fogTexture);
        _material.SetShaderParameter("map_half", new Vector2(map.HalfWidth, map.HalfHeight));
        _material.SetShaderParameter("cell_tex", BuildCellTexture());
        _material.SetShaderParameter("plain", System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--plain-terrain") >= 0);
        _material.SetShaderParameter("cell_uv", new Vector2(1f / map.Width, 1f / map.Height));
        _material.SetShaderParameter("dirt_col", DirtColor.SrgbToLinear());
        _material.SetShaderParameter("rock_col", RockColor.SrgbToLinear());
        _material.SetShaderParameter("rock_dark", RockDarkColor.SrgbToLinear());
        Mesh = null;
        BuildChunks();

        var forest = new ForestView { Name = "Forest" };
        AddChild(forest);
        forest.Init(map, this, _fogTexture);
    }

    private const string FogShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
uniform sampler2D fog : filter_linear;
uniform vec2 map_half;
uniform sampler2D cell_tex : source_color, filter_linear, repeat_disable;
uniform vec2 cell_uv;
uniform vec3 dirt_col;
uniform vec3 rock_col;
uniform vec3 rock_dark;
uniform bool plain = false;   // 성능 비교용 (--plain-terrain): 잡음·텍스처 없이 정점 색만
varying vec3 world_pos;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
float fbm(vec2 p) { return vnoise(p) * 0.6 + vnoise(p * 2.1 + 5.0) * 0.3 + vnoise(p * 4.3 + 11.0) * 0.1; }
void vertex() { world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
void fragment() {
    vec3 n = normalize(cross(dFdx(world_pos), dFdy(world_pos)));
    if (n.y < 0.0) n = -n;
    vec2 q = world_pos.xz;
    vec3 c;
    if (plain) {
        c = COLOR.rgb;   // 성능 비교용: 잡음·텍스처 없이
    } else {
        float m = fbm(q * 0.3);                    // 풀빛 얼룩
        float d = fbm(q * 0.09 + vec2(7.0, 3.0));  // 흙 자국
        float s = vnoise(q * 2.4);                 // 잔결
        // 칸 색: 잡음으로 흔든 좌표에서 읽어 경계를 불규칙하게 번지게 한다
        vec2 warp = (vec2(fbm(q * 0.22), fbm(q * 0.22 + 17.0)) - 0.5) * cell_uv * 1.3;
        vec4 cell = texture(cell_tex, (q + map_half) / (map_half * 2.0) + warp);
        float detail = cell.a * COLOR.a;
        c = mix(COLOR.rgb, cell.rgb, COLOR.a);
        c = mix(c, c * vec3(1.15, 1.08, 0.72), smoothstep(0.45, 0.75, m) * detail);   // 마른 풀 기운
        c = mix(c, dirt_col, smoothstep(0.66, 0.82, d) * detail * 0.5);
        // 비탈은 바위, 아주 가파르면 어두운 바위
        float rock = clamp((0.78 - n.y) * 3.0, 0.0, 0.9);
        c = mix(c, mix(rock_col, rock_dark, step(n.y, 0.5)), rock);
        c *= 0.86 + 0.24 * m + 0.08 * (s - 0.5);
    }
    // 햇빛 음영 (빛은 북서쪽 위에서): 높낮이가 이것으로 보인다
    c *= 0.6 + 0.52 * max(dot(n, normalize(vec3(-0.45, 0.8, -0.4))), 0.0);
    float f = texture(fog, (world_pos.xz + map_half) / (map_half * 2.0)).r;   // 0 미탐색, 0.5 탐색됨, 1 보임
    vec3 explored = vec3(dot(c, vec3(0.3, 0.59, 0.11)) * 0.55);
    vec3 dark = mix(vec3(0.0), explored, clamp(f * 2.0, 0.0, 1.0));
    ALBEDO = mix(dark, c, clamp(f * 2.0 - 1.0, 0.0, 1.0));
}";

    private ShaderMaterial _material = null!;
    private Image _fogImage = null!;
    private ImageTexture _fogTexture = null!;
    private byte[] _fogBytes = Array.Empty<byte>();

    /// <summary>시야 격자를 안개 텍스처로 올린다 (0 미탐색 → 0, 1 탐색됨 → 128, 2 보임 → 255).</summary>
    public void UpdateFog(ReadOnlySpan<byte> states)
    {
        if (_fogBytes.Length != states.Length) _fogBytes = new byte[states.Length];
        for (int i = 0; i < states.Length; i++) _fogBytes[i] = states[i] switch { 0 => 0, 1 => 128, _ => 255 };
        _fogImage.SetData(_map.Width, _map.Height, false, Image.Format.L8, _fogBytes);
        _fogTexture.Update(_fogImage);
    }

    /// <summary>
    /// 지면 좌표의 화면 높이. 메시와 똑같이 칸을 중심-모서리 삼각형 4개로 나눠 보간하므로 유닛이 지면에 붙는다.
    /// </summary>
    public float HeightAt(NVec2 p)
    {
        int w = _map.Width, h = _map.Height;
        float gx = (p.X + _map.HalfWidth) / _map.CellSize, gz = (p.Y + _map.HalfHeight) / _map.CellSize;
        int x = Math.Clamp((int)MathF.Floor(gx), 0, w - 1), z = Math.Clamp((int)MathF.Floor(gz), 0, h - 1);
        float fx = Math.Clamp(gx - x, 0f, 1f), fz = Math.Clamp(gz - z, 0f, 1f);
        float center = _center[z * w + x];
        float a = Corner(x, z), b = Corner(x + 1, z), d = Corner(x + 1, z + 1), e = Corner(x, z + 1);

        // 어느 변 쪽 삼각형인지: s = 중심 쪽 가중치 (중심 1, 변 0), along = 변을 따라간 위치
        float u = fx - 0.5f, v = fz - 0.5f, s, along, p0, p1;
        if (MathF.Abs(u) >= MathF.Abs(v))
        {
            if (u >= 0) { s = 2f * (1f - fx); along = fz; p0 = b; p1 = d; }
            else { s = 2f * fx; along = fz; p0 = a; p1 = e; }
        }
        else
        {
            if (v >= 0) { s = 2f * (1f - fz); along = fx; p0 = e; p1 = d; }
            else { s = 2f * fz; along = fx; p0 = a; p1 = b; }
        }
        if (s >= 0.9999f) return center;
        float t = Math.Clamp((along - 0.5f * s) / (1f - s), 0f, 1f);
        return s * center + (1f - s) * (p0 + (p1 - p0) * t);
    }

    /// <summary>3D 좌표 (x, z) 위치의 화면 높이.</summary>
    public float HeightAt(Vector3 p) => HeightAt(new NVec2(p.X, p.Z));

    private float Corner(int cx, int cz) => _corner[cz * (_map.Width + 1) + cx];

    /// <summary>칸 하나 = 한 픽셀 색 텍스처 (sRGB 색, 알파 = 얼룩 세기).</summary>
    private ImageTexture BuildCellTexture()
    {
        var img = Image.CreateEmpty(_map.Width, _map.Height, false, Image.Format.Rgba8);
        for (int y = 0; y < _map.Height; y++)
            for (int x = 0; x < _map.Width; x++)
                img.SetPixel(x, y, ColorOf(_map, x, y) with { A = DetailOf(_map, x, y) });
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>칸 중심·모서리 높이와 색을 미리 계산한다.</summary>
    private void BuildHeights()
    {
        int w = _map.Width, h = _map.Height;
        _center = new float[w * h];
        _cellColor = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                _center[y * w + x] = HeightOf(_map, x, y);
                // 정점 색은 선형 색으로 넣어야 화면에 지정한 sRGB 색 그대로 나온다 (그대로 넣으면 하얗게 바랜다)
                _cellColor[y * w + x] = ColorOf(_map, x, y).SrgbToLinear();
            }

        _corner = new float[(w + 1) * (h + 1)];
        _cornerColor = new Color[(w + 1) * (h + 1)];
        for (int cy = 0; cy <= h; cy++)
            for (int cx = 0; cx <= w; cx++)
            {
                float sum = 0, r = 0, g = 0, b = 0, a = 0;
                int n = 0;
                for (int y = cy - 1; y <= cy; y++)
                    for (int x = cx - 1; x <= cx; x++)
                    {
                        if (!_map.InBounds(x, y)) continue;
                        int i = y * w + x;
                        sum += _center[i];
                        r += _cellColor[i].R; g += _cellColor[i].G; b += _cellColor[i].B; a += _cellColor[i].A;
                        n++;
                    }
                _corner[cy * (w + 1) + cx] = sum / n;
                _cornerColor[cy * (w + 1) + cx] = new Color(r / n, g / n, b / n, a / n);
            }

        // 칸 중심을 주변 모서리 쪽으로 절반 끌어내려 칸마다 생기는 마름모 굴곡을 줄인다 (화면 표현만, 게임 규칙의 높이는 그대로)
        var smoothed = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float around = (Corner(x, y) + Corner(x + 1, y) + Corner(x, y + 1) + Corner(x + 1, y + 1)) * 0.25f;
                smoothed[y * w + x] = (_center[y * w + x] + around) * 0.5f;
            }
        _center = smoothed;
    }

    /// <summary>32×32칸씩 조각 메시를 만들어 자식으로 붙인다 (화면 밖 조각은 Godot 가 그리지 않는다).</summary>
    private void BuildChunks()
    {
        int w = _map.Width, h = _map.Height;
        float cs = _map.CellSize;
        var skirt = new Color("#7a6448").SrgbToLinear() with { A = 0f };

        for (int y0 = 0; y0 < h; y0 += ChunkCells)
        {
            for (int x0 = 0; x0 < w; x0 += ChunkCells)
            {
                int cw = Math.Min(ChunkCells, w - x0), ch = Math.Min(ChunkCells, h - y0);
                var verts = new List<Vector3>((cw + 1) * (ch + 1) + cw * ch);
                var colors = new List<Color>(verts.Capacity);
                var indices = new List<int>(cw * ch * 12);

                // 모서리 꼭짓점 → 중심 꼭짓점 순서
                for (int cy = 0; cy <= ch; cy++)
                    for (int cx = 0; cx <= cw; cx++)
                    {
                        int gx = x0 + cx, gy = y0 + cy;
                        verts.Add(new Vector3(gx * cs - _map.HalfWidth, Corner(gx, gy), gy * cs - _map.HalfHeight));
                        colors.Add(_cornerColor[gy * (w + 1) + gx]);
                    }
                int centerBase = verts.Count;
                for (int cy = 0; cy < ch; cy++)
                    for (int cx = 0; cx < cw; cx++)
                    {
                        int gx = x0 + cx, gy = y0 + cy;
                        verts.Add(new Vector3((gx + 0.5f) * cs - _map.HalfWidth, _center[gy * w + gx], (gy + 0.5f) * cs - _map.HalfHeight));
                        colors.Add(_cellColor[gy * w + gx]);
                    }

                // 칸마다 중심을 꼭짓점으로 하는 삼각형 4개
                for (int cy = 0; cy < ch; cy++)
                    for (int cx = 0; cx < cw; cx++)
                    {
                        int a = cy * (cw + 1) + cx, b = a + 1, e = a + cw + 1, d = e + 1;
                        int c = centerBase + cy * cw + cx;
                        indices.AddRange(new[] { c, a, b, c, b, d, c, d, e, c, e, a });
                    }

                // 맵 가장자리 단면
                if (y0 == 0) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, indices, x0 + cx, 0, x0 + cx + 1, 0, skirt);
                if (y0 + ch == h) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, indices, x0 + cx, h, x0 + cx + 1, h, skirt);
                if (x0 == 0) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, indices, 0, y0 + cy, 0, y0 + cy + 1, skirt);
                if (x0 + cw == w) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, indices, w, y0 + cy, w, y0 + cy + 1, skirt);

                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
                arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                AddChild(new MeshInstance3D
                {
                    Name = $"Chunk_{x0 / ChunkCells}_{y0 / ChunkCells}",
                    Mesh = mesh,
                    MaterialOverride = _material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }
        }
    }

    /// <summary>모서리 (ax,ay)-(bx,by) 사이 가장자리 단면을 바닥까지 내린다.</summary>
    private void AddSkirt(List<Vector3> verts, List<Color> colors, List<int> indices, int ax, int ay, int bx, int by, Color color)
    {
        float cs = _map.CellSize;
        var pa = new Vector3(ax * cs - _map.HalfWidth, Corner(ax, ay), ay * cs - _map.HalfHeight);
        var pb = new Vector3(bx * cs - _map.HalfWidth, Corner(bx, by), by * cs - _map.HalfHeight);
        int i = verts.Count;
        verts.Add(pa); verts.Add(pb); verts.Add(new Vector3(pb.X, EdgeBottom, pb.Z)); verts.Add(new Vector3(pa.X, EdgeBottom, pa.Z));
        for (int k = 0; k < 4; k++) colors.Add(color);
        indices.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
    }
}
