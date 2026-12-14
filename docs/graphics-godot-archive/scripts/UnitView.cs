using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 유닛 하나의 화면 표현 상태 (노드가 아닌 일반 객체 — 수천 기를 노드로 만들지 않기 위해).
/// 사람 뼈대(와 말)는 가는 선(원기둥)으로만, 무기·방패·갑옷만 별도 형태로 만들어
/// <see cref="PartSink"/> 에 넘기고, <see cref="UnitRenderer"/> 가 MultiMesh 로 한꺼번에 그린다.
/// 로컬 좌표에서 앞쪽은 -Z, 오른쪽은 +X.
/// 병종별 자세·동작은 UnitView.Motion.cs (모션 미리보기 페이지의 "제안" 안을 옮긴 것).
/// </summary>
public sealed partial class UnitView
{
    /// <summary>모든 부품에 곱하는 크기 배율 (부품 치수는 원래 크기 기준으로 적혀 있다).</summary>
    public const float VisualScale = 0.5f;
    public const float DeathRemoveTime = 3f;

    /// <summary>피격 움찔 동작 길이 (초).</summary>
    private const float HitAnimTime = 1.05f;

    private readonly TerrainView _terrain;
    private readonly Color _team, _shieldColor, _armorColor;
    private float _swingAmount;
    private float _height;
    private float _deathTime = -1f;
    private Quaternion _rotation;
    private bool _snap = true;   // 화면 밖에 있다 들어오면 높이·방향을 바로 맞춘다
    private float _lastHp;
    private float _hitTime = 99f;   // 마지막으로 체력이 준 뒤 지난 시간 (화면 쪽에서 감지)

    /// <summary>마지막으로 체력이 준 뒤 지난 시간(초). 체력바 표시에 쓴다.</summary>
    public float SinceHit => _hitTime;
    private readonly float _idleOffset;   // 대기 동작을 유닛마다 어긋나게

    /// <summary>모든 유닛이 함께 쓰는 대기 동작 시계 (초). <see cref="UnitRenderer"/> 가 프레임마다 한 번 진행한다.</summary>
    private static float _clock;

    public static void AdvanceClock(float dt) => _clock = (_clock + dt) % (IdlePeriod * 1000f);

    // 병종으로 정해지는 동작 값 (매 프레임 다시 판정하지 않게 미리 계산)
    private readonly string _motion;
    private readonly float _strike;
    private readonly float _walkCycle;   // 보병 걸음 한 주기 거리 (m)

    // 자세 공유 캐시: 자세는 병종·팀 색과 몇 단계로 끊은 동작 값만으로 정해진다.
    // 같은 키의 자세(유닛 기준 로컬 부품 목록)는 한 번만 계산해 모든 유닛이 함께 쓰고, 매 프레임에는 위치·방향(root)만 곱한다.
    private const int PhaseSteps = 32;    // 걸음 한 주기를 나누는 단계
    private const int AttackSteps = 16;   // 공격 동작 한 주기
    private const int IdleSteps = 16;     // 대기 동작 한 주기 (IdlePeriod 초)
    private const int HitSteps = 8;
    private const int DieSteps = 6;       // 쓰러지기 전 무릎 꺾임
    private const int MaxCachedPoses = 20000;   // 넘으면 비운다

    private sealed class Pose
    {
        public PartMesh[] Kinds = new PartMesh[40];
        public Color[] Colors = new Color[40];
        public float[] Locals = new float[40 * 12];   // 부품마다 행 우선 3x4
        public int Count;
    }

    private static readonly Dictionary<(UnitStats, Color), Dictionary<int, Pose>> PoseCache = new();
    private static int _cachedPoses;
    private readonly Dictionary<int, Pose> _poses;
    private Pose? _pose;      // 지금 자세 (공유 객체, 고치지 않는다)
    private Pose _building = null!;
    private static readonly float[] RootRows = new float[12];   // 그리기는 메인 스레드 하나에서만

