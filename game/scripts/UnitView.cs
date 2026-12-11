using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 유닛 하나의 화면 표현. 사람 뼈대는 가는 선(원기둥)으로만 그리고,
/// 무기(검)와 방패만 별도 형태로 붙인다. 로컬 좌표에서 앞쪽은 -Z.
/// </summary>
public partial class UnitView : Node3D
{
    // 뼈대 치수 (m)
    private const float HipY = 0.95f;
    private const float ShoulderY = 1.45f;
    private const float NeckTopY = 1.54f;
    private const float HeadRadius = 0.14f;
    private const float ThighLength = 0.48f;
    private const float ShinLength = 0.47f;
    private const float UpperArmLength = 0.32f;
    private const float ForearmLength = 0.30f;
    private const float StrideLength = 1.6f;   // 걷기 한 주기당 이동 거리
    private const float SwordLength = 0.9f;

    private static readonly CylinderMesh BoneMesh = new()
    {
        TopRadius = 0.035f, BottomRadius = 0.035f, Height = 1f, RadialSegments = 6, Rings = 1,
    };
    private static readonly SphereMesh HeadMesh = new()
    {
        Radius = HeadRadius, Height = HeadRadius * 2, RadialSegments = 12, Rings = 6,
    };
    private static readonly BoxMesh SwordMesh = new() { Size = new Vector3(0.04f, 0.04f, SwordLength) };
    private static readonly CylinderMesh ShieldMesh = new()
    {
        TopRadius = 0.28f, BottomRadius = 0.28f, Height = 0.04f, RadialSegments = 16, Rings = 1,
    };
    private static readonly TorusMesh RingMesh = new()
    {
        InnerRadius = 0.55f, OuterRadius = 0.62f, Rings = 24, RingSegments = 4,
    };
    private static readonly StandardMaterial3D SwordMaterial = Flat(new Color(0.78f, 0.78f, 0.82f));
    private static readonly StandardMaterial3D RingMaterial = Flat(new Color(0.3f, 1f, 0.35f));

    private Unit _unit = null!;
    private MeshInstance3D _torso = null!, _thighL = null!, _shinL = null!, _thighR = null!, _shinR = null!;
    private MeshInstance3D _upperArmL = null!, _forearmL = null!, _upperArmR = null!, _forearmR = null!;
    private MeshInstance3D _head = null!, _sword = null!, _shield = null!, _ring = null!;
    private float _swingAmount;   // 0 = 정지 자세, 1 = 걷기 자세 (부드럽게 전환)

    public Unit Unit => _unit;

    public bool Selected
    {
        get => _ring.Visible;
        set => _ring.Visible = value;
    }

    /// <summary>생성 직후 호출. 뼈대·장비 메시를 만든다.</summary>
    public void Init(Unit unit, Color teamColor)
    {
        _unit = unit;
        var boneMaterial = Flat(teamColor);
        var shieldMaterial = Flat(teamColor.Lightened(0.35f));

        _torso = AddPart(BoneMesh, boneMaterial);
        _thighL = AddPart(BoneMesh, boneMaterial);
        _shinL = AddPart(BoneMesh, boneMaterial);
        _thighR = AddPart(BoneMesh, boneMaterial);
        _shinR = AddPart(BoneMesh, boneMaterial);
        _upperArmL = AddPart(BoneMesh, boneMaterial);
        _forearmL = AddPart(BoneMesh, boneMaterial);
        _upperArmR = AddPart(BoneMesh, boneMaterial);
        _forearmR = AddPart(BoneMesh, boneMaterial);
        _head = AddPart(HeadMesh, boneMaterial);
        _sword = AddPart(SwordMesh, SwordMaterial);
        _shield = AddPart(ShieldMesh, shieldMaterial);
        _ring = AddPart(RingMesh, RingMaterial);
        _ring.Position = new Vector3(0, 0.02f, 0);
        _ring.Visible = false;

        Position = Conv.ToGodot(unit.Position);
        Basis = FacingBasis();
        UpdatePose();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        Position = Conv.ToGodot(_unit.Position);

        // 바라보는 방향으로 부드럽게 회전
        var current = Basis.GetRotationQuaternion();
        var target = FacingBasis().GetRotationQuaternion();
        Basis = new Basis(current.Slerp(target, 1f - Mathf.Exp(-14f * dt)));

        float swingTarget = _unit.IsMoving ? 1f : 0f;
        _swingAmount = Mathf.MoveToward(_swingAmount, swingTarget, dt * 6f);

        UpdatePose();
    }

