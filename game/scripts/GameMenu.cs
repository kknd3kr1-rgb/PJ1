using System;
using Godot;

namespace PJ1.Game;

/// <summary>
/// F10 게임 메뉴. 열면 게임을 일시 정지하고, 메뉴에서 Q 를 누르면 게임을 끝낸다.
/// F10·Esc 로 닫고 게임을 이어 간다. 일시 정지 중에도 입력을 받도록 ProcessMode 는 Always.
/// </summary>
public partial class GameMenu : Control
{
    /// <summary>종료 동작. 자동 테스트가 실제 종료 대신 기록만 하도록 바꿀 수 있다.</summary>
    public Action QuitAction { get; set; } = null!;

    public bool IsOpen => Visible;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;   // 열려 있는 동안 뒤의 맵·미니맵으로 클릭이 새지 않게
        Visible = false;
        QuitAction = () => GetTree().Quit();

        AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.45f), MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });

        var center = new CenterContainer { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.12f, 0.14f, 0.95f),
            ContentMarginLeft = 24, ContentMarginRight = 24, ContentMarginTop = 18, ContentMarginBottom = 18,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
        });
        center.AddChild(panel);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);

        var title = new Label { Text = "메뉴 (일시 정지)", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 22);
        box.AddChild(title);
        box.AddChild(MakeButton("게임 계속 (F10 · Esc)", Close));
        box.AddChild(MakeButton("게임 종료 (Q)", () => QuitAction()));
    }

    private static Button MakeButton(string text, Action onPressed)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(240, 40), FocusMode = FocusModeEnum.None };
        button.Pressed += onPressed;
        return button;
    }

    public void Open()
    {
        Visible = true;
        GetTree().Paused = true;
    }

    public void Close()
    {
        Visible = false;
        GetTree().Paused = false;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.F10)
        {
            if (IsOpen) Close(); else Open();
            GetViewport().SetInputAsHandled();
        }
        else if (IsOpen)
        {
            // 메뉴가 열려 있을 때의 키는 메뉴만 받는다 (Q 가 카메라 회전으로 가지 않게)
            if (key.Keycode == Key.Q) QuitAction();
            else if (key.Keycode == Key.Escape) Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
