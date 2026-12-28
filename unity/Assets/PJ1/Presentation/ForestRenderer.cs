using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 숲 = 큰 나무 덩어리 (그래픽 재설계 R4). 2×2칸(4m) 블록마다 나무 1그루(키 4.4~6.6m, 위치는 해시로 ±0.8m 흔듦),
    /// 숲 가장자리 칸엔 덤불. 모델은 nature.bytes (Quaternius Stylized Nature MegaKit, CC0): 활엽 셋·소나무 셋·덤불 하나,
    /// 모델마다 LOD0(약 750 삼각형)·LOD1(약 200). 기본 줌에선 LOD1, 줌인하면 LOD0. 잎 색은 색표(docs/graphics-redesign.md),
    /// 나무마다 잎 밝기·빛깔이 조금씩 다르다. 32×32칸 조각마다 개체 버퍼를 한 번 만들어 두고 매 프레임 카메라 시야에 든 조각만 그린다.
    /// </summary>
    public sealed class ForestRenderer : MonoBehaviour
    {
        private const int ChunkCells = 32;
        private const int BlockCells = 2;         // 나무 1그루가 차지하는 블록 (칸 수)
        private const float TreeMaxHeight = 7f;   // 조각 경계 상자 여유 (나무 최대 키)
        private const float CrownMargin = 6f;     // 조각 경계 상자 가로 여유 (수관 반지름 + 흔듦)

        // 색표(docs/graphics-redesign.md 4절): 소나무는 조금 더 푸르게.
        // 색상은 96~125° — 더 푸르면 후처리와 겹쳐 청록 덩어리로 보인다 (2026-12-20 촬영)
        private static readonly Color LeafMid = new Color32(0x43, 0x5f, 0x37, 255);
        private static readonly Color PineMid = Color.Lerp(new Color32(0x2e, 0x46, 0x30, 255), new Color32(0x45, 0x65, 0x40, 255), 0.5f);
        private static readonly Color TrunkColor = new Color32(0x5e, 0x48, 0x34, 255);
        private static readonly Color PineTrunk = new Color32(0x7a, 0x4a, 0x32, 255);   // 소나무 붉은 줄기

        // 종류 번호 = ModelNames 순서. 0~2 활엽, 3~5 소나무, 6 덤불
        internal static readonly string[] ModelNames = { "CommonTree_1", "CommonTree_2", "CommonTree_5", "Pine_1", "Pine_2", "Pine_5", "Bush_Common_Flowers" };
        internal const int Species = 7;
        internal const int BushKind = 6;
        private const int LodCount = 2;
        // 나무 종류 비율(누적, 덤불 제외 6종): 활엽 자리 / 소나무 무리 자리. 종류를 고루 섞으면 숲이 자잘한 점무늬로 보여 무리로 나눈다 (T1 2026-12-27)
        private static readonly float[] BroadShare = { 0.34f, 0.66f, 0.94f, 0.96f, 0.98f, 1f };
        private static readonly float[] PineShare = { 0.06f, 0.1f, 0.14f, 0.42f, 0.7f, 1f };
        private const float PineGrove = 0.6f;   // 무리 잡음이 이보다 큰 자리는 소나무 무리
        // 수관 가로 배율: 나무 수를 늘리지 않고 옆 나무와 맞닿게 한다 (원래 활엽 수관 지름은 키의 절반 = 약 2.7m, 나무 간격 4m)
        private const float BroadWiden = 1.38f, PineWiden = 1.2f;
        // 키 범위 (m): 활엽·소나무 / 덤불
        private static readonly float2 TreeHeightRange = new float2(4.8f, 6.6f);
        private static readonly float2 EdgeHeightRange = new float2(3.8f, 5.0f);   // 가장자리는 낮게: 숲이 가운데로 솟은 둥근 덩어리로 보인다
        private static readonly float2 BushHeightRange = new float2(0.8f, 1.9f);
        private const float AoMean = 0.85f;   // 메시마다 정점 AO 평균을 이 값으로 맞춘다 (셰이더가 0.3+0.7×AO 로 곱함)

        // LOD 전환: 직교 크기가 작으면(줌인) LOD0. 기본 크기 40 에선 LOD1. 깜빡임을 막으려 문턱을 둘로 나눈다.
        private const float Lod0Below = 22f;
        private const float Lod1Above = 26f;

        private struct Chunk
        {
            public Bounds Bounds;
            public InstanceBatch[][] Batches;   // [LOD][종류]
            public int Trees;
            public int Signature;   // 칸별 남은 나무 양 단계의 합 (벤 나무가 생겼는지 비교)
        }

        private readonly Dictionary<int2, Chunk> _chunks = new();   // 키 = 조각 왼쪽 아래 칸
        private TerrainRenderer _terrain;
        private Material _material;
        private Mesh[][] _meshes;   // [LOD][종류]
        private int _lod = 1;
        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;

        public int TreeCount { get; private set; }

        private readonly List<TreePlacement> _placeBuffer = new();

        /// <summary>
        /// 숲 칸에 남은 나무 양 (x, y → 0~<see cref="FullWood"/>). 있으면 일꾼이 베는 만큼 나무가 사라진다:
        /// 나무 1그루는 자기 2×2 블록 숲 칸들의 남은 비율 평균이 그루마다 정해진 문턱(0~0.85) 아래로 내려가면 지워진다.
        /// 다 베어 들판이 되면 지형 쪽(CellsChanged)이 조각을 다시 심는다.
        /// </summary>
        public Func<int, int, float> WoodLeft { get; set; }

        /// <summary>베지 않은 숲 칸의 나무 양. 2026-12-24 부터 숲은 줄지 않아 게임은 <see cref="WoodLeft"/> 를 넣지 않는다 (미리보기·시험만).</summary>
        public const float FullWood = 200f;

        /// <summary>남은 나무를 다시 살피는 주기 (초).</summary>
        public const float WoodCheckInterval = 1f;
        private float _woodTimer;

        public void Build(TerrainRenderer terrain, Camera camera)
        {
            _camera = camera;
            _terrain = terrain;
            var map = terrain.Map;
            _material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Trees" };
            _material.SetFloat("_Tree", 1f);        // 잎 높이 명암·바람 흔들림·정점 AO (Instanced.shader)
            _material.SetFloat("_TreeTop", 1f);     // 나무 메시는 키 1 로 정규화돼 있다
            _material.SetFloat("_TreeSway", 0.012f);   // × 키 약 5m = 꼭대기 흔들림 0.06m
            if (!BuildMeshes()) return;
            for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
                for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
                    BuildChunk(new int2(x0, y0));
            terrain.CellsChanged += OnCellsChanged;
            Debug.Log($"[숲] 나무 {TreeCount}그루, 조각 {_chunks.Count}개 (종류별 삼각형 LOD0 {string.Join("·", Array.ConvertAll(_meshes[0], m => m.triangles.Length / 3))} / LOD1 {string.Join("·", Array.ConvertAll(_meshes[1], m => m.triangles.Length / 3))})");
        }

        /// <summary>지형이 바뀐 칸(길이 숲을 지남 등)에 걸친 조각만 나무를 다시 심는다.</summary>
        private void OnCellsChanged(RectInt changed)
        {
            for (int y0 = changed.yMin / ChunkCells * ChunkCells; y0 < changed.yMax; y0 += ChunkCells)
                for (int x0 = changed.xMin / ChunkCells * ChunkCells; x0 < changed.xMax; x0 += ChunkCells)
                {
                    var key = new int2(x0, y0);
                    if (_chunks.TryGetValue(key, out var old))
                    {
                        TreeCount -= old.Trees;
                        Dispose(old);
                        _chunks.Remove(key);
                    }
                    BuildChunk(key);
                }
        }

        /// <summary>칸에 남은 나무 비율 0~1 (woodLeft 가 없으면 1).</summary>
        public static float LeftFraction(Func<int, int, float> woodLeft, int x, int y)
            => woodLeft == null ? 1f : math.saturate(woodLeft(x, y) / FullWood);

        /// <summary>칸 사각형 안 숲 칸들의 남은 양 단계(1/12 단위) 합. 바뀌면 그 안 나무가 베인 것 (조각 다시 심기·그림자 다시 굽기 판정).</summary>
        public static int CutSignature(TerrainMap map, RectInt cells, Func<int, int, float> woodLeft)
        {
            int sig = 0;
            for (int y = math.max(cells.yMin, 0); y < math.min(cells.yMax, map.Height); y++)
                for (int x = math.max(cells.xMin, 0); x < math.min(cells.xMax, map.Width); x++)
                    if (map[x, y] == TerrainType.Forest) sig += (int)math.ceil(LeftFraction(woodLeft, x, y) * 12f);
            return sig;
        }

        /// <summary>조각마다 칸별 남은 양 단계(1/12 단위)의 합을 다시 세어, 달라진 조각만 다시 심는다.</summary>
        private void CheckCutTrees()
        {
            var map = _terrain.Map;
            List<int2> dirty = null;
            foreach (var kv in _chunks)
            {
                int sig = CutSignature(map, new RectInt(kv.Key.x, kv.Key.y, ChunkCells, ChunkCells), WoodLeft);
                if (sig != kv.Value.Signature) (dirty ??= new List<int2>()).Add(kv.Key);
            }
            if (dirty == null) return;
            foreach (var key in dirty)
            {
                var old = _chunks[key];
                TreeCount -= old.Trees;
                Dispose(old);
                _chunks.Remove(key);
                BuildChunk(key);
            }
        }

        /// <summary>나무·덤불 한 그루가 설 자리 (<see cref="PlaceTrees"/>).</summary>
        public struct TreePlacement
        {
            public float2 Pos;   // 세계 x·z
            public float Size;   // 키 (m) = 인스턴스 크기 배율 (메시는 키 1)
            public float Yaw;
            public int Kind;     // ModelNames 번호 (BushKind = 덤불)
            public uint Tint;    // 잎 색 흔들기 해시
        }

        /// <summary>
        /// 칸 사각형 cells 에 서는 나무·덤불을 output 에 더한다: 숲 가장자리 칸의 덤불(칸마다) + 2×2칸 블록마다 나무 1그루(블록이 cells 에 걸치면).
        /// 숲 그리기(BuildChunk)와 그림자 굽기(TerrainShadows)가 같은 자리를 쓰도록 하나뿐인 놓기 규칙이다. 해시로 정해져 같은 입력이면 늘 같은 결과.
        /// </summary>
        public static void PlaceTrees(TerrainMap map, RectInt cells, Func<int, int, float> woodLeft, List<TreePlacement> output)
        {
            int xMin = math.max(cells.xMin, 0), yMin = math.max(cells.yMin, 0);
            int xMax = math.min(cells.xMax, map.Width), yMax = math.min(cells.yMax, map.Height);
            if (xMax <= xMin || yMax <= yMin) return;
            float cs = map.CellSize;

            // 가장자리 덤불: 열린 쪽 이웃 방향으로 덤불 띠 (한 칸에 최대 1개, 칸의 절반쯤)
            for (int y = yMin; y < yMax; y++)
                for (int x = xMin; x < xMax; x++)
                {
                    if (map[x, y] != TerrainType.Forest) continue;
                    int ox = 0, oy = 0;
                    if (!IsForest(map, x - 1, y)) ox = -1; else if (!IsForest(map, x + 1, y)) ox = 1;
                    if (!IsForest(map, x, y - 1)) oy = -1; else if (!IsForest(map, x, y + 1)) oy = 1;
                    if (ox == 0 && oy == 0) continue;
                    uint hb = Hash(x * 31 + 11, y * 17 + 7);
                    if ((hb & 0xff) / 255f > 0.15f + 0.8f * Noise(new float2(x, y) / 5f + 71f)) continue;   // 몰린 곳·빈 곳 (고르게 놓으면 공이 줄지은 듯 보였다)
                    if (LeftFraction(woodLeft, x, y) <= ((hb >> 8) & 0xff) / 255f * 0.5f) continue;   // 벤 만큼 사라짐
                    float2 c = new float2((x + 0.5f) * cs - map.HalfWidth, (y + 0.5f) * cs - map.HalfHeight);
                    float2 jit = new float2(((hb >> 16) & 0xff) / 255f - 0.5f, ((hb >> 24) & 0xff) / 255f - 0.5f) * 0.9f * cs;
                    output.Add(new TreePlacement
                    {
                        Pos = c + new float2(ox, oy) * 0.35f * cs + jit,
                        Size = math.lerp(BushHeightRange.x, BushHeightRange.y, ((hb >> 4) & 0xff) / 255f),
                        Yaw = (hb & 0xffff) / 65535f * math.PI * 2f,
                        Kind = BushKind,
                        Tint = Hash(y * 7 + 3, x * 13 + 5),
                    });
                }

            // 나무: 블록마다 1그루
            for (int by = yMin / BlockCells; by <= (yMax - 1) / BlockCells; by++)
                for (int bx = xMin / BlockCells; bx <= (xMax - 1) / BlockCells; bx++)
                {
                    uint hash = Hash(bx * 5 + 1, by * 3 + 2);
                    float2 center = new float2((bx + 0.5f) * BlockCells * cs - map.HalfWidth, (by + 0.5f) * BlockCells * cs - map.HalfHeight);
                    float2 jit = new float2((hash & 0xff) / 255f - 0.5f, ((hash >> 8) & 0xff) / 255f - 0.5f) * 1.6f;   // ±0.8m
                    float2 p = center + jit;
                    int cx = (int)math.floor((p.x + map.HalfWidth) / cs), cy = (int)math.floor((p.y + map.HalfHeight) / cs);
                    if (!map.InBounds(cx, cy) || map[cx, cy] != TerrainType.Forest) continue;   // 나무 중심 칸이 숲일 때만
                    bool edge = !IsForest(map, cx - 1, cy) || !IsForest(map, cx + 1, cy) || !IsForest(map, cx, cy - 1) || !IsForest(map, cx, cy + 1);
                    if (edge && ((hash >> 16) & 0xff) / 255f < 0.25f) continue;   // 가장자리는 듬성하게 (덤불이 메운다)
                    float threshold = ((hash >> 24) & 0xff) / 255f * 0.85f;
                    if (BlockLeft(map, bx, by, woodLeft) <= threshold) continue;   // 벤 만큼 사라짐
                    var share = Noise(new float2(bx, by) / 7f) > PineGrove ? PineShare : BroadShare;   // 7블록 = 28m 무리
                    float pick = ((hash >> 4) & 0xff) / 255f;
                    int kind = 0;
                    while (kind < BushKind - 1 && pick >= share[kind]) kind++;
                    uint h2 = Hash(by * 7 + 3, bx * 13 + 5);
                    output.Add(new TreePlacement
                    {
                        Pos = p,
                        // 키: 가장자리는 낮고, 안쪽은 20m 안팎으로 물결치게 (그루마다 제각각이면 덩어리로 안 보인다)
                        Size = edge
                            ? math.lerp(EdgeHeightRange.x, EdgeHeightRange.y, (h2 & 0xff) / 255f)
                            : math.lerp(TreeHeightRange.x, TreeHeightRange.y, math.saturate(0.6f * Noise(new float2(bx, by) / 5f + 31f) + 0.4f * (h2 & 0xff) / 255f)),
                        Yaw = ((hash >> 8) & 0xff) / 255f * math.PI * 2f,
                        Kind = kind,
                        Tint = h2 >> 8,
                    });
                }
        }

        /// <summary>값 잡음 0~1 (격자 1, 부드러운 보간): 나무 무리·잎 색·키의 큰 변화.</summary>
        private static float Noise(float2 p)
        {
            float2 f = math.floor(p);
            int2 i = (int2)f;
            float2 t = math.smoothstep(0f, 1f, p - f);
            float V(int x, int y) => (Hash(x * 3 + 19, y * 5 + 23) & 0xffff) / 65535f;
            return math.lerp(math.lerp(V(i.x, i.y), V(i.x + 1, i.y), t.x), math.lerp(V(i.x, i.y + 1), V(i.x + 1, i.y + 1), t.x), t.y);
        }

        /// <summary>블록(2×2칸)의 숲 칸 남은 비율 평균 (숲 칸이 없으면 0).</summary>
        private static float BlockLeft(TerrainMap map, int bx, int by, Func<int, int, float> woodLeft)
        {
            float sum = 0f; int n = 0;
            for (int dy = 0; dy < BlockCells; dy++)
                for (int dx = 0; dx < BlockCells; dx++)
                {
                    int x = bx * BlockCells + dx, y = by * BlockCells + dy;
                    if (!map.InBounds(x, y) || map[x, y] != TerrainType.Forest) continue;
                    sum += LeftFraction(woodLeft, x, y); n++;
                }
            return n == 0 ? 0f : sum / n;
        }

        private void AddInstance(NativeList<InstanceData>[] lists, int kind, float2 p, float yaw, float scale, uint tintHash, ref float minY, ref float maxY)
        {
            float h = _terrain.HeightAt(p);
            minY = math.min(minY, h); maxY = math.max(maxY, h);
            // 잎 색 흔들기: 밝기 0.85~1.12, 누런 쪽↔푸른 쪽. 잎 면은 TeamTint 라 셰이더가 ×1.3 하므로 미리 나눈다 (Instanced.shader)
            // 절반은 그루마다, 절반은 무리마다(약 30m): 같은 초록 한 장으로 보이지 않게 (T1)
            float bright = 0.8f + (tintHash & 0xff) / 255f * 0.16f + Noise(p / 26f + 47f) * 0.18f;
            float warm = (((tintHash >> 8) & 0xff) / 255f - 0.5f) * 0.6f + (Noise(p / 34f + 93f) - 0.5f) * 1.5f;
            var tint = new float3(1f + warm * 0.12f, 1f, 1f - warm * 0.16f) * bright / 1.3f;
            lists[kind].Add(new InstanceData
            {
                PosYaw = new float4(p.x, h, p.y, yaw),
                Color = new float4(tint, scale),   // a = 크기 배율 = 키 (m, 메시가 키 1 로 정규화돼 있다)
                Anim = new float4(0, 1, 0, 0),
            });
        }

        private void BuildChunk(int2 origin)
        {
            var map = _terrain.Map;
            int x0 = origin.x, y0 = origin.y;
            var lists = new NativeList<InstanceData>[Species];
            for (int k = 0; k < Species; k++) lists[k] = new NativeList<InstanceData>(64, Allocator.Temp);
            float minY = float.MaxValue, maxY = float.MinValue;
            float cs = map.CellSize;
            var cells = new RectInt(x0, y0, ChunkCells, ChunkCells);
            int signature = CutSignature(map, cells, WoodLeft);
            _placeBuffer.Clear();
            PlaceTrees(map, cells, WoodLeft, _placeBuffer);
            foreach (var t in _placeBuffer)
                AddInstance(lists, t.Kind, t.Pos, t.Yaw, t.Size, t.Tint, ref minY, ref maxY);

            int total = 0;
            for (int k = 0; k < Species; k++) total += lists[k].Length;
            if (total > 0)
            {
                var chunk = new Chunk
                {
                    Bounds = new Bounds(
                        new Vector3((x0 + ChunkCells * 0.5f) * cs - map.HalfWidth, (minY + maxY) * 0.5f + TreeMaxHeight * 0.5f, (y0 + ChunkCells * 0.5f) * cs - map.HalfHeight),
                        new Vector3(ChunkCells * cs + CrownMargin, maxY - minY + TreeMaxHeight + 1f, ChunkCells * cs + CrownMargin)),
                    Batches = new InstanceBatch[LodCount][],
                    Trees = total,
                    Signature = signature,
                };
                for (int l = 0; l < LodCount; l++)
                {
                    chunk.Batches[l] = new InstanceBatch[Species];
                    for (int k = 0; k < Species; k++)
                    {
                        chunk.Batches[l][k] = new InstanceBatch(_meshes[l][k], _material);
                        chunk.Batches[l][k].Upload(lists[k].AsArray(), lists[k].Length);   // 개체 수 0 이면 버퍼를 만들지 않는다
                    }
                }
                TreeCount += chunk.Trees;
                _chunks[origin] = chunk;
            }
            for (int k = 0; k < Species; k++) lists[k].Dispose();
        }

        private void LateUpdate()
        {
            if (_camera == null || _meshes == null) return;
            if (WoodLeft != null && (_woodTimer += Time.unscaledDeltaTime) >= WoodCheckInterval)
            {
                _woodTimer = 0f;
                CheckCutTrees();
            }
            // 줌인(직교 크기 작음)하면 LOD0, 기본 줌에선 LOD1
            if (_camera.orthographic)
            {
                float size = _camera.orthographicSize;
                if (_lod == 1 && size < Lod0Below) _lod = 0;
                else if (_lod == 0 && size > Lod1Above) _lod = 1;
            }
            else _lod = 1;
            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            foreach (var c in _chunks.Values)
            {
                if (!GeometryUtility.TestPlanesAABB(_planes, c.Bounds)) continue;
                foreach (var b in c.Batches[_lod]) b.Draw(c.Bounds);
            }
        }

        private static void Dispose(Chunk c) { foreach (var lod in c.Batches) foreach (var b in lod) b.Dispose(); }

        private static bool IsForest(TerrainMap map, int x, int y) => !map.InBounds(x, y) || map[x, y] == TerrainType.Forest;

        private void OnDestroy()
        {
            if (_terrain != null) _terrain.CellsChanged -= OnCellsChanged;
            foreach (var c in _chunks.Values) Dispose(c);
            _chunks.Clear();
            if (_meshes != null) foreach (var lod in _meshes) foreach (var m in lod) if (m != null) Destroy(m);
        }

        // 메시: nature.bytes 모델을 키 1 로 정규화하고, 잎 색을 색표 색으로 바꿔(밝기 변화만 남김) 만든다.
        // 정점 색 a = AO (평균을 AoMean 으로 맞춤), uv0 = (0, 잎이면 1): 잎만 개체 색(TeamTint 자리)으로 물든다.

        private bool BuildMeshes()
        {
            var models = NatureModels.Shared;
            _meshes = new Mesh[LodCount][];
            for (int l = 0; l < LodCount; l++)
            {
                _meshes[l] = new Mesh[Species];
                for (int k = 0; k < Species; k++)
                {
                    string name = ModelNames[k] + "@" + l;
                    if (!models.TryGetValue(name, out var model))
                    {
                        Debug.LogError($"[숲] nature.bytes 에 {name} 모델이 없습니다 — 숲을 그리지 않습니다");
                        _meshes = null;
                        return false;
                    }
                    bool pine = k >= 3 && k < BushKind;
                    _meshes[l][k] = BuildTreeMesh(ShapeOf(model, k), k == BushKind ? LeafMid : pine ? PineMid : LeafMid, pine ? PineTrunk : TrunkColor);
                }
            }
            return true;
        }

        /// <summary>
        /// 그리기·그림자에 함께 쓰는 나무 모양: 키를 1 로 줄이고, 잎 정점을 가로로 넓히고, 활엽은 수관 속에 어두운 잎 덩어리(36 삼각형)를 채운다.
        /// 잎 조각 사이로 붉은 가지·밝은 풀밭이 비쳐 성겨 보이던 것을 막는다 (T1). 원래 모델은 고치지 않는다.
        /// </summary>
        internal static NatureModel ShapeOf(NatureModel m, int kind)
        {
            float inv = 1f / m.Height, widen = kind == BushKind ? 1f : kind >= 3 ? PineWiden : BroadWiden;
            var pos = new List<Vector3>(m.Positions.Length + 20);
            var col = new List<Color32>(m.Colors);
            var idx = new List<int>(m.Indices);
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            long r = 0, g = 0, b = 0; int leaves = 0;
            for (int i = 0; i < m.Positions.Length; i++)
            {
                var p = m.Positions[i] * inv;
                var c = m.Colors[i];
                if (c.g > c.r)
                {
                    p.x *= widen; p.z *= widen;
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    r += c.r; g += c.g; b += c.b; leaves++;
                }
                pos.Add(p);
            }
            if (kind < 3 && leaves > 0)
            {
                const int Seg = 6, Rings = 3;
                Vector3 mid = (lo + hi) * 0.5f, half = Vector3.Scale((hi - lo) * 0.5f, new Vector3(0.7f, 0.55f, 0.7f));   // 잎 덩어리 안쪽 70%, 위는 더 낮게 (T1 에서 꼭대기 면이 잎 위로 납작하게 드러났다)
                int first = pos.Count;
                var leaf = new Color32((byte)(r / leaves), (byte)(g / leaves), (byte)(b / leaves), 255);
                void Put(Vector3 dir)
                {
                    pos.Add(mid + Vector3.Scale(half, dir));
                    leaf.a = (byte)(85 + 45 * (dir.y * 0.5f + 0.5f));   // 속은 어둡게 (AO), 아래로 갈수록 더
                    col.Add(leaf);
                }
                Put(Vector3.down);
                for (int ring = 1; ring <= Rings; ring++)
                {
                    float lat = math.PI * ring / (Rings + 1) - math.PI * 0.5f;
                    for (int s = 0; s < Seg; s++)
                    {
                        float a = math.PI * 2f * (s + 0.5f * (ring & 1)) / Seg;
                        Put(new Vector3(math.cos(lat) * math.cos(a), math.sin(lat), math.cos(lat) * math.sin(a)));
                    }
                }
                Put(Vector3.up);
                int top = pos.Count - 1;
                for (int s = 0; s < Seg; s++)
                {
                    int n = (s + 1) % Seg;
                    idx.AddRange(new[] { first, first + 1 + s, first + 1 + n });
                    for (int ring = 0; ring < Rings - 1; ring++)
                    {
                        int a = first + 1 + ring * Seg;
                        idx.AddRange(new[] { a + s, a + Seg + s, a + n, a + n, a + Seg + s, a + Seg + n });
                    }
                    int last = first + 1 + (Rings - 1) * Seg;
                    idx.AddRange(new[] { last + s, top, last + n });
                }
            }
            return new NatureModel { Name = m.Name, Min = new Vector3(0f, 0f, 0f), Max = new Vector3(0f, 1f, 0f), Positions = pos.ToArray(), Colors = col.ToArray(), Indices = idx.ToArray() };
        }

        private static float Luma(Color32 c) => (0.3f * c.r + 0.59f * c.g + 0.11f * c.b) / 255f;

        private static Mesh BuildTreeMesh(NatureModel m, Color leaf, Color trunk)
        {
            int n = m.Positions.Length;
            float k = 1f / m.Height;   // 키를 1 로 (인스턴스 크기 배율 = 키 m)
            var verts = new Vector3[n];
            var cols = new Color[n];
            var uvs = new Vector2[n];
            var isLeaf = new bool[n];
            float leafLuma = 0f, trunkLuma = 0f, ao = 0f; int nl = 0, nt = 0;
            for (int i = 0; i < n; i++)
            {
                var c = m.Colors[i];
                isLeaf[i] = c.g > c.r;
                if (isLeaf[i]) { leafLuma += Luma(c); nl++; }
                else if (c.r < 170) { trunkLuma += Luma(c); nt++; }   // 붉은 줄기 (꽃잎은 r 이 크다)
                ao += c.a / 255f;
            }
            leafLuma = nl > 0 ? leafLuma / nl : 1f; trunkLuma = nt > 0 ? trunkLuma / nt : 1f;
            float aoScale = AoMean / math.max(ao / n, 0.05f);
            for (int i = 0; i < n; i++)
            {
                var c = m.Colors[i];
                verts[i] = m.Positions[i] * k;
                float a = Mathf.Clamp01(c.a / 255f * aoScale);
                Color rgb;
                if (isLeaf[i]) rgb = leaf.linear * Mathf.Clamp(Luma(c) / leafLuma, 0.7f, 1.3f);
                else if (c.r < 170) rgb = trunk.linear * Mathf.Clamp(Luma(c) / trunkLuma, 0.7f, 1.3f);
                else rgb = new Color(c.r / 255f, c.g / 255f, c.b / 255f).linear * 0.8f;   // 꽃잎 등: 원래 색
                cols[i] = new Color(rgb.r, rgb.g, rgb.b, a);
                uvs[i] = new Vector2(0f, isLeaf[i] ? 1f : 0f);
            }
            var mesh = new Mesh { name = m.Name };
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetUVs(0, uvs);
            mesh.SetIndices(m.Indices, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);   // 삼각형 수를 로그로 읽으려고 읽기 가능하게 둔다 (모델 14개뿐)
            return mesh;
        }

        /// <summary>칸 좌표로 정해지는 32비트 난수.</summary>
        private static uint Hash(int x, int y)
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}
