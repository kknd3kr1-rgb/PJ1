using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 숲 칸마다 나무 3그루 (둥근 활엽수 75%, 침엽수 25%). 32×32칸 조각마다 개체 버퍼를 한 번 만들어 두고,
    /// 매 프레임 카메라 시야에 든 조각만 그린다 (Godot 보관본 ForestView 를 옮김).
    /// </summary>
    public sealed class ForestRenderer : MonoBehaviour
    {
        private const int ChunkCells = 32;
        private const int TreesPerCell = 3;
        private const float ConiferChance = 0.25f;
        private const float TreeHeight = 1.35f;

        private static readonly Color LeafColor = new Color32(0x3f, 0x75, 0x30, 255);
        private static readonly Color LeafDark = new Color32(0x2f, 0x5a, 0x24, 255);
        private static readonly Color LeafLight = new Color32(0x5d, 0x94, 0x40, 255);
        private static readonly Color TrunkColor = new Color32(0x6b, 0x4a, 0x2f, 255);

        private struct Chunk
        {
            public Bounds Bounds;
            public InstanceBatch Broadleaf, Conifer;
            public int Trees;
            public int Signature;   // 칸별 그루 수의 합 (벤 나무가 생겼는지 비교)
        }

        private readonly Dictionary<int2, Chunk> _chunks = new();   // 키 = 조각 왼쪽 아래 칸
        private TerrainRenderer _terrain;
        private Material _material;
        private Mesh _broadleafMesh, _coniferMesh;
        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;

        public int TreeCount { get; private set; }

        /// <summary>
        /// 숲 칸에 남은 나무 양 (x, y → 0~<see cref="GatherRules.WoodPerForestCell"/>). 있으면 일꾼이 베는 만큼 칸의 나무가 3 → 2 → 1그루로 줄어든다.
        /// 다 베어 들판이 되면 지형 쪽(CellsChanged)이 조각을 다시 심는다.
        /// </summary>
        public Func<int, int, float> WoodLeft { get; set; }

        /// <summary>남은 나무를 다시 살피는 주기 (초).</summary>
        public const float WoodCheckInterval = 1f;
        private float _woodTimer;

        public void Build(TerrainRenderer terrain, Camera camera)
        {
            _camera = camera;
            _terrain = terrain;
            var map = terrain.Map;
            _material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Trees" };
            _broadleafMesh = BuildBroadleafMesh();
            _coniferMesh = BuildConiferMesh();
            for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
                for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
                    BuildChunk(new int2(x0, y0));
            terrain.CellsChanged += OnCellsChanged;
            Debug.Log($"[숲] 나무 {TreeCount}그루, 조각 {_chunks.Count}개 (활엽수 {_broadleafMesh.vertexCount / 3}면, 침엽수 {_coniferMesh.vertexCount / 3}면)");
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
                        old.Broadleaf.Dispose(); old.Conifer.Dispose();
                        _chunks.Remove(key);
                    }
                    BuildChunk(key);
                }
        }

        /// <summary>칸에 세울 그루 수: 남은 나무 비율만큼 (조금이라도 남으면 1그루).</summary>
        private int TreesIn(int x, int y)
        {
            if (WoodLeft == null) return TreesPerCell;
            float left = math.saturate(WoodLeft(x, y) / GatherRules.WoodPerForestCell);
            return math.clamp((int)math.ceil(left * TreesPerCell), 0, TreesPerCell);
        }

        /// <summary>조각마다 칸별 그루 수 합을 다시 세어, 달라진 조각만 다시 심는다.</summary>
        private void CheckCutTrees()
        {
            var map = _terrain.Map;
            List<int2> dirty = null;
            foreach (var kv in _chunks)
            {
                int sig = 0;
                int x0 = kv.Key.x, y0 = kv.Key.y;
                for (int y = y0; y < math.min(y0 + ChunkCells, map.Height); y++)
                    for (int x = x0; x < math.min(x0 + ChunkCells, map.Width); x++)
                        if (map[x, y] == TerrainType.Forest) sig += TreesIn(x, y);
                if (sig != kv.Value.Signature) (dirty ??= new List<int2>()).Add(kv.Key);
            }
            if (dirty == null) return;
            foreach (var key in dirty)
            {
                var old = _chunks[key];
                TreeCount -= old.Trees;
                old.Broadleaf.Dispose(); old.Conifer.Dispose();
                _chunks.Remove(key);
                BuildChunk(key);
            }
        }

        private void BuildChunk(int2 origin)
        {
            var map = _terrain.Map;
            int x0 = origin.x, y0 = origin.y;
            var leaves = new NativeList<InstanceData>(ChunkCells * ChunkCells * TreesPerCell, Allocator.Temp);
            var pines = new NativeList<InstanceData>(ChunkCells * ChunkCells, Allocator.Temp);
            float minY = float.MaxValue, maxY = float.MinValue;
            int signature = 0;
            for (int y = y0; y < math.min(y0 + ChunkCells, map.Height); y++)
                for (int x = x0; x < math.min(x0 + ChunkCells, map.Width); x++)
                {
                    if (map[x, y] != TerrainType.Forest) continue;
                    int here = TreesIn(x, y);
                    signature += here;
                    float2 c = new float2((x + 0.5f) * map.CellSize - map.HalfWidth, (y + 0.5f) * map.CellSize - map.HalfHeight);
                    for (int t = 0; t < here; t++)
                    {
                        uint hash = Hash(x * TreesPerCell + t, y);
                        // 칸을 세 구역으로 나눠 고르게 흩되 구역 안에서는 무작위
                        float ang = math.PI * 2f * (t + ((hash >> 24) & 0xff) / 255f * 0.6f) / TreesPerCell;
                        float rad = (0.18f + (hash & 0xff) / 255f * 0.2f) * map.CellSize;
                        float s = 0.8f + ((hash >> 16) & 0xff) / 255f * 0.4f;
                        float2 p = c + new float2(math.cos(ang), math.sin(ang)) * rad;
                        float h = _terrain.HeightAt(p);
                        minY = math.min(minY, h); maxY = math.max(maxY, h);
                        var inst = new InstanceData
                        {
                            PosYaw = new float4(p.x, h, p.y, ((hash >> 8) & 0xff) / 255f * math.PI * 2f),
                            Color = new float4(1, 1, 1, s),
                            Anim = new float4(0, 1, 0, 0),
                        };
                        if (((hash >> 4) & 0xff) / 255f < ConiferChance) pines.Add(inst); else leaves.Add(inst);
                    }
                }
            if (leaves.Length + pines.Length > 0)
            {
                var chunk = new Chunk
                {
                    Bounds = new Bounds(
                        new Vector3((x0 + ChunkCells * 0.5f) * map.CellSize - map.HalfWidth, (minY + maxY) * 0.5f + TreeHeight, (y0 + ChunkCells * 0.5f) * map.CellSize - map.HalfHeight),
                        new Vector3(ChunkCells * map.CellSize + 4f, maxY - minY + TreeHeight * 3f, ChunkCells * map.CellSize + 4f)),
                    Broadleaf = new InstanceBatch(_broadleafMesh, _material),
                    Conifer = new InstanceBatch(_coniferMesh, _material),
                    Trees = leaves.Length + pines.Length,
                    Signature = signature,
                };
                chunk.Broadleaf.Upload(leaves.AsArray(), leaves.Length);
                chunk.Conifer.Upload(pines.AsArray(), pines.Length);
                TreeCount += chunk.Trees;
                _chunks[origin] = chunk;
            }
            leaves.Dispose(); pines.Dispose();
        }

        private void LateUpdate()
        {
            if (_camera == null) return;
            if (WoodLeft != null && (_woodTimer += Time.unscaledDeltaTime) >= WoodCheckInterval)
            {
                _woodTimer = 0f;
                CheckCutTrees();
            }
            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            foreach (var c in _chunks.Values)
            {
                if (!GeometryUtility.TestPlanesAABB(_planes, c.Bounds)) continue;
                c.Broadleaf.Draw(c.Bounds);
                c.Conifer.Draw(c.Bounds);
            }
        }

        private void OnDestroy()
        {
            if (_terrain != null) _terrain.CellsChanged -= OnCellsChanged;
            foreach (var c in _chunks.Values) { c.Broadleaf.Dispose(); c.Conifer.Dispose(); }
            _chunks.Clear();
        }

        /// <summary>둥근 활엽수: 줄기 + 잎 덩어리 셋 (아래 둘은 어둡게, 위 하나는 밝게).</summary>
        private static Mesh BuildBroadleafMesh()
        {
            var k = new MeshKit();
            float s = TreeHeight / 1.35f;
            k.Prism(4, 0.07f * s, 0f, 0.45f * s, TrunkColor);
            k.Blob(new Vector3(-0.18f, 0.72f, 0.08f) * s, 0.4f * s, LeafDark);
            k.Blob(new Vector3(0.2f, 0.68f, -0.06f) * s, 0.36f * s, LeafColor);
            k.Blob(new Vector3(-0.04f, 1.02f, -0.04f) * s, 0.33f * s, LeafLight);
            return k.ToMesh("Broadleaf");
        }

        /// <summary>침엽수: 가는 줄기 + 원뿔 두 겹.</summary>
        private static Mesh BuildConiferMesh()
        {
            var k = new MeshKit();
            float s = TreeHeight / 1.35f;
            k.Prism(4, 0.06f * s, 0f, 0.3f * s, TrunkColor);
            k.Cone(7, 0.5f * s, 0.22f * s, 1.0f * s, LeafColor);
            k.Cone(7, 0.36f * s, 0.55f * s, 1.35f * s, LeafColor);
            return k.ToMesh("Conifer");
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
