using Godot;

namespace PJ1.Game;

/// <summary>
/// 화면 안 유닛 머리 위에 체력바를 그린다.
/// 밀집 교전에서 바가 유닛을 가리지 않도록, 최근에 맞은 유닛(서서히 사라짐)과 선택된 다친 유닛만 그린다.
/// 체력이 가득한 유닛은 선택돼 있어도 그리지 않는다 (선택 표시는 발밑 고리).
/// </summary>
public partial class HpBarOverlay : Control
{
    private static readonly Vector2 BarSize = new(14, 2);
    private static readonly Color BackColor = new(0, 0, 0, 0.6f);
    private const float ShowAfterHit = 2.5f;   // 맞은 뒤 이 시간 동안 보임
    private const float FadeTime = 0.8f;       // 그중 마지막 구간에서 흐려짐

    private RtsCamera _camera = null!;
    private Dictionary<int, UnitView> _views = null!;
    private Func<int, Color> _teamColor = null!;

    public void Init(RtsCamera camera, Dictionary<int, UnitView> views, Func<int, Color> teamColor)
    {
        _camera = camera;
        _views = views;
        _teamColor = teamColor;
    }

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>전장의 안개 (없으면 모두 그림).</summary>
    public PlayerSight? Sight { get; set; }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        long t0 = UiProfile.Start();
        DrawBars();
        UiProfile.HpBars = System.Math.Max(UiProfile.HpBars, UiProfile.Since(t0));
    }

    private void DrawBars()
    {
        var screen = GetViewportRect().Grow(BarSize.X);
        var visibleGround = _camera.VisibleRegion(4f);   // 화면 밖 유닛은 투영 계산 전에 거른다
        foreach (var view in _views.Values)
        {
            var unit = view.Unit;
            if (unit.IsDead || unit.Hp >= unit.Stats.MaxHp) continue;
            float alpha = view.Selected ? 1f : Mathf.Clamp((ShowAfterHit - view.SinceHit) / FadeTime, 0f, 1f);
            if (alpha <= 0f) continue;
            if (!visibleGround.Contains(unit.Position.X, unit.Position.Y)) continue;
            if (Sight is not null && !Sight.IsShown(unit)) continue;

            var center = _camera.Camera.UnprojectPosition(view.TopPosition);
            if (!screen.HasPoint(center)) continue;

            var topLeft = center - BarSize / 2f;
            float ratio = Mathf.Clamp(unit.Hp / unit.Stats.MaxHp, 0f, 1f);
            DrawRect(new Rect2(topLeft - Vector2.One, BarSize + Vector2.One * 2), BackColor with { A = BackColor.A * alpha });
            DrawRect(new Rect2(topLeft, new Vector2(BarSize.X * ratio, BarSize.Y)), _teamColor(unit.Team).Lightened(0.25f) with { A = alpha });
        }
    }
}
