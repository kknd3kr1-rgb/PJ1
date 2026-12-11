using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 유닛 하나의 화면 표현. 사람 뼈대(와 말)는 가는 선(원기둥)으로만 그리고,
/// 무기·방패·중갑만 별도 형태로 붙인다. 로컬 좌표에서 앞쪽은 -Z.
/// </summary>
public partial class UnitView : Node3D
{
    private const float HeadRadius = 0.14f;
    private const float ThighLength = 0.48f;
    private const float ShinLength = 0.47f;
    private const float UpperArmLength = 0.32f;
    private const float ForearmLength = 0.30f;
    private const float StrideLength = 1.6f;       // 사람 걷기 한 주기 거리
    private const float HorseStrideLength = 2.8f;  // 말 한 주기 거리
    private const float AttackAnimTime = 0.35f;
    private const float DeathFallTime = 0.5f;
    private const float DeathRemoveTime = 3f;

    private static readonly CylinderMesh BoneMesh = new()
    {
        TopRadius = 0.035f, BottomRadius = 0.035f, Height = 1f, RadialSegments = 6, Rings = 1,
    };
    private static readonly SphereMesh HeadMesh = new()
    {
        Radius = HeadRadius, Height = HeadRadius * 2, RadialSegments = 12, Rings = 6,
    };
    private static readonly BoxMesh UnitBox = new() { Size = Vector3.One };
    private static readonly CylinderMesh ShieldMesh = new()
    {
        TopRadius = 0.28f, BottomRadius = 0.28f, Height = 0.04f, RadialSegments = 16, Rings = 1,
    };
    private static readonly TorusMesh RingMesh = new()
    {
        InnerRadius = 0.55f, OuterRadius = 0.62f, Rings = 24, RingSegments = 4,
    };
    private static readonly StandardMaterial3D SteelMaterial = Flat(new Color(0.8f, 0.8f, 0.84f));
    private static readonly StandardMaterial3D WoodMaterial = Flat(new Color(0.45f, 0.3f, 0.17f));
    private static readonly StandardMaterial3D StringMaterial = Flat(new Color(0.9f, 0.88f, 0.8f));
    private static readonly StandardMaterial3D HorseMaterial = Flat(new Color(0.3f, 0.22f, 0.15f));
    private static readonly StandardMaterial3D RingMaterial = Flat(new Color(0.3f, 1f, 0.35f));

    private Unit _unit = null!;
    private TerrainView _terrain = null!;

    // 사람 뼈대
    private MeshInstance3D _torso = null!, _head = null!;
    private MeshInstance3D _thighL = null!, _shinL = null!, _thighR = null!, _shinR = null!;
    private MeshInstance3D _upperArmL = null!, _forearmL = null!, _upperArmR = null!, _forearmR = null!;

    // 말 뼈대 (기병만)
    private MeshInstance3D? _horseBody, _horseNeck, _horseHead, _horseTail;
    private MeshInstance3D? _legFL, _legFR, _legBL, _legBR;

    // 장비
    private MeshInstance3D _weaponA = null!;   // 칼날·자루·활 위쪽·석궁 몸체
    private MeshInstance3D? _weaponB;          // 망치 머리·활 아래쪽·석궁 활대
    private MeshInstance3D? _stringA, _stringB; // 활시위
    private MeshInstance3D? _shield, _armor;
    private MeshInstance3D _ring = null!;

    private float _swingAmount;   // 0 = 정지 자세, 1 = 걷기 자세
    private float _height;
    private float _deathTime = -1f;

    public Unit Unit => _unit;

    public bool IsDying => _deathTime >= 0;

    public bool Selected
    {
        get => _ring.Visible;
        set => _ring.Visible = value && !IsDying;
    }

    /// <summary>체력바·클릭 판정에 쓰는 머리 위 지점 (전역 좌표).</summary>
    public Vector3 TopPosition => GlobalPosition + Vector3.Up * (_unit.Stats.Mounted ? 2.5f : 1.9f);

    /// <summary>클릭 판정용 몸통 중심 (전역 좌표).</summary>
    public Vector3 BodyPosition => GlobalPosition + Vector3.Up * (_unit.Stats.Mounted ? 1.5f : 1.0f);

