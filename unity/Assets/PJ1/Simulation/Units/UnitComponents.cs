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
    }

    /// <summary>바라보는 방향 (단위 벡터).</summary>
    public struct Facing : IComponentData
    {
        public float2 Value;
    }

    /// <summary>이번 틱의 움직임 기록 (걷기 연출·돌격 판정·진척 판정용).</summary>
    public struct UnitMotion : IComponentData
    {
        /// <summary>틱 시작 시점 위치. 다른 유닛의 판단은 이 값만 봐서 갱신 순서가 결과에 끼어들지 않게 한다.</summary>
        public float2 TickStart;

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

        /// <summary>공격 이동: 가는 길에 적과 싸운다 (전투 판단은 다음 묶음에서 옮김).</summary>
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

        public static UnitOrder Idle(int teamIndex) => new UnitOrder
        {
            Kind = OrderKind.None,
            FlowSlot = -1,
            CheckTimer = UnitMovement.SpreadDelay(teamIndex),
            BestDistance = float.MaxValue,
        };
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
        public float Amount;
        public Entity Attacker;
        public byte AttackerTeam;
        public int AttackerTeamIndex;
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
        public int Tick;
    }
}
