using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 병종 능력치와 팀 안 순번. 순번은 동점 판정·주기 작업 분산에 써서 팀 간 대칭을 유지한다.
    /// (소속 팀은 <see cref="Team"/>, 체력은 <see cref="Health"/>)
    /// </summary>
    public struct UnitCore : IComponentData
    {
        public UnitStats Stats;
        public int TeamIndex;

        /// <summary>병종 번호 (<see cref="UnitCatalog.All"/> 순서). 능력치로만 만든 유닛은 -1.</summary>
        public int TypeId;

        /// <summary>전장 전체에서 만든 순서 (core Unit.Id). AI 가 유닛을 정해진 순서로 보려고 쓴다.</summary>
        public int Id;
    }

    /// <summary>
    /// 숲 은신 상태 (<see cref="ForestStealth"/>). 정찰대가 숲에서 멈춰 있고 싸우지 않으면 숨고,
    /// 숨은 동안은 <see cref="RevealedTo"/> 에 든 팀(가까이 온 적 팀)만 본다.
    /// </summary>
    public struct UnitStealth : IComponentData
    {
        public bool Concealed;

        /// <summary>측정용 (매복 덕): 숨어 있었으면 숨김 확인 <see cref="ForestStealth.AmbushWindowChecks"/> 번 동안 남는다. 이 동안 준 피해를 매복 피해로 센다.</summary>
        [SaveAdded(17)] public byte AmbushLeft;

        /// <summary>은신 중에도 이 유닛을 보는 팀 (비트).</summary>
        public int RevealedTo;

        /// <summary>숲에서 멈춰 있은 시간 (초)과 지난 확인 때 위치.</summary>
        public float StillInForest;
        public float2 CheckPosition;

        /// <summary>이 팀에게 숨겨져 있는지 (ownTeam = 이 유닛의 팀).</summary>
        public bool IsHiddenFrom(byte ownTeam, byte team) => Concealed && team != ownTeam && (RevealedTo & (1 << (team & 31))) == 0;

        /// <summary>숨겨져 있는 팀 비트 (대상 찾기 격자용).</summary>
        public int HiddenMask(byte ownTeam) => Concealed ? ~RevealedTo & ~(1 << (ownTeam & 31)) : 0;
    }

    /// <summary>요충지 주둔·AI 운용 상태 (core Unit 의 HeldPoint·GarrisonPoint·AutoExplore).</summary>
    public struct UnitStrategy : IComponentData
    {
        /// <summary>주둔해 보너스를 받고 있는 요충지 번호 (-1 = 없음)와 그 보너스.</summary>
        public int HeldPoint;
        public float SightBonus;
        public float DamageTakenMultiplier;

        /// <summary>AI 가 지키라고 둔 요충지 위치. 주둔 병력은 싸운 뒤에도 시야 안 적만 찾는다.</summary>
        public bool HasGarrison;
        public float2 GarrisonPoint;

        /// <summary>정찰대 자동 탐색이 켜져 있는지 (<see cref="ScoutExplorer"/>).</summary>
        public bool AutoExplore;

        /// <summary>보급 범위(사령부·저장소 반경, 주둔한 요충지) 밖이라 식량을 소비하는 중인지 (<see cref="EconomyRules"/>).</summary>
        public bool OutOfSupply;

        /// <summary>보급 범위 밖인데 식량(부대 식량, 부대 밖이면 팀 식량)이 떨어져 굶주리는 중인지.</summary>
        public bool Starving;

        /// <summary>부대 앞 방향 (마지막 이동·진형 명령의 방향, 단위 벡터). <see cref="HasFront"/> 가 거짓이면 후방 판정을 하지 않는다 (부대 밖 유닛).</summary>
        public float2 Front;
        public bool HasFront;

        /// <summary>같은 부대원 가운데 싸우는 유닛이 있는지 (<see cref="SquadRules.AlertSightScale"/>, 0.5초마다 갱신). 부대 밖이면 거짓.</summary>
        public bool SquadFighting;

        /// <summary>
        /// 같은 부대원이 치고 있는 적들의 가운데 (<see cref="SquadFighting"/> 일 때만 뜻이 있음, 0.5초마다 갱신, 8m 넘게 옮겨졌을 때만 다시 씀).
        /// 28m 안에 적이 없는 뒷줄도 이 자리 둘레의 적을 찾아 거든다 (2026-12-27, 28m 제한 뒤 뒷줄이 서 있던 문제).
        /// </summary>
        public float2 SquadFightAt;

        /// <summary>부대 숙련 단계 0~3 (부대 밖이면 0): 공격 ×<see cref="CombatRules.VeterancyAttack"/>, 받는 피해 ×<see cref="CombatRules.VeterancyTaken"/>.</summary>
        public byte Veterancy;

        /// <summary>병영 연구 단계 0~2: 공격 ×<see cref="TroopResearch.Attack"/>, 받는 피해 ×<see cref="TroopResearch.Taken"/> (13-6 B).</summary>
        public byte Research;

        /// <summary>부대 진형 (<see cref="HasFront"/> 일 때만 뜻이 있음): 진형별 전투 효과 (<see cref="CombatRules.FacingDamageTaken"/>).</summary>
        public FormationKind Formation;

        /// <summary>굶주림 단계 0·1·2: 공격 속도 ×0.9·×0.8 (<see cref="EconomyRules.StarvingAttackSpeed"/>). 이동 속도는 그대로.</summary>
        public byte StarvationStage;

        /// <summary>지키는 언덕 번호 (0 = 없음)와, 지금 언덕 지킴 보너스를 받는 자리인지 (<see cref="HillGuardRules"/>, 0.25초마다 갱신). 근접 병력만.</summary>
        public int GuardedHill;
        public bool HillGuard;

        /// <summary>보급 수레만 쓰는 칸 (<see cref="SupplyCartRules"/>): 실은 식량, 맡은 부대(번호 + 1, 0 = 없음), 비어서 돌아가는 중인지.</summary>
        public bool IsCart;
        public float CartLoad;
        public byte CartSquad;
        public bool CartReturning;

        public static UnitStrategy Initial => new UnitStrategy { HeldPoint = -1, DamageTakenMultiplier = 1f };
    }

    /// <summary>바라보는 방향 (단위 벡터).</summary>
    public struct Facing : IComponentData
    {
        public float2 Value;
    }

    /// <summary>
    /// 틱 시작 시점 위치. 한 틱 안에서 다른 유닛의 위치는 이 값으로만 봐서,
    /// 먼저 움직인 유닛의 새 위치가 뒤에 처리되는 유닛의 판단에 끼어들지 않게 한다 (병렬 처리해도 같은 결과).
    /// </summary>
    public struct TickStart : IComponentData
    {
        public float2 Value;
    }

    /// <summary>이번 틱의 움직임 기록 (걷기 연출·돌격 판정·진척 판정용).</summary>
    public struct UnitMotion : IComponentData
    {
        /// <summary>이번 틱에 실제로 움직였는지.</summary>
        public bool IsMoving;

        /// <summary>멈추지 않고 달린 거리 (돌격 판정).</summary>
        public float RunDistance;

        /// <summary>지금까지 걸은 누적 거리 (걷기 애니메이션 위상).</summary>
        public float DistanceTravelled;
    }

    public enum OrderKind : byte
    {
        None,

        /// <summary>이동: 도착할 때까지 적을 무시한다.</summary>
        Move,

        /// <summary>공격 이동: 가는 길에 시야 안의 적과 싸우고, 다 잡으면 다시 슬롯으로 간다.</summary>
        AttackMove,
    }

    /// <summary>이동 명령 상태 (core Unit 의 MoveTarget·Flow·OrderDirect·OrderStall 등).</summary>
    public struct UnitOrder : IComponentData
    {
        public OrderKind Kind;

        /// <summary>대열 안 자기 자리 (최종 목표).</summary>
        public float2 Slot;

        /// <summary>그룹 명령 때 맞춰 갈 속도 (가장 느린 유닛 기준). 0 이면 자기 속도.</summary>
        public float GroupSpeed;

        /// <summary>따르는 흐름장 번호 (<see cref="FlowFieldSet"/>). -1 = 없음. 계산이 끝나기 전에는 직선으로 간다.</summary>
        public int FlowSlot;

        /// <summary>슬롯까지 직선으로 가도 되는지 (주기적으로 다시 확인).</summary>
        public bool Direct;
        public float CheckTimer;

        /// <summary>이번 명령에서 슬롯에 가장 가까웠던 거리, 더 가까워지지 못한 시간 (초).</summary>
        public float BestDistance;
        public float StallTime;

        /// <summary>지난 틱에 흐름장 남은 비용으로 진척을 쟀는지 (잣대가 바뀌면 기준값만 다시 잡는다).</summary>
        public bool ProgressByFlow;

        /// <summary>순찰 중이면 반대쪽 끝 (슬롯, 흐름장). 한쪽 끝에 도착하면 서로 바꿔 공격 이동을 이어 간다.</summary>
        public bool Patrolling;
        public float2 PatrolSlot;
        public int PatrolFlow;

        /// <summary>후퇴 중 (설계 13-16): 이동 속도 ×<see cref="SquadRules.RetreatSpeed"/>. 도착하거나 명령이 지워지면 풀린다.</summary>
        public bool Retreating;

        /// <summary>이 틱 전까지는 새 명령을 받지 않는다 (후퇴를 시작한 뒤 <see cref="SquadRules.RetreatLockSeconds"/> 초).</summary>
        public int CommandLockTick;

        /// <summary>
        /// 편입된 뒤 부대로 가는 중 (<see cref="Battlefield.IsJoining"/>): 사거리 안의 적 유닛하고만 싸우고 쫓지 않는다.
        /// 부대에 닿거나 새 명령을 받으면 풀린다. 길이 막혀 멈추면 남아 있어 다시 보낸다.
        /// </summary>
        public bool Joining;

        /// <summary>
        /// 우리 성을 쏘는 투석기를 잡으러 성에서 나온 중 (설계 6장 "성 지키기"). <see cref="Slot"/> = 나온 자리.
        /// Kind 가 None 이면 나가 싸우는 중, AttackMove 면 돌아가는 중. 새 명령을 받거나 돌아오면 풀린다.
        /// </summary>
        public bool Sally;

        /// <summary>
        /// 원래 자리 (사용자 결정 2026-12-26): 이동·공격 이동을 마치고 선 자리, 없으면 명령 없이 싸움을 시작한 자리.
        /// 새 명령을 받으면 지워진다. 여기서 <see cref="SquadRules.ReturnDistance"/> 넘게 벗어나면 싸운 뒤 돌아온다.
        /// </summary>
        public bool HasPost;
        public float2 Post;

        /// <summary>원래 자리로 돌아가는 중 (Kind = AttackMove). 도착하거나 새 명령을 받으면 풀린다.</summary>
        public bool Returning;

        /// <summary>
        /// 자리 지키기 (사용자 결정 2026-12-29, unity/Logs/hold-ambush-plan.md 1부): 선 자리에서 지금 닿는 적만 치고 쫓지 않는다.
        /// 알아채기·거들기·돌아오기·성에서 나가기를 하지 않는다. 새 명령(이동·공격·정지·후퇴 등)을 받으면 풀린다 (<see cref="UnitMovement.Clear"/>).
        /// </summary>
        [SaveAdded(17)] public bool Hold;

        /// <summary>예약한 자리 지키기 (Shift+H): 지금 이동을 마치고 제자리에 닿으면 <see cref="Hold"/> 를 켠다.</summary>
        [SaveAdded(17)] public bool HoldOnArrival;

        public static UnitOrder Idle(int teamIndex) => new UnitOrder
        {
            Kind = OrderKind.None,
            FlowSlot = -1,
            CheckTimer = UnitMovement.SpreadDelay(teamIndex),
            BestDistance = float.MaxValue,
            PatrolFlow = -1,
        };
    }

    /// <summary>교전 상태 (core Unit 의 AttackTargetId·Cooldown·Chase·Ignore 등).</summary>
    public struct UnitCombat : IComponentData
    {
        /// <summary>공격 대상 (없으면 Entity.Null).</summary>
        public Entity Target;

        /// <summary>플레이어가 직접 지정한 대상이면 true (죽을 때까지 쫓는다).</summary>
        public bool TargetIsManual;

        /// <summary>한 번이라도 싸웠거나 맞았으면 true. 시야 밖에 남은 적에게도 다가간다. 이동·정지 명령으로 초기화.</summary>
        public bool HasEngaged;

        public float Cooldown;

        /// <summary>마지막 공격 후 지난 시간 (초). 공격 연출용, 부상 회복의 비전투 판정 (<see cref="EconomyRules.CanRecover"/>).</summary>
        public float TimeSinceAttack;

        /// <summary>마지막으로 피해를 받은 뒤 지난 시간 (초). 부상 회복의 비전투 판정용.</summary>
        public float TimeSinceHit;

        /// <summary>체력을 0 이하로 만든 마지막 타격의 공격자 (화살은 쏜 유닛). 부대 숙련 처치 집계용 (<see cref="DeadUnit.Killer"/>).</summary>
        public Entity LastAttacker;

        /// <summary>투석기를 세운 시간 (초, 0~<see cref="SiegeRules.SetupSeconds"/>). 움직이면 0. 다 세워야 쏜다.</summary>
        public float Setup;

        public float RetargetTimer;

        /// <summary>대상이 없을 때 다음 탐색까지 남은 시간 (수천 유닛이 매 틱 탐색하지 않도록).</summary>
        public float SearchTimer;
        public float RepathTimer;

        /// <summary>추격 대상까지 직선으로 가도 되는지. false 면 추격 흐름장을 따른다.</summary>
        public bool ChaseDirect;

        /// <summary>따르는 추격 흐름장의 구역 키(-1 = 없음)와 만든 틱 (바뀌면 진척 기준을 다시 잡는다).</summary>
        public long ChaseKey;
        public int ChaseBuiltTick;

        /// <summary>지금 쫓는 대상과, 이번 추격에서 가장 가까웠던 거리·더 가까워지지 못한 시간.</summary>
        public Entity ChaseTarget;
        public float ChaseBestDistance;
        public float ChaseStallTime;

        /// <summary>닿을 수 없어 잠시 무시하는 적들 (최근 3개).</summary>
        public IgnoredTargets Ignored;

        public static UnitCombat Initial => new UnitCombat
        {
            TimeSinceAttack = 999f,
            TimeSinceHit = 999f,
            ChaseDirect = true,
            ChaseKey = -1,
            ChaseBestDistance = float.MaxValue,
        };
    }

    /// <summary>
    /// 닿을 수 없어 잠시 무시하는 적 3자리와 각각 남은 시간 (초). 돌아가며 덮어쓴다.
    /// 한 자리만 두면 닿을 수 없는 적 둘 사이를 끝없이 번갈아 쫓는다.
    /// </summary>
    public struct IgnoredTargets
    {
        public Entity A, B, C;
        public float TimerA, TimerB, TimerC;
        public byte Next;

        public readonly bool Contains(Entity e) => e != Entity.Null && (e == A || e == B || e == C);

        public void Add(Entity e, float duration)
        {
            switch (Next)
            {
                case 0: A = e; TimerA = duration; break;
                case 1: B = e; TimerB = duration; break;
                default: C = e; TimerC = duration; break;
            }
            Next = (byte)((Next + 1) % 3);
        }

        /// <summary>남은 시간을 줄이고, 다 된 자리는 비운다.</summary>
        public void Tick(float dt)
        {
            if (TimerA > 0f && (TimerA -= dt) <= 0f) A = Entity.Null;
            if (TimerB > 0f && (TimerB -= dt) <= 0f) B = Entity.Null;
            if (TimerC > 0f && (TimerC -= dt) <= 0f) C = Entity.Null;
        }
    }

    /// <summary>대상 찾기 격자(8m) 한 칸에 담는 유닛 정보 (틱 시작 시점 사본).</summary>
    public struct TargetGridEntry
    {
        public Entity Entity;
        public float2 Position;
        public float Radius;
        public byte Team;
        public int TeamIndex;
        public bool IsScout;
        public float Hp;
        public float Incoming;

        /// <summary>숲 은신으로 이 유닛을 못 보는 팀 (비트).</summary>
        public int HiddenFrom;

        /// <summary>건물 (유닛이 없을 때만 노린다, <see cref="TargetFilter.EnemyBuilding"/>).</summary>
        public bool IsBuilding;
    }

    /// <summary>대상 찾기 격자의 칸 규칙 (맵 원점 중심, 맵 밖은 가장자리 칸으로).</summary>
    public struct UnitGridInfo
    {
        public const float DefaultCellSize = 8f;
        public int Cols, Rows;
        public float CellSize;
        public float2 Half;

        public static UnitGridInfo For(TerrainMap map) => new UnitGridInfo
        {
            CellSize = DefaultCellSize,
            Half = new float2(map.HalfWidth, map.HalfHeight),
            Cols = math.max(1, (int)math.ceil(map.HalfWidth * 2 / DefaultCellSize)),
            Rows = math.max(1, (int)math.ceil(map.HalfHeight * 2 / DefaultCellSize)),
        };

        public int2 CellOf(float2 p)
        {
            var c = (int2)math.floor((p + Half) / CellSize);
            return math.clamp(c, int2.zero, new int2(Cols - 1, Rows - 1));
        }

        public int Key(int2 c) => c.y * Cols + c.x;
    }

    /// <summary>추격 흐름장 캐시 항목: 흐름장 번호와 만든 틱.</summary>
    public struct ChaseEntry
    {
        public int Slot;
        public int BuiltTick;
    }

    /// <summary>추격 흐름장을 만들어 달라는 요청 (틱 사이에 Battlefield 가 틱당 하나씩 만든다).</summary>
    public struct ChaseRequest
    {
        public Entity Unit;

        /// <summary>요청한 유닛의 Id (처리 순서. 엔티티 번호는 불러온 판에서 달라진다).</summary>
        public int UnitId;
        public long Key;
        public float2 TargetPosition;
        public bool Mounted;
        public float RequesterDistance;
        public float2 Requester;
    }

    /// <summary>원거리 공격으로 쏠 투사체 (전투 단계가 모아 두고 끝에 정해진 순서로 만든다).</summary>
    public struct ShotRequest
    {
        public Entity Owner;
        public byte OwnerTeam;
        public int OwnerTeamIndex;
        public Entity Target;
        public float2 Start;
        public float2 TargetPosition;
        public float Speed;
        public float Damage;
        public bool Rear;

        /// <summary>측정용 지형 효과 (<see cref="TerrainEdge"/>).</summary>
        public ushort Edge;

        /// <summary><see cref="Projectile.Splash"/>.</summary>
        public float Splash;
    }

    /// <summary>이 유닛을 향해 날아가는 중인 투사체 피해 합 (이미 죽을 대상에 또 쏘지 않게).</summary>
    public struct IncomingDamage : IComponentData
    {
        public float Value;
    }

    /// <summary>날아가는 화살·볼트. 대상을 따라가다 닿으면 피해를 준다 (대상이 사라지면 빗나감).</summary>
    public struct Projectile : IComponentData
    {
        public Entity Owner;
        public byte OwnerTeam;
        public int OwnerTeamIndex;
        public Entity Target;
        public float2 Start;
        public float2 Position;

        /// <summary>대상의 마지막 위치.</summary>
        public float2 TargetPosition;
        public float Speed;
        public float Damage;
        public bool Rear;

        /// <summary>측정용 지형 효과 (<see cref="TerrainEdge"/>). Rear 뒤 빈 바이트에 들어가 구조체 크기는 그대로다 (옛 저장은 0).</summary>
        [SaveAdded(17)] public ushort Edge;

        /// <summary>
        /// 투석기 돌이 다치게 하는 반경 (m). 0 이면 화살·볼트. 돌은 대상을 따라가지 않고 쏠 때 정한 자리에 떨어져
        /// 대상이 건물이면 <see cref="Damage"/> 를, 둘레의 적 유닛에게는 <see cref="SiegeRules.SplashDamage"/> 를 준다.
        /// </summary>
        public float Splash;

        /// <summary>비행 진행도 0~1 (포물선 표현용).</summary>
        public float Progress
        {
            get
            {
                float travelled = math.distance(Start, Position);
                float remaining = math.distance(Position, TargetPosition);
                float total = travelled + remaining;
                return total > 1e-4f ? travelled / total : 1f;
            }
        }
    }

    /// <summary>이번 틱에 모인 피해 한 건. 틱 끝에 정해진 순서로 한꺼번에 적용한다.</summary>
    public struct DamageEvent
    {
        public Entity Target;

        /// <summary>적용 순서용 번호. 피해 시스템이 정렬하기 전에 채운다 (유닛 = Id, 건물 = -1 - Id).</summary>
        public int TargetOrder;
        public float Amount;
        public Entity Attacker;
        public byte AttackerTeam;
        public int AttackerTeamIndex;

        /// <summary>후방 공격이었는지 (<see cref="CombatRules.IsRear"/>, 화면 표시용 <see cref="Battlefield.RearHitThisTick"/>).</summary>
        public bool Rear;

        /// <summary>측정용 지형 효과 (<see cref="TerrainEdge"/>). Rear 뒤 빈 바이트에 들어가 구조체 크기는 그대로다 (옛 저장은 0).</summary>
        [SaveAdded(17)] public ushort Edge;
    }


    /// <summary>
    /// 시뮬레이션 공용 자료 (싱글턴). <see cref="Battlefield"/> 가 매 틱 채운다.
    /// 지형·흐름장은 읽기 전용, 피해 목록은 투사체·전투 단계가 쓰고 피해 단계가 비운다.
    /// </summary>
    public struct BattleContext : IComponentData
    {
        public TerrainGrid Terrain;
        public FlowFieldSet Flows;
        public NativeList<DamageEvent> Damage;

        /// <summary>측정용: 팀마다 주고받은 유닛 피해를 지형 효과별로 (<see cref="TerrainEdge"/>).</summary>
        public NativeArray<float> TerrainDamage;
        public int Tick;

        /// <summary>대상 찾기 격자 (틱 시작 위치 기준, 매 틱 다시 채운다).</summary>
        public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
        public UnitGridInfo GridInfo;

        /// <summary>격자에 담긴 살아 있는 유닛 수 (팀 번호별, [<see cref="UnitGridSystem.TotalSlot"/>] = 전체). 건물은 세지 않는다.</summary>
        public NativeArray<int> GridUnitCounts;

        /// <summary>추격 흐름장 캐시 (구역 키 → 흐름장)와, 이번 틱에 나온 생성 요청.</summary>
        public NativeParallelHashMap<long, ChaseEntry> ChaseCache;
        public NativeList<ChaseRequest> ChaseRequests;

        /// <summary>이번 틱에 정리 단계가 지운 유닛 (화면의 쓰러짐용, 순서는 Battlefield 가 Id 로 맞춘다).</summary>
        public NativeQueue<DeadUnit> Dead;
    }

    /// <summary>이번 틱에 죽어 지워진 유닛 (화면 읽기 전용).</summary>
    public struct DeadUnit
    {
        public Entity Entity;
        public int Id;
        public int TypeId;
        public byte Team;
        public float2 Position;
        public float2 Facing;

        /// <summary>죽인 유닛 (마지막 타격, 없으면 Entity.Null). 이미 죽었을 수 있다.</summary>
        public Entity Killer;

        /// <summary>죽은 보급 수레가 싣고 있던 식량 (약탈, <see cref="SupplyCartRules"/>). 다른 유닛은 0.</summary>
        public float CartLoad;
    }
}
