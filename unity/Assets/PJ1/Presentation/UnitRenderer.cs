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
    /// 선(스틱) 유닛 그리기. 시뮬레이션 엔티티(Position + Team)를 읽기만 한다.
    /// 매 프레임 Burst Job 으로 화면 안 유닛만 골라 개체 버퍼에 담고, 한 번의 그리기 호출로 그린다 (유닛별 GameObject 없음).
    /// 방향: 공격 대상 → 이동 목표 순으로 바라보고, 둘 다 없으면 마지막 방향을 유지한다.
    /// 동작: 걷기(팔다리 흔들기)·공격(오른팔 내려치기)은 셰이더가 시간으로 움직인다.
    /// </summary>
    public sealed class UnitRenderer : MonoBehaviour
    {
        /// <summary>선 캐릭터 크기 배율 (모델 키 1.8m × 0.55 ≈ 1m, 나무 1.35m 와 어울리게).</summary>
        public const float VisualScale = 0.55f;
        private const float HipY = 0.9f, ShoulderY = 1.42f;

        /// <summary>팀 색 (sRGB): 파랑(플레이어), 빨강, 노랑, 보라.</summary>
        public static readonly Color[] TeamColors =
        {
            new(0.12f, 0.28f, 0.85f), new(0.8f, 0.15f, 0.15f), new(0.85f, 0.72f, 0.1f), new(0.55f, 0.2f, 0.75f),
        };

        public int DrawnCount { get; private set; }

        private TerrainRenderer _terrain;
        private RtsCameraController _camera;
        private InstanceBatch _batch;
        private NativeArray<InstanceData> _instances;
        private NativeHashMap<Entity, float> _facing;
        // 전투 유닛(공격 대상·능력치 있음) / 이동 명령만 있는 유닛 / 그 밖 — 쿼리마다 있는 컴포넌트만 배열로 읽는다
        private EntityQuery _fighters, _movers, _others;
        private bool _hasQuery;
        private NativeArray<float4> _teamColors;

        public void Init(TerrainRenderer terrain, RtsCameraController camera)
        {
            _terrain = terrain;
            _camera = camera;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Units" };
            material.SetFloat("_HipY", HipY);
            material.SetFloat("_ShoulderY", ShoulderY);
            material.SetFloat("_WalkFreq", 9f);
            _batch = new InstanceBatch(BuildStickMesh(), material);
            _facing = new NativeHashMap<Entity, float>(1024, Allocator.Persistent);
            _teamColors = new NativeArray<float4>(TeamColors.Length, Allocator.Persistent);
            for (int i = 0; i < TeamColors.Length; i++)
            {
                var c = TeamColors[i].linear;
                _teamColors[i] = new float4(c.r, c.g, c.b, VisualScale);
            }
        }

        private void LateUpdate()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || _batch == null) return;
            var em = world.EntityManager;
            if (!_hasQuery)
            {
                _fighters = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Position>(), ComponentType.ReadOnly<Team>(), ComponentType.ReadOnly<AttackTarget>(), ComponentType.ReadOnly<Fighter>() },
                });
                _movers = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Position>(), ComponentType.ReadOnly<Team>(), ComponentType.ReadOnly<MoveOrder>() },
                    None = new[] { ComponentType.ReadOnly<AttackTarget>() },
                });
                _others = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Position>(), ComponentType.ReadOnly<Team>() },
                    None = new[] { ComponentType.ReadOnly<AttackTarget>(), ComponentType.ReadOnly<MoveOrder>() },
                });
                _hasQuery = true;
            }
            em.CompleteAllTrackedJobs();   // 시뮬레이션 Job 이 쓰는 중인 값을 읽지 않도록

            int total = _fighters.CalculateEntityCount() + _movers.CalculateEntityCount() + _others.CalculateEntityCount();
            if (!_instances.IsCreated || _instances.Length < total)
            {
                if (_instances.IsCreated) _instances.Dispose();
                _instances = new NativeArray<InstanceData>(math.max(1024, math.ceilpow2(total)), Allocator.Persistent);
            }
            if (_facing.Capacity < total) _facing.Capacity = math.ceilpow2(math.max(total, 16));
            // 죽어 사라진 유닛의 방향 기록이 쌓이지 않게 가끔 비운다
            if (_facing.Count > total * 2 + 1024) _facing.Clear();

            var view = _camera.VisibleGround(3f);
            var count = new NativeArray<int>(1, Allocator.TempJob);
            Gather(_fighters, 0, count, view);
            Gather(_movers, 1, count, view);
            Gather(_others, 2, count, view);

            DrawnCount = count[0];
            _batch.Upload(_instances, DrawnCount);
            var center = new Vector3(view.center.x, 0, view.center.y);
            _batch.Draw(new Bounds(center, new Vector3(view.width, 40f, view.height)));
            count.Dispose();
        }

        /// <summary>쿼리 하나의 유닛을 읽어 화면 안 것만 개체 버퍼 뒤에 붙인다 (kind 0 전투, 1 이동, 2 그 밖).</summary>
        private void Gather(EntityQuery query, int kind, NativeArray<int> count, Rect view)
        {
            if (query.IsEmpty) return;
            var entities = query.ToEntityArray(Allocator.TempJob);
            var positions = query.ToComponentDataArray<Position>(Allocator.TempJob);
            var teams = query.ToComponentDataArray<Team>(Allocator.TempJob);
            var targets = kind == 0 ? query.ToComponentDataArray<AttackTarget>(Allocator.TempJob) : new NativeArray<AttackTarget>(0, Allocator.TempJob);
            var fighters = kind == 0 ? query.ToComponentDataArray<Fighter>(Allocator.TempJob) : new NativeArray<Fighter>(0, Allocator.TempJob);
            var moves = kind == 1 ? query.ToComponentDataArray<MoveOrder>(Allocator.TempJob) : new NativeArray<MoveOrder>(0, Allocator.TempJob);
            new BuildJob
            {
                Entities = entities, Positions = positions, Teams = teams,
                Targets = targets, Fighters = fighters, Moves = moves,
                Facing = _facing,
                TeamColors = _teamColors,
                Corner = _terrain.CornerHeights,
                MapW = _terrain.Map.Width, MapH = _terrain.Map.Height, CellSize = _terrain.Map.CellSize,
                ViewMin = new float2(view.xMin, view.yMin), ViewMax = new float2(view.xMax, view.yMax),
                Out = _instances, Count = count,
            }.Run();
            entities.Dispose(); positions.Dispose(); teams.Dispose(); targets.Dispose(); fighters.Dispose(); moves.Dispose();
        }

        private void OnDestroy()
        {
            _batch?.Dispose();
            if (_instances.IsCreated) _instances.Dispose();
            if (_facing.IsCreated) _facing.Dispose();
            if (_teamColors.IsCreated) _teamColors.Dispose();
        }

        [BurstCompile]
        private struct BuildJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Entities;
            [ReadOnly] public NativeArray<Position> Positions;
            [ReadOnly] public NativeArray<Team> Teams;
            [ReadOnly] public NativeArray<AttackTarget> Targets;   // 길이 0 이면 없음
            [ReadOnly] public NativeArray<Fighter> Fighters;
            [ReadOnly] public NativeArray<MoveOrder> Moves;
            public NativeHashMap<Entity, float> Facing;
            [ReadOnly] public NativeArray<float4> TeamColors;
            [ReadOnly] public NativeArray<float> Corner;
            public int MapW, MapH;
            public float CellSize;
            public float2 ViewMin, ViewMax;
            public NativeArray<InstanceData> Out;
            public NativeArray<int> Count;

            public void Execute()
            {
                int n = Count[0];
                for (int i = 0; i < Entities.Length; i++)
                {
                    float2 p = Positions[i].Value;
                    if (math.any(p < ViewMin) || math.any(p > ViewMax)) continue;   // 화면 밖은 그리지 않는다
                    var e = Entities[i];

                    // 바라볼 곳·걷기·공격
                    bool hasLook = false, moving = false;
                    float2 look = default;
                    float attack = 1f;
                    if (Targets.Length > 0 && Targets[i].Value != Entity.Null)
                    {
                        var target = Targets[i];
                        var f = Fighters[i];
                        look = target.Position; hasLook = true;
                        if (math.distance(p, target.Position) > f.Range) moving = true;
                        else if (f.Cooldown > 0f) attack = (f.Cooldown - f.CooldownLeft) / f.Cooldown;   // 방금 쳤으면 0 → 셰이더가 내려친다
                    }
                    else if (Moves.Length > 0 && Moves[i].HasTarget)
                    {
                        look = Moves[i].Target; hasLook = true; moving = true;
                    }

                    if (!Facing.TryGetValue(e, out float yaw)) yaw = 0f;
                    if (hasLook && math.distancesq(look, p) > 1e-4f)
                    {
                        float2 d = look - p;
                        yaw = math.atan2(d.x, d.y);
                        Facing[e] = yaw;
                    }

                    var team = TeamColors[math.min(Teams[i].Value, TeamColors.Length - 1)];
                    float h = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, p);
                    Out[n++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, h, p.y, yaw),
                        Color = team,
                        Anim = new float4(moving ? 1f : 0f, attack, (e.Index * 0.618034f) % 1f * 6.283f, 0f),
                    };
                }
                Count[0] = n;
            }
        }

        /// <summary>
        /// 선 캐릭터 (모델 키 1.8m, +Z 가 앞): 다리·몸통·팔은 가는 막대, 머리는 작은 각진 구, 오른손에 창.
        /// 몸통·머리띠는 팀 색으로 물들고(uv0.y = 1), 팔다리는 부품 번호(uv0.x)로 셰이더가 흔든다.
        /// </summary>
        private static Mesh BuildStickMesh()
        {
            var k = new MeshKit();
            var skin = new Color(0.86f, 0.8f, 0.72f);
            var white = Color.white;
            const float t = 0.16f;   // 선 두께 (m, 줄이기 전) — 기본 줌에서도 선이 보이게

            k.Part = 1; k.Bar(new Vector3(-0.12f, HipY, 0), new Vector3(-0.16f, 0f, 0), t, skin);   // 왼다리
            k.Part = 2; k.Bar(new Vector3(0.12f, HipY, 0), new Vector3(0.16f, 0f, 0), t, skin);     // 오른다리
            k.Part = 0;
            k.TeamTint = true;
            k.Bar(new Vector3(0, HipY - 0.05f, 0), new Vector3(0, ShoulderY + 0.05f, 0), t * 1.6f, white);   // 몸통 (팀 색)
            k.TeamTint = false;
            k.Bar(new Vector3(-0.2f, ShoulderY, 0), new Vector3(0.2f, ShoulderY, 0), t, skin);              // 어깨
            k.Blob(new Vector3(0, ShoulderY + 0.27f, 0), 0.17f, skin, 5, 3);                                // 머리
            k.Part = 3; k.Bar(new Vector3(-0.2f, ShoulderY, 0), new Vector3(-0.26f, 0.88f, 0.08f), t, skin);   // 왼팔
            k.Part = 4; k.Bar(new Vector3(0.2f, ShoulderY, 0), new Vector3(0.28f, 0.95f, 0.22f), t, skin);     // 오른팔
            k.Bar(new Vector3(0.28f, 0.6f, -0.35f), new Vector3(0.28f, 1.95f, 0.95f), 0.07f, new Color(0.45f, 0.3f, 0.17f));   // 창 자루
            k.Bar(new Vector3(0.28f, 1.95f, 0.95f), new Vector3(0.28f, 2.15f, 1.14f), 0.1f, new Color(0.8f, 0.8f, 0.84f));     // 창날
            return k.ToMesh("StickFigure");
        }

    }
}
