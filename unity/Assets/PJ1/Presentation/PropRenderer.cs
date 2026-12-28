using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 지형 소품 (그래픽 재설계 R8): 들판·물가·산기슭에 바위·덤불·풀포기·꽃 무리를 흩뿌린다. 장식일 뿐 통행·시뮬레이션과 상관없다.
    /// 모델은 props.bytes (tools/nature-bake/props.py, Quaternius Stylized Nature MegaKit, CC0). 4×4칸 블록마다 해시로 무리 하나를 놓을지 정하고,
    /// 무리 종류는 칸 종류로 정한다 (계곡 가 = 마른 풀·자갈, 산 1~2단·산 옆 = 바위 무리, 높은 산 = 드문 바위, 들판 = 덤불·꽃·바위·큰 풀).
    /// 숲·길·절벽·협곡·계곡 안쪽(물줄기)·막힌 칸·건물 원 안에는 놓지 않는다. 길이 생기면 지형 알림(CellsChanged)으로, 건물이 서면
    /// <see cref="Buildings"/> 를 1초마다 비교해 걸친 조각만 다시 심는다. 32×32칸 조각 인스턴싱, 화면 안 조각만 그림.
    /// LOD: 기본 줌(LOD1)에선 큰 소품(바위·덤불·큰 풀·꽃)만 줄인 메시로, 줌인(LOD0)하면 작은 풀포기·고사리·자갈까지.
    /// </summary>
    public sealed class PropRenderer : MonoBehaviour
    {
        private const int ChunkCells = 32;
        private const int BlockCells = 4;          // 무리 하나를 놓을지 정하는 블록 (칸 수)
        private const float MaxPropHeight = 4.5f;  // 조각 경계 상자 여유 (절벽 발치 큰 바위 ~4m, R7)
        private const float Margin = 4f;           // 조각 경계 상자 가로 여유 (무리 퍼짐)
        private const float AoMean = 0.85f;
        private const float Lod0Below = 22f;       // ForestRenderer 와 같은 문턱
        private const float Lod1Above = 26f;
        public const float BuildingCheckInterval = 1f;

        private enum Mode { Rock, Plant, AllGreen }

        private struct KindInfo
        {
            public string Name; public bool Big; public Mode Mode; public float2 Height; public Color Color;
            public KindInfo(string name, bool big, Mode mode, float h0, float h1, int rgb)
            {
                Name = name; Big = big; Mode = mode; Height = new float2(h0, h1);
                Color = new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
            }
        }

        // 순서 = props.py 의 PROPS 순서 (이름@0, 큰 소품은 이름@1 도). 색은 색표(docs/graphics-redesign.md 4절) 쪽 올리브·회갈색
        private static readonly KindInfo[] Kinds =
        {
            new("Rock_Medium_1", true, Mode.Rock, 0.9f, 1.7f, 0x7a7264),
            new("Rock_Medium_2", true, Mode.Rock, 0.9f, 1.6f, 0x766e61),
            new("Rock_Medium_3", true, Mode.Rock, 1.0f, 1.9f, 0x7d7568),
            new("Bush_Common", true, Mode.AllGreen, 1.3f, 1.9f, 0x4f6b3c),
            new("Bush_Common_Flowers", true, Mode.Plant, 1.3f, 1.9f, 0x4a6638),
            new("Grass_Wispy_Tall", true, Mode.AllGreen, 1.0f, 1.4f, 0x9a9358),
            new("Plant_1_Big", true, Mode.Plant, 1.1f, 1.5f, 0x5a7440),
            new("Flower_3_Group", true, Mode.Plant, 0.6f, 0.9f, 0x56703e),
            new("Flower_4_Group", true, Mode.Plant, 0.6f, 0.9f, 0x56703e),
            new("Grass_Common_Tall", false, Mode.AllGreen, 0.5f, 0.8f, 0x6d8a48),
            new("Grass_Common_Short", false, Mode.AllGreen, 0.4f, 0.6f, 0x748f4c),
            new("Fern_1", false, Mode.Plant, 0.4f, 0.6f, 0x5d7a42),
            new("Pebble_Round_1", false, Mode.Rock, 0.12f, 0.25f, 0x837b6d),
            new("Pebble_Round_3", false, Mode.Rock, 0.12f, 0.25f, 0x7f776a),
            new("Pebble_Square_4", false, Mode.Rock, 0.15f, 0.3f, 0x837b6d),
        };
        private const int KRock = 0, KBush = 3, KBushFlower = 4, KWispy = 5, KPlant = 6, KFlower3 = 7, KFlower4 = 8,
            KGrassTall = 9, KGrassShort = 10, KFern = 11, KPebble = 12;
        private const int LodCount = 2;

        private enum Cluster { Bush, Flower, Outcrop, Plant, Shore, Foothill, HighRock, CliffFoot }

        private struct Chunk
        {
            public Bounds Bounds;
            public InstanceBatch[][] Batches;   // [LOD][종류], LOD1 은 큰 소품만 (나머지 null)
            public int Count;
            public float3[] Rocks;   // 큰 바위 (x, z, 꼭대기 높이 y)
        }

        private readonly Dictionary<int2, Chunk> _chunks = new();
        private TerrainRenderer _terrain;
        private Material _plantMaterial, _rockMaterial;
        private Mesh[][] _meshes;   // [LOD][종류]
        private int _lod = 1;
        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;
        private List<float3> _buildings = new();   // (x, z, 반경)
        private float _buildingTimer;

        /// <summary>바위·건물이 바뀔 때마다 오른다 (UnitRenderer 가 가림 지도를 다시 만든다, R10 ②).</summary>
        public int OccluderVersion { get; private set; }
        /// <summary>지금 건물 (x, z, 반경). 1초마다 맞춘다.</summary>
        public IReadOnlyList<float3> BuildingList => _buildings;

        /// <summary>큰 바위를 모두 넘긴다 (x, z, 꼭대기 높이 y).</summary>
        public void EachRock(Action<float3> visit)
        {
            foreach (var c in _chunks.Values)
                foreach (var r in c.Rocks) visit(r);
        }

        public int PropCount { get; private set; }
        public int ClusterCount { get; private set; }

        /// <summary>건물 목록 (x, z, 반경 m). 있으면 1초마다 비교해 건물 원 안의 소품을 지운다 (건물은 지형 칸을 바꾸지 않아 CellsChanged 가 오지 않는다).</summary>
        public Func<List<float3>> Buildings { get; set; }

        /// <summary>전장의 건물 (짓는 중 포함) 위치·반경.</summary>
        public static List<float3> BuildingsOf(Battlefield field)
        {
            var list = new List<float3>();
            foreach (var e in field.AllBuildingEntities())
            {
                var b = field.BuildingOf(e);
                if (b.Kind == BuildingKind.Bridge) continue;   // 다리는 소품·그림자·가림에 넣지 않는다
                var p = field.PositionOf(e);
                list.Add(new float3(p.x, p.y, b.Radius));
            }
            return list;
        }

        public void Build(TerrainRenderer terrain, Camera camera)
        {
            _camera = camera;
            _terrain = terrain;
            var shader = Resources.Load<Shader>("PJ1/Instanced");
            _plantMaterial = new Material(shader) { name = "PJ1 Props (plants)" };
            _plantMaterial.SetFloat("_Tree", 1f);
            _plantMaterial.SetFloat("_TreeTop", 1f);
            _plantMaterial.SetFloat("_TreeSway", 0.03f);   // × 키 약 1m = 꼭대기 흔들림 0.03m
            _rockMaterial = new Material(shader) { name = "PJ1 Props (rocks)" };
            _rockMaterial.SetFloat("_Tree", 1f);
            _rockMaterial.SetFloat("_TreeTop", 1f);
            _rockMaterial.SetFloat("_TreeSway", 0f);
            if (!BuildMeshes()) return;
            try { _buildings = Buildings?.Invoke() ?? new List<float3>(); } catch (Exception) { _buildings = new List<float3>(); }
            var map = terrain.Map;
            for (int y0 = 0; y0 < map.Height; y0 += ChunkCells)
                for (int x0 = 0; x0 < map.Width; x0 += ChunkCells)
                    BuildChunk(new int2(x0, y0));
            terrain.CellsChanged += OnCellsChanged;
            Debug.Log($"[소품] 무리 {ClusterCount}개, 소품 {PropCount}개, 조각 {_chunks.Count}개");
        }

        private void OnCellsChanged(RectInt changed) => Rebuild(changed.xMin, changed.yMin, changed.xMax, changed.yMax);

        /// <summary>칸 사각형 [x0, x1)×[y0, y1) 에 걸친 조각을 다시 심는다.</summary>
        private void Rebuild(int x0, int y0, int x1, int y1)
        {
            OccluderVersion++;
            var map = _terrain.Map;
            x0 = math.max(x0, 0); y0 = math.max(y0, 0); x1 = math.min(x1, map.Width); y1 = math.min(y1, map.Height);
            for (int cy = y0 / ChunkCells * ChunkCells; cy < y1; cy += ChunkCells)
                for (int cx = x0 / ChunkCells * ChunkCells; cx < x1; cx += ChunkCells)
                {
                    var key = new int2(cx, cy);
                    if (_chunks.TryGetValue(key, out var old))
                    {
                        PropCount -= old.Count;
                        Dispose(old);
                        _chunks.Remove(key);
                    }
                    BuildChunk(key);
                }
        }

        private void CheckBuildings()
        {
            List<float3> now;
            try { now = Buildings(); } catch (Exception) { return; }   // 전장이 이미 정리된 경우
            if (now == null) return;
            bool same = now.Count == _buildings.Count;
            for (int i = 0; same && i < now.Count; i++) same = now[i].Equals(_buildings[i]);
            if (same) return;
            var before = new HashSet<float3>(_buildings);
            var after = new HashSet<float3>(now);
            _buildings = now;
            OccluderVersion++;
            var map = _terrain.Map;
            void Touch(float3 b)
            {
                float r = b.z + 1f;
                var c0 = map.CellOf(b.xy - r);
                var c1 = map.CellOf(b.xy + r);
                Rebuild(c0.x, c0.y, c1.x + 1, c1.y + 1);
            }
            foreach (var b in after) if (!before.Contains(b)) Touch(b);
            foreach (var b in before) if (!after.Contains(b)) Touch(b);
        }

        // ── 놓기 ──────────────────────────────────────────

        /// <summary>소품을 놓을 수 있는 칸: 들판·산. 막힌 칸 제외.</summary>
        private static bool Allowed(TerrainMap map, int x, int y)
        {
            if (!map.InBounds(x, y) || map.IsBlocked(x, y)) return false;
            var t = map[x, y];
            if (t == TerrainType.Field || t == TerrainType.Mountain) return true;
            return false;   // 계곡은 가장자리까지 물이 차는 곳이 있어 놓지 않는다 (R8 촬영 ⑥: 물 위 바위·풀). 물가 무리는 계곡 옆 들판·산 칸에
        }

        private static bool Near(TerrainMap map, int x, int y, int r, TerrainType type)
        {
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (map.InBounds(x + dx, y + dy) && map[x + dx, y + dy] == type) return true;
            return false;
        }

        /// <summary>16칸 격자 값 잡음 (0~1, 양선형): 들판 무리가 몰린 곳·빈 곳을 만든다.</summary>
        private static float Patchiness(int x, int y)
        {
            float fx = x / 16f, fy = y / 16f;
            int ix = (int)math.floor(fx), iy = (int)math.floor(fy);
            float tx = math.smoothstep(0f, 1f, fx - ix), ty = math.smoothstep(0f, 1f, fy - iy);
            float a = (Hash(ix, iy) & 0xffff) / 65535f, b = (Hash(ix + 1, iy) & 0xffff) / 65535f;
            float c = (Hash(ix, iy + 1) & 0xffff) / 65535f, d = (Hash(ix + 1, iy + 1) & 0xffff) / 65535f;
            return math.lerp(math.lerp(a, b, tx), math.lerp(c, d, tx), ty);
        }

        private bool InBuilding(List<float3> near, float2 p)
        {
            foreach (var b in near)
                if (math.distancesq(p, b.xy) < (b.z + 0.5f) * (b.z + 0.5f)) return true;
            return false;
        }

        private struct Placer
        {
            public PropRenderer Owner;
            public TerrainMap Map;
            public NativeList<InstanceData>[] Lists;
            public List<float3> Near;
            public float MinY, MaxY;
            public int Count;
            public Unity.Mathematics.Random Rng;

            /// <summary>center 둘레 radius 안 무작위 자리에 kind 하나 (칸이 안 되면 건너뜀). sizeMul 은 키 배율.</summary>
            public void Add(int kind, float2 center, float radius, float sizeMul = 1f)
            {
                float ang = Rng.NextFloat(0f, math.PI * 2f);
                float dist = math.sqrt(Rng.NextFloat()) * radius;
                float2 p = center + new float2(math.cos(ang), math.sin(ang)) * dist;
                var cell = Map.CellOf(p);
                float yaw = Rng.NextFloat(0f, math.PI * 2f);
                var info = Kinds[kind];
                float h = math.lerp(info.Height.x, info.Height.y, Rng.NextFloat()) * sizeMul;
                float bright = Rng.NextFloat(0.88f, 1.1f);
                float warm = Rng.NextFloat(-0.5f, 0.5f);
                if (!Allowed(Map, cell.x, cell.y) || Owner.InBuilding(Near, p)) return;
                float y = Owner._terrain.HeightAt(p);
                if (info.Mode == Mode.Rock) y -= 0.08f * h;   // 비탈에서 뜨지 않게 조금 묻는다
                MinY = math.min(MinY, y); MaxY = math.max(MaxY, y);
                var tint = new float3(1f + warm * 0.08f, 1f, 1f - warm * 0.1f) * bright / 1.3f;   // 셰이더가 ×1.3 (Instanced.shader)
                Lists[kind].Add(new InstanceData
                {
                    PosYaw = new float4(p.x, y, p.y, yaw),
                    Color = new float4(tint, h),   // a = 키 (m, 메시가 키 1 로 정규화돼 있다)
                    Anim = new float4(0, 1, 0, 0),
                });
                Count++;
            }

            public int Range(int min, int maxInclusive) => Rng.NextInt(min, maxInclusive + 1);
            public int Rock() => KRock + Rng.NextInt(0, 3);
            public int Pebble() => KPebble + Rng.NextInt(0, 3);
            public int Flower() => Rng.NextBool() ? KFlower3 : KFlower4;
        }

        private static void PlaceCluster(ref Placer pl, Cluster type, float2 c)
        {
            switch (type)
            {
                case Cluster.Bush:
                    for (int i = pl.Range(2, 4); i > 0; i--) pl.Add(pl.Rng.NextFloat() < 0.6f ? KBushFlower : KBush, c, 1.8f);
                    for (int i = pl.Range(1, 3); i > 0; i--) pl.Add(KWispy, c, 2.5f);
                    for (int i = pl.Range(0, 2); i > 0; i--) pl.Add(pl.Flower(), c, 2.5f);
                    for (int i = pl.Range(2, 4); i > 0; i--) pl.Add(KGrassTall, c, 3f);
                    break;
                case Cluster.Flower:
                    for (int i = pl.Range(3, 6); i > 0; i--) pl.Add(pl.Flower(), c, 2f);
                    for (int i = pl.Range(2, 4); i > 0; i--) pl.Add(KGrassShort, c, 2.5f);
                    break;
                case Cluster.Outcrop:
                    for (int i = pl.Range(1, 2); i > 0; i--) pl.Add(pl.Rock(), c, 1.2f);
                    for (int i = pl.Range(1, 3); i > 0; i--) pl.Add(KWispy, c, 2.5f);
                    for (int i = pl.Range(2, 4); i > 0; i--) pl.Add(pl.Pebble(), c, 2.5f);
                    break;
                case Cluster.Plant:
                    for (int i = pl.Range(2, 3); i > 0; i--) pl.Add(KPlant, c, 1.5f);
                    for (int i = pl.Range(1, 2); i > 0; i--) pl.Add(KBushFlower, c, 2f);
                    for (int i = pl.Range(1, 2); i > 0; i--) pl.Add(KFern, c, 2f);
                    break;
                case Cluster.Shore:   // 계곡 가: 갈대처럼 마른 풀, 자갈, 작은 바위
                    for (int i = pl.Range(3, 5); i > 0; i--) pl.Add(KWispy, c, 2.5f);
                    if (pl.Rng.NextFloat() < 0.5f) pl.Add(pl.Rock(), c, 1.5f, 0.65f);
                    for (int i = pl.Range(2, 4); i > 0; i--) pl.Add(pl.Pebble(), c, 2.5f);
                    for (int i = pl.Range(0, 2); i > 0; i--) pl.Add(KFern, c, 2.5f);
                    break;
                case Cluster.Foothill:
                    for (int i = pl.Range(2, 3); i > 0; i--) pl.Add(pl.Rock(), c, 2f);
                    for (int i = pl.Range(0, 2); i > 0; i--) pl.Add(KWispy, c, 2.5f);
                    for (int i = pl.Range(3, 5); i > 0; i--) pl.Add(pl.Pebble(), c, 3f);
                    break;
                case Cluster.CliffFoot:   // R7 절벽 발치: 무너져 내린 큰 바위 (절벽 벽 아래 곧은 선을 끊는다)
                    for (int i = pl.Range(2, 3); i > 0; i--) pl.Add(pl.Rock(), c, 2.2f, pl.Rng.NextFloat(1.5f, 2.2f));
                    for (int i = pl.Range(1, 2); i > 0; i--) pl.Add(pl.Rock(), c, 3f, 0.9f);
                    for (int i = pl.Range(3, 5); i > 0; i--) pl.Add(pl.Pebble(), c, 3f, 1.5f);
                    break;
                case Cluster.HighRock:
                    for (int i = pl.Range(1, 2); i > 0; i--) pl.Add(pl.Rock(), c, 1.5f);
                    for (int i = pl.Range(1, 3); i > 0; i--) pl.Add(pl.Pebble(), c, 2f);
                    break;
            }
        }

        private void BuildChunk(int2 origin)
        {
            var map = _terrain.Map;
            int x0 = origin.x, y0 = origin.y;
            int x1 = math.min(x0 + ChunkCells, map.Width), y1 = math.min(y0 + ChunkCells, map.Height);
            float cs = map.CellSize;
            var lists = new NativeList<InstanceData>[Kinds.Length];
            for (int k = 0; k < Kinds.Length; k++) lists[k] = new NativeList<InstanceData>(32, Allocator.Temp);

            // 이 조각(+ 무리 퍼짐)에 걸친 건물만
            var near = new List<float3>();
            float2 lo = new float2(x0 * cs - map.HalfWidth, y0 * cs - map.HalfHeight) - Margin;
            float2 hi = new float2(x1 * cs - map.HalfWidth, y1 * cs - map.HalfHeight) + Margin;
            foreach (var b in _buildings)
                if (b.x + b.z >= lo.x && b.x - b.z <= hi.x && b.y + b.z >= lo.y && b.y - b.z <= hi.y) near.Add(b);

            var pl = new Placer
            {
                Owner = this, Map = map, Lists = lists, Near = near,
                MinY = float.MaxValue, MaxY = float.MinValue,
            };
            int clusters = 0;

            // 무리: 4×4칸 블록마다 하나까지
            for (int by = y0; by < y1; by += BlockCells)
                for (int bx = x0; bx < x1; bx += BlockCells)
                {
                    uint h = Hash(bx * 7 + 3, by * 11 + 5);
                    int cx = bx + (int)(h & 3), cy = by + (int)((h >> 2) & 3);
                    if (!Allowed(map, cx, cy)) continue;
                    float roll = ((h >> 8) & 0xffff) / 65535f;
                    var t = map[cx, cy];
                    int level = t == TerrainType.Mountain ? map.MountainLevelAt(cx, cy) : 0;
                    Cluster type; float chance;
                    if (Near(map, cx, cy, 1, TerrainType.Cliff)) { type = Cluster.CliffFoot; chance = 0.85f; }
                    else if (Near(map, cx, cy, 2, TerrainType.Valley)) { type = Cluster.Shore; chance = 0.5f; }
                    else if (level >= 3) { type = Cluster.HighRock; chance = 0.12f; }
                    else if (level >= 1 || Near(map, cx, cy, 2, TerrainType.Mountain)) { type = Cluster.Foothill; chance = 0.3f; }
                    else
                    {
                        // T1: 고르게 흩으면 점무늬로 보인다 → 몰린 곳(최대 0.55)과 빈 풀밭(0.03)을 뚜렷이 나누고, 무리 종류도 자리마다 모은다
                        chance = 0.03f + 0.52f * math.smoothstep(0.42f, 0.72f, Patchiness(cx, cy));
                        if (Near(map, cx, cy, 3, TerrainType.Forest)) chance = math.max(chance, 0.3f);   // 숲 둘레는 덤불로 풀밭과 잇는다
                        float pick = math.saturate(0.5f + (Patchiness(cx + 4000, cy + 1700) - 0.5f) * 1.6f + (((h >> 24) & 0xff) / 255f - 0.5f) * 0.5f);
                        type = pick < 0.45f ? Cluster.Bush : pick < 0.7f ? Cluster.Flower : pick < 0.9f ? Cluster.Outcrop : Cluster.Plant;
                    }
                    if (roll >= chance) continue;
                    pl.Rng = new Unity.Mathematics.Random(h | 1u);
                    float2 c = map.CenterOf(cx, cy) + pl.Rng.NextFloat2(-0.5f, 0.5f) * cs;
                    int before = pl.Count;
                    PlaceCluster(ref pl, type, c);
                    if (pl.Count > before) clusters++;
                }

            // 들판 낱개 풀포기 (줌인 때만 보이는 작은 소품)
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    if (map[x, y] != TerrainType.Field) continue;
                    uint h = Hash(x * 13 + 1, y * 29 + 9);
                    if ((h & 0xff) / 255f >= 0.06f) continue;
                    pl.Rng = new Unity.Mathematics.Random(h | 1u);
                    pl.Add(pl.Rng.NextBool() ? KGrassTall : KGrassShort, map.CenterOf(x, y), cs * 0.5f);
                }

            if (pl.Count > 0)
            {
                var rocks = new List<float3>();
                for (int k = 0; k < Kinds.Length; k++)
                    if (Kinds[k].Big && Kinds[k].Mode == Mode.Rock)
                        for (int i = 0; i < lists[k].Length; i++)
                        {
                            var d = lists[k][i];
                            rocks.Add(new float3(d.PosYaw.x, d.PosYaw.z, d.PosYaw.y + d.Color.w));
                        }
                var chunk = new Chunk
                {
                    Bounds = new Bounds(
                        new Vector3((lo.x + hi.x) * 0.5f, (pl.MinY + pl.MaxY) * 0.5f + MaxPropHeight * 0.5f, (lo.y + hi.y) * 0.5f),
                        new Vector3(hi.x - lo.x, pl.MaxY - pl.MinY + MaxPropHeight + 1f, hi.y - lo.y)),
                    Batches = new InstanceBatch[LodCount][],
                    Count = pl.Count,
                    Rocks = rocks.ToArray(),
                };
                for (int l = 0; l < LodCount; l++)
                {
                    chunk.Batches[l] = new InstanceBatch[Kinds.Length];
                    for (int k = 0; k < Kinds.Length; k++)
                    {
                        if (_meshes[l][k] == null) continue;
                        chunk.Batches[l][k] = new InstanceBatch(_meshes[l][k], Kinds[k].Mode == Mode.Rock ? _rockMaterial : _plantMaterial);
                        chunk.Batches[l][k].Upload(lists[k].AsArray(), lists[k].Length);
                    }
                }
                PropCount += chunk.Count;
                ClusterCount += clusters;
                _chunks[origin] = chunk;
            }
            for (int k = 0; k < Kinds.Length; k++) lists[k].Dispose();
        }

        private void LateUpdate()
        {
            if (_camera == null || _meshes == null) return;
            if (Buildings != null && (_buildingTimer += Time.unscaledDeltaTime) >= BuildingCheckInterval)
            {
                _buildingTimer = 0f;
                CheckBuildings();
            }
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
                foreach (var b in c.Batches[_lod]) b?.Draw(c.Bounds);
            }
        }

        private static void Dispose(Chunk c) { foreach (var lod in c.Batches) foreach (var b in lod) b?.Dispose(); }

        private void OnDestroy()
        {
            if (_terrain != null) _terrain.CellsChanged -= OnCellsChanged;
            foreach (var c in _chunks.Values) Dispose(c);
            _chunks.Clear();
            if (_meshes != null) foreach (var lod in _meshes) foreach (var m in lod) if (m != null) Destroy(m);
            if (_plantMaterial != null) Destroy(_plantMaterial);
            if (_rockMaterial != null) Destroy(_rockMaterial);
        }

        // ── 메시 ──────────────────────────────────────────

        private bool BuildMeshes()
        {
            var asset = Resources.Load<TextAsset>("PJ1/props");
            if (asset == null)
            {
                Debug.LogError("[소품] Resources/PJ1/props.bytes 가 없습니다 (tools/nature-bake/props.py) — 소품을 그리지 않습니다");
                return false;
            }
            var models = NatureModels.Read(asset.bytes);
            _meshes = new Mesh[LodCount][];
            for (int l = 0; l < LodCount; l++)
            {
                _meshes[l] = new Mesh[Kinds.Length];
                for (int k = 0; k < Kinds.Length; k++)
                {
                    if (l == 1 && !Kinds[k].Big) continue;   // 기본 줌에선 큰 소품만
                    string name = Kinds[k].Name + "@" + l;
                    if (!models.TryGetValue(name, out var model))
                    {
                        Debug.LogError($"[소품] props.bytes 에 {name} 모델이 없습니다 — 소품을 그리지 않습니다");
                        _meshes = null;
                        return false;
                    }
                    _meshes[l][k] = BuildPropMesh(model, Kinds[k]);
                }
            }
            return true;
        }

        private static float Luma(Color32 c) => (0.3f * c.r + 0.59f * c.g + 0.11f * c.b) / 255f;

        /// <summary>
        /// 키 1 로 정규화. 바위·AllGreen 은 모든 정점, Plant 는 초록 정점만 종류 색으로 바꾸고(원래 명암 비율만 남김) 개체 색조(uv0.y = 1)를 받는다.
        /// Plant 의 꽃잎 등은 원래 색 × 0.8. 정점 색 a = AO (평균을 AoMean 으로).
        /// </summary>
        private static Mesh BuildPropMesh(NatureModel m, in KindInfo info)
        {
            int n = m.Positions.Length;
            float k = 1f / m.Height;
            var verts = new Vector3[n];
            var cols = new Color[n];
            var uvs = new Vector2[n];
            var recolor = new bool[n];
            float sum = 0f, ao = 0f; int nr = 0;
            for (int i = 0; i < n; i++)
            {
                var c = m.Colors[i];
                recolor[i] = info.Mode != Mode.Plant || c.g > c.r;
                if (recolor[i]) { sum += Luma(c); nr++; }
                ao += c.a / 255f;
            }
            float mean = nr > 0 ? sum / nr : 1f;
            float aoScale = AoMean / math.max(ao / math.max(n, 1), 0.05f);
            var baseCol = info.Color.linear;
            for (int i = 0; i < n; i++)
            {
                var c = m.Colors[i];
                verts[i] = m.Positions[i] * k;
                float a = Mathf.Clamp01(c.a / 255f * aoScale);
                Color rgb = recolor[i]
                    ? baseCol * Mathf.Clamp(Luma(c) / math.max(mean, 0.01f), 0.7f, 1.3f)
                    : new Color(c.r / 255f, c.g / 255f, c.b / 255f).linear * 0.8f;
                cols[i] = new Color(rgb.r, rgb.g, rgb.b, a);
                uvs[i] = new Vector2(0f, recolor[i] ? 1f : 0f);
            }
            var mesh = new Mesh { name = "Prop " + m.Name };
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetUVs(0, uvs);
            mesh.SetIndices(m.Indices, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>칸 좌표로 정해지는 32비트 난수 (ForestRenderer 와 같은 식).</summary>
        private static uint Hash(int x, int y)
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}
