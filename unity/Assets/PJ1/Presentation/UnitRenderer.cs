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
    /// 3D 유닛 그리기 (KayKit 로우폴리 모델 + 구운 뼈 동작). <see cref="Battlefield"/> 의 엔티티를 읽기만 한다.
    /// 매 프레임 Burst Job 으로 화면 안 유닛만 골라 개체 버퍼에 담고, (팀, 병종) 스킨 메시마다 한 번씩 그린다 (유닛별 GameObject 없음, 최대 팀 4 × 병종 14 호출).
    /// 직교 카메라라 모든 유닛이 같은 크기로 보이므로, 줌과 화면 안 유닛 수로 LOD(<see cref="Lod"/>) 하나를 골라 전체에 쓴다.
    /// 스킨은 <see cref="Skins"/> (팀별·병종별, 없으면 <see cref="SkinSettings.ForTeams"/>) 로 Init 때 메시를 만든다.
    /// 위치는 틱 시작 위치(TickStart)와 지금 위치 사이를 <see cref="TickAlpha"/> 로 보간해 틱 사이에도 부드럽게 움직인다.
    /// 방향은 Facing, 걷기는 누적 이동 거리(걸음과 다리가 맞게), 공격은 마지막 공격 뒤 지난 시간으로 셰이더가 움직인다.
    /// <see cref="ViewerTeam"/> 이 정해져 있으면 그 팀이 지금 보지 못하는 칸의 적과 숨은 적은 그리지 않는다.
    /// </summary>
    public sealed class UnitRenderer : MonoBehaviour
    {
        /// <summary>유닛 크기 배율 (모델 키 1.8 × 0.55 ≈ 1m, 나무 1.35m 와 어울리게).</summary>
        public const float VisualScale = 0.55f;
        /// <summary>걷기 한 주기(두 걸음) 동안 가는 거리(m): 누적 이동 거리를 이 길이마다 걷기 동작 한 번으로 바꾼다.</summary>
        public const float StrideLength = 0.9f;
        /// <summary>말 달리기 한 주기 동안 가는 거리(m).</summary>
        public const float RideStrideLength = 2.2f;
        /// <summary>LOD 를 고르는 기준: 유닛 1m 가 화면에서 이 픽셀 이상이면 가까운 모델 (0), 다음 값 이상이면 중간 (1), 아니면 먼 모델 (2).</summary>
        public const float Lod0Pixels = 40f, Lod1Pixels = 15f;
        /// <summary>화면 안 유닛이 이보다 많으면 한 단계 간단한 LOD 를 쓴다 (내장 그래픽 기준 삼각형 수 제한).</summary>
        public const int Lod0MaxUnits = 400, Lod1MaxUnits = 2500;

        /// <summary>팀 색 (sRGB): 파랑(플레이어), 빨강, 노랑, 보라.</summary>
        public static readonly Color[] TeamColors =
        {
            new(0.12f, 0.28f, 0.85f), new(0.8f, 0.15f, 0.15f), new(0.85f, 0.72f, 0.1f), new(0.55f, 0.2f, 0.75f),
        };

        /// <summary>그릴 전장. null 이면 아무것도 그리지 않는다.</summary>
        public Battlefield Source { get; set; }

        /// <summary>화면을 보는 팀 (안개·은신 기준). 음수면 모두 보인다.</summary>
        public int ViewerTeam { get; set; } = -1;

        /// <summary>지난 틱 이후 지난 시간 / 틱 길이 (0~1). 게임 진행 쪽이 매 프레임 넣는다. 1 이면 보간 없이 지금 위치.</summary>
        public float TickAlpha { get; set; } = 1f;

        /// <summary>진행 중인 플레이 (있으면 보간 비율을 여기서 읽는다).</summary>
        public PlayGame Game { get; set; }

        /// <summary>팀별·병종별 스킨 ([팀][병종 번호]). Init 전에 넣는다. null 이면 내 팀은 저장값, 나머지는 무작위.</summary>
        public UnitSkin[][] Skins { get; set; }

        public int DrawnCount { get; private set; }
        /// <summary>이번 프레임에 쓴 LOD (0 가까이 ~ 2 멀리).</summary>
        public int Lod { get; private set; }
        private int _fogVersion = -1;

        private TerrainRenderer _terrain;
        private RtsCameraController _camera;
        private MultiMeshBatch[] _batches;
        private NativeArray<InstanceData> _instances, _sorted;
        private NativeArray<int> _keys, _starts;
        private int _typeCount;
        private EntityQuery _units;
        private World _queryWorld;
        private NativeArray<float4> _teamColors;
        private NativeArray<byte> _noVision;

        public void Init(TerrainRenderer terrain, RtsCameraController camera)
        {
            _terrain = terrain;
            _camera = camera;
            var material = UnitMeshes.CreateMaterial();
            _batches = new MultiMeshBatch[UnitMeshes.LodCount];
            for (int l = 0; l < _batches.Length; l++) _batches[l] = new MultiMeshBatch(BuildMeshes(l), material);
            _starts = new NativeArray<int>(_batches[0].MeshCount + 1, Allocator.Persistent);
            _teamColors = new NativeArray<float4>(TeamColors.Length, Allocator.Persistent);
            for (int i = 0; i < TeamColors.Length; i++)
            {
                var c = TeamColors[i].linear;
                _teamColors[i] = new float4(c.r, c.g, c.b, VisualScale);
            }
            _noVision = new NativeArray<byte>(0, Allocator.Persistent);
        }

        private void LateUpdate()
        {
            var field = Source;
            if (field == null || _batches == null || !field.World.IsCreated) { DrawnCount = 0; return; }
            var em = field.EntityManager;
            if (_queryWorld != field.World)
            {
                _units = em.CreateEntityQuery(
                    ComponentType.ReadOnly<Position>(), ComponentType.ReadOnly<TickStart>(), ComponentType.ReadOnly<Team>(),
                    ComponentType.ReadOnly<Facing>(), ComponentType.ReadOnly<UnitMotion>(), ComponentType.ReadOnly<UnitCombat>(),
                    ComponentType.ReadOnly<UnitStealth>(), ComponentType.ReadOnly<UnitCore>());
                _queryWorld = field.World;
            }
            em.CompleteAllTrackedJobs();   // 시뮬레이션 Job 이 쓰는 중인 값을 읽지 않도록
            if (Game != null) TickAlpha = Game.TickAlpha;

            // 전장의 안개: 보는 팀의 시야가 바뀌었을 때만 지형 안개 텍스처를 고친다
            if (ViewerTeam >= 0)
            {
                var sight = field.VisionOf((byte)ViewerTeam);
                if (sight.Version != _fogVersion) { _terrain.UpdateFog(sight.States); _fogVersion = sight.Version; }
            }

            int total = _units.CalculateEntityCount();
            if (!_instances.IsCreated || _instances.Length < total)
            {
                if (_instances.IsCreated) { _instances.Dispose(); _sorted.Dispose(); _keys.Dispose(); }
                int cap = math.max(1024, math.ceilpow2(total));
                _instances = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _sorted = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _keys = new NativeArray<int>(cap, Allocator.Persistent);
            }

            var view = _camera.VisibleGround(3f);
            var count = new NativeArray<int>(1, Allocator.TempJob);
            if (total > 0)
            {
                var vision = ViewerTeam >= 0 ? field.VisionOf((byte)ViewerTeam).States : _noVision.AsReadOnly();
                var positions = _units.ToComponentDataArray<Position>(Allocator.TempJob);
                var starts = _units.ToComponentDataArray<TickStart>(Allocator.TempJob);
                var teams = _units.ToComponentDataArray<Team>(Allocator.TempJob);
                var facings = _units.ToComponentDataArray<Facing>(Allocator.TempJob);
                var motions = _units.ToComponentDataArray<UnitMotion>(Allocator.TempJob);
                var combats = _units.ToComponentDataArray<UnitCombat>(Allocator.TempJob);
                var stealths = _units.ToComponentDataArray<UnitStealth>(Allocator.TempJob);
                var cores = _units.ToComponentDataArray<UnitCore>(Allocator.TempJob);
                new BuildJob
                {
                    Positions = positions, Starts = starts, Teams = teams, Facings = facings,
                    Motions = motions, Combats = combats, Stealths = stealths, Cores = cores,
                    TypeCount = _typeCount,
                    Alpha = math.saturate(TickAlpha),
                    Viewer = ViewerTeam, Vision = vision,
                    TeamColors = _teamColors,
                    Corner = _terrain.CornerHeights,
                    MapW = _terrain.Map.Width, MapH = _terrain.Map.Height, CellSize = _terrain.Map.CellSize,
                    ViewMin = new float2(view.xMin, view.yMin), ViewMax = new float2(view.xMax, view.yMax),
                    Out = _instances, Keys = _keys, Sorted = _sorted, MeshStarts = _starts, Count = count,
                }.Run();
                positions.Dispose(); starts.Dispose(); teams.Dispose(); facings.Dispose();
                motions.Dispose(); combats.Dispose(); stealths.Dispose(); cores.Dispose();
            }

            DrawnCount = count[0];
            count.Dispose();
            if (DrawnCount == 0) return;
            Lod = ChooseLod(_camera.Camera, DrawnCount);
            var center = new Vector3(view.center.x, 0, view.center.y);
            _batches[Lod].Draw(_sorted, DrawnCount, _starts, new Bounds(center, new Vector3(view.width, 40f, view.height)));
        }

        /// <summary>유닛 1m 가 화면에서 몇 픽셀인지와 그릴 유닛 수로 LOD 를 고른다.</summary>
        public static int ChooseLod(Camera cam, int count)
        {
            float pixelsPerMeter = cam != null && cam.orthographic ? cam.pixelHeight / (2f * cam.orthographicSize) : 10f;
            int lod = pixelsPerMeter >= Lod0Pixels ? 0 : pixelsPerMeter >= Lod1Pixels ? 1 : 2;
            if (lod == 0 && count > Lod0MaxUnits) lod = 1;
            if (lod == 1 && count > Lod1MaxUnits) lod = 2;
            return lod;
        }

        private void OnDestroy()
        {
            if (_batches != null) foreach (var b in _batches) b?.Dispose();
            if (_instances.IsCreated) { _instances.Dispose(); _sorted.Dispose(); _keys.Dispose(); }
            if (_starts.IsCreated) _starts.Dispose();
            if (_teamColors.IsCreated) _teamColors.Dispose();
            if (_noVision.IsCreated) _noVision.Dispose();
        }

        [BurstCompile]
        private struct BuildJob : IJob
        {
            [ReadOnly] public NativeArray<Position> Positions;
            [ReadOnly] public NativeArray<TickStart> Starts;
            [ReadOnly] public NativeArray<Team> Teams;
            [ReadOnly] public NativeArray<Facing> Facings;
            [ReadOnly] public NativeArray<UnitMotion> Motions;
            [ReadOnly] public NativeArray<UnitCombat> Combats;
            [ReadOnly] public NativeArray<UnitStealth> Stealths;
            [ReadOnly] public NativeArray<UnitCore> Cores;
            public int TypeCount;
            public float Alpha;
            public int Viewer;
            [ReadOnly] public NativeArray<byte>.ReadOnly Vision;   // 길이 0 이면 안개 없음
            [ReadOnly] public NativeArray<float4> TeamColors;
            [ReadOnly] public NativeArray<float> Corner;
            public int MapW, MapH;
            public float CellSize;
            public float2 ViewMin, ViewMax;
            public NativeArray<InstanceData> Out, Sorted;
            public NativeArray<int> Keys, MeshStarts;   // Keys = 개체별 메시 번호, MeshStarts = 메시별 시작 위치 (길이 메시 수 + 1)
            public NativeArray<int> Count;

            public void Execute()
            {
                int n = Count[0];
                float half = 0.5f * CellSize;
                for (int i = 0; i < Positions.Length; i++)
                {
                    float2 p = math.lerp(Starts[i].Value, Positions[i].Value, Alpha);
                    if (math.any(p < ViewMin) || math.any(p > ViewMax)) continue;   // 화면 밖은 그리지 않는다
                    byte team = Teams[i].Value;

                    // 보는 팀 기준: 적은 지금 보이는 칸에 있고 숨지 않았을 때만
                    if (Viewer >= 0 && team != Viewer)
                    {
                        if (Stealths[i].IsHiddenFrom(team, (byte)Viewer)) continue;
                        if (Vision.Length > 0)
                        {
                            int cx = (int)math.floor((p.x + MapW * half) / CellSize), cy = (int)math.floor((p.y + MapH * half) / CellSize);
                            if (cx < 0 || cy < 0 || cx >= MapW || cy >= MapH || Vision[cy * MapW + cx] != 2) continue;
                        }
                    }

                    float2 f = Facings[i].Value;
                    float yaw = math.atan2(f.x, f.y);
                    var motion = Motions[i];
                    var combat = Combats[i];
                    // 방금 친 유닛은 0 부터 커지며 셰이더가 내려친다. 대상이 없으면 쉬는 자세
                    float attack = combat.Target != Entity.Null ? math.min(combat.TimeSinceAttack, 1f) : 1f;
                    float stride = Cores[i].Stats.Mounted ? RideStrideLength : StrideLength;
                    float phase = motion.DistanceTravelled / stride * 6.2831853f;

                    float h = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, p);
                    int type = math.clamp(Cores[i].TypeId, 0, TypeCount - 1);   // 능력치로만 만든 유닛(-1)은 첫 병종 모양
                    Keys[n] = math.min(team, TeamColors.Length - 1) * TypeCount + type;
                    Out[n++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, h, p.y, yaw),
                        Color = TeamColors[math.min(team, TeamColors.Length - 1)],
                        Anim = new float4(motion.IsMoving ? 1f : 0f, attack, phase, 0f),
                    };
                }
                Count[0] = n;

                // 메시 번호 순으로 세어 나누기 (메시마다 버퍼 한 구간)
                for (int m = 0; m < MeshStarts.Length; m++) MeshStarts[m] = 0;
                for (int k = 0; k < n; k++) MeshStarts[Keys[k] + 1]++;
                for (int m = 1; m < MeshStarts.Length; m++) MeshStarts[m] += MeshStarts[m - 1];
                for (int k = 0; k < n; k++)
                {
                    int key = Keys[k];
                    int at = MeshStarts[key]++;
                    Sorted[at] = Out[k];
                }
                for (int m = MeshStarts.Length - 1; m > 0; m--) MeshStarts[m] = MeshStarts[m - 1];   // 채우며 밀린 시작 위치 되돌리기
                MeshStarts[0] = 0;
            }
        }

        /// <summary>
        /// 팀 × 병종 스킨 메시 (번호 = 팀 × 병종 수 + 병종). 같은 병종·같은 스킨이면 메시를 함께 쓴다.
        /// </summary>
        private Mesh[] BuildMeshes(int lod)
        {
            var types = UnitCatalog.All;
            _typeCount = types.Count;
            int teams = TeamColors.Length;
            var skins = Skins ?? SkinSettings.ForTeams(teams, ViewerTeam >= 0 ? ViewerTeam : 0, 1u);
            var cache = new System.Collections.Generic.Dictionary<(int, UnitSkin), Mesh>();   // LOD 마다 따로
            var meshes = new Mesh[teams * _typeCount];
            for (int t = 0; t < teams; t++)
                for (int i = 0; i < _typeCount; i++)
                {
                    var skin = t < skins.Length && skins[t] != null && i < skins[t].Length ? skins[t][i] : UnitSkinCatalog.ByType[i].Default;
                    skin = UnitSkinCatalog.ByType[i].Sanitize(skin);
                    if (!cache.TryGetValue((i, skin), out var mesh)) cache[(i, skin)] = mesh = UnitMeshes.Build(types[i], skin, lod);
                    meshes[t * _typeCount + i] = mesh;
                }
            return meshes;
        }

    }
}
