using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 회화풍 지형 메시 (Godot 보관본 TerrainView 를 옮김).
    /// 32×32칸 조각마다 메시 하나 (화면 밖 조각은 Unity 가 그리지 않는다). 칸마다 중심 꼭짓점을 둔 삼각형 4개,
    /// 모서리 높이는 이웃 칸 평균, 정점 법선은 모서리 높이 중앙 차분. 색·잡음·길·안개는 셰이더(PJ1/Terrain)가 그린다.
    /// </summary>
    public sealed class TerrainRenderer : MonoBehaviour
    {
        private const int ChunkCells = 32;
        private const float EdgeBottom = -3f;
        private const int RoadTexScale = 4;

        /// <summary>산 1단계당 화면 높이 (m). 5단계 = 6m.</summary>
        public const float MountainStepHeight = 1.2f;
        /// <summary>절벽 높이 (m).</summary>
        public const float CliffHeight = 7f;

        // 색 (sRGB). 문자열 해석은 느리므로 한 번만 만든다
        private static readonly Color[] MountainColors = { Hex(0x8fa953), Hex(0xa7a35e), Hex(0xb08f62), Hex(0x9c8a74), Hex(0xbdb3a3) };
        private static readonly Color FieldColor = Hex(0x7fa84e), DirtRoadColor = Hex(0xb39a68), PavedColor = Hex(0xb5b0a6),
            ForestColor = Hex(0x56803a), CliffColor = Hex(0x8f8475), ValleyColor = Hex(0x6f9a46), CanyonColor = Hex(0xb08f62),
            DirtColor = Hex(0xa88f5f), RockColor = Hex(0x8f8475), RockDarkColor = Hex(0x6e6458), SkirtColor = Hex(0x7a6448);

        public TerrainData Map { get; private set; }

        /// <summary>모서리 높이 ((W+1)×(H+1)). 유닛·나무 높이 계산용으로 Job 에서도 읽는다.</summary>
        public NativeArray<float> CornerHeights => _corner;

        private NativeArray<float> _corner;
        private float[] _center = Array.Empty<float>();
        private Color[] _cellColor = Array.Empty<Color>(), _cornerColor = Array.Empty<Color>();
        private Vector3[] _cornerNormal = Array.Empty<Vector3>();
        private Material _material;
        private Texture2D _fogTexture;

        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        public static Color ColorOf(CellType type) => type switch
        {
            CellType.Field => FieldColor,
            CellType.DirtRoad => DirtRoadColor,
            CellType.PavedRoad => PavedColor,
            CellType.Forest => ForestColor,
            CellType.Mountain => MountainColors[0],
            CellType.Cliff => CliffColor,
            CellType.Valley => ValleyColor,
            CellType.Canyon => CanyonColor,
            _ => Color.magenta,
        };

        public static Color ColorOf(TerrainData map, int x, int y)
            => map[x, y] == CellType.Mountain ? MountainColors[math.clamp(map.MountainLevelAt(x, y), 1, 5) - 1] : ColorOf(map[x, y]);

        public static float HeightOf(TerrainData map, int x, int y) => map[x, y] switch
        {
            CellType.Mountain => map.MountainLevelAt(x, y) * MountainStepHeight,
            CellType.Cliff => CliffHeight,
            CellType.Valley => -1.2f,
            CellType.Canyon => -1.2f,
            _ => 0f,
        };

        /// <summary>칸 종류별 얼룩 세기 (칸 텍스처 알파). 풀밭일수록 얼룩·흙 자국이 많다.</summary>
        private static float DetailOf(TerrainData map, int x, int y) => map[x, y] switch
        {
            CellType.Field => 1f,
            CellType.Valley => 1f,
            CellType.Forest => 0.4f,
            CellType.Mountain => map.MountainLevelAt(x, y) <= 2 ? 0.6f : 0.3f,
            CellType.Canyon => 0.3f,
            _ => 0f,
        };

        private static bool IsRoad(CellType t) => t is CellType.DirtRoad or CellType.PavedRoad;

        public void Build(TerrainData map)
        {
            Map = map;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildHeights();
            long tHeights = sw.ElapsedMilliseconds;

            var shader = Resources.Load<Shader>("PJ1/Terrain");
            _material = new Material(shader) { name = "PJ1 Terrain" };
            _material.SetTexture("_CellTex", BuildCellTexture());
            _material.SetTexture("_RoadTex", BuildRoadTexture());
            _material.SetTexture("_GrassTex", Resources.Load<Texture2D>("PJ1/terrain_grass"));
            _material.SetTexture("_DetailTex", Resources.Load<Texture2D>("PJ1/terrain_detail"));
            _material.SetVector("_CellUV", new Vector4(1f / map.Width, 1f / map.Height));
            _material.SetColor("_DirtCol", DirtColor.linear);
            _material.SetColor("_RockCol", RockColor.linear);
            _material.SetColor("_RockDark", RockDarkColor.linear);
            _material.SetColor("_DirtRoadCol", DirtRoadColor.linear);
            _material.SetColor("_PavedCol", PavedColor.linear);

            // 전장의 안개 (전역): 지금은 모두 보임. 시야 규칙이 옮겨지면 UpdateFog 로 채운다
            _fogTexture = new Texture2D(map.Width, map.Height, TextureFormat.R8, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Fog" };
            var fog = new byte[map.Width * map.Height];
            Array.Fill(fog, (byte)255);
            _fogTexture.SetPixelData(fog, 0);
            _fogTexture.Apply(false);
            Shader.SetGlobalTexture("_PJ1FogTex", _fogTexture);
            Shader.SetGlobalVector("_PJ1MapHalf", new Vector4(map.HalfWidth, map.HalfHeight));
            long tTex = sw.ElapsedMilliseconds;

            BuildChunks();
            Debug.Log($"[지형] {map.Width}×{map.Height}칸: 높이·법선 {tHeights}ms, 텍스처 {tTex - tHeights}ms, 메시 {sw.ElapsedMilliseconds - tTex}ms");
        }

        /// <summary>시야 격자를 안개 텍스처로 올린다 (0 미탐색 → 0, 1 탐색됨 → 128, 2 보임 → 255).</summary>
        public void UpdateFog(NativeArray<byte> states)
        {
            var data = _fogTexture.GetPixelData<byte>(0);
            for (int i = 0; i < data.Length; i++) data[i] = states[i] switch { 0 => (byte)0, 1 => (byte)128, _ => (byte)255 };
            _fogTexture.Apply(false);
        }

        /// <summary>지면 (x, z) 의 화면 높이 (모서리 높이 쌍선형 보간). Job 에서도 쓸 수 있게 정적 함수.</summary>
        public static float HeightAt(NativeArray<float> corner, int width, int height, float cellSize, float2 p)
        {
            float fx = (p.x + width * cellSize * 0.5f) / cellSize, fz = (p.y + height * cellSize * 0.5f) / cellSize;
            fx = math.clamp(fx, 0, width - 0.001f); fz = math.clamp(fz, 0, height - 0.001f);
            int x = (int)fx, z = (int)fz;
            float tx = fx - x, tz = fz - z;
            int w1 = width + 1;
            float a = corner[z * w1 + x], b = corner[z * w1 + x + 1], c = corner[(z + 1) * w1 + x], d = corner[(z + 1) * w1 + x + 1];
            return math.lerp(math.lerp(a, b, tx), math.lerp(c, d, tx), tz);
        }

        public float HeightAt(float2 p) => HeightAt(_corner, Map.Width, Map.Height, Map.CellSize, p);

        private void OnDestroy()
        {
            if (_corner.IsCreated) _corner.Dispose();
        }

        private float Corner(int cx, int cz) => _corner[cz * (Map.Width + 1) + cx];

        private void BuildHeights()
        {
            int w = Map.Width, h = Map.Height;
            _center = new float[w * h];
            _cellColor = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    _center[y * w + x] = HeightOf(Map, x, y);
                    _cellColor[y * w + x] = ColorOf(Map, x, y).linear;   // 정점 색은 선형으로 (안 하면 하얗게 바랜다)
                }

            if (_corner.IsCreated) _corner.Dispose();
            _corner = new NativeArray<float>((w + 1) * (h + 1), Allocator.Persistent);
            _cornerColor = new Color[(w + 1) * (h + 1)];
            for (int cy = 0; cy <= h; cy++)
                for (int cx = 0; cx <= w; cx++)
                {
                    float sum = 0, r = 0, g = 0, b = 0;
                    int n = 0;
                    for (int y = cy - 1; y <= cy; y++)
                        for (int x = cx - 1; x <= cx; x++)
                        {
                            if (!Map.InBounds(x, y)) continue;
                            int i = y * w + x;
                            sum += _center[i];
                            r += _cellColor[i].r; g += _cellColor[i].g; b += _cellColor[i].b;
                            n++;
                        }
                    _corner[cy * (w + 1) + cx] = sum / n;
                    _cornerColor[cy * (w + 1) + cx] = new Color(r / n, g / n, b / n, 1f);
                }

            // 칸 중심을 주변 모서리 쪽으로 절반 끌어내려 칸마다 생기는 마름모 굴곡을 줄인다 (화면 표현만)
            var smoothed = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float around = (Corner(x, y) + Corner(x + 1, y) + Corner(x, y + 1) + Corner(x + 1, y + 1)) * 0.25f;
                    smoothed[y * w + x] = (_center[y * w + x] + around) * 0.5f;
                }
            _center = smoothed;

            _cornerNormal = new Vector3[(w + 1) * (h + 1)];
            float cs = Map.CellSize;
            for (int cz = 0; cz <= h; cz++)
                for (int cx = 0; cx <= w; cx++)
                {
                    int x0 = Math.Max(cx - 1, 0), x1 = Math.Min(cx + 1, w), z0 = Math.Max(cz - 1, 0), z1 = Math.Min(cz + 1, h);
                    float dx = (Corner(x1, cz) - Corner(x0, cz)) / ((x1 - x0) * cs);
                    float dz = (Corner(cx, z1) - Corner(cx, z0)) / ((z1 - z0) * cs);
                    _cornerNormal[cz * (w + 1) + cx] = new Vector3(-dx, 1f, -dz).normalized;
                }
        }

        /// <summary>칸 하나 = 한 픽셀 색 텍스처 (sRGB 색, 알파 = 얼룩 세기). 길 칸은 주변 땅 색 (길은 길 텍스처가 따로 그린다).</summary>
        private Texture2D BuildCellTexture()
        {
            int w = Map.Width, h = Map.Height;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color c;
                    if (!IsRoad(Map[x, y])) c = WithAlpha(ColorOf(Map, x, y), DetailOf(Map, x, y));
                    else
                    {
                        float r = 0, g = 0, b = 0, a = 0; int n = 0;
                        for (int yy = y - 1; yy <= y + 1; yy++)
                            for (int xx = x - 1; xx <= x + 1; xx++)
                            {
                                if (!Map.InBounds(xx, yy) || IsRoad(Map[xx, yy])) continue;
                                var cc = ColorOf(Map, xx, yy);
                                r += cc.r; g += cc.g; b += cc.b; a += DetailOf(Map, xx, yy); n++;
                            }
                        c = n == 0 ? FieldColor : new Color(r / n, g / n, b / n, a / n);
                    }
                    px[y * w + x] = c;
                }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Cell Colors" };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>길 표시 텍스처 (R = 길, G = 포장길). 칸 단위 계단을 4배 해상도에서 흐려 두고 셰이더가 문턱으로 잘라 곡선으로 만든다.</summary>
        private Texture2D BuildRoadTexture()
        {
            int s = RoadTexScale, w = Map.Width * s, h = Map.Height * s;
            var road = new float[w * h];
            var paved = new byte[w * h];
            for (int cy = 0; cy < Map.Height; cy++)
                for (int cx = 0; cx < Map.Width; cx++)
                {
                    var t = Map[cx, cy];
                    if (!IsRoad(t)) continue;
                    byte pv = t == CellType.PavedRoad ? (byte)255 : (byte)0;
                    for (int y = cy * s; y < cy * s + s; y++)
                        for (int x = cx * s; x < cx * s + s; x++) { road[y * w + x] = 1f; paved[y * w + x] = pv; }
                }
            var tmp = new float[w * h];
            BoxBlur(road, tmp, w, h, 3);
            BoxBlur(road, tmp, w, h, 3);
            var bytes = new byte[w * h * 2];
            for (int i = 0; i < w * h; i++)
            {
                bytes[i * 2] = (byte)(Math.Min(road[i], 1f) * 255f + 0.5f);
                bytes[i * 2 + 1] = paved[i];   // 포장길 채널은 길 색만 정하므로 흐리지 않는다
            }
            var tex = new Texture2D(w, h, TextureFormat.RG16, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Roads" };
            tex.SetPixelData(bytes, 0);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>가로·세로 상자 흐림. 세로는 열 단위로 걸으면 메모리를 건너뛰어 느리므로 행 단위로 열별 누적합을 민다.</summary>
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
            var colSum = new float[w];
            int cnt = 0;
            for (int y = 0; y <= Math.Min(r, h - 1); y++) { AddRow(colSum, tmp, y * w, w, 1f); cnt++; }
            for (int y = 0; y < h; y++)
            {
                int row = y * w; float inv = 1f / cnt;
                for (int x = 0; x < w; x++) v[row + x] = colSum[x] * inv;
                int add = y + r + 1, rem = y - r;
                if (add < h) { AddRow(colSum, tmp, add * w, w, 1f); cnt++; }
                if (rem >= 0) { AddRow(colSum, tmp, rem * w, w, -1f); cnt--; }
            }
        }

        private static void AddRow(float[] sum, float[] src, int row, int w, float sign)
        {
            for (int x = 0; x < w; x++) sum[x] += src[row + x] * sign;
        }

        private void BuildChunks()
        {
            int w = Map.Width, h = Map.Height;
            var skirt = WithAlpha(SkirtColor.linear, 0f);
            for (int y0 = 0; y0 < h; y0 += ChunkCells)
                for (int x0 = 0; x0 < w; x0 += ChunkCells)
                {
                    var mesh = BuildChunkMesh(x0, y0, skirt);
                    var go = new GameObject($"Chunk_{x0 / ChunkCells}_{y0 / ChunkCells}");
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = _material;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
        }

        private Mesh BuildChunkMesh(int x0, int y0, Color skirt)
        {
            int w = Map.Width, h = Map.Height;
            float cs = Map.CellSize;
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
                    verts.Add(new Vector3(gx * cs - Map.HalfWidth, Corner(gx, gy), gy * cs - Map.HalfHeight));
                    colors.Add(_cornerColor[gy * (w + 1) + gx]);
                    normals.Add(_cornerNormal[gy * (w + 1) + gx]);
                }
            int centerBase = verts.Count;
            for (int cy = 0; cy < ch; cy++)
                for (int cx = 0; cx < cw; cx++)
                {
                    int gx = x0 + cx, gy = y0 + cy;
                    verts.Add(new Vector3((gx + 0.5f) * cs - Map.HalfWidth, _center[gy * w + gx], (gy + 0.5f) * cs - Map.HalfHeight));
                    colors.Add(_cellColor[gy * w + gx]);
                    int k = gy * (w + 1) + gx;
                    normals.Add((_cornerNormal[k] + _cornerNormal[k + 1] + _cornerNormal[k + w + 1] + _cornerNormal[k + w + 2]).normalized);
                }

            // 칸마다 중심을 꼭짓점으로 하는 삼각형 4개 (Unity 는 시계 방향이 앞면이지만 양면으로 그린다)
            for (int cy = 0; cy < ch; cy++)
                for (int cx = 0; cx < cw; cx++)
                {
                    int a = cy * (cw + 1) + cx, b = a + 1, e = a + cw + 1, d = e + 1;
                    int c = centerBase + cy * cw + cx;
                    indices.Add(c); indices.Add(b); indices.Add(a); indices.Add(c); indices.Add(d); indices.Add(b);
                    indices.Add(c); indices.Add(e); indices.Add(d); indices.Add(c); indices.Add(a); indices.Add(e);
                }

            // 맵 가장자리 단면
            if (y0 == 0) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, normals, indices, x0 + cx, 0, x0 + cx + 1, 0, skirt);
            if (y0 + ch == h) for (int cx = 0; cx < cw; cx++) AddSkirt(verts, colors, normals, indices, x0 + cx, h, x0 + cx + 1, h, skirt);
            if (x0 == 0) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, normals, indices, 0, y0 + cy, 0, y0 + cy + 1, skirt);
            if (x0 + cw == w) for (int cy = 0; cy < ch; cy++) AddSkirt(verts, colors, normals, indices, w, y0 + cy, w, y0 + cy + 1, skirt);

            var mesh = new Mesh { name = $"Terrain_{x0}_{y0}" };
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetNormals(normals);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        private void AddSkirt(List<Vector3> verts, List<Color> colors, List<Vector3> normals, List<int> indices, int ax, int ay, int bx, int by, Color color)
        {
            float cs = Map.CellSize;
            var pa = new Vector3(ax * cs - Map.HalfWidth, Corner(ax, ay), ay * cs - Map.HalfHeight);
            var pb = new Vector3(bx * cs - Map.HalfWidth, Corner(bx, by), by * cs - Map.HalfHeight);
            int i = verts.Count;
            verts.Add(pa); verts.Add(pb); verts.Add(new Vector3(pb.x, EdgeBottom, pb.z)); verts.Add(new Vector3(pa.x, EdgeBottom, pa.z));
            for (int k = 0; k < 4; k++) { colors.Add(color); normals.Add(Vector3.right); }   // 수평 법선 → 셰이더가 각진 면으로 판정
            indices.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
    }
}
