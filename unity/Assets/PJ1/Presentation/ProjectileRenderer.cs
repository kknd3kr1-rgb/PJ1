using PJ1.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 화살·석궁 볼트·투석기 돌 그리기. 시뮬레이션의 <see cref="Projectile"/> 엔티티를 읽기만 한다.
    /// 매 프레임 Burst Job 으로 화면 안 투사체만 골라 화살·볼트·돌 세 메시로 나눠 한 번씩 그린다 (그리기 호출 최대 3번, 돌이 떠 있으면 땅 그림자 1번 더).
    /// 높이는 출발점→목표점 진행도로 포물선을 그리고(볼트는 낮게), 날아가는 방향으로 기울인다.
    /// 보는 팀이 지금 보지 못하는 칸의 투사체는 그리지 않는다.
    /// </summary>
    public sealed class ProjectileRenderer : MonoBehaviour
    {
        /// <summary>화살이 가장 높이 뜨는 높이 = 날아갈 거리 × 이 값 (볼트는 <see cref="BoltArc"/>).</summary>
        public const float ArrowArc = 0.16f, BoltArc = 0.05f, StoneArc = 0.3f;
        /// <summary>투석기 돌이 떠나는 높이 (m, 던지는 팔 끝, 설계 13-11).</summary>
        public const float StoneLaunchHeight = 1.4f;
        /// <summary>쏘는 높이·맞는 높이 (m, 사람 가슴께).</summary>
        public const float LaunchHeight = 0.6f, HitHeight = 0.45f;

        public Battlefield Source { get; set; }
        /// <summary>보간 비율·보는 팀을 함께 쓴다.</summary>
        public UnitRenderer Units { get; set; }
        public int DrawnCount { get; private set; }

        private TerrainRenderer _terrain;
        private RtsCameraController _camera;
        private MultiMeshBatch _batch;
        private NativeArray<InstanceData> _out, _sorted;
        private NativeArray<int> _keys, _starts;
        private NativeArray<byte> _noVision;
        private EntityQuery _query;
        private World _queryWorld;
        private float _boltSpeed;
        private InstanceBatch _stoneShadow;          // 떠 있는 돌의 땅 그림자: 높이와 떨어질 곳이 읽힌다 (돌이 있을 때만 그리기 호출 1번)
        private NativeArray<InstanceData> _shadowData;
        private const int MaxStoneShadows = 64;

        public void Init(TerrainRenderer terrain, RtsCameraController camera)
        {
            _terrain = terrain;
            _camera = camera;
            var material = new Material(Resources.Load<Shader>("PJ1/Projectile")) { name = "PJ1 Projectiles" };
            _batch = new MultiMeshBatch(new[] { ArrowMesh(), BoltMesh(), StoneMesh() }, material);
            _starts = new NativeArray<int>(4, Allocator.Persistent);
            _noVision = new NativeArray<byte>(0, Allocator.Persistent);
            var quad = new Mesh { name = "PJ1 Stone Shadow", vertices = new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) }, triangles = new[] { 0, 2, 1, 0, 3, 2 } };
            _stoneShadow = new InstanceBatch(quad, new Material(Resources.Load<Shader>("PJ1/UnitShadow")) { name = "PJ1 Stone Shadow" });
            _shadowData = new NativeArray<InstanceData>(MaxStoneShadows, Allocator.Persistent);
            _boltSpeed = UnitCatalog.Crossbowman.Stats.ProjectileSpeed - 0.5f;   // 석궁 볼트는 화살보다 빠르다 (화살 22·25, 볼트 35 m/s)
        }

        /// <summary>
        /// 화살: 가는 나무 대 + 쇠 촉 + 흰 깃 (길이 0.75m, +Z 가 앞) + 뒤로 가늘어지는 옅은 꼬리.
        /// 2026-12-27: 길이 1m·굵기 7cm 는 줌인하면 병사만 한 통나무로 보였다. 멀리서는 <see cref="WidthScale"/> 로 굵힌다.
        /// </summary>
        public static Mesh ArrowMesh()
        {
            var k = new MeshKit();
            k.Bar(new Vector3(0, 0, -0.38f), new Vector3(0, 0, 0.28f), 0.04f, new Color(0.62f, 0.46f, 0.28f));
            k.Bar(new Vector3(0, 0, 0.27f), new Vector3(0, 0, 0.38f), 0.06f, new Color(0.6f, 0.61f, 0.65f));
            var white = new Color(0.9f, 0.88f, 0.8f);
            k.Quad(new Vector3(0, 0, -0.38f), new Vector3(0, 0, -0.2f), new Vector3(0, 0.07f, -0.25f), new Vector3(0, 0.07f, -0.4f), white);
            k.Quad(new Vector3(-0.07f, 0, -0.4f), new Vector3(0, 0, -0.2f), new Vector3(0.07f, 0, -0.4f), new Vector3(0, 0, -0.38f), white);
            Tail(k, -0.38f, 1.0f, 0.05f, new Color(0.42f, 0.44f, 0.28f));
            return k.ToMesh("PJ1 Arrow");
        }

        /// <summary>날아온 자취: 뒤로 가늘어지는 두 면 (엇갈려 어느 각도에서도 보임). 불투명이라 풀밭보다 조금만 밝은 색을 쓴다.</summary>
        private static void Tail(MeshKit k, float from, float length, float width, Color color)
        {
            float w = width * 0.5f;
            var tip = new Vector3(0, 0, from - length);
            k.Tri(new Vector3(-w, 0, from), new Vector3(w, 0, from), tip, color);
            k.Tri(new Vector3(0, -w, from), new Vector3(0, w, from), tip, color);
        }

        /// <summary>1m 가 이만큼 적은 픽셀로 보이면 화살·볼트를 굵혀 대가 한 픽셀 남짓은 되게 한다 (기본 줌 13.5px 에서 약 2배, 최대 2.4배).</summary>
        public static float WidthScale(float pixelsPerMeter) => math.clamp(27f / math.max(1f, pixelsPerMeter), 1f, 2.4f);

        /// <summary>석궁 볼트: 짧고 굵은 대 + 넓은 촉.</summary>
        public static Mesh BoltMesh()
        {
            var k = new MeshKit();
            k.Bar(new Vector3(0, 0, -0.24f), new Vector3(0, 0, 0.14f), 0.06f, new Color(0.3f, 0.2f, 0.11f));
            k.Bar(new Vector3(0, 0, 0.13f), new Vector3(0, 0, 0.28f), 0.09f, new Color(0.5f, 0.52f, 0.57f));
            Tail(k, -0.24f, 1.5f, 0.06f, new Color(0.5f, 0.52f, 0.5f));   // 화살보다 빨라 자취가 길고 쇠빛
            return k.ToMesh("PJ1 Bolt");
        }

        /// <summary>투석기 돌: 울퉁불퉁한 돌덩이 (지름 약 0.7m, 범위 투사체 <see cref="Projectile.Splash"/>).</summary>
        public static Mesh StoneMesh()
        {
            var k = new MeshKit();
            k.Blob(Vector3.zero, 0.34f, new Color(0.52f, 0.5f, 0.47f), 6, 3);
            k.Blob(new Vector3(0.12f, 0.1f, -0.06f), 0.2f, new Color(0.6f, 0.58f, 0.54f), 5, 2);
            return k.ToMesh("PJ1 Stone");
        }

        private void LateUpdate()
        {
            var field = Source;
            DrawnCount = 0;
            if (field == null || _batch == null || !field.World.IsCreated) return;
            var em = field.EntityManager;
            if (_queryWorld != field.World)
            {
                _query = em.CreateEntityQuery(ComponentType.ReadOnly<Projectile>());
                _queryWorld = field.World;
            }
            em.CompleteAllTrackedJobs();
            int total = _query.CalculateEntityCount();
            if (total == 0) return;
            if (!_out.IsCreated || _out.Length < total)
            {
                if (_out.IsCreated) { _out.Dispose(); _sorted.Dispose(); _keys.Dispose(); }
                int cap = math.max(1024, math.ceilpow2(total));
                _out = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _sorted = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _keys = new NativeArray<int>(cap, Allocator.Persistent);
            }

            int viewer = Units != null ? Units.ViewerTeam : -1;
            var view = _camera.VisibleGround(3f);
            var count = new NativeArray<int>(1, Allocator.TempJob);
            var shots = _query.ToComponentDataArray<Projectile>(Allocator.TempJob);
            new BuildJob
            {
                Shots = shots,
                BoltSpeed = _boltSpeed,
                Width = WidthScale(FxRules.PixelsPerMeter(_camera.Camera)),
                Alpha = Units != null ? math.saturate(Units.TickAlpha) : 1f,
                Dt = SimTime.TickSeconds,
                Vision = viewer >= 0 ? field.VisionOf((byte)viewer).States : _noVision.AsReadOnly(),
                Corner = _terrain.CornerHeights,
                MapW = _terrain.Map.Width, MapH = _terrain.Map.Height, CellSize = _terrain.Map.CellSize,
                ViewMin = new float2(view.xMin, view.yMin), ViewMax = new float2(view.xMax, view.yMax),
                Out = _out, Keys = _keys, Sorted = _sorted, MeshStarts = _starts, Count = count,
            }.Run();
            shots.Dispose();
            DrawnCount = count[0];
            count.Dispose();
            if (DrawnCount == 0) return;
            var center = new Vector3(view.center.x, 0, view.center.y);
            var bounds = new Bounds(center, new Vector3(view.width, 60f, view.height));
            _batch.Draw(_sorted, DrawnCount, _starts, bounds);
            int stones = GraphicsOptions.Shadows ? math.min(DrawnCount - _starts[2], MaxStoneShadows) : 0;
            for (int i = 0; i < stones; i++)
            {
                var s = _sorted[_starts[2] + i];
                float ground = _terrain.HeightAt(s.PosYaw.xz);
                float up = math.max(0f, s.PosYaw.y - ground);
                s.PosYaw.y = ground;
                s.Color.w = 1f + math.min(up * 0.06f, 0.6f);   // 높이 뜰수록 넓게 (2 를 넘으면 셰이더가 건물 그림자로 본다)
                _shadowData[i] = s;
            }
            _stoneShadow.Upload(_shadowData, stones);
            _stoneShadow.Draw(bounds);
        }

        private void OnDestroy()
        {
            _batch?.Dispose();
            _stoneShadow?.Dispose();
            if (_shadowData.IsCreated) _shadowData.Dispose();
            if (_out.IsCreated) { _out.Dispose(); _sorted.Dispose(); _keys.Dispose(); }
            if (_starts.IsCreated) _starts.Dispose();
            if (_noVision.IsCreated) _noVision.Dispose();
        }

        [BurstCompile]
        private struct BuildJob : IJob
        {
            [ReadOnly] public NativeArray<Projectile> Shots;
            public float BoltSpeed, Width;
            public float Alpha, Dt;
            [ReadOnly] public NativeArray<byte>.ReadOnly Vision;
            [ReadOnly] public NativeArray<float> Corner;
            public int MapW, MapH;
            public float CellSize;
            public float2 ViewMin, ViewMax;
            public NativeArray<InstanceData> Out, Sorted;
            public NativeArray<int> Keys, MeshStarts;
            public NativeArray<int> Count;

            public void Execute()
            {
                int n = 0;
                float half = 0.5f * CellSize;
                for (int i = 0; i < Shots.Length; i++)
                {
                    var s = Shots[i];
                    float2 to = s.TargetPosition - s.Position;
                    float rest = math.length(to);
                    float2 dir = rest > 1e-4f ? to / rest : math.normalizesafe(s.Position - s.Start, new float2(0, 1));
                    // 틱 사이 보간: 지난 틱 자리(한 틱 덜 간 곳)에서 지금 자리로
                    float step = math.min(s.Speed * Dt, math.distance(s.Start, s.Position));
                    float2 p = s.Position - dir * step * (1f - Alpha);
                    if (math.any(p < ViewMin) || math.any(p > ViewMax)) continue;
                    if (Vision.Length > 0)
                    {
                        int cx = (int)math.floor((p.x + MapW * half) / CellSize), cy = (int)math.floor((p.y + MapH * half) / CellSize);
                        if (cx < 0 || cy < 0 || cx >= MapW || cy >= MapH || Vision[cy * MapW + cx] != 2) continue;
                    }

                    bool stone = s.Splash > 0f;
                    bool bolt = !stone && s.Speed >= BoltSpeed;
                    float total = math.distance(s.Start, s.TargetPosition);
                    float done = math.distance(s.Start, p);
                    float t = total > 1e-3f ? math.saturate(done / total) : 1f;
                    float arc = (stone ? StoneArc : bolt ? BoltArc : ArrowArc) * total;
                    float h0 = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, s.Start) + (stone ? StoneLaunchHeight : LaunchHeight);
                    float h1 = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, s.TargetPosition) + HitHeight;
                    float y = math.lerp(h0, h1, t) + 4f * arc * t * (1f - t);
                    // 기울기: 높이 변화 / 수평 거리
                    float slope = total > 1e-3f ? ((h1 - h0) + 4f * arc * (1f - 2f * t)) / total : 0f;

                    Keys[n] = stone ? 2 : bolt ? 1 : 0;
                    Out[n++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, y, p.y, math.atan2(dir.x, dir.y)),
                        Color = new float4(stone ? 1f : Width, 1, 1, 1),
                        Anim = new float4(math.atan(slope), 0, 0, 0),
                    };
                }
                Count[0] = n;
                // 메시 번호(0 화살, 1 볼트, 2 돌) 순으로 나누기
                for (int m = 0; m < 4; m++) MeshStarts[m] = 0;
                for (int k = 0; k < n; k++) MeshStarts[Keys[k] + 1]++;
                MeshStarts[2] += MeshStarts[1];
                MeshStarts[3] += MeshStarts[2];
                int a = 0, b = MeshStarts[1], c = MeshStarts[2];
                for (int k = 0; k < n; k++) Sorted[Keys[k] == 0 ? a++ : Keys[k] == 1 ? b++ : c++] = Out[k];
            }
        }
    }
}