    private Basis FacingBasis()
    {
        var f = _unit.Facing;
        return Basis.LookingAt(new Vector3(f.X, 0, f.Y), Vector3.Up);
    }

    private void UpdatePose()
    {
        float phase = _unit.DistanceTravelled / StrideLength * Mathf.Tau;
        float swing = Mathf.Sin(phase) * 0.55f * _swingAmount;
        // 다리를 뒤로 보낼 때 무릎을 살짝 굽힌다
        float kneeL = 0.5f * _swingAmount * Mathf.Max(0f, -Mathf.Sin(phase));
        float kneeR = 0.5f * _swingAmount * Mathf.Max(0f, Mathf.Sin(phase));

        var hip = new Vector3(0, HipY, 0);
        var shoulder = new Vector3(0, ShoulderY, 0);

        // 몸통과 머리
        PlaceBone(_torso, hip, new Vector3(0, NeckTopY, 0));
        _head.Position = new Vector3(0, NeckTopY + HeadRadius, 0);

        // 다리: 왼쪽은 +swing, 오른쪽은 -swing
        var kneeLPos = Limb(hip, swing, ThighLength, -0.08f);
        var footLPos = Limb(kneeLPos, swing - kneeL, ShinLength, -0.04f);
        var kneeRPos = Limb(hip, -swing, ThighLength, 0.08f);
        var footRPos = Limb(kneeRPos, -swing - kneeR, ShinLength, 0.04f);
        PlaceBone(_thighL, hip, kneeLPos);
        PlaceBone(_shinL, kneeLPos, footLPos);
        PlaceBone(_thighR, hip, kneeRPos);
        PlaceBone(_shinR, kneeRPos, footRPos);

        // 왼팔: 방패를 앞으로 든 고정 자세
        var elbowL = Limb(shoulder, 0.35f, UpperArmLength, -0.18f);
        var handL = Limb(elbowL, 1.45f, ForearmLength, -0.04f);
        PlaceBone(_upperArmL, shoulder, elbowL);
        PlaceBone(_forearmL, elbowL, handL);
        _shield.Transform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), handL + new Vector3(-0.04f, 0, -0.05f));

        // 오른팔: 검을 들고 걸음에 맞춰 흔든다 (오른다리와 반대 위상)
        float armSwing = 0.2f + swing * 0.6f;
        var elbowR = Limb(shoulder, armSwing, UpperArmLength, 0.18f);
        var handR = Limb(elbowR, armSwing + 0.9f, ForearmLength, 0.03f);
        PlaceBone(_upperArmR, shoulder, elbowR);
        PlaceBone(_forearmR, elbowR, handR);
        var swordDir = new Vector3(0, Mathf.Sin(0.5f + swing * 0.3f), -Mathf.Cos(0.5f + swing * 0.3f));
        _sword.Transform = new Transform3D(Basis.LookingAt(swordDir, Vector3.Up), handR + swordDir * (SwordLength / 2f));
    }

    /// <summary>
    /// from 에서 아래로 뻗은 마디의 끝점. angle 이 양수면 앞(-Z)으로 들린다.
    /// sideX 는 좌우 벌어짐.
    /// </summary>
    private static Vector3 Limb(Vector3 from, float angle, float length, float sideX)
        => from + new Vector3(sideX, -Mathf.Cos(angle) * length, -Mathf.Sin(angle) * length);

    /// <summary>원기둥 하나를 두 점 사이에 선처럼 배치한다.</summary>
    private static void PlaceBone(MeshInstance3D bone, Vector3 a, Vector3 b)
    {
        var dir = b - a;
        if (dir.Y < 0) dir = -dir;   // 위쪽을 향하게 맞춰 반대 방향 회전 특이점을 피한다
        float length = dir.Length();
        if (length < 1e-4f) return;

        var rotation = new Basis(new Quaternion(Vector3.Up, dir / length));
        bone.Transform = new Transform3D(rotation * Basis.FromScale(new Vector3(1, length, 1)), (a + b) / 2f);
    }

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
