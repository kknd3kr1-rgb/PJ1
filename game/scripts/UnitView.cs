using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 유닛 하나의 화면 표현 상태 (노드가 아닌 일반 객체 — 수천 기를 노드로 만들지 않기 위해).
/// 사람 뼈대(와 말)는 가는 선(원기둥)으로만, 무기·방패·중갑만 별도 형태로 만들어
/// <see cref="PartSink"/> 에 넘기고, <see cref="UnitRenderer"/> 가 MultiMesh 로 한꺼번에 그린다.
/// 로컬 좌표에서 앞쪽은 -Z.
/// </summary>
public sealed class UnitView
{
    /// <summary>모든 부품에 곱하는 크기 배율 (부품 치수는 원래 크기 기준으로 적혀 있다).</summary>
    public const float VisualScale = 0.5f;
    private const float HeadRadius = 0.14f;   // 머리 메시 반지름 (UnitRenderer 와 맞춤)
    private const float ThighLength = 0.48f;
    private const float ShinLength = 0.47f;
    private const float UpperArmLength = 0.32f;
    private const float ForearmLength = 0.30f;
    private const float StrideLength = 1.6f;
    private const float HorseStrideLength = 2.8f;
    private const float AttackAnimTime = 0.35f;
    private const float DeathFallTime = 0.5f;
    public const float DeathRemoveTime = 3f;

    private static readonly Color Steel = new(0.8f, 0.8f, 0.84f);
    private static readonly Color Wood = new(0.45f, 0.3f, 0.17f);
    private static readonly Color BowString = new(0.9f, 0.88f, 0.8f);
    private static readonly Color HorseColor = new(0.3f, 0.22f, 0.15f);
    private static readonly Color RingColor = new(0.3f, 1f, 0.35f);

    private readonly TerrainView _terrain;
    private readonly Color _team, _shieldColor, _armorColor;
    private float _swingAmount;
    private float _height;
    private float _deathTime = -1f;
    private Quaternion _rotation;
    private bool _snap = true;   // 화면 밖에 있다 들어오면 높이·방향을 바로 맞춘다

    // 자세 공유 캐시: 자세는 병종·팀 색과 몇 단계로 끊은 동작 값(걸음 단계·흔들림·공격 진행·활 당김)만으로 정해진다.
    // 같은 키의 자세(유닛 기준 로컬 부품 목록)는 한 번만 계산해 모든 유닛이 함께 쓰고, 매 프레임에는 위치·방향(root)만 곱한다.
    private const int PhaseSteps = 32;    // 걸음 한 주기를 나누는 단계
    private const int SwingSteps = 2;     // 걷기 흔들림 0~1 (멈춤·반·완전)
    private const int AttackSteps = 8;    // 공격 동작 0~1
    private const int DrawSteps = 8;      // 활 시위 당김 0~1
    private const int MaxCachedPoses = 20000;   // 넘으면 비운다 (자세 하나 약 1.6KB → 최대 약 32MB)

    private sealed class Pose
    {
        public PartMesh[] Kinds = new PartMesh[24];
        public Color[] Colors = new Color[24];
        public float[] Locals = new float[24 * 12];   // 부품마다 행 우선 3x4
        public int Count;
    }

    private static readonly Dictionary<(UnitStats, Color), Dictionary<int, Pose>> PoseCache = new();
    private static int _cachedPoses;
    private readonly Dictionary<int, Pose> _poses;
    private Pose? _pose;      // 지금 자세 (공유 객체, 고치지 않는다)
    private Pose _building = null!;
    private static readonly float[] RootRows = new float[12];   // 그리기는 메인 스레드 하나에서만

