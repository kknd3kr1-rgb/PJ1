using Godot;

namespace PJ1.Game;

/// <summary>드래그 선택 사각형을 화면에 그리는 오버레이. 마우스 입력은 가로채지 않는다.</summary>
public partial class SelectionOverlay : Control
{
    private static readonly Color FillColor = new(0.3f, 1f, 0.35f, 0.12f);
    private static readonly Color BorderColor = new(0.3f, 1f, 0.35f, 0.9f);

    private Rect2 _rect;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public void ShowRect(Rect2 rect)
    {
        _rect = rect;
        Visible = true;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(_rect, FillColor, true);
        DrawRect(_rect, BorderColor, false, 1.5f);
    }
}