    /// <summary>캐시에 있는 자세 수 (성능 확인용).</summary>
    public static int CachedPoseCount => _cachedPoses;

    public UnitView(Unit unit, Color teamColor, TerrainView terrain)
    {
        Unit = unit;
        _terrain = terrain;
        _team = teamColor;
        _shieldColor = teamColor.Lightened(0.35f);
        _armorColor = teamColor.Darkened(0.35f);
        _height = terrain.HeightAt(unit.Position);
        _rotation = FacingRotation();
        _lastHp = unit.Hp;
        _idleOffset = (unit.Id * 0.618034f) % 1f * IdlePeriod;
        _motion = MotionKeyOf(unit.Stats);
        _strike = StrikePoint(_motion);
        _walkCycle = 2f * GaitOf(_motion).S * 1.6f;
        if (!PoseCache.TryGetValue((unit.Stats, teamColor), out _poses!))
            PoseCache[(unit.Stats, teamColor)] = _poses = new Dictionary<int, Pose>();
    }

    public Unit Unit { get; }

    public bool Selected { get; set; }

    public bool IsDying => _deathTime >= 0;

    /// <summary>사망 연출이 끝나 지워도 되는지.</summary>
    public bool Finished => _deathTime >= DeathRemoveTime;

    public Vector3 WorldPosition => Conv.ToGodot(Unit.Position, _height);

    /// <summary>체력바 위치 (전역 좌표).</summary>
    public Vector3 TopPosition => WorldPosition + Vector3.Up * (Unit.Stats.Mounted ? 2.5f : 1.9f) * VisualScale;

    /// <summary>클릭 판정용 몸통 중심 (전역 좌표).</summary>
    public Vector3 BodyPosition => WorldPosition + Vector3.Up * (Unit.Stats.Mounted ? 1.5f : 1.0f);

    /// <summary>화면 밖 유닛은 매 프레임 갱신하지 않고, 다시 보일 때 바로 맞추도록 표시만 한다.</summary>
    public void MarkHidden() => _snap = true;

    /// <summary>사망 연출 시간만 진행 (화면 밖이어도 지울 때를 알아야 하므로).</summary>
    public void UpdateDeath(float dt)
    {
        if (!Unit.IsDead) return;
        if (_deathTime < 0) _deathTime = 0;
        _deathTime += dt;
    }

    /// <summary>화면 안일 때 매 프레임 상태 갱신.</summary>
    public void Update(float dt)
    {
        if (Unit.IsDead)
        {
            UpdateDeath(dt);
            return;
        }

        if (_snap)
        {
            _snap = false;
            _height = _terrain.HeightAt(Unit.Position);
            _rotation = FacingRotation();
            _lastHp = Unit.Hp;
        }
        if (Unit.Hp < _lastHp - 0.01f) _hitTime = 0f;
        else _hitTime += dt;
        _lastHp = Unit.Hp;

        _height = Mathf.MoveToward(_height, _terrain.HeightAt(Unit.Position), dt * 6f);
        // Slerp 를 반복하면 오차가 쌓이므로 앞뒤로 정규화한다
        _rotation = _rotation.Normalized().Slerp(FacingRotation(), 1f - Mathf.Exp(-14f * dt)).Normalized();
        _swingAmount = Mathf.MoveToward(_swingAmount, Unit.IsMoving ? 1f : 0f, dt * 6f);
    }