    // 자세 계산 입력 (단계로 끊은 값)
    private float _pPhase, _pSwing, _pAttackT, _pDrawn;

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
        }
        _height = Mathf.MoveToward(_height, _terrain.HeightAt(Unit.Position), dt * 6f);
        // Slerp 를 반복하면 오차가 쌓이므로 앞뒤로 정규화한다
        _rotation = _rotation.Normalized().Slerp(FacingRotation(), 1f - Mathf.Exp(-14f * dt)).Normalized();
        _swingAmount = Mathf.MoveToward(_swingAmount, Unit.IsMoving ? 1f : 0f, dt * 6f);
    }

    /// <summary>
    /// 현재 자세의 부품들을 sink 에 넣는다 (화면 안일 때만 호출).
    /// repose 가 false 면 지난번에 계산한 자세를 그대로 쓰고 위치·방향만 새로 맞춘다.
    /// </summary>
    public void Emit(PartSink sink)
    {
        if (_pose is null) RebuildPose();
        var pose = _pose!;

        var basis = new Basis(_rotation);
        if (IsDying)
        {
            // 옆으로 쓰러진다
            float fall = Mathf.Min(1f, _deathTime / DeathFallTime);
            basis = new Basis(FacingRotation()) * new Basis(Vector3.Back, fall * Mathf.Pi / 2f);
        }
        var root = new Transform3D(basis * Basis.FromScale(Vector3.One * VisualScale), WorldPosition);

        if (Selected && !IsDying)
            sink.Add(PartMesh.Ring, root * new Transform3D(Basis.FromScale(Vector3.One * (Unit.Stats.Radius / (0.45f * VisualScale))), new Vector3(0, 0.03f, 0)), RingColor);

        PartSink.ToRows(root, RootRows, 0);
        for (int i = 0; i < pose.Count; i++)
            sink.AddProduct(pose.Kinds[i], RootRows, pose.Locals, i * 12, pose.Colors[i]);
    }

    /// <summary>
    /// 지금 동작 상태에 맞는 자세를 고른다. 동작 값을 단계로 끊은 키로 공유 캐시를 찾고, 없을 때만 새로 계산한다.
    /// </summary>
    public void RebuildPose()
    {
        var stats = Unit.Stats;
        bool bow = stats.Weapon is WeaponKind.Bow or WeaponKind.Longbow;
        bool crossbow = stats.Weapon == WeaponKind.Crossbow;

        int swingQ = Mathf.RoundToInt(Mathf.Clamp(_swingAmount, 0f, 1f) * SwingSteps);
        int phaseQ = 0;
        if (swingQ > 0)   // 흔들림이 없으면 걸음 단계는 자세에 영향이 없다
        {
            float cycle = Unit.DistanceTravelled / (stats.Mounted ? HorseStrideLength : StrideLength);
            phaseQ = (int)((cycle - Mathf.Floor(cycle)) * PhaseSteps) % PhaseSteps;
        }
        int attackQ = 0;
        if (!bow && !crossbow && Unit.TimeSinceAttack < AttackAnimTime)
            attackQ = 1 + Math.Min(AttackSteps - 1, (int)(Unit.TimeSinceAttack / AttackAnimTime * AttackSteps));
        if (attackQ > 0) phaseQ = swingQ = 0;   // 근접 공격 동작 중에는 걸음을 멈춘 자세로 (경우의 수 줄이기)
        int drawQ = bow ? Mathf.RoundToInt(Mathf.Clamp(Unit.TimeSinceAttack / (stats.AttackCooldown * 0.8f), 0f, 1f) * DrawSteps) : 0;

        int key = phaseQ | swingQ << 6 | attackQ << 10 | drawQ << 14;
        if (_poses.TryGetValue(key, out var cached))
        {
            _pose = cached;
            return;
        }

        if (_cachedPoses >= MaxCachedPoses)
        {
            foreach (var set in PoseCache.Values) set.Clear();
            _cachedPoses = 0;
        }

        _pPhase = (float)phaseQ / PhaseSteps * Mathf.Tau;
        _pSwing = (float)swingQ / SwingSteps;
        _pAttackT = attackQ == 0 ? 1f : (attackQ - 0.5f) / AttackSteps;
        _pDrawn = (float)drawQ / DrawSteps;
        _building = new Pose();
        EmitBody();
        _poses[key] = _building;
        _cachedPoses++;
        _pose = _building;
    }

    /// <summary>바라보는 방향 회전 (-Z 가 Facing 을 향하도록 Y축 회전). LookingAt 보다 싸다.</summary>
    private Quaternion FacingRotation()
    {
        var f = Unit.Facing;
        if (f.LengthSquared() < 1e-8f) return Quaternion.Identity;
        return new Quaternion(Vector3.Up, Mathf.Atan2(-f.X, -f.Y));
    }

    private void EmitBody()
    {
        var stats = Unit.Stats;
        float phase = _pPhase;
        float swing = Mathf.Sin(phase) * 0.55f * _pSwing;
        float attackT = _pAttackT;
        float attack = attackT < 1f ? Mathf.Sin(attackT * Mathf.Pi) : 0f;

        Vector3 hip, shoulder;
        if (stats.Mounted)
        {
            float horsePhase = _pPhase;
            float bob = Mathf.Abs(Mathf.Sin(horsePhase)) * 0.06f * _pSwing;
            EmitHorse(horsePhase);
            hip = new Vector3(0, 1.5f + bob, 0.1f);
            shoulder = hip + new Vector3(0, 0.5f, 0);
            EmitRiderLegs(hip);
            swing = 0;   // 말 위에서는 팔을 흔들지 않는다
        }
        else
        {
            hip = new Vector3(0, 0.95f, 0);
            shoulder = new Vector3(0, 1.45f, 0);
            EmitWalkingLegs(hip, phase);
        }

        var neckTop = shoulder + new Vector3(0, 0.09f, 0);
        Bone(hip, neckTop, _team);
        Add(PartMesh.Head, new Transform3D(Basis.Identity, neckTop + new Vector3(0, HeadRadius, 0)), _team);

        if (stats.Armor == ArmorType.Heavy)
            Box((hip + shoulder) / 2f + new Vector3(0, 0.03f, 0), Basis.Identity, new Vector3(0.36f, 0.5f, 0.24f), _armorColor);

        switch (stats.Weapon)
        {
            case WeaponKind.Sword:
            case WeaponKind.Dagger:
            case WeaponKind.Hammer:
                PoseOneHanded(shoulder, swing, attack);
                break;
            case WeaponKind.Spear:
                PoseSpear(shoulder, attack);
                break;
            case WeaponKind.Bow:
            case WeaponKind.Longbow:
                PoseBow(shoulder);
                break;
            case WeaponKind.Crossbow:
                PoseCrossbow(shoulder);
                break;
        }
    }

    private void EmitWalkingLegs(Vector3 hip, float phase)
    {
        float swing = Mathf.Sin(phase) * 0.55f * _pSwing;
        float kneeL = 0.5f * _pSwing * Mathf.Max(0f, -Mathf.Sin(phase));
        float kneeR = 0.5f * _pSwing * Mathf.Max(0f, Mathf.Sin(phase));

        var kneeLPos = Limb(hip, swing, ThighLength, -0.08f);
        var footLPos = Limb(kneeLPos, swing - kneeL, ShinLength, -0.04f);
        var kneeRPos = Limb(hip, -swing, ThighLength, 0.08f);
        var footRPos = Limb(kneeRPos, -swing - kneeR, ShinLength, 0.04f);
        Bone(hip, kneeLPos, _team);
        Bone(kneeLPos, footLPos, _team);
        Bone(hip, kneeRPos, _team);
        Bone(kneeRPos, footRPos, _team);
    }

    private void EmitRiderLegs(Vector3 hip)
    {
        var kneeL = hip + new Vector3(-0.3f, -0.25f, -0.2f);
        var kneeR = hip + new Vector3(0.3f, -0.25f, -0.2f);
        Bone(hip, kneeL, _team);
        Bone(kneeL, kneeL + new Vector3(-0.02f, -0.45f, 0.12f), _team);
        Bone(hip, kneeR, _team);
        Bone(kneeR, kneeR + new Vector3(0.02f, -0.45f, 0.12f), _team);
    }

    private void EmitHorse(float phase)
    {
        float swing = Mathf.Sin(phase) * 0.5f * _pSwing;
        const float legLength = 1.25f;

        Bone(new Vector3(0, 1.3f, 0.65f), new Vector3(0, 1.35f, -0.6f), HorseColor, 2.2f);
        Bone(new Vector3(0, 1.35f, -0.6f), new Vector3(0, 1.9f, -0.95f), HorseColor, 1.6f);
        Bone(new Vector3(0, 1.9f, -0.95f), new Vector3(0, 1.65f, -1.35f), HorseColor, 1.4f);
        Bone(new Vector3(0, 1.3f, 0.65f), new Vector3(0, 0.85f, 0.95f), HorseColor);

        var frontL = new Vector3(-0.15f, 1.25f, -0.5f);
        var frontR = new Vector3(0.15f, 1.25f, -0.5f);
        var backL = new Vector3(-0.15f, 1.25f, 0.55f);
        var backR = new Vector3(0.15f, 1.25f, 0.55f);
        Bone(frontL, Limb(frontL, swing, legLength, 0), HorseColor, 1.3f);
        Bone(frontR, Limb(frontR, -swing, legLength, 0), HorseColor, 1.3f);
        Bone(backL, Limb(backL, -swing, legLength, 0), HorseColor, 1.3f);
        Bone(backR, Limb(backR, swing, legLength, 0), HorseColor, 1.3f);
    }

    /// <summary>검·단검·망치: 오른손으로 내려치기, 왼손은 방패 또는 자연스럽게.</summary>
    private void PoseOneHanded(Vector3 shoulder, float swing, float attack)
    {
        var stats = Unit.Stats;

        float upper = 0.25f + swing * 0.6f + attack * 1.2f;
        var elbowR = Limb(shoulder, upper, UpperArmLength, 0.18f);
        var handR = Limb(elbowR, upper + 0.8f - attack * 0.3f, ForearmLength, 0.03f);
        Bone(shoulder, elbowR, _team);
        Bone(elbowR, handR, _team);

        float pitch = 0.6f - attack * 1.5f;
        var dir = new Vector3(0, Mathf.Sin(pitch), -Mathf.Cos(pitch));
        var look = Basis.LookingAt(dir, Vector3.Up);

        switch (stats.Weapon)
        {
            case WeaponKind.Sword:
                Box(handR + dir * 0.45f, look, new Vector3(0.05f, 0.03f, 0.9f), Steel);
                break;
            case WeaponKind.Dagger:
                Box(handR + dir * 0.18f, look, new Vector3(0.04f, 0.03f, 0.35f), Steel);
                break;
            case WeaponKind.Hammer:
                Box(handR + dir * 0.45f, look, new Vector3(0.04f, 0.04f, 1.0f), Wood);
                Box(handR + dir * 0.92f, look, new Vector3(0.28f, 0.16f, 0.16f), Steel);
                break;
        }

        Vector3 elbowL, handL;
        if (stats.HasShield)
        {
            elbowL = Limb(shoulder, 0.35f, UpperArmLength, -0.18f);
            handL = Limb(elbowL, 1.45f, ForearmLength, -0.04f);
            Add(PartMesh.Shield, new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), handL + new Vector3(-0.04f, 0, -0.05f)), _shieldColor);
        }
        else
        {
            elbowL = Limb(shoulder, 0.15f - swing * 0.6f, UpperArmLength, -0.16f);
            handL = Limb(elbowL, 0.4f - swing * 0.6f, ForearmLength, -0.03f);
        }
        Bone(shoulder, elbowL, _team);
        Bone(elbowL, handL, _team);
    }

    /// <summary>창: 두 손으로 앞으로 겨누고 찌른다.</summary>
    private void PoseSpear(Vector3 shoulder, float attack)
    {
        var elbowR = Limb(shoulder, 0.6f + attack * 0.5f, UpperArmLength, 0.16f);
        var handR = Limb(elbowR, 1.4f - attack * 0.3f, ForearmLength, -0.05f);
        var elbowL = Limb(shoulder, 0.9f + attack * 0.5f, UpperArmLength, -0.16f);
        var handL = Limb(elbowL, 1.5f, ForearmLength, 0.06f);
        Bone(shoulder, elbowR, _team);
        Bone(elbowR, handR, _team);
        Bone(shoulder, elbowL, _team);
        Bone(elbowL, handL, _team);

        var dir = new Vector3(0, Mathf.Sin(0.1f), -Mathf.Cos(0.1f));
        var look = Basis.LookingAt(dir, Vector3.Up);
        const float length = 2.4f;
        Box(handR + dir * (length / 2f - 0.6f), look, new Vector3(0.04f, 0.04f, length), Wood);
        Box(handR + dir * (length - 0.55f), look, new Vector3(0.07f, 0.03f, 0.22f), Steel);
    }

    /// <summary>활: 왼손으로 활을 앞으로 들고, 오른손은 공격 주기에 맞춰 시위를 당긴다.</summary>
    private void PoseBow(Vector3 shoulder)
    {
        var stats = Unit.Stats;
        float bowLength = stats.Weapon == WeaponKind.Longbow ? 1.8f : stats.Mounted ? 1.0f : 1.2f;

        var elbowL = Limb(shoulder, 1.45f, UpperArmLength, -0.12f);
        var handL = Limb(elbowL, 1.55f, ForearmLength, 0.02f);
        Bone(shoulder, elbowL, _team);
        Bone(elbowL, handL, _team);

        float drawn = _pDrawn;
        var handR = new Vector3(0.06f, shoulder.Y + 0.05f, Mathf.Lerp(handL.Z + 0.1f, shoulder.Z - 0.05f, drawn));
        var elbowR = new Vector3(0.22f, shoulder.Y - 0.05f, handR.Z + 0.25f);
        Bone(shoulder, elbowR, _team);
        Bone(elbowR, handR, _team);

        var top = handL + new Vector3(0, bowLength / 2f, 0.15f);
        var bottom = handL + new Vector3(0, -bowLength / 2f, 0.15f);
        Bone(handL, top, Wood);
        Bone(handL, bottom, Wood);
        var nock = new Vector3(handL.X, handL.Y, Mathf.Max(handR.Z, top.Z));
        Bone(top, nock, BowString, 0.3f);
        Bone(nock, bottom, BowString, 0.3f);
    }

    /// <summary>석궁: 두 손으로 가슴 앞에 수평으로 겨눈다.</summary>
    private void PoseCrossbow(Vector3 shoulder)
    {
        var elbowL = Limb(shoulder, 1.1f, UpperArmLength, -0.14f);
        var handL = Limb(elbowL, 1.55f, ForearmLength, 0.1f);
        var elbowR = Limb(shoulder, 0.9f, UpperArmLength, 0.14f);
        var handR = Limb(elbowR, 1.45f, ForearmLength, -0.08f);
        Bone(shoulder, elbowL, _team);
        Bone(elbowL, handL, _team);
        Bone(shoulder, elbowR, _team);
        Bone(elbowR, handR, _team);

        var center = new Vector3(0, handR.Y, handR.Z - 0.3f);
        Box(center, Basis.Identity, new Vector3(0.07f, 0.07f, 0.8f), Wood);
        Box(center + new Vector3(0, 0, -0.35f), Basis.Identity, new Vector3(0.7f, 0.04f, 0.05f), Wood);
    }

    /// <summary>from 에서 아래로 뻗은 마디의 끝점. angle 이 양수면 앞(-Z)으로 들린다. sideX 는 좌우 벌어짐.</summary>
    private static Vector3 Limb(Vector3 from, float angle, float length, float sideX)
        => from + new Vector3(sideX, -Mathf.Cos(angle) * length, -Mathf.Sin(angle) * length);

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
