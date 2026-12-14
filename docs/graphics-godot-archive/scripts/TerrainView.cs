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
    private Vector3[] _cornerNormal = Array.Empty<Vector3>();   // 모서리 꼭짓점 부드러운 법선 ((W+1)×(H+1))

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

    // 색 문자열 해석은 느리므로 한 번만 (칸마다 부르면 지형 생성이 수십 ms 늘어난다)
    private static readonly Color FieldColor = new("#7fa84e"), DirtRoadColor = new("#b39a68"), PavedColor = new("#b5b0a6"),
        ForestColor = new("#56803a"), CliffColor = new("#8f8475"), ValleyColor = new("#6f9a46"), CanyonColor = new("#b08f62");

    public static Color ColorOf(TerrainType type) => type switch
    {
        TerrainType.Field => FieldColor,
        TerrainType.DirtRoad => DirtRoadColor,
        TerrainType.PavedRoad => PavedColor,
        TerrainType.Forest => ForestColor,
        TerrainType.Mountain => MountainColors[0],
        TerrainType.Cliff => CliffColor,
        TerrainType.Valley => ValleyColor,
        TerrainType.Canyon => CanyonColor,
        _ => Colors.Magenta,
    };

    public void Init(TerrainMap map)
    {
        _map = map;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double Lap() { double t = sw.Elapsed.TotalMilliseconds; sw.Restart(); return t; }
        BuildHeights();
        double tHeights = Lap();
        // 조명 없이 지정한 색 그대로. 전장의 안개: 미탐색 검정, 탐색됨 회색 음영, 보임 원래 색 (fog 텍스처 한 칸 = 지형 한 칸)
        _fogImage = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.L8);
        _fogImage.Fill(Colors.White);
        _fogTexture = ImageTexture.CreateFromImage(_fogImage);
        _material = new ShaderMaterial { Shader = new Shader { Code = FogShader } };
        _material.SetShaderParameter("fog", _fogTexture);
        _material.SetShaderParameter("map_half", new Vector2(map.HalfWidth, map.HalfHeight));
        double tSetup = Lap();
        _material.SetShaderParameter("cell_tex", BuildCellTexture());
        double tCell = Lap();
        _material.SetShaderParameter("plain", System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--plain-terrain") >= 0);
        _material.SetShaderParameter("cell_uv", new Vector2(1f / map.Width, 1f / map.Height));
        _material.SetShaderParameter("dirt_col", DirtColor.SrgbToLinear());
        _material.SetShaderParameter("rock_col", RockColor.SrgbToLinear());
        _material.SetShaderParameter("rock_dark", RockDarkColor.SrgbToLinear());
        Lap();
        _material.SetShaderParameter("road_tex", BuildRoadTexture());
        _material.SetShaderParameter("grass_tex", LoadTexture("res://textures/terrain_grass.png"));
        _material.SetShaderParameter("detail_tex", LoadTexture("res://textures/terrain_detail.png"));
        double tRoad = Lap();
        _material.SetShaderParameter("dirt_road_col", ColorOf(TerrainType.DirtRoad).SrgbToLinear());
        _material.SetShaderParameter("paved_col", ColorOf(TerrainType.PavedRoad).SrgbToLinear());
        Mesh = null;
        BuildChunks();
        double tChunks = Lap();

        var forest = new ForestView { Name = "Forest" };
        AddChild(forest);
        forest.Init(map, this, _fogTexture);
        // 구간별 시간 (지형 생성이 느려졌을 때 원인 찾기용)
        GD.Print($"[지형] 높이·법선 {tHeights:F0}ms, 셰이더 준비 {tSetup:F0}ms, 칸 텍스처 {tCell:F0}ms, 길 텍스처 {tRoad:F0}ms, 메시 {tChunks:F0}ms(배열 {MeshDataMs:F0}ms), 숲 {Lap():F0}ms");
    }

    /// <summary>안개 텍스처(칸 하나 = 한 픽셀)를 부드럽게 읽는 셰이더 함수. 지형·숲이 함께 쓴다.
    /// 칸 경계의 톱니를 없애려고 잡음으로 좌표를 흔들고 십자 5점을 평균한다. fog·map_half 유니폼과 vnoise 가 필요하다.</summary>
    public const string SoftFogGlsl = @"
