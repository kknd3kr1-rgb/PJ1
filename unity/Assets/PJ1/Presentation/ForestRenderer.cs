using System.Collections.Generic;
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
        }

        private readonly List<Chunk> _chunks = new();
        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;

        public int TreeCount { get; private set; }

        public void Build(TerrainRenderer terrain, Camera camera)
        {
            _camera = camera;
            var map = terrain.Map;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Trees" };
            var broadleaf = BuildBroadleafMesh();
            var conifer = BuildConiferMesh();
            var leaves = new NativeList<InstanceData>(ChunkCells * ChunkCells * TreesPerCell, Allocator.Temp);
            var pines = new NativeList<InstanceData>(ChunkCells * ChunkCells, Allocator.Temp);

            for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
                for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
                {
                    leaves.Clear(); pines.Clear();
                    float minY = float.MaxValue, maxY = float.MinValue;
                    for (int y = y0; y < math.min(y0 + ChunkCells, map.Height); y++)
                        for (int x = x0; x < math.min(x0 + ChunkCells, map.Width); x++)
                        {
                            if (map[x, y] != CellType.Forest) continue;
                            float2 c = new float2((x + 0.5f) * map.CellSize - map.HalfWidth, (y + 0.5f) * map.CellSize - map.HalfHeight);
                            for (int t = 0; t < TreesPerCell; t++)
                            {
                                uint hash = Hash(x * TreesPerCell + t, y);
                                // 칸을 세 구역으로 나눠 고르게 흩되 구역 안에서는 무작위
                                float ang = math.PI * 2f * (t + ((hash >> 24) & 0xff) / 255f * 0.6f) / TreesPerCell;
                                float rad = (0.18f + (hash & 0xff) / 255f * 0.2f) * map.CellSize;
                                float s = 0.8f + ((hash >> 16) & 0xff) / 255f * 0.4f;
                                float2 p = c + new float2(math.cos(ang), math.sin(ang)) * rad;
                                float h = terrain.HeightAt(p);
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
                    if (leaves.Length + pines.Length == 0) continue;

                    var chunk = new Chunk
                    {
                        Bounds = new Bounds(
                            new Vector3((x0 + ChunkCells * 0.5f) * map.CellSize - map.HalfWidth, (minY + maxY) * 0.5f + TreeHeight, (y0 + ChunkCells * 0.5f) * map.CellSize - map.HalfHeight),
                            new Vector3(ChunkCells * map.CellSize + 4f, maxY - minY + TreeHeight * 3f, ChunkCells * map.CellSize + 4f)),
                        Broadleaf = new InstanceBatch(broadleaf, material),
                        Conifer = new InstanceBatch(conifer, material),
                    };
                    chunk.Broadleaf.Upload(leaves.AsArray(), leaves.Length);
                    chunk.Conifer.Upload(pines.AsArray(), pines.Length);
                    TreeCount += leaves.Length + pines.Length;
                    _chunks.Add(chunk);
                }
            leaves.Dispose(); pines.Dispose();
            Debug.Log($"[숲] 나무 {TreeCount}그루, 조각 {_chunks.Count}개 (활엽수 {broadleaf.vertexCount / 3}면, 침엽수 {conifer.vertexCount / 3}면)");
        }

        private void LateUpdate()
        {
            if (_camera == null) return;
            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            foreach (var c in _chunks)
            {
                if (!GeometryUtility.TestPlanesAABB(_planes, c.Bounds)) continue;
                c.Broadleaf.Draw(c.Bounds);
                c.Conifer.Draw(c.Bounds);
            }
        }

        private void OnDestroy()
        {
            foreach (var c in _chunks) { c.Broadleaf.Dispose(); c.Conifer.Dispose(); }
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
