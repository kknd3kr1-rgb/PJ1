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
        /// <summary>LOD 를 고르는 기준: 유닛 1m 가 화면에서 이 픽셀 이상이면 가까운 모델 (0), 다음 값 이상이면 중간 (1), 아니면 먼 모델 (2).</summary>
        public const float Lod0Pixels = 40f, Lod1Pixels = 15f;
        /// <summary>화면 안 유닛이 이보다 많으면 한 단계 간단한 LOD 를 쓴다 (내장 그래픽 기준 삼각형 수 제한).</summary>
        public const int Lod0MaxUnits = 400, Lod1MaxUnits = 2500;
        /// <summary>유닛 수 때문에 간단한 LOD 로 바꾼 뒤에는 상한의 이 비율 아래로 줄어야 자세한 LOD 로 돌아간다 (상한 근처에서 모든 유닛 모양이 깜빡이지 않게).</summary>
        public const float LodReturnRatio = 0.85f;

        /// <summary>고를 수 있는 팀 색 (sRGB, 게임 설정 13-13).</summary>
        private static readonly (string Name, Color Color)[] NormalPalette =
        {
            ("파랑", new(0.17f, 0.31f, 0.72f)), ("빨강", new(0.72f, 0.2f, 0.18f)), ("노랑", new(0.8f, 0.68f, 0.2f)), ("보라", new(0.56f, 0.24f, 0.62f)),   // 형광처럼 튀지 않게 채도를 낮춤 (G3 2026-12-25)
            ("하늘", new(0.22f, 0.62f, 0.7f)), ("주황", new(0.84f, 0.44f, 0.16f)), ("분홍", new(0.84f, 0.45f, 0.62f)), ("흰색", new(0.82f, 0.82f, 0.82f)),
        };

        /// <summary>
        /// 색약용 팀 색 (사용자 결정 2026-12-27): 적색·녹색·청색 색약을 흉내 내 가장 비슷한 두 색의 차이(CIEDE2000)가 커지게 골랐다 —
        /// 기본 네 팀 30, 여덟 색 가운데 아무 넷 19 이상 (기본 묶음은 파랑·보라가 적색약에서 3). 저장 파일은 색 번호를 적으므로 칸 수는 같아야 한다.
        /// </summary>
        private static readonly (string Name, Color Color)[] SafePalette =
        {
            ("파랑", new(0.19f, 0.25f, 0.83f)), ("빨강", new(0.7f, 0.08f, 0.06f)), ("노랑", new(0.96f, 0.86f, 0.36f)), ("흰색", new(0.86f, 0.93f, 0.95f)),
            ("하늘", new(0.35f, 0.74f, 0.96f)), ("주황", new(0.79f, 0.49f, 0.07f)), ("자주", new(0.47f, 0.09f, 0.35f)), ("초록", new(0.07f, 0.54f, 0.44f)),
        };

        /// <summary>지금 쓰는 팀 색 묶음 (접근성 옵션).</summary>
        public static (string Name, Color Color)[] Palette => AccessibilityOptions.SafeColors ? SafePalette : NormalPalette;

        private static int[] _picked;

        /// <summary>팀 색을 정한다 (화면을 차리기 전에). null 이면 기본 순서.</summary>
        public static void SetTeamColors(int[] indices)
        {
            _picked = GameSetup.DistinctColors(indices, TeamColors.Length, NormalPalette.Length);
            RefreshTeamColors();
        }

        /// <summary>고른 번호 그대로 지금 묶음의 색을 다시 넣는다 (게임 중에 색약용 색을 켜고 끌 때도).</summary>
        public static void RefreshTeamColors()
        {
            var palette = Palette;
            for (int t = 0; t < TeamColors.Length; t++) TeamColors[t] = palette[_picked != null ? _picked[t] : t].Color;
            UnitIcons.Clear();   // 병종 아이콘은 팀 색으로 그려 둔 그림이다
        }

        /// <summary>지금 판의 팀 색 (sRGB): 기본은 파랑(플레이어), 빨강, 노랑, 보라.</summary>
        public static readonly Color[] TeamColors =
        {
            NormalPalette[0].Color, NormalPalette[1].Color, NormalPalette[2].Color, NormalPalette[3].Color,
        };

        /// <summary>그릴 전장. null 이면 아무것도 그리지 않는다.</summary>
        public Battlefield Source
        {
            get => _source;
            set
            {
                if (_source == value) return;
                if (_source != null) _source.Ticked -= CollectDeaths;
                _source = value;
                _corpseCount = 0;
                if (_source != null) _source.Ticked += CollectDeaths;   // 틱마다 죽은 유닛을 모은다 (한 프레임에 틱이 여러 번 돌아도 놓치지 않게)
            }
        }
        private Battlefield _source;

        /// <summary>화면 시계(초). 비우면 Time.time. 미리보기 도구는 시뮬레이션 시간을 넣는다.</summary>
        public System.Func<float> Clock { get; set; }
        private float Now => Clock?.Invoke() ?? Time.time;

        /// <summary>시체: 쓰러지는 동작 뒤 누워 있다가 <see cref="CorpseSinkStart"/> 초부터 땅으로 스며 <see cref="CorpseSeconds"/> 초에 사라진다. 최대 <see cref="MaxCorpses"/> 구(넘으면 오래된 것부터).</summary>
        public const float CorpseSeconds = 10f, CorpseSinkStart = 8f, CorpseFallSeconds = 0.8f;
        public const int MaxCorpses = 2000;

        /// <summary>그리는 중인 시체 수 (화면 밖 포함, 사라질 때가 지난 것 제외).</summary>
        public int CorpseCount { get; private set; }

        private struct Corpse
        {
            public float2 Position;
            public float Yaw;
            public int Type;
            public byte Team;
            public float Time;
        }
        private NativeArray<Corpse> _corpses;
        private int _corpseNext, _corpseCount;

        /// <summary>이번 틱에 죽은 유닛을 시체 목록(고리 버퍼)에 넣는다.</summary>
        private void CollectDeaths()
        {
            var dead = _source.DeadThisTick;
            if (dead.Length == 0) return;
            if (!_corpses.IsCreated) _corpses = new NativeArray<Corpse>(MaxCorpses, Allocator.Persistent);
            float now = Now;
            for (int i = 0; i < dead.Length; i++)
            {
                var d = dead[i];
                _corpses[_corpseNext] = new Corpse
                {
                    Position = d.Position,
                    Yaw = math.atan2(d.Facing.x, d.Facing.y),
                    Type = MeshTypeOf(d.TypeId, _typeCount, false, false),   // 공성 병기 잔해는 접힌 모양 그대로 (쓰러짐 동작은 사람 뼈만 움직인다)
                    Team = d.Team,
                    Time = now,
                };
                _corpseNext = (_corpseNext + 1) % MaxCorpses;
                _corpseCount = math.min(_corpseCount + 1, MaxCorpses);
            }
        }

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
        private const int FogCleared = -2;

        /// <summary>그릴 때 쓸 칸 상태. 관전(-1)이거나 안개를 걷은 팀이면 none(길이 0 = 안개 없음)을 돌려준다.</summary>
        public static NativeArray<byte>.ReadOnly SightCells(Battlefield field, int viewer, NativeArray<byte> none)
        {
            if (viewer < 0) return none.AsReadOnly();
            var sight = field.VisionOf((byte)viewer);
            return sight.RevealAll ? none.AsReadOnly() : sight.States;
        }

        private TerrainRenderer _terrain;
        private RtsCameraController _camera;
        private MultiMeshBatch[] _batches;
        private MultiMeshBatch[] _silhouettes;   // 가려졌을 만한 유닛만 (R10 ②)
        private Material _silhouette;
        private NativeArray<InstanceData> _silSorted;
        private NativeArray<byte> _hidden;
        private NativeArray<int> _silStarts;
        // 가림 지도: 칸마다 가리는 것의 꼭대기 높이 (월드 y). _occGround = 지형·숲, _occTop = 거기에 바위·건물을 더한 것
        private NativeArray<float> _occGround, _occTop;
        private float _occMax;
        private int _occVersion = -1;
        private RectInt _occDirty;
        /// <summary>바위·건물 자리를 읽을 소품 렌더러. 없으면 실루엣은 모든 유닛에 그린다.</summary>
        public PropRenderer Props { get; set; }
        /// <summary>이번 프레임에 실루엣을 그린 유닛 수.</summary>
        public int SilhouetteCount { get; private set; }
        /// <summary>가림 지도의 나무·건물 높이 (m, 넉넉하게).</summary>
        public const float TreeOccluderHeight = 7f, BuildingOccluderHeight = 8f;
        private NativeArray<InstanceData> _instances, _sorted;
        private NativeArray<int> _keys, _starts;
        private int _typeCount;
        private EntityQuery _units;
        private World _queryWorld;
        private NativeArray<float4> _teamColors;
        private NativeArray<float> _typeScales;     // 병종마다 몸집 배율 (R10 ③)
        private NativeArray<float> _typeStrides;    // 병종마다 이동 동작 한 주기에 가는 거리 (m, UnitMeshes.StrideMeters)
        private NativeArray<float2> _attackClips;   // 메시 번호마다 (공격 동작 길이 초, 맞는 순간 0~1)
        private NativeArray<byte> _noVision;
        // 맞음 표시: 엔티티 번호마다 지난 프레임 체력·판 번호·마지막으로 맞은 시각
        private NativeArray<float> _lastHp, _hitTime;
        private NativeArray<int> _lastVersion;
        private NativeArray<int> _corpseCountOut = default;
        // 일꾼: 엔티티 번호마다 상태 (1 = 캐는 중, 2 = 짐을 짐, 4 = 돌). 짐은 별도 메시(나무 다발·돌 자루) 두 개로 그린다
        private NativeArray<byte> _work;
        private NativeArray<InstanceData> _loads, _loadsSorted;
        private NativeArray<int> _loadKeys, _loadStarts, _loadCount;
        private MultiMeshBatch _loadBatch;
        private InstanceBatch _shadowBatch;   // 발밑 둥근 그림자 (그래픽 2단계, 그리기 호출 1번)
        private int _workerType;
        /// <summary>병종 메시 뒤에 붙는 보급 수레 메시 수 (빈 것, 실은 것).</summary>
        private const int CartMeshes = 2;
        /// <summary>수레 뒤에 붙는 공성 병기 메시 수 (충차, 접힌 투석기, 세운 투석기, 설계 13-11).</summary>
        private const int SiegeMeshes = 3;
        private const int ExtraMeshes = CartMeshes + SiegeMeshes;

        /// <summary>
        /// 병종 번호 → 메시 번호 (팀 안에서). 병종 뒤에 수레 2개(빈 것, 실은 것), 그 뒤에 공성 3개.
        /// 능력치로만 만든 유닛(-1) 등 목록 밖 번호는 첫 병종 모양.
        /// </summary>
        public static int MeshTypeOf(int typeId, int typeCount, bool carrying, bool deployed)
        {
            if (typeId == SupplyCartRules.TypeId) return typeCount - ExtraMeshes + (carrying ? 1 : 0);
            if (typeId == SiegeRules.RamTypeId) return typeCount - SiegeMeshes;
            if (typeId == SiegeRules.CatapultTypeId) return typeCount - SiegeMeshes + (deployed ? 2 : 1);
            return math.clamp(typeId, 0, math.max(0, typeCount - ExtraMeshes - 1));
        }

        /// <summary>
        /// 공성 병기의 공격 진행 (셰이더 anim.y). 움직이면 1(굴러가기). 멈춘 접힌 투석기는 세우기 동작을 Setup/세우는 시간만큼,
        /// 그 밖에 멈춘 공성 병기는 공격 동작이 아니면 마지막 장면(0.999)에 둔다: 1 이면 셰이더가 서기·움찔 동작(사람 뼈만 움직임)으로 바꿔 공성 뼈가 쉬는 자세로 튄다.
        /// </summary>
        public static float SiegeAttackProgress(float attack, bool moving, bool catapult, bool deployed, float setup)
        {
            if (moving) return 1f;
            if (catapult && !deployed) return math.min(setup / SiegeRules.SetupSeconds, 0.999f);
            return math.min(attack, 0.999f);
        }
        public const byte WorkGathering = 1, WorkCarrying = 2, WorkStone = 4;
        /// <summary>이번 프레임에 그린 일꾼 짐 수.</summary>
        public int LoadsDrawn => _loadCount.IsCreated ? _loadCount[0] : 0;
        /// <summary>맞은 유닛이 반응하는 시간(초): 앞 0.12초 번쩍임, 서 있으면 움찔 동작, 늘 윗몸을 뒤로 젖힘 (셰이더 PJ1/UnitModel).</summary>
        public const float HitReactSeconds = 0.45f;
        /// <summary>근접 공격이 맞는 순간 앞으로 내딛는 거리(m).</summary>
        public const float LungeMeters = 0.12f;
        /// <summary>다음 공격이 늦어져도(사거리 밖 등) 맞는 자세로 기다리는 최대 시간(초).</summary>
        public const float WindupGrace = 0.25f;

        /// <summary>
        /// 공격 동작 진행 (0~1, 1 = 공격 아님). 동작의 맞는 장면(<paramref name="impact"/>)이 피해 순간(TimeSinceAttack = 0)과 같도록
        /// 앞부분(젖히기)은 다음 공격 전에, 뒷부분(마무리)은 공격 뒤에 둔다. 동작이 공격 간격보다 길면 빨리 튼다.
        /// </summary>
        public static float AttackProgress(bool hasTarget, bool moving, float timeSinceAttack, float cooldown, float attackCooldown, float clipSeconds, float impact)
        {
            if (!hasTarget) return 1f;
            float len = math.max(0.05f, math.min(clipSeconds, math.max(0.3f, attackCooldown * 0.95f)));
            if (timeSinceAttack < (1f - impact) * len) return impact + timeSinceAttack / len;
            if (!moving && cooldown < impact * len && cooldown > -WindupGrace) return impact - math.max(cooldown, 0f) / len;
            return 1f;
        }

        /// <summary>근접 공격 내딛기 (0~1): 맞는 장면에서 가장 크다.</summary>
        public static float Lunge(float progress, float impact) =>
            progress >= 1f ? 0f : math.exp(-math.square((progress - impact) / 0.15f));

        /// <summary>가려진 유닛 실루엣 재질 (PJ1/UnitSilhouette, 뼈 텍스처는 유닛 재질과 같다).</summary>
        public static Material CreateSilhouetteMaterial()
        {
            var m = new Material(Resources.Load<Shader>("PJ1/UnitSilhouette")) { name = "PJ1 Unit Silhouette", renderQueue = SilhouetteQueue };
            UnitMeshes.ApplyMaterial(m);
            return m;
        }

        /// <summary>실루엣 그리는 차례: 불투명(나무·건물·지형·유닛 2000) 뒤, 투명 앞.</summary>
        public const int SilhouetteQueue = 2460;

        public void Init(TerrainRenderer terrain, RtsCameraController camera)
        {
            _terrain = terrain;
            _camera = camera;
            var material = UnitMeshes.CreateMaterial();
            _batches = new MultiMeshBatch[UnitMeshes.LodCount];
            for (int l = 0; l < _batches.Length; l++) _batches[l] = new MultiMeshBatch(BuildMeshes(l), material);
            _silhouette = CreateSilhouetteMaterial();
            _silhouettes = new MultiMeshBatch[UnitMeshes.LodCount];
            for (int l = 1; l < _silhouettes.Length; l++) _silhouettes[l] = new MultiMeshBatch(_batches[l].Meshes, _silhouette);   // 단색이라 가까워도 LOD1 이면 된다
            _silStarts = new NativeArray<int>(_batches[0].MeshCount + 1, Allocator.Persistent);
            _occDirty = new RectInt(0, 0, terrain.Map.Width, terrain.Map.Height);
            terrain.CellsChanged += MarkOccluders;
            _starts = new NativeArray<int>(_batches[0].MeshCount + 1, Allocator.Persistent);
            _teamColors = new NativeArray<float4>(TeamColors.Length, Allocator.Persistent);
            FillTeamColors();
            _typeScales = new NativeArray<float>(_typeCount, Allocator.Persistent);
            for (int i = 0; i < _typeCount; i++) _typeScales[i] = i < UnitCatalog.All.Count ? UnitMeshes.BodyScale(UnitCatalog.All[i]) : 1f;
            _typeStrides = new NativeArray<float>(_typeCount, Allocator.Persistent);
            for (int i = 0; i < _typeCount; i++)
                _typeStrides[i] = i < UnitCatalog.All.Count ? UnitMeshes.StrideMeters(UnitCatalog.All[i]) : i < _typeCount - SiegeMeshes ? UnitMeshes.CartStrideMeters : UnitMeshes.SiegeRollMeters;
            _noVision = new NativeArray<byte>(0, Allocator.Persistent);
            _corpseCountOut = new NativeArray<int>(1, Allocator.Persistent);
            _workerType = UnitCatalog.Worker.Id;
            var loadMat = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Worker Loads" };
            loadMat.SetFloat("_WalkFreq", 0f);
            _loadBatch = new MultiMeshBatch(new[] { WoodLoadMesh(), StoneLoadMesh() }, loadMat);
            var shadowQuad = new Mesh { name = "PJ1 Unit Shadow", vertices = new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) }, triangles = new[] { 0, 2, 1, 0, 3, 2 } };
            _shadowBatch = new InstanceBatch(shadowQuad, new Material(Resources.Load<Shader>("PJ1/UnitShadow")) { name = "PJ1 Unit Shadow" });
            _loadStarts = new NativeArray<int>(3, Allocator.Persistent);
            _loadCount = new NativeArray<int>(1, Allocator.Persistent);
        }

        /// <summary>등에 진 나무 다발 (가로로 놓은 통나무 셋, m 단위).</summary>
        public static Mesh WoodLoadMesh()
        {
            var k = new MeshKit();
            var bark = new Color(0.48f, 0.33f, 0.2f);
            k.Bar(new Vector3(-0.32f, 0.0f, 0f), new Vector3(0.32f, 0.0f, 0f), 0.11f, bark);
            k.Bar(new Vector3(-0.3f, 0.0f, -0.11f), new Vector3(0.34f, 0.0f, -0.11f), 0.1f, bark * 0.9f);
            k.Bar(new Vector3(-0.28f, 0.1f, -0.05f), new Vector3(0.3f, 0.1f, -0.05f), 0.1f, bark * 1.1f);
            k.Bar(new Vector3(0f, -0.07f, -0.06f), new Vector3(0f, 0.16f, -0.06f), 0.03f, new Color(0.85f, 0.8f, 0.6f));   // 묶은 끈
            return k.ToMesh("WorkerLoad_Wood");
        }

        /// <summary>등에 진 돌 자루 (자루 + 위로 보이는 돌덩이, m 단위).</summary>
        public static Mesh StoneLoadMesh()
        {
            var k = new MeshKit();
            k.Blob(new Vector3(0f, 0f, -0.04f), 0.16f, new Color(0.66f, 0.56f, 0.4f), 6, 3);   // 자루
            k.Blob(new Vector3(-0.05f, 0.13f, -0.03f), 0.08f, new Color(0.62f, 0.62f, 0.6f), 5, 2);
            k.Blob(new Vector3(0.06f, 0.12f, -0.06f), 0.07f, new Color(0.5f, 0.5f, 0.49f), 5, 2);
            return k.ToMesh("WorkerLoad_Stone");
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
                    ComponentType.ReadOnly<UnitStealth>(), ComponentType.ReadOnly<UnitCore>(), ComponentType.ReadOnly<Health>());
                _queryWorld = field.World;
            }
            em.CompleteAllTrackedJobs();   // 시뮬레이션 Job 이 쓰는 중인 값을 읽지 않도록
            if (Game != null) TickAlpha = Game.TickAlpha;

            // 전장의 안개: 보는 팀의 시야가 바뀌었을 때만 지형 안개 텍스처를 고친다
            if (ViewerTeam >= 0)
            {
                var sight = field.VisionOf((byte)ViewerTeam);
                if (sight.RevealAll)   // 안개를 걷은 판(연습 미션): 한 번만 걷는다. 다시 끄면 아래에서 새로 칠한다
                {
                    if (_fogVersion != FogCleared) { _terrain.ClearFog(); _fogVersion = FogCleared; }
                }
                else if (sight.Version != _fogVersion) { _terrain.UpdateFog(sight.States); _fogVersion = sight.Version; }
            }

            int total = _units.CalculateEntityCount();
            if (!_corpses.IsCreated) _corpses = new NativeArray<Corpse>(MaxCorpses, Allocator.Persistent);
            int need = total + _corpseCount;
            if (!_instances.IsCreated || _instances.Length < need)
            {
                if (_instances.IsCreated) { _instances.Dispose(); _sorted.Dispose(); _keys.Dispose(); _silSorted.Dispose(); _hidden.Dispose(); }
                int cap = math.max(1024, math.ceilpow2(need));
                _instances = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _sorted = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _keys = new NativeArray<int>(cap, Allocator.Persistent);
                _silSorted = new NativeArray<InstanceData>(cap, Allocator.Persistent);
                _hidden = new NativeArray<byte>(cap, Allocator.Persistent);
            }

            var entities = _units.ToEntityArray(Allocator.TempJob);
            int capacity = 0;
            for (int i = 0; i < entities.Length; i++) capacity = math.max(capacity, entities[i].Index + 1);
            if (!_lastHp.IsCreated || _lastHp.Length < capacity)
            {
                int cap = math.ceilpow2(math.max(1024, capacity));
                var hp = new NativeArray<float>(cap, Allocator.Persistent);
                var hit = new NativeArray<float>(cap, Allocator.Persistent);
                var ver = new NativeArray<int>(cap, Allocator.Persistent);
                if (_lastHp.IsCreated)
                {
                    NativeArray<float>.Copy(_lastHp, hp, _lastHp.Length);
                    NativeArray<float>.Copy(_hitTime, hit, _hitTime.Length);
                    NativeArray<int>.Copy(_lastVersion, ver, _lastVersion.Length);
                    _lastHp.Dispose(); _hitTime.Dispose(); _lastVersion.Dispose();
                }
                _lastHp = hp; _hitTime = hit; _lastVersion = ver;
            }

            // 보급 수레의 짐 상태
            if (!_work.IsCreated || _work.Length < _lastHp.Length)
            {
                if (_work.IsCreated) _work.Dispose();
                _work = new NativeArray<byte>(_lastHp.Length, Allocator.Persistent);
            }
            var workerCores = _units.ToComponentDataArray<UnitCore>(Allocator.Temp);
            int workers = 0;
            for (int i = 0; i < entities.Length; i++)
            {
                if (workerCores[i].TypeId == SupplyCartRules.TypeId)   // 보급 수레: 짐이 있으면 실은 모양
                {
                    _work[entities[i].Index] = field.CartLoad(entities[i]) > 1f ? WorkCarrying : (byte)0;
                    continue;
                }
            }
            workerCores.Dispose();
            if (!_loads.IsCreated || _loads.Length < math.max(64, workers))
            {
                if (_loads.IsCreated) { _loads.Dispose(); _loadsSorted.Dispose(); _loadKeys.Dispose(); }
                int lc = math.ceilpow2(math.max(64, workers));
                _loads = new NativeArray<InstanceData>(lc, Allocator.Persistent);
                _loadsSorted = new NativeArray<InstanceData>(lc, Allocator.Persistent);
                _loadKeys = new NativeArray<int>(lc, Allocator.Persistent);
            }

            var view = _camera.VisibleGround(3f);
            var count = new NativeArray<int>(3, Allocator.TempJob);   // [0] 그린 유닛, [1] 실루엣, [2] 넓은 네모 안의 유닛 (LOD 고르기용)
            ScreenAxes(_camera.Camera, ExactCull ? ScreenMargin : 1e9f, out var screenRight, out var screenUp, out var screenHalf);
            bool silhouettes = GraphicsOptions.Silhouettes;
            FillTeamColors();   // 게임 중에 접근성 옵션을 바꾸면 바로 보이게
            UpdateOccluders(silhouettes);
            float3 look = _camera.Camera.transform.forward;
            float flat = math.max(math.length(look.xz), 1e-3f);
            {
                var vision = SightCells(field, ViewerTeam, _noVision);
                var positions = _units.ToComponentDataArray<Position>(Allocator.TempJob);
                var starts = _units.ToComponentDataArray<TickStart>(Allocator.TempJob);
                var teams = _units.ToComponentDataArray<Team>(Allocator.TempJob);
                var facings = _units.ToComponentDataArray<Facing>(Allocator.TempJob);
                var motions = _units.ToComponentDataArray<UnitMotion>(Allocator.TempJob);
                var combats = _units.ToComponentDataArray<UnitCombat>(Allocator.TempJob);
                var stealths = _units.ToComponentDataArray<UnitStealth>(Allocator.TempJob);
                var cores = _units.ToComponentDataArray<UnitCore>(Allocator.TempJob);
                var healths = _units.ToComponentDataArray<Health>(Allocator.TempJob);
                new BuildJob
                {
                    Positions = positions, Starts = starts, Teams = teams, Facings = facings,
                    Motions = motions, Combats = combats, Stealths = stealths, Cores = cores,
                    Healths = healths, Entities = entities, LastHp = _lastHp, LastVersion = _lastVersion, HitTime = _hitTime,
                    Now = Now,
                    Corpses = _corpses, CorpseCount = _corpseCount, CorpseCounted = _corpseCountOut,
                    Work = _work, WorkerType = _workerType, Loads = _loads, LoadKeys = _loadKeys, LoadsSorted = _loadsSorted, LoadStarts = _loadStarts, LoadCount = _loadCount,
                    TypeCount = _typeCount,
                    Alpha = math.saturate(TickAlpha),
                    Viewer = ViewerTeam, Vision = vision,
                    TeamColors = _teamColors, AttackClips = _attackClips, TypeScales = _typeScales, TypeStrides = _typeStrides,
                    Corner = _terrain.CornerHeights,
                    MapW = _terrain.Map.Width, MapH = _terrain.Map.Height, CellSize = _terrain.Map.CellSize,
                    ViewMin = new float2(view.xMin, view.yMin), ViewMax = new float2(view.xMax, view.yMax),
                    ScreenRight = screenRight, ScreenUp = screenUp, ScreenHalf = screenHalf,
                    Out = _instances, Keys = _keys, Sorted = _sorted, MeshStarts = _starts, Count = count,
                    Silhouettes = silhouettes, MaskOccluders = Props != null, OccTop = _occTop, OccMax = _occMax,
                    ToCamera = -look.xz / flat, RaySlope = -look.y / flat,
                    Hidden = _hidden, SilSorted = _silSorted, SilStarts = _silStarts,
                }.Run();
                positions.Dispose(); starts.Dispose(); teams.Dispose(); facings.Dispose();
                motions.Dispose(); combats.Dispose(); stealths.Dispose(); cores.Dispose();
                healths.Dispose();
            }

            entities.Dispose();
            CorpseCount = _corpseCountOut[0];
            DrawnCount = count[0];
            SilhouetteCount = count[1];
            int wide = count[2];
            count.Dispose();
            // 둘레까지 넉넉히 센 수로 고른다: 화면을 조금 움직일 때마다 LOD 가 바뀌지 않고, 거르기를 더해도 모양이 예전과 같다
            if (wide > 0) Lod = ChooseLod(PixelsPerMeter(_camera.Camera), wide, Lod, GraphicsOptions.Level);
            if (DrawnCount == 0) return;
            var center = new Vector3(view.center.x, 0, view.center.y);
            _batches[Lod].Draw(_sorted, DrawnCount, _starts, new Bounds(center, new Vector3(view.width, 40f, view.height)));
            _silhouettes[math.max(Lod, 1)].Draw(_silSorted, SilhouetteCount, _silStarts, new Bounds(center, new Vector3(view.width, 40f, view.height)));   // 가려진 유닛 (ESC 옵션창에서 끔)
            _shadowBatch.Upload(_sorted, GraphicsOptions.Shadows ? DrawnCount : 0);   // 그림자 끄기 (ESC 옵션창)
            _shadowBatch.Draw(new Bounds(center, new Vector3(view.width, 40f, view.height)));
            if (_loadCount[0] > 0) _loadBatch.Draw(_loadsSorted, _loadCount[0], _loadStarts, new Bounds(center, new Vector3(view.width, 40f, view.height)));
        }

        private void FillTeamColors()
        {
            for (int i = 0; i < TeamColors.Length; i++)
            {
                var c = TeamColors[i].linear;
                _teamColors[i] = new float4(c.r, c.g, c.b, VisualScale);
            }
        }

        private void MarkOccluders(RectInt changed)
        {
            if (_occDirty.width <= 0) { _occDirty = changed; return; }
            int x0 = math.min(_occDirty.xMin, changed.xMin), y0 = math.min(_occDirty.yMin, changed.yMin);
            _occDirty = new RectInt(x0, y0, math.max(_occDirty.xMax, changed.xMax) - x0, math.max(_occDirty.yMax, changed.yMax) - y0);
        }

        /// <summary>가림 지도를 바뀐 만큼만 고친다: 지형·숲은 바뀐 칸 둘레만, 바위·건물은 바뀌었을 때 다시 얹는다.</summary>
        private void UpdateOccluders(bool update)
        {
            var map = _terrain.Map;
            int w = map.Width, h = map.Height;
            if (!_occGround.IsCreated)
            {
                _occGround = new NativeArray<float>(w * h, Allocator.Persistent);
                _occTop = new NativeArray<float>(w * h, Allocator.Persistent);
            }
            if (!update) return;   // 배열은 Job 에 늘 넣어야 해서 만들기만 한다
            int version = Props != null ? Props.OccluderVersion : 0;
            if (_occDirty.width <= 0 && version == _occVersion) return;
            var corner = _terrain.CornerHeights;
            // 나무는 칸 밖으로 수관이 나가므로 이웃 칸까지 (바뀐 칸의 이웃도 다시)
            for (int y = math.max(_occDirty.yMin - 1, 0); y < math.min(_occDirty.yMax + 1, h) && _occDirty.width > 0; y++)
                for (int x = math.max(_occDirty.xMin - 1, 0); x < math.min(_occDirty.xMax + 1, w); x++)
                {
                    int c = y * (w + 1) + x;
                    float top = math.max(math.max(corner[c], corner[c + 1]), math.max(corner[c + w + 1], corner[c + w + 2]));
                    bool tree = false;
                    for (int yy = y - 1; yy <= y + 1 && !tree; yy++)
                        for (int xx = x - 1; xx <= x + 1 && !tree; xx++) tree = map.InBounds(xx, yy) && map[xx, yy] == TerrainType.Forest;
                    _occGround[y * w + x] = tree ? top + TreeOccluderHeight : top;
                }
            _occDirty = default;
            _occVersion = version;
            NativeArray<float>.Copy(_occGround, _occTop);
            if (Props != null)
            {
                Props.EachRock(r => RaiseOccluder(map, r.xy, 1f, r.z));
                foreach (var b in Props.BuildingList) RaiseOccluder(map, b.xy, b.z + 1f, _terrain.HeightAt(b.xy) + BuildingOccluderHeight);
            }
            _occMax = float.MinValue;
            for (int i = 0; i < _occTop.Length; i++) _occMax = math.max(_occMax, _occTop[i]);
        }

        private void RaiseOccluder(TerrainMap map, float2 p, float radius, float top)
        {
            var c0 = map.CellOf(p - radius);
            var c1 = map.CellOf(p + radius);
            for (int y = math.max(c0.y, 0); y <= math.min(c1.y, map.Height - 1); y++)
                for (int x = math.max(c0.x, 0); x <= math.min(c1.x, map.Width - 1); x++)
                    _occTop[y * map.Width + x] = math.max(_occTop[y * map.Width + x], top);
        }

        /// <summary>
        /// 발밑 p(높이 y)에서 카메라 쪽으로 가며, 시선보다 높이 솟은 칸이 하나라도 있으면 true (가려졌을 수 있음, 넉넉하게 잡는다).
        /// 실제로 가려진 픽셀만 그리는 일은 셰이더의 깊이 비교가 한다. slope = 시선이 1m 갈 때 오르는 높이.
        /// </summary>
        public static bool MaybeHidden(NativeArray<float> top, float topMax, int w, int h, float cell, float2 p, float y, float2 toCamera, float slope)
        {
            float step = cell * 0.7f, half = 0.5f * cell;
            float ray = y + 0.3f, rise = math.max(step * slope, 0.05f);   // 0.3: 평평한 땅의 작은 굴곡은 무시
            float2 at = p;
            while (ray < topMax)
            {
                int cx = (int)math.floor((at.x + w * half) / cell), cy = (int)math.floor((at.y + h * half) / cell);
                if (cx < 0 || cy < 0 || cx >= w || cy >= h) return false;
                if (top[cy * w + cx] > ray) return true;
                at += toCamera * step;
                ray += rise;
            }
            return false;
        }

        /// <summary>유닛 1m 가 화면에서 차지하는 픽셀 수.</summary>
        private static float PixelsPerMeter(Camera cam) =>
            cam != null && cam.orthographic ? cam.pixelHeight / (2f * cam.orthographicSize) : 10f;

        /// <summary>화면 둘레로 더 그리는 폭 (m, 화면 방향): 발밑이 화면 밖이어도 몸·무기·투석기가 걸쳐 보이는 유닛.</summary>
        public const float ScreenMargin = 6f;

        /// <summary>화면 방향으로 한 번 더 거를지 (늘 켬. 끄고 켠 그림과 시간을 견줄 때만 끈다).</summary>
        public static bool ExactCull = true;

        /// <summary>
        /// 화면 안인지 보는 두 축 (w = 카메라 자리까지 뺀 값): <see cref="RtsCameraController.VisibleGround"/> 는 돌아간 화면을 감싸는 가로세로 네모라
        /// 보이는 땅의 3~6배다. 직교 카메라에서는 월드 자리를 카메라의 오른쪽·위 방향에 비추면 바로 화면 자리다.
        /// </summary>
        public static void ScreenAxes(Camera cam, float margin, out float4 right, out float4 up, out float2 half)
        {
            float3 at = cam.transform.position, r = cam.transform.right, u = cam.transform.up;
            right = new float4(r, -math.dot(r, at));
            up = new float4(u, -math.dot(u, at));
            half = cam.orthographic ? new float2(cam.orthographicSize * cam.aspect, cam.orthographicSize) + margin : 1e9f;
        }

        public static bool OnScreen(float3 world, float4 right, float4 up, float2 half)
            => math.abs(math.dot(right, new float4(world, 1f))) <= half.x && math.abs(math.dot(up, new float4(world, 1f))) <= half.y;

        /// <summary>유닛 1m 의 픽셀 수와 그릴 유닛 수로 LOD 를 고른다. 앞 프레임 LOD(previous)가 더 간단했으면 유닛 수 상한을 <see cref="LodReturnRatio"/> 배로 낮춰 본다.</summary>
        public static int ChooseLod(float pixelsPerMeter, int count, int previous) => ChooseLod(pixelsPerMeter, count, previous, GraphicsLevel.High);

        /// <summary>품질 단계의 상한으로 고른다 (<see cref="GraphicsLevel"/>).</summary>
        public static int ChooseLod(float pixelsPerMeter, int count, int previous, GraphicsLevel level)
        {
            pixelsPerMeter /= level.UnitPixelsScale;
            int lod = pixelsPerMeter >= Lod0Pixels ? 0 : pixelsPerMeter >= Lod1Pixels ? 1 : 2;
            if (lod == 0 && count > Limit(level.Lod0MaxUnits, previous > 0)) lod = 1;
            if (lod == 1 && count > Limit(level.Lod1MaxUnits, previous > 1)) lod = 2;
            return lod;

            static float Limit(int max, bool simpler) => simpler ? max * LodReturnRatio : max;
        }

        private void OnDestroy()
        {
            if (_terrain != null) _terrain.CellsChanged -= MarkOccluders;
            if (_batches != null) foreach (var b in _batches) b?.Dispose();
            if (_silhouettes != null) foreach (var b in _silhouettes) b?.Dispose();
            if (_silStarts.IsCreated) _silStarts.Dispose();
            if (_occGround.IsCreated) { _occGround.Dispose(); _occTop.Dispose(); }
            if (_instances.IsCreated) { _instances.Dispose(); _sorted.Dispose(); _keys.Dispose(); _silSorted.Dispose(); _hidden.Dispose(); }
            if (_starts.IsCreated) _starts.Dispose();
            if (_teamColors.IsCreated) _teamColors.Dispose();
            if (_attackClips.IsCreated) _attackClips.Dispose();
            if (_typeScales.IsCreated) _typeScales.Dispose();
            if (_typeStrides.IsCreated) _typeStrides.Dispose();
            if (_noVision.IsCreated) _noVision.Dispose();
            if (_lastHp.IsCreated) { _lastHp.Dispose(); _hitTime.Dispose(); _lastVersion.Dispose(); }
            if (_corpses.IsCreated) _corpses.Dispose();
            _loadBatch?.Dispose();
            _shadowBatch?.Dispose();
            if (_work.IsCreated) _work.Dispose();
            if (_loads.IsCreated) { _loads.Dispose(); _loadsSorted.Dispose(); _loadKeys.Dispose(); }
            if (_loadStarts.IsCreated) { _loadStarts.Dispose(); _loadCount.Dispose(); }
            if (_corpseCountOut.IsCreated) _corpseCountOut.Dispose();
            if (_source != null) _source.Ticked -= CollectDeaths;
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
            [ReadOnly] public NativeArray<Health> Healths;
            [ReadOnly] public NativeArray<Entity> Entities;
            public NativeArray<float> LastHp, HitTime;
            public NativeArray<int> LastVersion;
            public float Now;
            [ReadOnly] public NativeArray<Corpse> Corpses;
            public int CorpseCount;
            public NativeArray<int> CorpseCounted;
            [ReadOnly] public NativeArray<byte> Work;
            public int WorkerType;
            public NativeArray<InstanceData> Loads, LoadsSorted;
            public NativeArray<int> LoadKeys, LoadStarts, LoadCount;
            public int TypeCount;
            public float Alpha;
            public int Viewer;
            [ReadOnly] public NativeArray<byte>.ReadOnly Vision;   // 길이 0 이면 안개 없음
            [ReadOnly] public NativeArray<float4> TeamColors;
            [ReadOnly] public NativeArray<float2> AttackClips;
            [ReadOnly] public NativeArray<float> TypeScales, TypeStrides;
            [ReadOnly] public NativeArray<float> Corner;
            public int MapW, MapH;
            public float CellSize;
            public float2 ViewMin, ViewMax;
            public float4 ScreenRight, ScreenUp;   // 화면 방향으로 거르기 (ScreenAxes)
            public float2 ScreenHalf;
            public NativeArray<InstanceData> Out, Sorted;
            public NativeArray<int> Keys, MeshStarts;   // Keys = 개체별 메시 번호, MeshStarts = 메시별 시작 위치 (길이 메시 수 + 1)
            public NativeArray<int> Count;
            // 가려진 유닛 실루엣 (R10 ②): 앞에 솟은 칸이 있는 유닛만 SilSorted 에 메시 순으로 담는다
            public bool Silhouettes, MaskOccluders;
            [ReadOnly] public NativeArray<float> OccTop;
            public float OccMax, RaySlope;
            public float2 ToCamera;
            public NativeArray<byte> Hidden;
            public NativeArray<InstanceData> SilSorted;
            public NativeArray<int> SilStarts;

            public void Execute()
            {
                int n = Count[0], wide = 0;
                int ln = 0;   // 일꾼 짐
                float half = 0.5f * CellSize;
                for (int i = 0; i < Positions.Length; i++)
                {
                    // 맞음: 같은 엔티티의 체력이 지난 프레임보다 줄었으면 지금 시각을 적는다 (화면 밖 유닛도 기록)
                    var e = Entities[i];
                    float hpNow = Healths[i].Value;
                    if (LastVersion[e.Index] != e.Version) { LastVersion[e.Index] = e.Version; HitTime[e.Index] = -100f; }
                    else if (hpNow < LastHp[e.Index] - 0.01f) HitTime[e.Index] = Now;
                    LastHp[e.Index] = hpNow;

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
                    int typeId = Cores[i].TypeId;
                    bool siege = SiegeRules.IsSiege(typeId), catapult = typeId == SiegeRules.CatapultTypeId;
                    bool deployed = catapult && combat.Setup >= SiegeRules.SetupSeconds;
                    int type = MeshTypeOf(typeId, TypeCount, (Work[e.Index] & WorkCarrying) != 0, deployed);
                    int key = math.min(team, TeamColors.Length - 1) * TypeCount + type;
                    // 무기가 맞는 장면이 피해 순간(= 칼 궤적 효과)과 같도록 젖히기는 공격 전에, 마무리는 공격 뒤에
                    var clip = AttackClips[key];
                    float attack = AttackProgress(combat.Target != Entity.Null, motion.IsMoving, combat.TimeSinceAttack, combat.Cooldown,
                        Cores[i].Stats.AttackCooldown, clip.x, clip.y);
                    if (siege) attack = SiegeAttackProgress(attack, motion.IsMoving, catapult, deployed, combat.Setup);
                    if (Cores[i].Stats.ProjectileSpeed <= 0f) p += f * (LungeMeters * Lunge(attack, clip.y));   // 근접: 맞는 순간 한 발 내딛기 (충차는 통나무를 칠 때 수레째 조금)
                    float phase = motion.DistanceTravelled / TypeStrides[type] * 6.2831853f;

                    float h = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, p);
                    wide++;
                    if (!OnScreen(new float3(p.x, h, p.y), ScreenRight, ScreenUp, ScreenHalf)) continue;
                    if (Cores[i].TypeId == WorkerType)
                    {
                        byte w = Work[e.Index];
                        // 캐는 중이고 멈춰 있으면 도끼·곡괭이질을 되풀이한다 (공격 동작을 0.9초마다 다시)
                        if ((w & WorkGathering) != 0 && !motion.IsMoving && attack >= 1f)
                            attack = math.frac(Now / 0.9f + (e.Index & 15) * 0.0625f);
                        if ((w & WorkCarrying) != 0 && ln < Loads.Length)
                        {
                            float2 back = p - f * 0.06f;   // 머리 위·어깨에 얹는다 (넓은 밀짚모자에 가리지 않게)
                            LoadKeys[ln] = (w & WorkStone) != 0 ? 1 : 0;
                            Loads[ln++] = new InstanceData
                            {
                                PosYaw = new float4(back.x, h + 1.02f * UnitMeshes.ViewScale, back.y, yaw),
                                Color = new float4(1f, 1f, 1f, UnitMeshes.ViewScale),
                                Anim = new float4(0f, 1f, 0f, 0f),
                            };
                        }
                    }
                    Hidden[n] = (byte)(Silhouettes && (!MaskOccluders || MaybeHidden(OccTop, OccMax, MapW, MapH, CellSize, p, h, ToCamera, RaySlope)) ? 1 : 0);
                    Keys[n] = key;
                    Out[n++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, h, p.y, yaw),
                        Color = TeamColors[math.min(team, TeamColors.Length - 1)] * new float4(1f, 1f, 1f, TypeScales[type]),
                        Anim = new float4(motion.IsMoving ? 1f : 0f, attack, phase, math.saturate(1f - (Now - HitTime[e.Index]) / HitReactSeconds)),
                    };
                }
                // 시체: 같은 (팀, 병종) 메시로 쓰러지는 동작(anim.x = -1, y = 진행)을 그린다
                int alive = 0;
                for (int i = 0; i < CorpseCount; i++)
                {
                    var c = Corpses[i];
                    float age = Now - c.Time;
                    if (age > CorpseSeconds || age < 0f) continue;
                    alive++;
                    float2 p = c.Position;
                    if (math.any(p < ViewMin) || math.any(p > ViewMax)) continue;
                    if (Viewer >= 0 && c.Team != Viewer && Vision.Length > 0)
                    {
                        int cx = (int)math.floor((p.x + MapW * half) / CellSize), cy = (int)math.floor((p.y + MapH * half) / CellSize);
                        if (cx < 0 || cy < 0 || cx >= MapW || cy >= MapH || Vision[cy * MapW + cx] != 2) continue;
                    }
                    float sink = math.saturate((age - CorpseSinkStart) / (CorpseSeconds - CorpseSinkStart)) * 0.7f;
                    float h = TerrainRenderer.HeightAt(Corner, MapW, MapH, CellSize, p) - sink;
                    wide++;
                    if (!OnScreen(new float3(p.x, h, p.y), ScreenRight, ScreenUp, ScreenHalf)) continue;
                    int team = math.min(c.Team, TeamColors.Length - 1);
                    Hidden[n] = 0;   // 시체는 비추지 않는다
                    Keys[n] = team * TypeCount + c.Type;
                    Out[n++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, h, p.y, c.Yaw),
                        Color = TeamColors[team] * new float4(1f, 1f, 1f, TypeScales[c.Type]),
                        Anim = new float4(-1f, math.saturate(age / CorpseFallSeconds), 0f, 0f),
                    };
                }
                CorpseCounted[0] = alive;
                // 짐: 0 나무, 1 돌 순으로 나누기
                LoadStarts[0] = 0; LoadStarts[1] = 0; LoadStarts[2] = 0;
                for (int k = 0; k < ln; k++) LoadStarts[LoadKeys[k] + 1]++;
                LoadStarts[2] += LoadStarts[1];
                int la = 0, lb = LoadStarts[1];
                for (int k = 0; k < ln; k++) LoadsSorted[LoadKeys[k] == 0 ? la++ : lb++] = Loads[k];
                LoadCount[0] = ln;
                Count[0] = n;
                Count[2] = wide;

                // 실루엣: 같은 메시 순서로 나누기
                int sn = 0;
                for (int m = 0; m < SilStarts.Length; m++) SilStarts[m] = 0;
                for (int k = 0; k < n; k++) if (Hidden[k] != 0) { SilStarts[Keys[k] + 1]++; sn++; }
                for (int m = 1; m < SilStarts.Length; m++) SilStarts[m] += SilStarts[m - 1];
                for (int k = 0; k < n; k++) if (Hidden[k] != 0) SilSorted[SilStarts[Keys[k]]++] = Out[k];
                for (int m = SilStarts.Length - 1; m > 0; m--) SilStarts[m] = SilStarts[m - 1];
                SilStarts[0] = 0;
                Count[1] = sn;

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
            _typeCount = types.Count + ExtraMeshes;   // 병종 뒤에 보급 수레 (빈 것, 실은 것), 공성 병기 (충차, 접힌·세운 투석기)
            var carts = new[]
            {
                UnitMeshes.BuildCart(false, lod), UnitMeshes.BuildCart(true, lod),
                UnitMeshes.BuildSiege(SiegeKind.Ram, false, lod), UnitMeshes.BuildSiege(SiegeKind.Catapult, false, lod), UnitMeshes.BuildSiege(SiegeKind.Catapult, true, lod),
            };
            var siegeClips = new[] { "ram_hit", "catapult_deploy", "catapult_fire" };
            int teams = TeamColors.Length;
            var skins = Skins ?? SkinSettings.ForTeams(teams, ViewerTeam >= 0 ? ViewerTeam : 0, 1u);
            var cache = new System.Collections.Generic.Dictionary<(int, UnitSkin), Mesh>();   // LOD 마다 따로
            var meshes = new Mesh[teams * _typeCount];
            if (_attackClips.IsCreated) _attackClips.Dispose();
            _attackClips = new NativeArray<float2>(meshes.Length, Allocator.Persistent);
            for (int t = 0; t < teams; t++)
                for (int i = 0; i < _typeCount; i++)
                {
                    if (i >= types.Count)
                    {
                        int extra = i - types.Count;
                        meshes[t * _typeCount + i] = carts[extra];
                        if (extra < CartMeshes) _attackClips[t * _typeCount + i] = new float2(1f, 0.5f);   // 수레는 공격하지 않는다
                        else
                        {
                            var sc = UnitModelData.Shared.Clips[siegeClips[extra - CartMeshes]];
                            _attackClips[t * _typeCount + i] = new float2(sc.Seconds, sc.Impact);
                        }
                        continue;
                    }
                    var skin = t < skins.Length && skins[t] != null && i < skins[t].Length ? skins[t][i] : UnitSkinCatalog.ByType[i].Default;
                    skin = UnitSkinCatalog.ByType[i].Sanitize(skin);
                    if (!cache.TryGetValue((i, skin), out var mesh)) cache[(i, skin)] = mesh = UnitMeshes.Build(types[i], skin, lod);
                    meshes[t * _typeCount + i] = mesh;
                    var atk = UnitModelData.Shared.Clips[UnitMeshes.AttackClip(skin.Weapon)];
                    _attackClips[t * _typeCount + i] = new float2(atk.Seconds, atk.Impact);
                }
            return meshes;
        }

    }
}