float soft_fog(vec2 p) {
    vec2 px = 1.0 / vec2(textureSize(fog, 0));
    vec2 uv = (p + map_half) / (map_half * 2.0)
        + (vec2(vnoise(p * 0.3), vnoise(p * 0.3 + 19.0)) - 0.5) * px * 1.6;   // 경계를 불규칙한 곡선으로
    vec2 dx = vec2(px.x * 0.9, 0.0), dy = vec2(0.0, px.y * 0.9);
    return texture(fog, uv).r * 0.4
        + (texture(fog, uv + dx).r + texture(fog, uv - dx).r + texture(fog, uv + dy).r + texture(fog, uv - dy).r) * 0.15;
}
";

    /// <summary>값 잡음 (지형·숲 셰이더 공용).</summary>
    public const string NoiseGlsl = @"
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
";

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
uniform sampler2D road_tex : filter_linear, repeat_disable;   // R = 길, G = 포장길
uniform vec3 dirt_road_col;
uniform vec3 paved_col;
uniform sampler2D grass_tex : filter_linear_mipmap, repeat_enable;    // 풀 무늬 (RGB, 0.5 = 변화 없음)
uniform sampler2D detail_tex : filter_linear_mipmap, repeat_enable;   // R = 흙 무늬, G = 포장돌 무늬 (0.5 = 변화 없음)
uniform bool plain = false;   // 성능 비교용 (--plain-terrain): 잡음·텍스처 없이 정점 색만
varying vec3 world_pos;
varying vec3 world_nrm;
" + NoiseGlsl + SoftFogGlsl + @"
float fbm(vec2 p) { return vnoise(p) * 0.6 + vnoise(p * 2.1 + 5.0) * 0.3 + vnoise(p * 4.3 + 11.0) * 0.1; }
void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    world_nrm = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
}
void fragment() {
    vec3 fn = normalize(cross(dFdx(world_pos), dFdy(world_pos)));
    if (fn.y < 0.0) fn = -fn;
    // 완만한 언덕은 정점 법선으로 부드럽게, 절벽처럼 가파른 곳만 각진 면 그대로
    vec3 n = normalize(mix(normalize(world_nrm), fn, smoothstep(0.7, 0.45, fn.y)));
    vec2 q = world_pos.xz;
    vec3 c;
    if (plain) {
        c = COLOR.rgb;   // 성능 비교용: 잡음·텍스처 없이
    } else {
        float m = fbm(q * 0.3);                    // 풀빛 얼룩
        float d = fbm(q * 0.09 + vec2(7.0, 3.0));  // 흙 자국
        vec3 grass = texture(grass_tex, q / 20.0).rgb * 2.0;     // 20m 마다 반복 (기본 줌에서도 붓질 덩어리가 보이게)
        float dirt_t = texture(detail_tex, q / 12.0).r * 2.0;    // 12m 마다 반복
        // 칸 색: 잡음으로 흔든 좌표에서 읽어 경계를 불규칙하게 번지게 한다
        vec2 warp = (vec2(fbm(q * 0.22), fbm(q * 0.22 + 17.0)) - 0.5) * cell_uv * 1.3;
        vec4 cell = texture(cell_tex, (q + map_half) / (map_half * 2.0) + warp);
        float detail = cell.a * COLOR.a;
        c = mix(COLOR.rgb, cell.rgb, COLOR.a);
        c = mix(c, c * vec3(1.15, 1.08, 0.72), smoothstep(0.45, 0.75, m) * detail);   // 마른 풀 기운
        c *= mix(vec3(1.0), grass, 1.0 * detail);      // 풀밭 붓질 무늬 (풀 많은 칸일수록 세게)
        c = mix(c, dirt_col * mix(1.0, dirt_t, 0.6), smoothstep(0.66, 0.82, d) * detail * 0.5);
        // 비탈은 바위, 아주 가파르면 어두운 바위
        float rock = clamp((0.78 - n.y) * 3.0, 0.0, 0.9);
        c = mix(c, mix(rock_col, rock_dark, step(n.y, 0.5)) * mix(1.0, dirt_t, 0.5), rock);   // 바위는 흙 갈라짐 무늬를 빌려 쓴다
        c *= 0.86 + 0.24 * m;
        // 길: 칸 단위 계단 대신 부드럽게 보간한 길 표시를 잡음 섞인 문턱으로 잘라 가장자리를 둥글게
        vec2 ruv = (q + map_half) / (map_half * 2.0) + warp * 0.35;
        vec2 road = texture(road_tex, ruv).rg;
        float edge = road.r + (vnoise(q * 1.7) - 0.5) * 0.16;
        float on_road = smoothstep(0.36, 0.46, edge);
        vec3 rc = mix(dirt_road_col, paved_col, road.g);
        float pave_t = texture(detail_tex, q / 4.0).g * 2.0;      // 포장돌은 4m 마다
        rc *= (0.9 + 0.12 * m) * mix(1.0, mix(dirt_t, pave_t, road.g), 0.7);
        c = mix(c, rc, on_road);
        c *= 1.0 - 0.12 * (smoothstep(0.24, 0.36, edge) - on_road);   // 길 가장자리 얕은 그늘
    }
    // 햇빛 음영 (빛은 북서쪽 위에서): 높낮이가 이것으로 보인다
    c *= 0.6 + 0.52 * max(dot(n, normalize(vec3(-0.45, 0.8, -0.4))), 0.0);
    float f = soft_fog(world_pos.xz);   // 0 미탐색, 0.5 탐색됨, 1 보임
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
        var bytes = new byte[_map.Width * _map.Height * 4];
        void Put(int x, int y, Color c)
        {
            int i = (y * _map.Width + x) * 4;
            bytes[i] = (byte)(c.R * 255f + 0.5f); bytes[i + 1] = (byte)(c.G * 255f + 0.5f);
            bytes[i + 2] = (byte)(c.B * 255f + 0.5f); bytes[i + 3] = (byte)(c.A * 255f + 0.5f);
        }
        for (int y = 0; y < _map.Height; y++)
            for (int x = 0; x < _map.Width; x++)
            {
                if (!IsRoad(_map[x, y])) { Put(x, y, ColorOf(_map, x, y) with { A = DetailOf(_map, x, y) }); continue; }
                // 길 칸 아래는 주변 길 아닌 칸의 평균 색 (없으면 들판)
                float r = 0, g = 0, b = 0, a = 0; int n = 0;
                for (int yy = y - 1; yy <= y + 1; yy++)
                    for (int xx = x - 1; xx <= x + 1; xx++)
                    {
                        if (!_map.InBounds(xx, yy) || IsRoad(_map[xx, yy])) continue;
                        var c = ColorOf(_map, xx, yy);
                        r += c.R; g += c.G; b += c.B; a += DetailOf(_map, xx, yy); n++;
                    }
                Put(x, y, n == 0 ? ColorOf(TerrainType.Field) : new Color(r / n, g / n, b / n, a / n));
            }
        return ImageTexture.CreateFromImage(Image.CreateFromData(_map.Width, _map.Height, false, Image.Format.Rgba8, bytes));
    }

    /// <summary>무늬 그림. 가져온 텍스처(VRAM 압축 + 밉맵, .import 설정)를 쓰고, 아직 가져오기 전이면 PNG 를 직접 읽는다.
    /// 시작할 때 한 번만 읽는다. 출처는 docs/asset-credits.md.</summary>
    private static Texture2D LoadTexture(string path)
    {
        if (ResourceLoader.Exists(path) && GD.Load<Texture2D>(path) is { } imported) return imported;
        var img = new Image();
        var bytes = Godot.FileAccess.GetFileAsBytes(path);
        if (bytes.Length == 0 || img.LoadPngFromBuffer(bytes) != Error.Ok)
        {
            GD.PushError($"[지형] 무늬 그림을 읽지 못함: {path}");
            img = Image.CreateEmpty(4, 4, false, Image.Format.Rgb8);
            img.Fill(new Color(0.5f, 0.5f, 0.5f));
        }
        else GD.Print($"[지형] 가져오기 전 그림을 직접 읽음 (에디터나 --import 로 한 번 가져오면 압축본을 씀): {path}");
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    private static bool IsRoad(TerrainType t) => t is TerrainType.DirtRoad or TerrainType.PavedRoad;

    /// <summary>길 표시 텍스처 배율 (칸 하나 = 4×4 픽셀).</summary>
    private const int RoadTexScale = 4;

    /// <summary>길 표시 텍스처 (R = 길, G = 포장길). 칸 단위 계단을 4배 해상도에서 흐려 두고,
    /// 셰이더가 문턱으로 잘라 가장자리를 둥근 곡선으로 만든다.</summary>
    private ImageTexture BuildRoadTexture()
    {
        int s = RoadTexScale, w = _map.Width * s, h = _map.Height * s;
        var road = new float[w * h];
        var paved = new float[w * h];
        for (int cy = 0; cy < _map.Height; cy++)
            for (int cx = 0; cx < _map.Width; cx++)
            {
                var t = _map[cx, cy];
                if (!IsRoad(t)) continue;
                float pv = t == TerrainType.PavedRoad ? 1f : 0f;
                for (int y = cy * s; y < cy * s + s; y++)
                    for (int x = cx * s; x < cx * s + s; x++) { road[y * w + x] = 1f; paved[y * w + x] = pv; }
            }
        var tmp = new float[w * h];
        for (int pass = 0; pass < 2; pass++)
        {
            BoxBlur(road, tmp, w, h, 3);   // 포장길 채널은 길 색만 정하므로 흐리지 않는다
        }
        var bytes = new byte[w * h * 2];
        for (int i = 0; i < w * h; i++)
        {
            bytes[i * 2] = (byte)(Math.Min(road[i], 1f) * 255f + 0.5f);
            bytes[i * 2 + 1] = (byte)(Math.Min(paved[i], 1f) * 255f + 0.5f);
        }
        return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rg8, bytes));
    }

    /// <summary>가로·세로 상자 흐림 (반지름 r 픽셀, 가장자리는 잘린 창 평균).</summary>
    private static void BoxBlur(float[] v, float[] tmp, int w, int h, int r)
    {
        for (int y = 0; y < h; y++)
        {
            int row = y * w; float sum = 0; int n = 0;
            for (int x = 0; x <= Math.Min(r, w - 1); x++) { sum += v[row + x]; n++; }
            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = sum / n;
                int add = x + r + 1, rem = x - r;
                if (add < w) { sum += v[row + add]; n++; }
                if (rem >= 0) { sum -= v[row + rem]; n--; }
            }
        }
        // 세로 흐림은 열 단위로 걸으면 메모리를 건너뛰어 느리므로, 행 단위로 열별 누적합을 밀어 간다
        var colSum = new float[w];
        int cnt = 0;
        for (int y = 0; y <= Math.Min(r, h - 1); y++) { AddRow(colSum, tmp, y * w, 0, w, 1f); cnt++; }
        for (int y = 0; y < h; y++)
        {
            int row = y * w; float inv = 1f / cnt;
            for (int x = 0; x < w; x++) v[row + x] = colSum[x] * inv;
            int add = y + r + 1, rem = y - r;
            if (add < h) { AddRow(colSum, tmp, add * w, 0, w, 1f); cnt++; }
            if (rem >= 0) { AddRow(colSum, tmp, rem * w, 0, w, -1f); cnt--; }
        }
    }

    private static void AddRow(float[] sum, float[] src, int row, int xs, int xe, float sign)
    {
        for (int x = xs; x < xe; x++) sum[x - xs] += src[row + x] * sign;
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

        _cornerNormal = new Vector3[(w + 1) * (h + 1)];
        for (int cy = 0; cy <= h; cy++)
            for (int cx = 0; cx <= w; cx++)
                _cornerNormal[cy * (w + 1) + cx] = CornerNormal(cx, cy);
    }

    /// <summary>32×32칸씩 조각 메시를 만들어 자식으로 붙인다 (화면 밖 조각은 Godot 가 그리지 않는다).</summary>
    private void BuildChunks()
    {
        int w = _map.Width, h = _map.Height;
        float cs = _map.CellSize;
        var skirt = new Color("#7a6448").SrgbToLinear() with { A = 0f };

        // 조각별 정점·색·법선·인덱스 배열은 Godot 객체를 쓰지 않으므로 여러 스레드로 나눠 만들고,
        // 메시·노드 생성만 메인 스레드에서 한다
        var origins = new List<(int x0, int y0)>();
        for (int y0 = 0; y0 < h; y0 += ChunkCells)
            for (int x0 = 0; x0 < w; x0 += ChunkCells)
                origins.Add((x0, y0));
        var data = new (Vector3[] v, Color[] c, Vector3[] n, int[] i)[origins.Count];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        System.Threading.Tasks.Parallel.For(0, origins.Count, k => data[k] = BuildChunkData(origins[k].x0, origins[k].y0, skirt));
        MeshDataMs = sw.Elapsed.TotalMilliseconds;

        for (int k = 0; k < origins.Count; k++)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = data[k].v;
            arrays[(int)Mesh.ArrayType.Color] = data[k].c;
            arrays[(int)Mesh.ArrayType.Normal] = data[k].n;
            arrays[(int)Mesh.ArrayType.Index] = data[k].i;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            AddChild(new MeshInstance3D
            {
                Name = $"Chunk_{origins[k].x0 / ChunkCells}_{origins[k].y0 / ChunkCells}",
                Mesh = mesh,
                MaterialOverride = _material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    /// <summary>메시 단계 중 배열 만들기에 쓴 시간 (나머지는 Godot 메시·노드 생성).</summary>
    private double MeshDataMs;

    /// <summary>(x0, y0) 에서 시작하는 32×32칸 조각의 메시 배열 (스레드 안전: 미리 계산한 배열만 읽는다).</summary>
    private (Vector3[] v, Color[] c, Vector3[] n, int[] i) BuildChunkData(int x0, int y0, Color skirt)
    {
        int w = _map.Width, h = _map.Height;
        float cs = _map.CellSize;
        int cw = Math.Min(ChunkCells, w - x0), ch = Math.Min(ChunkCells, h - y0);
        var verts = new List<Vector3>((cw + 1) * (ch + 1) + cw * ch);
        var colors = new List<Color>(verts.Capacity);
        var normals = new List<Vector3>(verts.Capacity);
        var indices = new List<int>(cw * ch * 12);

        // 모서리 꼭짓점 → 중심 꼭짓점 순서
        for (int cy = 0; cy <= ch; cy++)
            for (int cx = 0; cx <= cw; cx++)
            {
                int gx = x0 + cx, gy = y0 + cy;
                verts.Add(new Vector3(gx * cs - _map.HalfWidth, Corner(gx, gy), gy * cs - _map.HalfHeight));
                colors.Add(_cornerColor[gy * (w + 1) + gx]);
                normals.Add(_cornerNormal[gy * (w + 1) + gx]);
            }
        int centerBase = verts.Count;
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                int gx = x0 + cx, gy = y0 + cy;
                verts.Add(new Vector3((gx + 0.5f) * cs - _map.HalfWidth, _center[gy * w + gx], (gy + 0.5f) * cs - _map.HalfHeight));
                colors.Add(_cellColor[gy * w + gx]);
                int k = gy * (w + 1) + gx;
                normals.Add((_cornerNormal[k] + _cornerNormal[k + 1] + _cornerNormal[k + w + 1] + _cornerNormal[k + w + 2]).Normalized());
            }

        // 칸마다 중심을 꼭짓점으로 하는 삼각형 4개
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                int a = cy * (cw + 1) + cx, b = a + 1, e = a + cw + 1, d = e + 1;
                int c = centerBase + cy * cw + cx;
                indices.Add(c); indices.Add(a); indices.Add(b); indices.Add(c); indices.Add(b); indices.Add(d);
                indices.Add(c); indices.Add(d); indices.Add(e); indices.Add(c); indices.Add(e); indices.Add(a);
            }

        // 맵 가장자리 단면
        if (y0 == 0) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, indices, x0 + cx, 0, x0 + cx + 1, 0, skirt);
        if (y0 + ch == h) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, indices, x0 + cx, h, x0 + cx + 1, h, skirt);
        if (x0 == 0) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, indices, 0, y0 + cy, 0, y0 + cy + 1, skirt);
        if (x0 + cw == w) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, indices, w, y0 + cy, w, y0 + cy + 1, skirt);

        // 가장자리 단면은 법선 대신 셰이더의 각진 면 법선을 쓴다 (수평 법선 → 가파름으로 판정)
        while (normals.Count < verts.Count) normals.Add(Vector3.Right);
        return (verts.ToArray(), colors.ToArray(), normals.ToArray(), indices.ToArray());
    }

    /// <summary>모서리 꼭짓점의 부드러운 법선 (이웃 모서리 높이 중앙 차분).</summary>
    private Vector3 CornerNormal(int cx, int cz)
    {
        int w = _map.Width, h = _map.Height;
        int x0 = Math.Max(cx - 1, 0), x1 = Math.Min(cx + 1, w), z0 = Math.Max(cz - 1, 0), z1 = Math.Min(cz + 1, h);
        float cs = _map.CellSize;
        float dx = (Corner(x1, cz) - Corner(x0, cz)) / ((x1 - x0) * cs);
        float dz = (Corner(cx, z1) - Corner(cx, z0)) / ((z1 - z0) * cs);
        return new Vector3(-dx, 1f, -dz).Normalized();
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
