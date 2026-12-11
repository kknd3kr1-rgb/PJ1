using Godot;

namespace PJ1.Game;

/// <summary>우클릭 지점에 잠깐 나타났다가 줄어들며 사라지는 표시. 이동은 초록, 공격은 빨강.</summary>
public partial class ClickMarker : MeshInstance3D
{
    private const float Lifetime = 0.45f;

    private static readonly TorusMesh MarkerMesh = new()
    {
        InnerRadius = 0.45f, OuterRadius = 0.55f, Rings = 24, RingSegments = 4,
    };
    private static readonly StandardMaterial3D MoveMaterial = Flat(new Color(0.3f, 1f, 0.35f));
    private static readonly StandardMaterial3D AttackMaterial = Flat(new Color(1f, 0.25f, 0.2f));

    private float _age;

    public static ClickMarker Create(Vector3 groundPoint, bool attack)
    {
        return new ClickMarker
        {
            Mesh = MarkerMesh,
            MaterialOverride = attack ? AttackMaterial : MoveMaterial,
            Position = groundPoint + new Vector3(0, 0.05f, 0),
        };
    }

    public override void _Process(double delta)
    {
        _age += (float)delta;
        if (_age >= Lifetime)
        {
            QueueFree();
            return;
        }
        float s = 1f - _age / Lifetime;
        Scale = new Vector3(s, 1, s);
    }

    private static StandardMaterial3D Flat(Color color) => new()
    {
        AlbedoColor = color,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
}
