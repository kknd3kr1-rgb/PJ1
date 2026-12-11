using Godot;

namespace PJ1.Game;

/// <summary>다친 유닛이나 선택된 유닛 머리 위에 체력바를 그린다.</summary>
public partial class HpBarOverlay : Control
{
    private static readonly Vector2 BarSize = new(30, 4);
    private static readonly Color BackColor = new(0, 0, 0, 0.6f);
    private static readonly Color PlayerColor = new(0.3f, 0.9f, 0.35f);
    private static readonly Color EnemyColor = new(0.95f, 0.3f, 0.25f);

    private Camera3D _camera = null!;
    private Dictionary<int, UnitView> _views = null!;
    private int _playerTeam;

    public void Init(Camera3D camera, Dictionary<int, UnitView> views, int playerTeam)
    {
        _camera = camera;
        _views = views;
        _playerTeam = playerTeam;
    }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        foreach (var view in _views.Values)
        {
            var unit = view.Unit;
            if (unit.IsDead || (unit.Hp >= unit.Stats.MaxHp && !view.Selected)) continue;

            var center = _camera.UnprojectPosition(view.TopPosition);
            var topLeft = center - BarSize / 2f;
            float ratio = Mathf.Clamp(unit.Hp / unit.Stats.MaxHp, 0f, 1f);
            DrawRect(new Rect2(topLeft - Vector2.One, BarSize + Vector2.One * 2), BackColor);
            DrawRect(new Rect2(topLeft, new Vector2(BarSize.X * ratio, BarSize.Y)), unit.Team == _playerTeam ? PlayerColor : EnemyColor);
        }
    }
}
