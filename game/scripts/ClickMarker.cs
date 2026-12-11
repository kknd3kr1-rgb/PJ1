using Godot;

namespace PJ1.Game;

/// <summary>우클릭 이동 지점에 잠깐 나타났다가 줄어들며 사라지는 표시.</summary>
public partial class ClickMarker : MeshInstance3D
{
    private const float Lifetime = 0.45f;

    private static readonly TorusMesh MarkerMesh = new()
    {
        InnerRadius = 0.45f, OuterRadius = 0.55f, Rings = 24, RingSegments = 4,
    };
    private static readonly StandardMaterial3D MarkerMaterial = new()
    {
        AlbedoColor = new Color(0.3f, 1f, 0.35f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    private float _age;

    public static ClickMarker Create(Vector3 groundPoint)
    {
        return new ClickMarker
        {
            Mesh = MarkerMesh,
            MaterialOverride = MarkerMaterial,
            Position = groundPoint + new Vector3(0, 0.03f, 0),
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
}