    /// <summary>생성 직후 호출. 뼈대·장비 메시를 만든다.</summary>
    public void Init(Unit unit, Color teamColor, TerrainView terrain)
    {
        _unit = unit;
        _terrain = terrain;
        var stats = unit.Stats;
        var bone = Flat(teamColor);

        _torso = AddPart(BoneMesh, bone);
        _head = AddPart(HeadMesh, bone);
        _thighL = AddPart(BoneMesh, bone);
        _shinL = AddPart(BoneMesh, bone);
        _thighR = AddPart(BoneMesh, bone);
        _shinR = AddPart(BoneMesh, bone);
        _upperArmL = AddPart(BoneMesh, bone);
        _forearmL = AddPart(BoneMesh, bone);
        _upperArmR = AddPart(BoneMesh, bone);
        _forearmR = AddPart(BoneMesh, bone);

        if (stats.Mounted)
        {
            _horseBody = AddPart(BoneMesh, HorseMaterial);
            _horseNeck = AddPart(BoneMesh, HorseMaterial);
            _horseHead = AddPart(BoneMesh, HorseMaterial);
            _horseTail = AddPart(BoneMesh, HorseMaterial);
            _legFL = AddPart(BoneMesh, HorseMaterial);
            _legFR = AddPart(BoneMesh, HorseMaterial);
            _legBL = AddPart(BoneMesh, HorseMaterial);
            _legBR = AddPart(BoneMesh, HorseMaterial);
        }

        switch (stats.Weapon)
        {
            case WeaponKind.Sword:
            case WeaponKind.Dagger:
                _weaponA = AddPart(UnitBox, SteelMaterial);
                break;
            case WeaponKind.Hammer:
                _weaponA = AddPart(UnitBox, WoodMaterial);
                _weaponB = AddPart(UnitBox, SteelMaterial);
                break;
            case WeaponKind.Spear:
                _weaponA = AddPart(UnitBox, WoodMaterial);
                _weaponB = AddPart(UnitBox, SteelMaterial);
                break;
            case WeaponKind.Bow:
            case WeaponKind.Longbow:
                _weaponA = AddPart(BoneMesh, WoodMaterial);
                _weaponB = AddPart(BoneMesh, WoodMaterial);
                _stringA = AddPart(BoneMesh, StringMaterial);
                _stringB = AddPart(BoneMesh, StringMaterial);
                break;
            case WeaponKind.Crossbow:
                _weaponA = AddPart(UnitBox, WoodMaterial);
                _weaponB = AddPart(UnitBox, WoodMaterial);
                break;
        }

        if (stats.HasShield) _shield = AddPart(ShieldMesh, Flat(teamColor.Lightened(0.35f)));
        if (stats.Armor == ArmorType.Heavy) _armor = AddPart(UnitBox, Flat(teamColor.Darkened(0.35f)));

        _ring = AddPart(RingMesh, RingMaterial);
        _ring.Position = new Vector3(0, 0.03f, 0);
        _ring.Scale = Vector3.One * (stats.Radius / 0.45f);
        _ring.Visible = false;

        _height = _terrain.HeightAt(unit.Position);
        Position = Conv.ToGodot(unit.Position, _height);
        Basis = FacingBasis();
        UpdatePose();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        if (_unit.IsDead)
        {
            UpdateDeath(dt);
            return;
        }

        _height = Mathf.MoveToward(_height, _terrain.HeightAt(_unit.Position), dt * 6f);
        Position = Conv.ToGodot(_unit.Position, _height);

        // 바라보는 방향으로 부드럽게 회전
        var current = Basis.GetRotationQuaternion();
        var target = FacingBasis().GetRotationQuaternion();
        Basis = new Basis(current.Slerp(target, 1f - Mathf.Exp(-14f * dt)));

        _swingAmount = Mathf.MoveToward(_swingAmount, _unit.IsMoving ? 1f : 0f, dt * 6f);
        UpdatePose();
    }

    private void UpdateDeath(float dt)
    {
        if (_deathTime < 0)
        {
            _deathTime = 0;
            _ring.Visible = false;
        }
        _deathTime += dt;

        // 옆으로 쓰러진다
        float fall = Mathf.Min(1f, _deathTime / DeathFallTime);
        Basis = FacingBasis() * new Basis(Vector3.Back, fall * Mathf.Pi / 2f);
        if (_deathTime >= DeathRemoveTime) QueueFree();
    }

    private Basis FacingBasis()
    {
        var f = _unit.Facing;
        return Basis.LookingAt(new Vector3(f.X, 0, f.Y), Vector3.Up);
    }

