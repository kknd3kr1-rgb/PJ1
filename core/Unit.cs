using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 게임 세계의 유닛 하나. 좌표는 지면 평면 기준 (X, Y) 이며
/// 엔진 쪽에서 3D 의 (X, 높이, Z) 로 옮겨 그린다.
/// </summary>
public sealed class Unit
{
    internal Unit(int id, int team, int teamIndex, UnitStats stats, Vector2 position, Vector2 facing)
    {
        Id = id;
        Team = team;
        TeamIndex = teamIndex;
        TickStartPosition = position;
        Stats = stats;
        Position = position;
        Facing = facing.LengthSquared() > 1e-6f ? Vector2.Normalize(facing) : Vector2.UnitY;
        Hp = stats.MaxHp;
    }

    public int Id { get; }

    /// <summary>소속 진영. 0 = 플레이어.</summary>
    public int Team { get; }

    /// <summary>같은 팀 안에서 몇 번째로 생성됐는지 (0부터). 동점 판정에 써서 팀 간 대칭을 유지한다.</summary>
    public int TeamIndex { get; }

    public UnitStats Stats { get; }

    public Vector2 Position { get; internal set; }

    /// <summary>바라보는 방향 (단위 벡터).</summary>
    public Vector2 Facing { get; internal set; }

    public float Hp { get; internal set; }

    public bool IsDead { get; internal set; }

    /// <summary>이 유닛을 향해 날아가는 중인 투사체 피해 합. 원거리 유닛이 이미 죽을 대상에 또 쏘지 않게 쓴다.</summary>
    public float IncomingDamage { get; internal set; }

    /// <summary>이동 명령의 최종 목표 지점. null 이면 이동 명령 없음.</summary>
    public Vector2? MoveTarget { get; internal set; }

    /// <summary>공격 대상 유닛 Id.</summary>
    public int? AttackTargetId { get; internal set; }

    /// <summary>이번 틱에 실제로 움직였는지 (걷기 애니메이션용).</summary>
    public bool IsMoving { get; internal set; }

    /// <summary>지금까지 걸은 누적 거리. 걷기 애니메이션 위상 계산에 쓴다.</summary>
    public float DistanceTravelled { get; internal set; }

    /// <summary>마지막 공격 후 지난 시간 (초). 공격 애니메이션용.</summary>
    public float TimeSinceAttack { get; internal set; } = 999f;

    // ── 내부 상태 ──

    /// <summary>
    /// 틱 시작 시점 위치. 한 틱 안에서 다른 유닛의 위치를 볼 때는 이 값을 써서,
    /// 먼저 움직인 유닛의 새 위치가 뒤에 처리되는 유닛의 판단에 끼어들지 않게 한다.
    /// </summary>
    internal Vector2 TickStartPosition { get; set; }

    internal List<Vector2> Path { get; set; } = new();
    internal int PathIndex { get; set; }
    internal bool HasPath => PathIndex < Path.Count;

    /// <summary>플레이어가 직접 내린 이동 명령 중이면 도착할 때까지 적을 무시한다.</summary>
    internal bool ManualMove { get; set; }

    internal float Cooldown { get; set; }

    /// <summary>멈추지 않고 달린 거리 (돌격 판정).</summary>
    internal float RunDistance { get; set; }

    internal float RepathTimer { get; set; }

    /// <summary>플레이어가 직접 지정한 공격 대상이면 true (죽을 때까지 쫓는다).</summary>
    internal bool TargetIsManual { get; set; }

    internal float RetargetTimer { get; set; }

    /// <summary>한 번이라도 싸웠거나 맞았으면 true. 시야 밖에 남은 적에게도 다가간다. 이동·정지 명령으로 초기화.</summary>
    internal bool HasEngaged { get; set; }

    /// <summary>공격 이동 목표. 가는 길에 시야 안의 적과 싸우고, 다 잡으면 다시 이 지점으로 간다.</summary>
    internal Vector2? AttackMoveTarget { get; set; }

    /// <summary>순찰 중이면 반대쪽 끝 (슬롯, 흐름장). 한쪽 끝에 도착하면 서로 바꿔 공격 이동을 이어 간다.</summary>
    internal (Vector2 Slot, FlowRequest Flow)? PatrolOther { get; set; }

    /// <summary>순찰 중인지.</summary>
    public bool IsPatrolling => PatrolOther is not null;

