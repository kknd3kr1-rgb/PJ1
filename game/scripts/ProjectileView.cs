using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>Core 의 투사체 목록을 가는 막대(화살)로 그린다. 포물선으로 날아가는 모습.</summary>
public partial class ProjectileView : Node3D
{
    private const float LaunchHeight = 1.5f;
    private const float HitHeight = 1.1f;
    private const float ArcRatio = 0.12f;   // 비행 거리 대비 최고 높이

    private static readonly BoxMesh ArrowMesh = new() { Size = new Vector3(0.03f, 0.03f, 0.7f) };
    private static readonly StandardMaterial3D ArrowMaterial = new()
    {
        AlbedoColor = new Color(0.12f, 0.1f, 0.08f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    private readonly List<MeshInstance3D> _pool = new();
    private GameWorld _world = null!;
    private TerrainView _terrain = null!;

    public void Init(GameWorld world, TerrainView terrain)
    {
        _world = world;
        _terrain = terrain;
    }

    public override void _Process(double delta)
    {
        var projectiles = _world.Projectiles;
        while (_pool.Count < projectiles.Count)
        {
            var arrow = new MeshInstance3D { Mesh = ArrowMesh, MaterialOverride = ArrowMaterial };
            AddChild(arrow);
            _pool.Add(arrow);
        }

        for (int i = 0; i < _pool.Count; i++)
        {
            var arrow = _pool[i];
            if (i >= projectiles.Count)
            {
                arrow.Visible = false;
                continue;
            }

            var p = projectiles[i];
            float t = p.Progress;
            float startY = _terrain.HeightAt(p.Start) + LaunchHeight;
            float endY = _terrain.HeightAt(p.TargetPosition) + HitHeight;
            float total = System.Numerics.Vector2.Distance(p.Start, p.TargetPosition);
            float arc = total * ArcRatio;

            float y = Mathf.Lerp(startY, endY, t) + 4f * arc * t * (1f - t);
            // 진행 방향 기울기: 직선 성분 + 포물선 미분
            float slope = total > 1e-3f ? (endY - startY) / total + 4f * arc * (1f - 2f * t) / total : 0f;
            var flat = Conv.ToGodot(p.TargetPosition - p.Start).Normalized();
            var dir = (flat + Vector3.Up * slope).Normalized();

            arrow.Visible = true;
            arrow.Position = Conv.ToGodot(p.Position, y);
            if (dir.LengthSquared() > 1e-6f && Mathf.Abs(dir.Dot(Vector3.Up)) < 0.999f)
                arrow.Basis = Basis.LookingAt(dir, Vector3.Up);
        }
    }
}
