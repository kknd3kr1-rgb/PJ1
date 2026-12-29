using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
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

        /// <summary>산 1단계당 화면 높이 (m). 5단계 = 12.5m. 화면에서 높낮이가 그림자로 읽히게 과장 (1.2 → 2.5, graphics-rebuild.md R2). 규칙상 높이 단계는 시뮬레이션의 Elevation 이 정한다.</summary>
        public const float MountainStepHeight = 2.5f;
        /// <summary>절벽 화면 높이 (m). 7 → 14: 가장 높은 산(12.5m)보다 높게, 현실보다 과장해서라도 높낮이 차가 확실한 곳이 있게 (사용자 2026-12-21, graphics-rebuild.md R2).</summary>
        public const float CliffHeight = 14f;

        // 색 (sRGB, 그래픽 3단계: docs/graphics-redesign.md 4장 색표 — 라임 대신 올리브, 채도 0.45 이하, 흙길은 풀밭보다 밝게). 문자열 해석은 느리므로 한 번만 만든다
        private static readonly Color[] MountainColors = { Hex(0x758552), Hex(0x8a8558), Hex(0x8e7b5f), Hex(0x857b6e), Hex(0xa9a397) };
        private static readonly Color FieldColor = Hex(0x6f8752), DirtRoadColor = Hex(0xa8936c), PavedColor = Hex(0xa6a39a),
            ForestColor = Hex(0x6c8450),   /* R6d: 그림자 텍스처는 숲 밖이 흰색인데 화면엔 흐린 띠가 남음 → 칸 색 번짐이 원인이라 풀밭(#6f8752)과 거의 같게 */   /* 숲 바닥: 풀밭보다 조금 짙은 풀빛. 예전 #3e4a34 는 나무가 듬성한 숲 가장자리 칸까지 번져 숲 둘레 검은 띠가 됐다 (R6 촬영) — 그늘은 이제 구운 나무 그림자(TerrainShadows)가 그린다 */ CliffColor = Hex(0x857b6e), ValleyColor = Hex(0x667f4c), CanyonColor = Hex(0x9a8262),
            DirtColor = Hex(0xa8936c), RockColor = Hex(0x857b6e), RockDarkColor = Hex(0x5e564d), SkirtColor = Hex(0x6a5a44),
            DryGrassColor = Hex(0x8c8a5a), LushGrassColor = Hex(0x566e40), SandColor = Hex(0xb8a57e),
            WaterShallowColor = Hex(0x5f7e84), WaterDeepColor = Hex(0x4f6f7a);

        public TerrainMap Map { get; private set; }

        /// <summary>모서리 높이 ((W+1)×(H+1)). 유닛·나무 높이 계산용으로 Job 에서도 읽는다.</summary>
        public NativeArray<float> CornerHeights => _walk;

        private NativeArray<float> _corner;
        private NativeArray<float> _walk;   // 걷는 높이 = 모서리 높이 + 다리 칸은 바닥 높이까지 올림
        private int _walkBridges = -1;
        private float[] _center = Array.Empty<float>();
        private Color[] _cellColor = Array.Empty<Color>(), _cornerColor = Array.Empty<Color>();
        private Vector3[] _cornerNormal = Array.Empty<Vector3>();
        /// <summary>
        /// 땅은 다른 불투명한 것(유닛·건물·나무 = 2000)을 그린 뒤에 그린다: 가려진 자리는 무거운 땅 셰이더를 돌리지 않는다.
        /// 실루엣(<see cref="UnitRenderer.SilhouetteQueue"/>)보다는 앞이어야 언덕에 가려진 유닛이 비친다.
        /// </summary>
        public const int GroundQueue = 2005;
        private Material _material;
        private Texture2D _fogTexture, _cellTex, _roadTex, _typeTex, _waterTex;

        /// <summary>물 거리장 범위 (m): 계곡 가장자리에서 안쪽 +, 바깥 − 으로 이 값까지만 담는다 (R7).</summary>
        public const float WaterFieldRange = 16f;
        private MeshFilter[] _chunkFilters = Array.Empty<MeshFilter>();
        private ushort[] _snapshot = Array.Empty<ushort>();   // 칸 종류 | 산 단계 << 8 (바뀐 칸 찾기용)
        private float _checkTimer;
        private int _seenVersion = -1;   // TerrainMap.Version: 그대로면 칸 비교를 건너뛴다
        private TerrainShadows _shadows;   // R6 구운 햇빛 그림자·AO (셰이더 _ShadowTex: R 햇빛, G AO)
        private ForestRenderer _forest;    // 벤 나무 양(WoodLeft)을 읽으려고 (같은 화면 묶음의 숲)
        private PropRenderer _props;       // 건물 목록(Buildings)을 읽으려고 — 건물 그림자 굽기 (세션 6)
        private float _cutTimer;

        /// <summary>구운 햇빛 그림자·AO 텍스처 (칸당 4픽셀, R = 햇빛 받음, G = AO).</summary>
        public Texture2D ShadowTexture => _shadows?.Texture;

        /// <summary>물 거리장 (R7): 칸 (x, y) 중심에서 계곡 가장자리까지 m (계곡 안 +, 밖 −, ±WaterFieldRange 로 자름).</summary>
        public float WaterDistanceAt(int x, int y) => Mathf.HalfToFloat(_waterTex.GetPixelData<ushort>(0)[y * Map.Width + x]);

        /// <summary>
        /// 지형 칸이 바뀌어(길 건설 등) 화면을 고친 뒤 부른다. 인자 = 바뀐 칸을 감싼 사각형 (칸 좌표).
        /// 숲 그리기가 그 안의 나무를 다시 심는다.
        /// </summary>
        public event Action<RectInt> CellsChanged;

        /// <summary>바뀐 칸을 찾는 주기 (초).</summary>
        public const float ChangeCheckInterval = 0.5f;

        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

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
            _ => Color.magenta,
        };

        public static Color ColorOf(TerrainMap map, int x, int y)
            => map[x, y] == TerrainType.Mountain ? MountainColors[math.clamp(map.MountainLevelAt(x, y), 1, 5) - 1] : ColorOf(map[x, y]);

        public static float HeightOf(TerrainMap map, int x, int y) => map[x, y] switch
        {
            TerrainType.Mountain => map.MountainLevelAt(x, y) * MountainStepHeight,
            TerrainType.Cliff => CliffHeight,
            TerrainType.Valley => -1.2f,
            TerrainType.Canyon => -1.2f,
            _ => 0f,
        };

        /// <summary>칸 종류별 얼룩 세기 (칸 텍스처 알파). 풀밭일수록 얼룩·흙 자국이 많다.</summary>
        private static float DetailOf(TerrainMap map, int x, int y) => map[x, y] switch
        {
            TerrainType.Field => 1f,
            TerrainType.Valley => 1f,
            TerrainType.Forest => 0.8f,   // 숲 바닥도 풀 무늬 (0.4 는 민 색 띠로 보였다)
            TerrainType.Mountain => map.MountainLevelAt(x, y) <= 2 ? 0.6f : 0.3f,
            TerrainType.Canyon => 0.3f,
            _ => 0f,
        };

        private static bool IsRoad(TerrainType t) => t is TerrainType.DirtRoad or TerrainType.PavedRoad;

        /// <summary>지형을 한 번에 만든다.</summary>
        public void Build(TerrainMap map)
        {
            var steps = BuildSteps(map, spread: false);
            while (steps.MoveNext()) { }
        }

        /// <summary>
        /// <see cref="Build"/> 와 같은 일을 같은 순서로 하며, 한 걸음마다 진행 정도(0~1)와 다음에 할 일을 내놓는다.
        /// spread 면 그림자를 굽는 동안에도(작업 스레드) 내놓아 로딩 화면이 멈추지 않는다. 끝날 때까지 Update 는 아무 일도 하지 않는다 (_snapshot 이 빈 동안).
        /// </summary>
        public IEnumerator<(float Progress, string Text)> BuildSteps(TerrainMap map, bool spread)
        {
            Map = map;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildHeights();
            long tHeights = sw.ElapsedMilliseconds;
            yield return (0.15f, Lang.T("땅 색 칠하기"));

            var shader = Resources.Load<Shader>("PJ1/Terrain");
            _material = new Material(shader) { name = "PJ1 Terrain", renderQueue = GroundQueue };
            _material.SetTexture("_CellTex", _cellTex = BuildCellTexture());
            _material.SetTexture("_RoadTex", _roadTex = BuildRoadTexture());
            yield return (0.25f, Lang.T("물가 그리기"));
            _material.SetTexture("_TypeTex", _typeTex = BuildTypeTexture());
            _material.SetTexture("_WaterTex", _waterTex = BuildWaterTexture());
            _material.SetFloat("_WaterRange", WaterFieldRange);
            _material.SetTexture("_GrassTex", Resources.Load<Texture2D>("PJ1/terrain_grass"));
            _material.SetTexture("_DetailTex", Resources.Load<Texture2D>("PJ1/terrain_detail"));
            _material.SetTexture("_MatArr", TerrainMaterials.Shared);   // R5 지형 스플랫: 수채 재질 배열 (무늬·높이)
            _material.SetVector("_CellUV", new Vector4(1f / map.Width, 1f / map.Height));
            _material.SetColor("_DirtCol", DirtColor.linear);
            _material.SetColor("_RockCol", RockColor.linear);
            _material.SetColor("_RockDark", RockDarkColor.linear);
            _material.SetColor("_DirtRoadCol", DirtRoadColor.linear);
            _material.SetColor("_PavedCol", PavedColor.linear);
            _material.SetColor("_DryCol", DryGrassColor.linear);
            _material.SetColor("_LushCol", LushGrassColor.linear);
            _material.SetColor("_SandCol", SandColor.linear);
            _material.SetColor("_WaterShallow", WaterShallowColor.linear);
            _material.SetColor("_WaterDeep", WaterDeepColor.linear);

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
            yield return (0.4f, Lang.T("땅 모양 만들기"));

            BuildChunks();
            long tMesh = sw.ElapsedMilliseconds;
            yield return (0.5f, Lang.T("햇빛과 그림자 그리기"));
            _shadows?.Dispose();
            _shadows = new TerrainShadows(map);
            _shadows.BeginAll(_corner, null);
            for (float t0 = Time.realtimeSinceStartup; spread && !_shadows.AllReady;)   // 막대는 보통 0.6초 걸리는 것에 맞춘 어림
                yield return (1f - 0.5f * math.exp(-(Time.realtimeSinceStartup - t0) / 0.4f), Lang.T("햇빛과 그림자 그리기"));
            _shadows.FinishAll(null);   // 시작할 땐 나무가 모두 서 있다 (벤 나무는 Update 가 1초마다 살핀다)
            _material.SetTexture("_ShadowTex", _shadows.Texture);
            _snapshot = new ushort[map.Width * map.Height];
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++) _snapshot[y * map.Width + x] = KeyOf(x, y);
            Debug.Log($"[지형] {map.Width}×{map.Height}칸: 높이·법선 {tHeights}ms, 텍스처 {tTex - tHeights}ms, 메시 {tMesh - tTex}ms, 그림자 {sw.ElapsedMilliseconds - tMesh}ms");
        }

        /// <summary>시야 격자를 안개 텍스처로 올린다 (0 미탐색 → 0, 1 탐색됨 → 128, 2 보임 → 255).</summary>
        public void UpdateFog(NativeArray<byte>.ReadOnly states)
        {
            var data = _fogTexture.GetPixelData<byte>(0);
            for (int i = 0; i < data.Length; i++) data[i] = states[i] switch { 0 => (byte)0, 1 => (byte)128, _ => (byte)255 };
            _fogTexture.Apply(false);
        }

        /// <summary>안개를 모두 걷는다 (연습 미션: <see cref="VisionMap.RevealAll"/>).</summary>
        public void ClearFog()
        {
            var data = _fogTexture.GetPixelData<byte>(0);
            for (int i = 0; i < data.Length; i++) data[i] = 255;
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

        public float HeightAt(float2 p) => HeightAt(_walk, Map.Width, Map.Height, Map.CellSize, p);

        /// <summary>다리 바닥 윗면의 높이 (m). 강가 평지와 같다.</summary>
        public const float BridgeDeckHeight = 0f;

        /// <summary>걷는 높이를 다시 채운다 (땅 높이나 다리가 바뀐 뒤).</summary>
        private void FillWalkHeights()
        {
            if (!_walk.IsCreated || _walk.Length != _corner.Length)
            {
                if (_walk.IsCreated) _walk.Dispose();
                _walk = new NativeArray<float>(_corner.Length, Allocator.Persistent);
            }
            _walk.CopyFrom(_corner);
            _walkBridges = Map.BridgeVersion;
            if (_walkBridges != 0) RaiseBridges(Map, _walk);
        }

        /// <summary>완성된 다리 칸의 모서리 높이를 다리 바닥까지 올린다 (칸 모서리 배열, 가로 폭 + 1).</summary>
        public static void RaiseBridges(TerrainMap map, NativeArray<float> corners)
        {
            int w = map.Width, h = map.Height;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (map.WaterAt(x, y) != WaterKind.Bridge) continue;
                    for (int k = 0; k < 4; k++)
                    {
                        int i = (y + (k >> 1)) * (w + 1) + x + (k & 1);
                        corners[i] = math.max(corners[i], BridgeDeckHeight);
                    }
                }
        }

        private void OnDestroy()
        {
            _shadows?.Dispose();
            if (_corner.IsCreated) _corner.Dispose();
            if (_walk.IsCreated) _walk.Dispose();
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
            CarveCanyons();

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

            SmoothCanyonCorners();
            FillWalkHeights();

            // 칸 중심을 주변 모서리 쪽으로 절반 끌어내려 칸마다 생기는 마름모 굴곡을 줄인다 (화면 표현만).
            // 협곡 둘레 칸은 중심을 모서리 평균에 딱 맞춘다 (한 칸짜리 깊은 홈이 피라미드 모양으로 파이지 않게)
            var smoothed = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float around = (Corner(x, y) + Corner(x + 1, y) + Corner(x, y + 1) + Corner(x + 1, y + 1)) * 0.25f;
                    smoothed[y * w + x] = NearCanyon(x, y) ? around : (_center[y * w + x] + around) * 0.5f;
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

        /// <summary>
        /// 협곡을 이어진 홈으로 (화면 높이만): 협곡은 1~2칸 실이 대각선 계단처럼 이어지고 사이에 산 칸이 끼어 있다.
        /// 협곡 칸 비율을 5×5 로 흐린 값으로 깊이를 정해, 둘레 땅 높이에서 협곡 바닥까지 부드럽게 판다 (산 사이 끼인 칸도 함께 파여 홈이 끊기지 않게).
        /// </summary>
        private void CarveCanyons()
        {
            int w = Map.Width, h = Map.Height;
            const float Floor = -1.2f;
            float[] k = { 1, 4, 6, 4, 1 };
            var carved = new List<(int I, float H)>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!NearCanyon(x, y) && !NearCanyon2(x, y)) continue;
                    float mask = 0, wsum = 0, ground = 0, gw = 0;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (!Map.InBounds(xx, yy)) continue;
                            float wt = k[dx + 2] * k[dy + 2];
                            bool c = Map[xx, yy] == TerrainType.Canyon;
                            mask += c ? wt : 0f; wsum += wt;
                            if (!c) { ground += HeightOf(Map, xx, yy) * wt; gw += wt; }
                        }
                    mask /= wsum;
                    float baseH = gw > 0 ? ground / gw : 0f;   // 둘레 땅 높이 (협곡 칸 자기 높이 대신)
                    float depth = math.smoothstep(0.12f, 0.42f, mask);
                    if (Map[x, y] == TerrainType.Canyon) depth = math.max(depth, 0.75f);
                    carved.Add((y * w + x, math.lerp(baseH, Floor, depth)));
                }
            foreach (var (i, hgt) in carved) _center[i] = Map[i % w, i / w] == TerrainType.Canyon ? hgt : math.min(_center[i], hgt);
        }

        private bool NearCanyon2(int x, int y)
        {
            for (int yy = y - 2; yy <= y + 2; yy++)
                for (int xx = x - 2; xx <= x + 2; xx++)
                    if (Map.InBounds(xx, yy) && Map[xx, yy] == TerrainType.Canyon) return true;
            return false;
        }

        /// <summary>칸 (x, y) 둘레 3×3 에 협곡 칸이 있는지.</summary>
        private bool NearCanyon(int x, int y)
        {
            for (int yy = y - 1; yy <= y + 1; yy++)
                for (int xx = x - 1; xx <= x + 1; xx++)
                    if (Map.InBounds(xx, yy) && Map[xx, yy] == TerrainType.Canyon) return true;
            return false;
        }

        /// <summary>
        /// 협곡 벽 다듬기 (화면 높이만, 유닛 발 높이도 같은 모서리 높이를 쓰므로 함께 맞는다):
        /// 협곡 칸에 닿은 모서리를 이웃 모서리 평균 쪽으로 몇 번 끌어 지그재그 계단 벽을 고른 비탈로.
        /// 협곡 칸 네 모서리가 모두 협곡인 바닥은 그대로 깊이를 지킨다.
        /// </summary>
        private void SmoothCanyonCorners()
        {
            int w = Map.Width, h = Map.Height, w1 = w + 1;
            var touch = new List<int>();
            for (int cy = 0; cy <= h; cy++)
                for (int cx = 0; cx <= w; cx++)
                {
                    int canyon = 0, cells = 0;
                    for (int y = cy - 1; y <= cy; y++)
                        for (int x = cx - 1; x <= cx; x++)
                        {
                            if (!Map.InBounds(x, y)) continue;
                            cells++;
                            if (Map[x, y] == TerrainType.Canyon) canyon++;
                        }
                    if (canyon > 0 && canyon < cells) touch.Add(cy * w1 + cx);   // 협곡 가장자리 모서리
                }
            if (touch.Count == 0) return;
            var next = new float[touch.Count];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int k = 0; k < touch.Count; k++)
                {
                    int i = touch[k], cx = i % w1, cy = i / w1;
                    float sum = 0; int m = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = cx + dx, y = cy + dy;
                            if (x < 0 || y < 0 || x > w || y > h) continue;
                            float wgt = dx == 0 && dy == 0 ? 2f : 1f;
                            sum += _corner[y * w1 + x] * wgt; m += (int)wgt;
                        }
                    next[k] = sum / m;
                }
                for (int k = 0; k < touch.Count; k++) _corner[touch[k]] = next[k];
            }
        }

        /// <summary>칸 하나 = 한 픽셀 색 텍스처 (sRGB 색, 알파 = 얼룩 세기). 길 칸은 주변 땅 색 (길은 길 텍스처가 따로 그린다).</summary>
        private Texture2D BuildCellTexture()
        {
            int w = Map.Width, h = Map.Height;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Cell Colors" };
            var px = tex.GetPixelData<Color32>(0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) px[y * w + x] = CellPixel(x, y);
            tex.Apply(false, false);   // 길이 지어지면 부분만 고치려고 읽기 가능하게 둔다
            return tex;
        }

        /// <summary>
        /// 칸 종류 가림막: R = 둘레 3×3 칸 중 계곡 비율, G = 협곡 비율, B = 절벽 비율, A = 여울 비율 (셰이더가 계곡 한가운데 물줄기·물가 모래, 협곡 그늘을 그린다).
        /// 둘레 평균이라 넓은 계곡 한가운데만 1 에 가깝다.
        /// </summary>
        private Texture2D BuildTypeTexture()
        {
            int w = Map.Width, h = Map.Height;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Terrain Types" };
            BuildFordLook();
            var px = tex.GetPixelData<Color32>(0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) px[y * w + x] = TypePixel(x, y);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 깎아지른 곳: 절벽 칸이거나, 산 칸인데 이웃과 높이가 5m(두 단) 넘게 차이 나는 칸.
        /// (R6g: 봉우리 풀 구멍은 절벽이 아니라 급하게 솟은 산 칸이라 절벽 비율에 안 걸렸다)
        /// </summary>
        public static bool IsCrag(TerrainMap map, int x, int y)
        {
            if (!map.InBounds(x, y)) return false;
            var t = map[x, y];
            if (t == TerrainType.Cliff) return true;
            if (t != TerrainType.Mountain) return false;
            float h = HeightOf(map, x, y);
            return Drop(x - 1, y) || Drop(x + 1, y) || Drop(x, y - 1) || Drop(x, y + 1);
            bool Drop(int nx, int ny) => map.InBounds(nx, ny) && math.abs(HeightOf(map, nx, ny) - h) >= MountainStepHeight * 2f;
        }

        /// <summary>여울로 그리는 칸 (<see cref="BuildFordLook"/>).</summary>
        private bool[] _fordLook;

        /// <summary>여울을 강가까지 넓히는 거리 (칸).</summary>
        private const int FordBankReach = 3;

        /// <summary>
        /// 여울로 그리는 칸: 여울 칸, 그리고 여울 칸에서 <see cref="FordBankReach"/>칸 안의 물줄기 아닌 계곡 칸(강가 얕은 띠).
        /// 규칙의 여울은 물줄기(계곡 가장자리에서 5m 안쪽) 칸에만 있어 그대로 그리면 강 가운데 섬처럼 떠 보였다 (R14 다리 재촬영, 2026-12-24).
        /// 강가 띠는 규칙에서도 빨리 지나가는 칸이라 뜻이 맞는다. 물줄기 칸으로는 넓히지 않는다 (여울 폭이 강을 따라 늘지 않게).
        /// </summary>
        private void BuildFordLook()
        {
            int w = Map.Width, h = Map.Height;
            if (_fordLook == null || _fordLook.Length != w * h) _fordLook = new bool[w * h];
            else System.Array.Clear(_fordLook, 0, _fordLook.Length);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (Map.WaterAt(x, y) != WaterKind.Ford) continue;
                    _fordLook[y * w + x] = true;
                    for (int yy = math.max(0, y - FordBankReach); yy <= math.min(h - 1, y + FordBankReach); yy++)
                        for (int xx = math.max(0, x - FordBankReach); xx <= math.min(w - 1, x + FordBankReach); xx++)
                            if (Map[xx, yy] == TerrainType.Valley && Map.WaterAt(xx, yy) == WaterKind.None) _fordLook[yy * w + xx] = true;
                }
        }

        private Color32 TypePixel(int x, int y)
        {
            int valley = 0, canyon = 0, cliff = 0, ford = 0, n = 0;
            for (int yy = y - 1; yy <= y + 1; yy++)
                for (int xx = x - 1; xx <= x + 1; xx++)
                {
                    if (!Map.InBounds(xx, yy)) continue;
                    var t = Map[xx, yy];
                    if (t == TerrainType.Valley) { valley++; if (_fordLook[yy * Map.Width + xx]) ford++; }
                    else if (t == TerrainType.Canyon) canyon++;
                    else if (IsCrag(Map, xx, yy)) cliff++;
                    n++;
                }
            n = math.max(n, 1);
            // B = 절벽 비율 (R9a 지적 ⑦: 절벽 꼭대기에 둘레 풀 칸 색이 번져 풀빛 구멍이 보였다 → 셰이더가 높은 곳의 절벽 둘레를 바위로 칠한다. 예전 B 는 칸 해상도 햇빛, R6 부터 안 씀)
            // A = 여울 비율 (설계 13-12, 2026-12-24): 셰이더가 여울 자리의 물을 얕게, 바닥 자갈·돌과 돌 둘레 흰 물살로 그린다
            return new Color32((byte)(valley * 255 / n), (byte)(canyon * 255 / n), (byte)(cliff * 255 / n), (byte)(ford * 255 / n));
        }

        // ---------- R7 물 거리장 ----------

        /// <summary>
        /// 물 거리장 텍스처 (칸 해상도, RHalf, 양선형): 칸 중심에서 계곡 가장자리까지 거리 (m).
        /// 계곡 칸은 +(안쪽), 아닌 칸은 −(바깥), ±WaterFieldRange 로 자른다. 양선형 보간하면 가장자리에서 0 이 된다.
        /// 셰이더가 이 값으로 모래 띠 → 젖은 띠 → 거품 선 → 얕은 물 → 깊은 물을 칠한다 (graphics-rebuild.md 기법 7).
        /// </summary>
        private Texture2D BuildWaterTexture()
        {
            var tex = new Texture2D(Map.Width, Map.Height, TextureFormat.RHalf, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Water Distance" };
            FillWaterTexture(tex);
            return tex;
        }

        private void FillWaterTexture(Texture2D tex)
        {
            int w = Map.Width, h = Map.Height;
            var inside = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) inside[y * w + x] = Map[x, y] == TerrainType.Valley;
            var dIn = ChamferDistance(inside, w, h, false);    // 계곡 칸 → 가장 가까운 계곡 아닌 칸 (칸 수)
            var dOut = ChamferDistance(inside, w, h, true);    // 계곡 아닌 칸 → 가장 가까운 계곡 칸
            var px = tex.GetPixelData<ushort>(0);
            float cs = Map.CellSize;
            for (int i = 0; i < w * h; i++)
            {
                // 칸 중심 사이 거리 − 반 칸 = 가장자리까지 거리
                float d = inside[i] ? (dIn[i] - 0.5f) * cs : -(dOut[i] - 0.5f) * cs;
                px[i] = Mathf.FloatToHalf(math.clamp(d, -WaterFieldRange, WaterFieldRange));
            }
            tex.Apply(false, false);
        }

        /// <summary>
        /// 모따기(1, √2) 두 번 훑기 거리 변환: 각 칸에서 target 과 다른 종류(seekInside=false 면 inside=false 칸, true 면 inside=true 칸)
        /// 의 가장 가까운 칸까지 거리 (칸 수). 자기 자신이 찾는 종류면 0. 범위 밖은 큰 값.
        /// </summary>
        public static float[] ChamferDistance(bool[] inside, int w, int h, bool seekInside)
        {
            const float Big = 1e6f, D1 = 1f, D2 = 1.41421356f;
            var d = new float[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = inside[i] == seekInside ? 0f : Big;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; float v = d[i];
                    if (v == 0f) continue;
                    if (x > 0) v = math.min(v, d[i - 1] + D1);
                    if (y > 0)
                    {
                        v = math.min(v, d[i - w] + D1);
                        if (x > 0) v = math.min(v, d[i - w - 1] + D2);
                        if (x < w - 1) v = math.min(v, d[i - w + 1] + D2);
                    }
                    d[i] = v;
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = y * w + x; float v = d[i];
                    if (v == 0f) continue;
                    if (x < w - 1) v = math.min(v, d[i + 1] + D1);
                    if (y < h - 1)
                    {
                        v = math.min(v, d[i + w] + D1);
                        if (x < w - 1) v = math.min(v, d[i + w + 1] + D2);
                        if (x > 0) v = math.min(v, d[i + w - 1] + D2);
                    }
                    d[i] = v;
                }
            return d;
        }

        /// <summary>바뀐 칸 사각형 안에 계곡 칸이 생기거나 없어졌는지 (스냅숏은 이미 새 값이라 지금 칸 종류와 물 텍스처 부호를 비교).</summary>
        private bool ValleyChanged(RectInt r)
        {
            if (_waterTex == null) return false;
            var px = _waterTex.GetPixelData<ushort>(0);
            int w = Map.Width;
            for (int y = r.yMin; y < r.yMax; y++)
                for (int x = r.xMin; x < r.xMax; x++)
                    if ((Map[x, y] == TerrainType.Valley) != (Mathf.HalfToFloat(px[y * w + x]) > 0f)) return true;
            return false;
        }

        private Color32 CellPixel(int x, int y)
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
                    return c;
        }

        /// <summary>길 표시 텍스처 (R = 길, G = 포장길). 칸 단위 계단을 4배 해상도에서 흐려 두고 셰이더가 문턱으로 잘라 곡선으로 만든다.</summary>
        private Texture2D BuildRoadTexture()
        {
            int sc = RoadTexScale;
            var tex = new Texture2D(Map.Width * sc, Map.Height * sc, TextureFormat.RG16, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Roads" };
            _roadTex = tex;
            UpdateRoads(new RectInt(0, 0, Map.Width, Map.Height));
            return tex;
        }

        /// <summary>
        /// 길 텍스처의 칸 사각형 inner 부분을 다시 계산한다. 흐림이 가장자리에서 어긋나지 않게 둘레 RoadMargin 칸을 더 읽고,
        /// 결과는 inner 안만 쓴다 (흐림이 닿는 거리 6px < 2칸 = 8px).
        /// </summary>
        private void UpdateRoads(RectInt inner)
        {
            const int margin = 4;
            int sc = RoadTexScale;
            var win = new RectInt(math.max(inner.xMin - margin, 0), math.max(inner.yMin - margin, 0), 0, 0);
            win.xMax = math.min(inner.xMax + margin, Map.Width); win.yMax = math.min(inner.yMax + margin, Map.Height);
            var cells = new NativeArray<byte>(win.width * win.height, Allocator.TempJob);
            for (int cy = 0; cy < win.height; cy++)
                for (int cx = 0; cx < win.width; cx++)
                {
                    var t = Map[win.xMin + cx, win.yMin + cy];
                    cells[cy * win.width + cx] = t == TerrainType.PavedRoad ? (byte)2 : t == TerrainType.DirtRoad ? (byte)1 : (byte)0;
                }
            int w = win.width * sc, h = win.height * sc;
            var road = new NativeArray<float>(w * h, Allocator.TempJob);
            var tmp = new NativeArray<float>(w * h, Allocator.TempJob);
            var colSum = new NativeArray<float>(w, Allocator.TempJob);
            new RoadJob
            {
                Cells = cells, CellsW = win.width, Scale = sc, W = w, H = h,
                Road = road, Tmp = tmp, ColSum = colSum, Out = _roadTex.GetPixelData<byte>(0), OutW = Map.Width * sc,
                OffX = win.xMin * sc, OffY = win.yMin * sc,
                InnerMin = new int2((inner.xMin - win.xMin) * sc, (inner.yMin - win.yMin) * sc),
                InnerMax = new int2((inner.xMax - win.xMin) * sc, (inner.yMax - win.yMin) * sc),
            }.Run();
            cells.Dispose(); road.Dispose(); tmp.Dispose(); colSum.Dispose();
            _roadTex.Apply(false, false);
        }

        /// <summary>길 텍스처 계산 (Burst): 칸을 Scale 배로 키워 칠하고, 상자 흐림 두 번, R = 흐린 길, G = 포장길(흐리지 않음).</summary>
        [BurstCompile]
        private struct RoadJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Cells;
            public int CellsW, Scale, W, H;
            public NativeArray<float> Road, Tmp, ColSum;
            [NativeDisableContainerSafetyRestriction] public NativeArray<byte> Out;   // 길 텍스처 전체 (OutW 폭), 창 안 InnerMin~InnerMax 만 쓴다
            public int OutW, OffX, OffY;
            public int2 InnerMin, InnerMax;

            public void Execute()
            {
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        Road[y * W + x] = Cells[(y / Scale) * CellsW + x / Scale] != 0 ? 1f : 0f;
                BoxBlur(3); BoxBlur(3);
                for (int y = InnerMin.y; y < InnerMax.y; y++)
                    for (int x = InnerMin.x; x < InnerMax.x; x++)
                    {
                        int i = y * W + x, o = (OffY + y) * OutW + OffX + x;
                        Out[o * 2] = (byte)(math.min(Road[i], 1f) * 255f + 0.5f);
                        Out[o * 2 + 1] = Cells[(y / Scale) * CellsW + x / Scale] == 2 ? (byte)255 : (byte)0;   // 포장길 채널은 길 색만 정하므로 흐리지 않는다
                    }
            }

            /// <summary>가로·세로 상자 흐림. 세로는 행 단위로 열별 누적합을 민다 (메모리를 건너뛰지 않게).</summary>
            private void BoxBlur(int r)
            {
                for (int y = 0; y < H; y++)
                {
                    int row = y * W; float sum = 0; int n = 0;
                    for (int x = 0; x <= math.min(r, W - 1); x++) { sum += Road[row + x]; n++; }
                    for (int x = 0; x < W; x++)
                    {
                        Tmp[row + x] = sum / n;
                        int add = x + r + 1, rem = x - r;
                        if (add < W) { sum += Road[row + add]; n++; }
                        if (rem >= 0) { sum -= Road[row + rem]; n--; }
                    }
                }
                for (int x = 0; x < W; x++) ColSum[x] = 0f;
                int cnt = 0;
                for (int y = 0; y <= math.min(r, H - 1); y++) { AddRow(y * W, 1f); cnt++; }
                for (int y = 0; y < H; y++)
                {
                    int row = y * W; float inv = 1f / cnt;
                    for (int x = 0; x < W; x++) Road[row + x] = ColSum[x] * inv;
                    int add = y + r + 1, rem = y - r;
                    if (add < H) { AddRow(add * W, 1f); cnt++; }
                    if (rem >= 0) { AddRow(rem * W, -1f); cnt--; }
                }
            }

            private void AddRow(int row, float sign)
            {
                for (int x = 0; x < W; x++) ColSum[x] += Tmp[row + x] * sign;
            }
        }

        private void BuildChunks()
        {
            int w = Map.Width, h = Map.Height;
            var skirt = WithAlpha(SkirtColor.linear, 0f);
            var filters = new List<MeshFilter>();
            for (int y0 = 0; y0 < h; y0 += ChunkCells)
                for (int x0 = 0; x0 < w; x0 += ChunkCells)
                {
                    var mesh = BuildChunkMesh(x0, y0, skirt);
                    var go = new GameObject($"Chunk_{x0 / ChunkCells}_{y0 / ChunkCells}");
                    go.transform.SetParent(transform, false);
                    var filter = go.AddComponent<MeshFilter>();
                    filter.sharedMesh = mesh;
                    filters.Add(filter);
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = _material;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
            _chunkFilters = filters.ToArray();
        }

        // ---------- 지형 변화 (길 건설 등) ----------

        private ushort KeyOf(int x, int y) => (ushort)((int)Map[x, y] | Map.MountainLevelAt(x, y) << 8);

        private void Update()
        {
            if (Map == null || _snapshot.Length == 0) return;
            if (_walkBridges != Map.BridgeVersion) FillWalkHeights();   // 다리가 놓이거나 부서졌다
            _shadows?.Tick(_corner, _forest != null ? _forest.WoodLeft : null);   // 다시 굽기를 프레임마다 하나씩 (나눠 굽기, 세션 6)
            if ((_cutTimer += Time.unscaledDeltaTime) >= ForestRenderer.WoodCheckInterval)
            {
                _cutTimer = 0f;
                if (_forest == null && transform.parent != null) _forest = transform.parent.GetComponentInChildren<ForestRenderer>();
                if (_forest != null) _shadows?.CheckCutTrees(_corner, _forest.WoodLeft);   // 벤 나무 그림자 지우기 (바뀐 조각만)
                CheckBuildingsNow();
            }
            _checkTimer += Time.unscaledDeltaTime;
            if (_checkTimer < ChangeCheckInterval) return;
            _checkTimer = 0f;
            CheckChangesNow();
        }

        /// <summary>새로 서거나 사라진 건물 둘레만 그림자를 다시 굽는다 (Update 가 1초마다, 촬영 도구는 찍기 직전에 — batchmode 에선 Update 가 안 돈다).</summary>
        public void CheckBuildingsNow()
        {
            if (_forest == null && transform.parent != null) _forest = transform.parent.GetComponentInChildren<ForestRenderer>();
            if (_props == null && transform.parent != null) _props = transform.parent.GetComponentInChildren<PropRenderer>();
            if (_props != null && _props.Buildings != null) _shadows?.CheckBuildings(_corner, _forest != null ? _forest.WoodLeft : null, _props.Buildings);
        }

        /// <summary>타이머를 기다리지 않고 지형 변화(길 등)를 바로 반영한다. 촬영 도구(SceneShots)가 찍기 직전에 부른다.</summary>
        public void CheckChangesNow()
        {
            if (Map == null || _snapshot.Length == 0) return;
            if (Map.Version == _seenVersion) return;
            _seenVersion = Map.Version;
            int w = Map.Width, h = Map.Height;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            bool heightChanged = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    ushort key = KeyOf(x, y);
                    int i = y * w + x;
                    if (key == _snapshot[i]) continue;
                    var before = (TerrainType)(_snapshot[i] & 0xff);
                    float oldH = before == TerrainType.Mountain ? (_snapshot[i] >> 8) * MountainStepHeight : HeightOfType(before);
                    if (math.abs(oldH - HeightOf(Map, x, y)) > 1e-3f) heightChanged = true;
                    _snapshot[i] = key;
                    minX = math.min(minX, x); minY = math.min(minY, y); maxX = math.max(maxX, x); maxY = math.max(maxY, y);
                }
            if (maxX < 0) return;
            ApplyChange(new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1), heightChanged);
        }

        private static float HeightOfType(TerrainType t) => t switch
        {
            TerrainType.Cliff => CliffHeight,
            TerrainType.Valley => -1.2f,
            TerrainType.Canyon => -1.2f,
            _ => 0f,
        };

        /// <summary>바뀐 칸 사각형 주변만 다시 그린다: 칸 색 텍스처, 길 텍스처, 정점 색(높이가 바뀌었으면 높이·법선 전체), 걸친 조각 메시.</summary>
        private void ApplyChange(RectInt changed, bool heightChanged)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int w = Map.Width, h = Map.Height;
            // 길 칸은 이웃 땅 색을 쓰므로 한 칸 둘레까지
            var ring = new RectInt(math.max(changed.xMin - 1, 0), math.max(changed.yMin - 1, 0), 0, 0);
            ring.xMax = math.min(changed.xMax + 1, w); ring.yMax = math.min(changed.yMax + 1, h);
            var px = _cellTex.GetPixelData<Color32>(0);
            for (int y = ring.yMin; y < ring.yMax; y++)
                for (int x = ring.xMin; x < ring.xMax; x++) px[y * w + x] = CellPixel(x, y);
            _cellTex.Apply(false, false);
            if (ValleyChanged(changed)) BuildFordLook();   // 길이 여울을 덮는 등
            var tp = _typeTex.GetPixelData<Color32>(0);
            for (int y = ring.yMin; y < ring.yMax; y++)
                for (int x = ring.xMin; x < ring.xMax; x++) tp[y * w + x] = TypePixel(x, y);
            _typeTex.Apply(false, false);
            if (ValleyChanged(changed)) FillWaterTexture(_waterTex);   // 계곡 칸이 바뀐 때만 물 거리장 다시 (맵 전체 ~10ms)
            UpdateRoads(new RectInt(math.max(changed.xMin - 2, 0), math.max(changed.yMin - 2, 0),
                math.min(changed.width + 4, w - math.max(changed.xMin - 2, 0)), math.min(changed.height + 4, h - math.max(changed.yMin - 2, 0))));

            if (heightChanged) BuildHeights();
            else
            {
                for (int y = changed.yMin; y < changed.yMax; y++)
                    for (int x = changed.xMin; x < changed.xMax; x++) _cellColor[y * w + x] = ColorOf(Map, x, y).linear;
                for (int cy = changed.yMin; cy <= changed.yMax; cy++)
                    for (int cx = changed.xMin; cx <= changed.xMax; cx++)
                    {
                        float r = 0, g = 0, b = 0; int n = 0;
                        for (int y = cy - 1; y <= cy; y++)
                            for (int x = cx - 1; x <= cx; x++)
                            {
                                if (!Map.InBounds(x, y)) continue;
                                var c = _cellColor[y * w + x];
                                r += c.r; g += c.g; b += c.b; n++;
                            }
                        _cornerColor[cy * (w + 1) + cx] = new Color(r / n, g / n, b / n, 1f);
                    }
            }

            // 걸친 조각 메시 (높이가 바뀌면 이웃 조각의 법선도 바뀌므로 한 칸 둘레까지)
            var skirt = WithAlpha(SkirtColor.linear, 0f);
            int chunksX = (w + ChunkCells - 1) / ChunkCells;
            int c0x = math.max(changed.xMin - 1, 0) / ChunkCells, c1x = math.min(changed.xMax, w - 1) / ChunkCells;
            int c0y = math.max(changed.yMin - 1, 0) / ChunkCells, c1y = math.min(changed.yMax, h - 1) / ChunkCells;
            for (int cy = c0y; cy <= c1y; cy++)
                for (int cx = c0x; cx <= c1x; cx++)
                {
                    var f = _chunkFilters[cy * chunksX + cx];
                    var old = f.sharedMesh;
                    f.sharedMesh = BuildChunkMesh(cx * ChunkCells, cy * ChunkCells, skirt);
                    if (Application.isPlaying) Destroy(old); else DestroyImmediate(old);   // EditMode 시험(WaterFieldTests)에서도 부를 수 있게
                }
            _shadows?.BakeChanged(changed, _corner, _forest != null ? _forest.WoodLeft : null);   // 바뀐 칸 둘레 그림자·AO 다시 굽기
            CellsChanged?.Invoke(changed);
            Debug.Log($"[지형] 칸 {changed.width}×{changed.height} 바뀜 → 다시 그림 {sw.ElapsedMilliseconds}ms{(heightChanged ? " (높이 포함)" : "")}");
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