    private void UpdatePose()
    {
        var stats = _unit.Stats;
        float phase = _unit.DistanceTravelled / StrideLength * Mathf.Tau;
        float swing = Mathf.Sin(phase) * 0.55f * _swingAmount;
        float attackT = _unit.TimeSinceAttack / AttackAnimTime;
        float attack = attackT < 1f ? Mathf.Sin(attackT * Mathf.Pi) : 0f;

        Vector3 hip, shoulder;
        if (stats.Mounted)
        {
            float horsePhase = _unit.DistanceTravelled / HorseStrideLength * Mathf.Tau;
            float bob = Mathf.Abs(Mathf.Sin(horsePhase)) * 0.06f * _swingAmount;
            UpdateHorse(horsePhase);
            hip = new Vector3(0, 1.5f + bob, 0.1f);
            shoulder = hip + new Vector3(0, 0.5f, 0);
            UpdateRiderLegs(hip);
            swing = 0;   // 말 위에서는 팔을 흔들지 않는다
        }
        else
        {
            hip = new Vector3(0, 0.95f, 0);
            shoulder = new Vector3(0, 1.45f, 0);
            UpdateWalkingLegs(hip, phase);
        }

        var neckTop = shoulder + new Vector3(0, 0.09f, 0);
        PlaceBone(_torso, hip, neckTop);
        _head.Position = neckTop + new Vector3(0, HeadRadius, 0);

        if (_armor is not null)
            _armor.Transform = new Transform3D(Basis.FromScale(new Vector3(0.36f, 0.5f, 0.24f)), (hip + shoulder) / 2f + new Vector3(0, 0.03f, 0));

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

    private void UpdateWalkingLegs(Vector3 hip, float phase)
    {
        float swing = Mathf.Sin(phase) * 0.55f * _swingAmount;
        float kneeL = 0.5f * _swingAmount * Mathf.Max(0f, -Mathf.Sin(phase));
        float kneeR = 0.5f * _swingAmount * Mathf.Max(0f, Mathf.Sin(phase));

        var kneeLPos = Limb(hip, swing, ThighLength, -0.08f);
        var footLPos = Limb(kneeLPos, swing - kneeL, ShinLength, -0.04f);
        var kneeRPos = Limb(hip, -swing, ThighLength, 0.08f);
        var footRPos = Limb(kneeRPos, -swing - kneeR, ShinLength, 0.04f);
        PlaceBone(_thighL, hip, kneeLPos);
        PlaceBone(_shinL, kneeLPos, footLPos);
        PlaceBone(_thighR, hip, kneeRPos);
        PlaceBone(_shinR, kneeRPos, footRPos);
    }

    private void UpdateRiderLegs(Vector3 hip)
    {
        var kneeL = hip + new Vector3(-0.3f, -0.25f, -0.2f);
        var footL = kneeL + new Vector3(-0.02f, -0.45f, 0.12f);
        var kneeR = hip + new Vector3(0.3f, -0.25f, -0.2f);
        var footR = kneeR + new Vector3(0.02f, -0.45f, 0.12f);
        PlaceBone(_thighL, hip, kneeL);
        PlaceBone(_shinL, kneeL, footL);
        PlaceBone(_thighR, hip, kneeR);
        PlaceBone(_shinR, kneeR, footR);
    }

    private void UpdateHorse(float phase)
    {
        float swing = Mathf.Sin(phase) * 0.5f * _swingAmount;
        const float legLength = 1.25f;

        PlaceBone(_horseBody!, new Vector3(0, 1.3f, 0.65f), new Vector3(0, 1.35f, -0.6f), 2.2f);
        PlaceBone(_horseNeck!, new Vector3(0, 1.35f, -0.6f), new Vector3(0, 1.9f, -0.95f), 1.6f);
        PlaceBone(_horseHead!, new Vector3(0, 1.9f, -0.95f), new Vector3(0, 1.65f, -1.35f), 1.4f);
        PlaceBone(_horseTail!, new Vector3(0, 1.3f, 0.65f), new Vector3(0, 0.85f, 0.95f));

        var frontL = new Vector3(-0.15f, 1.25f, -0.5f);
        var frontR = new Vector3(0.15f, 1.25f, -0.5f);
        var backL = new Vector3(-0.15f, 1.25f, 0.55f);
        var backR = new Vector3(0.15f, 1.25f, 0.55f);
        PlaceBone(_legFL!, frontL, Limb(frontL, swing, legLength, 0), 1.3f);
        PlaceBone(_legFR!, frontR, Limb(frontR, -swing, legLength, 0), 1.3f);
        PlaceBone(_legBL!, backL, Limb(backL, -swing, legLength, 0), 1.3f);
        PlaceBone(_legBR!, backR, Limb(backR, swing, legLength, 0), 1.3f);
    }

    /// <summary>검·단검·망치: 오른손으로 내려치기, 왼손은 방패 또는 자연스럽게.</summary>
    private void PoseOneHanded(Vector3 shoulder, float swing, float attack)
    {
        var stats = _unit.Stats;

        float upper = 0.25f + swing * 0.6f + attack * 1.2f;
        var elbowR = Limb(shoulder, upper, UpperArmLength, 0.18f);
        var handR = Limb(elbowR, upper + 0.8f - attack * 0.3f, ForearmLength, 0.03f);
        PlaceBone(_upperArmR, shoulder, elbowR);
        PlaceBone(_forearmR, elbowR, handR);

        float pitch = 0.6f - attack * 1.5f;
        var dir = new Vector3(0, Mathf.Sin(pitch), -Mathf.Cos(pitch));
        var look = Basis.LookingAt(dir, Vector3.Up);

        switch (stats.Weapon)
        {
            case WeaponKind.Sword:
                PlaceBox(_weaponA, handR + dir * 0.45f, look, new Vector3(0.05f, 0.03f, 0.9f));
                break;
            case WeaponKind.Dagger:
                PlaceBox(_weaponA, handR + dir * 0.18f, look, new Vector3(0.04f, 0.03f, 0.35f));
                break;
            case WeaponKind.Hammer:
                PlaceBox(_weaponA, handR + dir * 0.45f, look, new Vector3(0.04f, 0.04f, 1.0f));
                PlaceBox(_weaponB!, handR + dir * 0.92f, look, new Vector3(0.28f, 0.16f, 0.16f));
                break;
        }

        Vector3 elbowL, handL;
        if (_shield is not null)
        {
            elbowL = Limb(shoulder, 0.35f, UpperArmLength, -0.18f);
            handL = Limb(elbowL, 1.45f, ForearmLength, -0.04f);
            _shield.Transform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), handL + new Vector3(-0.04f, 0, -0.05f));
        }
        else
        {
            elbowL = Limb(shoulder, 0.15f - swing * 0.6f, UpperArmLength, -0.16f);
            handL = Limb(elbowL, 0.4f - swing * 0.6f, ForearmLength, -0.03f);
        }
        PlaceBone(_upperArmL, shoulder, elbowL);
        PlaceBone(_forearmL, elbowL, handL);
    }

    /// <summary>창: 두 손으로 앞으로 겨누고 찌른다.</summary>
    private void PoseSpear(Vector3 shoulder, float attack)
    {
        var elbowR = Limb(shoulder, 0.6f + attack * 0.5f, UpperArmLength, 0.16f);
        var handR = Limb(elbowR, 1.4f - attack * 0.3f, ForearmLength, -0.05f);
        var elbowL = Limb(shoulder, 0.9f + attack * 0.5f, UpperArmLength, -0.16f);
        var handL = Limb(elbowL, 1.5f, ForearmLength, 0.06f);
        PlaceBone(_upperArmR, shoulder, elbowR);
        PlaceBone(_forearmR, elbowR, handR);
        PlaceBone(_upperArmL, shoulder, elbowL);
        PlaceBone(_forearmL, elbowL, handL);

        var dir = new Vector3(0, Mathf.Sin(0.1f), -Mathf.Cos(0.1f));
        var look = Basis.LookingAt(dir, Vector3.Up);
        const float length = 2.4f;
        PlaceBox(_weaponA, handR + dir * (length / 2f - 0.6f), look, new Vector3(0.04f, 0.04f, length));
        PlaceBox(_weaponB!, handR + dir * (length - 0.55f), look, new Vector3(0.07f, 0.03f, 0.22f));
    }

    /// <summary>활: 왼손으로 활을 앞으로 들고, 오른손은 공격 주기에 맞춰 시위를 당긴다.</summary>
    private void PoseBow(Vector3 shoulder)
    {
        var stats = _unit.Stats;
        float bowLength = stats.Weapon == WeaponKind.Longbow ? 1.8f : stats.Mounted ? 1.0f : 1.2f;

        var elbowL = Limb(shoulder, 1.45f, UpperArmLength, -0.12f);
        var handL = Limb(elbowL, 1.55f, ForearmLength, 0.02f);
        PlaceBone(_upperArmL, shoulder, elbowL);
        PlaceBone(_forearmL, elbowL, handL);

        // 쏜 직후 손이 활 쪽에 있다가 점점 뒤로 당겨진다
        float drawn = Mathf.Clamp(_unit.TimeSinceAttack / (stats.AttackCooldown * 0.8f), 0f, 1f);
        var handR = new Vector3(0.06f, shoulder.Y + 0.05f, Mathf.Lerp(handL.Z + 0.1f, shoulder.Z - 0.05f, drawn));
        var elbowR = new Vector3(0.22f, shoulder.Y - 0.05f, handR.Z + 0.25f);
        PlaceBone(_upperArmR, shoulder, elbowR);
        PlaceBone(_forearmR, elbowR, handR);

        var top = handL + new Vector3(0, bowLength / 2f, 0.15f);
        var bottom = handL + new Vector3(0, -bowLength / 2f, 0.15f);
        PlaceBone(_weaponA, handL, top);
        PlaceBone(_weaponB!, handL, bottom);
        var nock = new Vector3(handL.X, handL.Y, Mathf.Max(handR.Z, top.Z));
        PlaceBone(_stringA!, top, nock, 0.3f);
        PlaceBone(_stringB!, nock, bottom, 0.3f);
    }

    /// <summary>석궁: 두 손으로 가슴 앞에 수평으로 겨눈다.</summary>
    private void PoseCrossbow(Vector3 shoulder)
    {
        var elbowL = Limb(shoulder, 1.1f, UpperArmLength, -0.14f);
        var handL = Limb(elbowL, 1.55f, ForearmLength, 0.1f);
        var elbowR = Limb(shoulder, 0.9f, UpperArmLength, 0.14f);
        var handR = Limb(elbowR, 1.45f, ForearmLength, -0.08f);
        PlaceBone(_upperArmL, shoulder, elbowL);
        PlaceBone(_forearmL, elbowL, handL);
        PlaceBone(_upperArmR, shoulder, elbowR);
        PlaceBone(_forearmR, elbowR, handR);

        var center = new Vector3(0, handR.Y, handR.Z - 0.3f);
        PlaceBox(_weaponA, center, Basis.Identity, new Vector3(0.07f, 0.07f, 0.8f));
        PlaceBox(_weaponB!, center + new Vector3(0, 0, -0.35f), Basis.Identity, new Vector3(0.7f, 0.04f, 0.05f));
    }

    /// <summary>
    /// from 에서 아래로 뻗은 마디의 끝점. angle 이 양수면 앞(-Z)으로 들린다.
    /// sideX 는 좌우 벌어짐.
    /// </summary>
    private static Vector3 Limb(Vector3 from, float angle, float length, float sideX)
        => from + new Vector3(sideX, -Mathf.Cos(angle) * length, -Mathf.Sin(angle) * length);

    /// <summary>원기둥 하나를 두 점 사이에 선처럼 배치한다. thickness 는 기본 굵기 배율.</summary>
    private static void PlaceBone(MeshInstance3D bone, Vector3 a, Vector3 b, float thickness = 1f)
    {
        var dir = b - a;
        if (dir.Y < 0) dir = -dir;   // 위쪽을 향하게 맞춰 반대 방향 회전 특이점을 피한다
        float length = dir.Length();
        if (length < 1e-4f) return;

        var rotation = new Basis(new Quaternion(Vector3.Up, dir / length));
        bone.Transform = new Transform3D(rotation * Basis.FromScale(new Vector3(thickness, length, thickness)), (a + b) / 2f);
    }

    private static void PlaceBox(MeshInstance3D box, Vector3 center, Basis rotation, Vector3 size)
        => box.Transform = new Transform3D(rotation * Basis.FromScale(size), center);

    private MeshInstance3D AddPart(Mesh mesh, Material material)
    {
        var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(part);
        return part;
    }

    private static StandardMaterial3D Flat(Color color) => new()
    {
        AlbedoColor = color,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
}
