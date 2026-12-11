using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 테스트 장면 진입점. 지형·카메라·양 진영 군대·UI 를 코드로 구성하고
/// 매 프레임 Core 규칙을 진행시킨다.
/// </summary>
public partial class Main : Node3D
{
    public const int PlayerTeam = 0;
    public const int EnemyTeam = 1;

    public static readonly NVec2 PlayerStart = new(-30, -14);
    public static readonly NVec2 EnemyStart = new(26, 6);

    private static readonly Color PlayerColor = new(0.12f, 0.28f, 0.85f);
    private static readonly Color EnemyColor = new(0.8f, 0.15f, 0.15f);

    private GameWorld _world = null!;
    private TerrainView _terrainView = null!;
    private RtsCamera _camera = null!;
    private Node3D _unitRoot = null!;
    private readonly Dictionary<int, UnitView> _views = new();
    private SelectionController _selection = null!;
    private Label _hud = null!;
    private Label _result = null!;

    public override void _Ready()
    {
        var map = TestMaps.Skirmish();
        _world = new GameWorld(map);

        BuildEnvironment();
        _terrainView = new TerrainView { Name = "Terrain" };
        AddChild(_terrainView);
        _terrainView.Init(map);

        _camera = new RtsCamera
        {
            Name = "RtsCamera",
            Bound = map.HalfWidth,
            Position = Conv.ToGodot(PlayerStart + new NVec2(4, 4)),
            HeightAt = _terrainView.HeightAt,
        };
        AddChild(_camera);

        _unitRoot = new Node3D { Name = "Units" };
        AddChild(_unitRoot);
        SpawnArmy(PlayerTeam, PlayerColor, PlayerStart, EnemyStart - PlayerStart);
        SpawnArmy(EnemyTeam, EnemyColor, EnemyStart, PlayerStart - EnemyStart);

        var projectiles = new ProjectileView { Name = "Projectiles" };
        AddChild(projectiles);
        projectiles.Init(_world, _terrainView);

        BuildUi(out var overlay, out var hpBars);

        _selection = new SelectionController { Name = "Selection", PlayerTeam = PlayerTeam };
        AddChild(_selection);
        _selection.Init(_world, _camera, overlay, this, _views);
        hpBars.Init(_camera.Camera, _views, PlayerTeam);

        if (AutoTest.Requested)
        {
            var autoTest = new AutoTest { Name = "AutoTest" };
            AddChild(autoTest);
            autoTest.Init(_world, _camera, _selection, _views, () => _result.Text);
        }
    }

    public override void _Process(double delta)
    {
        _world.Tick((float)delta);

        // 사망 연출이 시작된 유닛은 목록에서 뺀다 (UnitView 가 스스로 사라짐)
        foreach (var id in _views.Where(kv => kv.Value.Unit.IsDead).Select(kv => kv.Key).ToList())
            _views.Remove(id);

        UpdateHud();
    }

    /// <summary>모든 병종을 2기씩. 보병이 앞줄, 기병이 가운데, 궁병이 뒷줄.</summary>
    private void SpawnArmy(int team, Color color, NVec2 center, NVec2 forward)
    {
        var order = UnitCatalog.All
            .OrderBy(s => s.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
            .SelectMany(s => new[] { s, s })
            .ToList();
        var offsets = Formation.Grid(order.Count, 2.2f, forward);

        for (int i = 0; i < order.Count; i++)
        {
            var unit = _world.Spawn(order[i], team, center + offsets[i], forward);
            var view = new UnitView { Name = $"Unit{unit.Id}" };
            _unitRoot.AddChild(view);
            view.Init(unit, color, _terrainView);
            _views[unit.Id] = view;
        }
    }

    private void UpdateHud()
    {
        var selected = _selection.Selected
            .Select(_world.Find).OfType<Unit>()
            .GroupBy(u => u.Stats.Name)
            .Select(g => $"{g.Key} {g.Count()}");
        string selectedText = string.Join(", ", selected);

        string terrainText = "";
        if (_camera.GroundPointFromScreen(GetViewport().GetMousePosition()) is { } ground)
        {
            var info = _world.Terrain.InfoAt(Conv.ToCore(ground));
            terrainText = $"지형: {info.Name} — {info.Description}";
        }

        _hud.Text = "좌클릭/드래그: 선택 (Shift 추가)   우클릭: 이동 · 적 우클릭: 공격   Ctrl+우클릭: 공격 이동   H: 정지\n"
                  + "WASD·방향키·화면 가장자리: 카메라 이동   휠: 줌\n"
                  + $"아군 {_world.CountAlive(PlayerTeam)} / 적 {_world.CountAlive(EnemyTeam)}\n"
                  + $"선택({_selection.SelectedCount}): {selectedText}\n"
                  + terrainText;

        if (_world.CountAlive(EnemyTeam) == 0) _result.Text = "승리!";
        else if (_world.CountAlive(PlayerTeam) == 0) _result.Text = "패배";
    }

    private void BuildUi(out SelectionOverlay overlay, out HpBarOverlay hpBars)
    {
        var ui = new CanvasLayer { Name = "UI" };
        AddChild(ui);

        hpBars = new HpBarOverlay { Name = "HpBars" };
        ui.AddChild(hpBars);
        overlay = new SelectionOverlay { Name = "SelectionOverlay" };
        ui.AddChild(overlay);

        _hud = new Label { Position = new Vector2(14, 10) };
        Outline(_hud, 4);
        ui.AddChild(_hud);

        _result = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _result.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _result.AddThemeFontSizeOverride("font_size", 72);
        Outline(_result, 10);
        ui.AddChild(_result);
    }

    private static void Outline(Label label, int size)
    {
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", size);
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
}
