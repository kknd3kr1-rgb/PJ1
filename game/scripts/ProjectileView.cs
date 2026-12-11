using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>Core 의 투사체를 가는 막대(화살)로 MultiMesh 에 한꺼번에 그린다. 포물선 비행, 화면 안만.</summary>
public partial class ProjectileView : MultiMeshInstance3D
{
    private const float LaunchHeight = 1.5f * UnitView.VisualScale;
    private const float HitHeight = 1.1f * UnitView.VisualScale;
    private const float ArcRatio = 0.12f;   // 비행 거리 대비 최고 높이
    private const int Stride = 12;

    private GameWorld _world = null!;
    private TerrainView _terrain = null!;
    private RtsCamera _camera = null!;
    private float[] _buffer = Array.Empty<float>();

    public void Init(GameWorld world, TerrainView terrain, RtsCamera camera)
    {
        _world = world;
        _terrain = terrain;
        _camera = camera;
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new BoxMesh { Size = new Vector3(0.02f, 0.02f, 0.4f) },
        };
        MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.12f, 0.1f, 0.08f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-2000, -100, -2000), new Vector3(4000, 200, 4000));
    }

    /// <summary>전장의 안개 (없으면 모두 그림).</summary>
    public PlayerSight? Sight { get; set; }

    public override void _Process(double delta)
    {
        var visible = _camera.VisibleGroundRect(4f);
        var projectiles = _world.Projectiles;

        if (projectiles.Count > Multimesh.InstanceCount)
        {
            int capacity = Math.Max(projectiles.Count, Math.Max(256, Multimesh.InstanceCount * 2));
            Multimesh.InstanceCount = capacity;
            _buffer = new float[capacity * Stride];
        }

        int count = 0;
        foreach (var p in projectiles)
        {
            if (!visible.HasPoint(new Vector2(p.Position.X, p.Position.Y))) continue;
            if (Sight is not null && !Sight.IsShown(p.Position)) continue;

            float t = p.Progress;
            float startY = _terrain.HeightAt(p.Start) + LaunchHeight;
            float endY = _terrain.HeightAt(p.TargetPosition) + HitHeight;
            float total = System.Numerics.Vector2.Distance(p.Start, p.TargetPosition);
            float arc = total * ArcRatio;

            float y = Mathf.Lerp(startY, endY, t) + 4f * arc * t * (1f - t);
            float slope = total > 1e-3f ? (endY - startY) / total + 4f * arc * (1f - 2f * t) / total : 0f;
            var flat = Conv.ToGodot(p.TargetPosition - p.Start).Normalized();
            var dir = (flat + Vector3.Up * slope).Normalized();
            var basis = dir.LengthSquared() > 1e-6f && Mathf.Abs(dir.Dot(Vector3.Up)) < 0.999f
                ? Basis.LookingAt(dir, Vector3.Up)
                : Basis.Identity;
            var origin = Conv.ToGodot(p.Position, y);

            int o = count * Stride;
            _buffer[o + 0] = basis.X.X; _buffer[o + 1] = basis.Y.X; _buffer[o + 2] = basis.Z.X; _buffer[o + 3] = origin.X;
            _buffer[o + 4] = basis.X.Y; _buffer[o + 5] = basis.Y.Y; _buffer[o + 6] = basis.Z.Y; _buffer[o + 7] = origin.Y;
            _buffer[o + 8] = basis.X.Z; _buffer[o + 9] = basis.Y.Z; _buffer[o + 10] = basis.Z.Z; _buffer[o + 11] = origin.Z;
            count++;
        }

        if (Multimesh.InstanceCount > 0) Multimesh.Buffer = _buffer;
        Multimesh.VisibleInstanceCount = count;
    }
}