    /// <summary>
    /// 자동 탐색 스킬이 켜져 있는지 (정찰대만). 켜져 있으면 <see cref="ScoutExplorer"/> 가 맵 곳곳으로 알아서 보낸다.
    /// 플레이어가 직접 명령하면 꺼진다 (엔진 쪽 입력 처리에서).
    /// </summary>
    public bool AutoExplore { get; set; }

    /// <summary>
    /// 숲 은신 중인지 (정찰대가 숲에서 <see cref="ForestStealth.ConcealDelay"/> 초 이상 멈춰 있고 싸우지 않음).
    /// 은신 중이면 적은 <see cref="ForestStealth.RevealRange"/> 안에 들어와야 본다.
    /// </summary>
    public bool Concealed { get; internal set; }

    /// <summary>은신 중에도 이 유닛을 보는 팀 (비트, 가까이 온 적 팀).</summary>
    internal int RevealedTo { get; set; }

    /// <summary>숲에서 멈춰 있은 시간 (초).</summary>
    internal float StillInForest { get; set; }
    internal Vector2 StealthCheckPosition { get; set; }

    /// <summary>이 팀에게 숨겨져 있는지 (숲 은신 중이고 그 팀 유닛이 가까이 없음).</summary>
    public bool IsHiddenFrom(int team) => Concealed && team != Team && (RevealedTo & (1 << (team & 31))) == 0;

    /// <summary>
    /// AI 가 이 유닛을 지키라고 둔 요충지 위치 (없으면 null). 주둔 병력은 싸운 뒤에도 시야 안 적만 찾아,
    /// 맵 멀리 있는 적을 쫓아가 요충지를 비우지 않는다.
    /// </summary>
    public Vector2? GarrisonPoint { get; internal set; }

    /// <summary>주둔해 보너스를 받고 있는 요충지 (없으면 null). <see cref="GameWorld"/> 가 주기적으로 갱신한다.</summary>
    public StrategicPoint? HeldPoint { get; internal set; }

    /// <summary>그룹 명령 시 맞춰 갈 속도 (가장 느린 유닛 기준). null 이면 자기 속도.</summary>
    internal float? GroupSpeed { get; set; }

    /// <summary>이동·공격 이동 명령에 쓰는 공유 흐름장.</summary>
    internal FlowField? Flow { get; set; }

    /// <summary>지금 명령의 흐름장 요청. 다른 스레드에서 만드는 동안 <see cref="Flow"/> 는 null 이고, 정해진 틱에 채워진다.</summary>
    internal FlowRequest? FlowOrder { get; set; }

    /// <summary>명령 목표(슬롯)까지 직선으로 가도 되는지 (주기적으로 다시 확인).</summary>
    internal bool OrderDirect { get; set; }
    internal float OrderCheckTimer { get; set; }

    /// <summary>이번 명령에서 슬롯에 가장 가까웠던 거리 (진척 판정용).</summary>
    internal float OrderBestDistance { get; set; } = float.MaxValue;

    /// <summary>슬롯에 더 가까워지지 못한 시간 (초).</summary>
    internal float OrderStallTime { get; set; }

    /// <summary>추격 대상까지 직선으로 가도 되는지. false 면 추격 흐름장(ChaseField)을 따른다.</summary>
    internal bool ChaseDirect { get; set; } = true;

    /// <summary>추격용 공유 흐름장 (대상 주변 구역마다 하나).</summary>
    internal FlowField? ChaseField { get; set; }

    /// <summary>지금 쫓는 대상 (바뀌면 추격 진척 기록을 새로 시작).</summary>
    internal int? ChaseTargetId { get; set; }

    /// <summary>이번 추격에서 대상에 가장 가까웠던 거리, 더 가까워지지 못한 시간 (초).</summary>
    internal float ChaseBestDistance { get; set; } = float.MaxValue;
    internal float ChaseStallTime { get; set; }

    /// <summary>닿을 수 없어 잠시 무시하는 적과 남은 시간 (초).</summary>
    internal int? IgnoredTargetId { get; set; }
    internal float IgnoreTimer { get; set; }

    /// <summary>대상이 없을 때 다음 탐색까지 남은 시간 (수천 유닛이 매 틱 탐색하지 않도록).</summary>
    internal float SearchTimer { get; set; }
}
