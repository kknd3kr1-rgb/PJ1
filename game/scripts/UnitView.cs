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

    // 자세 캐시: 유닛 기준(로컬) 부품 목록. 몇 프레임에 한 번만 다시 계산하고, 매 프레임에는 위치·방향(root)만 곱한다.
    private PartMesh[] _kinds = new PartMesh[24];
    private Color[] _colors = new Color[24];
    private float[] _locals = new float[24 * 12];   // 부품마다 행 우선 3x4
    private int _partCount = -1;   // -1 = 아직 계산 안 함
    private static readonly float[] RootRows = new float[12];   // 그리기는 메인 스레드 하나에서만

    public UnitView(Unit unit, Color teamColor, TerrainView terrain)
    {
        Unit = unit;
        _terrain = terrain;
        _team = teamColor;
        _shieldColor = teamColor.Lightened(0.35f);
        _armorColor = teamColor.Darkened(0.35f);
        _height = terrain.HeightAt(unit.Position);
        _rotation = FacingRotation();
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
    public void Emit(PartSink sink, bool repose)
    {
        if (repose || _partCount < 0) RebuildPose();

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
        for (int i = 0; i < _partCount; i++)
            sink.AddProduct(_kinds[i], RootRows, _locals, i * 12, _colors[i]);
    }

    /// <summary>걷기·공격 자세를 다시 계산해 로컬 부품 목록을 채운다.</summary>
    private void RebuildPose()
    {
        _partCount = 0;
        EmitBody();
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
        float phase = Unit.DistanceTravelled / StrideLength * Mathf.Tau;
        float swing = Mathf.Sin(phase) * 0.55f * _swingAmount;
        float attackT = Unit.TimeSinceAttack / AttackAnimTime;
        float attack = attackT < 1f ? Mathf.Sin(attackT * Mathf.Pi) : 0f;

        Vector3 hip, shoulder;
        if (stats.Mounted)
        {
            float horsePhase = Unit.DistanceTravelled / HorseStrideLength * Mathf.Tau;
            float bob = Mathf.Abs(Mathf.Sin(horsePhase)) * 0.06f * _swingAmount;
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
        float swing = Mathf.Sin(phase) * 0.55f * _swingAmount;
        float kneeL = 0.5f * _swingAmount * Mathf.Max(0f, -Mathf.Sin(phase));
        float kneeR = 0.5f * _swingAmount * Mathf.Max(0f, Mathf.Sin(phase));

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
        float swing = Mathf.Sin(phase) * 0.5f * _swingAmount;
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

        float drawn = Mathf.Clamp(Unit.TimeSinceAttack / (stats.AttackCooldown * 0.8f), 0f, 1f);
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
        if (_partCount == _kinds.Length)
        {
            Array.Resize(ref _kinds, _kinds.Length * 2);
            Array.Resize(ref _colors, _colors.Length * 2);
            Array.Resize(ref _locals, _locals.Length * 2);
        }
        _kinds[_partCount] = kind;
        _colors[_partCount] = color;
        PartSink.ToRows(local, _locals, _partCount * 12);
        _partCount++;
    }
}
