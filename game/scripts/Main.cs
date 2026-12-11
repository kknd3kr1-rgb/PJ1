using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 테스트 장면 진입점. 최소한의 환경(단색 지면·격자)과 카메라, 유닛을 코드로 구성하고
/// 매 프레임 Core 규칙을 진행시킨다.
/// </summary>
public partial class Main : Node3D
{
    private const float MapHalfSize = 50f;
    private const int PlayerTeam = 0;
    private const int EnemyTeam = 1;

    private static readonly Color PlayerColor = new(0.12f, 0.28f, 0.85f);
    private static readonly Color EnemyColor = new(0.8f, 0.15f, 0.15f);

    private readonly GameWorld _world = new(MapHalfSize);
    private readonly Dictionary<int, UnitView> _views = new();
    private SelectionController _selection = null!;
    private Label _hud = null!;

    public override void _Ready()
    {
        BuildEnvironment();
        BuildGround();

        var camera = new RtsCamera { Name = "RtsCamera", Bound = MapHalfSize, Position = new Vector3(-2, 0, 0) };
        AddChild(camera);

        var units = new Node3D { Name = "Units" };
        AddChild(units);
        SpawnGroup(units, PlayerTeam, PlayerColor, new NVec2(-8, 2), 9);
        SpawnGroup(units, EnemyTeam, EnemyColor, new NVec2(10, -6), 5);

        var ui = new CanvasLayer { Name = "UI" };
        AddChild(ui);
        var overlay = new SelectionOverlay { Name = "SelectionOverlay" };
        ui.AddChild(overlay);
        _hud = new Label { Position = new Vector2(14, 10) };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        ui.AddChild(_hud);

        _selection = new SelectionController { Name = "Selection", PlayerTeam = PlayerTeam };
        AddChild(_selection);
        _selection.Init(_world, camera, overlay, this, _views);

        if (AutoTest.Requested)
        {
            var autoTest = new AutoTest { Name = "AutoTest" };
            AddChild(autoTest);
            autoTest.Init(_world, camera, _selection);
        }
    }

    public override void _Process(double delta)
    {
        _world.Tick((float)delta);

        _hud.Text = "좌클릭/드래그: 선택 (Shift: 추가)   우클릭: 이동\n"
                  + "WASD·방향키·화면 가장자리: 카메라 이동   휠: 줌\n"
                  + $"선택: {_selection.SelectedCount}명";
    }

    private void SpawnGroup(Node3D parent, int team, Color color, NVec2 center, int count)
    {
        var offsets = Formation.Grid(count, UnitStats.Swordsman.Radius * 2.6f, NVec2.UnitY);
        foreach (var offset in offsets)
        {
            var unit = _world.Spawn(UnitStats.Swordsman, team, center + offset);
            var view = new UnitView { Name = $"Unit{unit.Id}" };
            parent.AddChild(view);
            view.Init(unit, color);
            _views[unit.Id] = view;
        }
    }

    private void BuildEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.16f, 0.17f, 0.19f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.6f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 30, 0), LightEnergy = 0.8f });
    }

    /// <summary>단색 지면 + 10m 간격 격자선 + 맵 경계선.</summary>
    private void BuildGround()
    {
        var ground = new MeshInstance3D
        {
            Name = "Ground",
            Mesh = new PlaneMesh { Size = new Vector2(MapHalfSize * 2, MapHalfSize * 2) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.58f, 0.44f) },
        };
        AddChild(ground);

        var lines = new ImmediateMesh();
        var gridMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.42f, 0.48f, 0.36f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        lines.SurfaceBegin(Mesh.PrimitiveType.Lines, gridMaterial);
        const float y = 0.01f;
        for (float v = -MapHalfSize; v <= MapHalfSize + 0.01f; v += 10f)
        {
            lines.SurfaceAddVertex(new Vector3(v, y, -MapHalfSize));
            lines.SurfaceAddVertex(new Vector3(v, y, MapHalfSize));
            lines.SurfaceAddVertex(new Vector3(-MapHalfSize, y, v));
            lines.SurfaceAddVertex(new Vector3(MapHalfSize, y, v));
        }
        lines.SurfaceEnd();
        AddChild(new MeshInstance3D { Name = "Grid", Mesh = lines });
    }
}