    /// <summary>
    /// 현재 자세의 부품들을 sink 에 넣는다 (화면 안일 때만 호출).
    /// </summary>
    public void Emit(PartSink sink)
    {
        if (_pose is null) RebuildPose();
        var pose = _pose!;

        var root = new Transform3D(new Basis(_rotation) * Basis.FromScale(Vector3.One * VisualScale), WorldPosition);
        if (IsDying)
        {
            root = new Transform3D(new Basis(FacingRotation()) * Basis.FromScale(Vector3.One * VisualScale), WorldPosition) * DeathFall();
        }
        else if (Selected)
        {
            sink.Add(PartMesh.Ring, root * new Transform3D(Basis.FromScale(Vector3.One * (Unit.Stats.Radius / (0.45f * VisualScale))), new Vector3(0, 0.03f, 0)), RingColor);
        }

        // 숲 은신 중: 몸 색을 짙은 숲색으로 반쯤 섞고, 발밑에 어두운 녹색 고리 (반투명 재질 없이 구분)
        bool hidden = Unit.Concealed && !IsDying;
        if (hidden && !Selected)
            sink.Add(PartMesh.Ring, root * new Transform3D(Basis.FromScale(Vector3.One * (Unit.Stats.Radius / (0.45f * VisualScale))), new Vector3(0, 0.03f, 0)), ConcealRingColor);

        PartSink.ToRows(root, RootRows, 0);
        for (int i = 0; i < pose.Count; i++)
            sink.AddProduct(pose.Kinds[i], RootRows, pose.Locals, i * 12, hidden ? pose.Colors[i].Lerp(CamoColor, 0.55f) : pose.Colors[i]);
    }

    /// <summary>바라보는 방향 회전 (-Z 가 Facing 을 향하도록 Y축 회전). LookingAt 보다 싸다.</summary>
    private Quaternion FacingRotation()
    {
        var f = Unit.Facing;
        if (f.LengthSquared() < 1e-8f) return Quaternion.Identity;
        return new Quaternion(Vector3.Up, Mathf.Atan2(-f.X, -f.Y));
    }

    // ── 부품 추가 ──

    /// <summary>두 점 사이에 선(원기둥)을 놓는다. thickness 는 기본 굵기 배율.</summary>
    private void Bone(Vector3 a, Vector3 b, Color color, float thickness = 1f)
    {
        var dir = b - a;
        if (dir.Y < 0) dir = -dir;   // 위쪽을 향하게 맞춰 반대 방향 회전 특이점을 피한다
        float length = dir.Length();
        if (length < 1e-4f) return;

        var rotation = new Basis(new Quaternion(Vector3.Up, dir / length));
        Add(PartMesh.Bone, new Transform3D(rotation * Basis.FromScale(new Vector3(thickness, length, thickness)), (a + b) / 2f), color);
    }

    private void Box(Vector3 center, Basis rotation, Vector3 size, Color color)
        => Add(PartMesh.Box, new Transform3D(rotation * Basis.FromScale(size), center), color);

    /// <summary>start 에서 dir 방향으로 length 만큼 뻗은 상자 (망치 머리·화살통 등).</summary>
    private void BoxAlong(Vector3 start, Vector3 dir, float length, float width, float height, Color color)
    {
        dir = dir.Normalized();
        var side = Mathf.Abs(dir.Y) < 0.95f ? dir.Cross(Vector3.Up).Normalized() : Vector3.Right;
        var up = dir.Cross(side);
        Box(start + dir * (length / 2f), new Basis(side, up, dir), new Vector3(width, height, length), color);
    }

    /// <summary>방패 원판. normal 은 앞면 방향, radius 는 반지름 (m).</summary>
    private void Disc(Vector3 center, Vector3 normal, float radius, Color color)
    {
        var rotation = new Basis(new Quaternion(Vector3.Up, normal.Normalized()));
        float s = radius / 0.28f;
        Add(PartMesh.Shield, new Transform3D(rotation * Basis.FromScale(new Vector3(s, 1f, s)), center), color);
    }

    private void Add(PartMesh kind, Transform3D local, Color color)
    {
        var p = _building;
        if (p.Count == p.Kinds.Length)
        {
            Array.Resize(ref p.Kinds, p.Kinds.Length * 2);
            Array.Resize(ref p.Colors, p.Colors.Length * 2);
            Array.Resize(ref p.Locals, p.Locals.Length * 2);
        }
        p.Kinds[p.Count] = kind;
        p.Colors[p.Count] = color;
        PartSink.ToRows(local, p.Locals, p.Count * 12);
        p.Count++;
    }
}
