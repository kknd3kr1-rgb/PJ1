using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 게임 화면에서 부대 프리셋을 만들고 고치는 창. 병종마다 수를 정하고(합계 최대 200), 이름을 붙여 저장한다.
/// 저장한 프리셋은 파일에 남아 다음 게임에서도 쓴다. "저장 후 적용"은 연 부대 카드에 바로 불러온다.
/// </summary>
public partial class SquadPresetEditor : PanelContainer
{
    private SquadPresetLibrary _library = null!;
    private Action _persist = null!;
    private Action<int, SquadPreset> _apply = null!;

    private Label _heading = null!;
    private LineEdit _name = null!;
    private Label _total = null!;
    private Button _save = null!, _saveApply = null!, _delete = null!;
    private readonly Dictionary<string, SpinBox> _counts = new();
    private string? _editingName;
    private int _squad = -1;

    public void Init(SquadPresetLibrary library, Action persist, Action<int, SquadPreset> apply)
    {
        _library = library;
        _persist = persist;
        _apply = apply;
    }

    public override void _Ready()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        var style = new StyleBoxFlat { BgColor = new Color(0.07f, 0.08f, 0.1f, 0.96f) };
        style.SetCornerRadiusAll(6);
        style.SetContentMarginAll(12);
        AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);

        _heading = new Label();
        _heading.AddThemeFontSizeOverride("font_size", 18);
        box.AddChild(_heading);

        var nameRow = new HBoxContainer();
        nameRow.AddChild(new Label { Text = "이름" });
        _name = new LineEdit { CustomMinimumSize = new Vector2(260, 0), PlaceholderText = "비우면 구성으로 자동 (예: 검병100+궁병100)" };
        nameRow.AddChild(_name);
        box.AddChild(nameRow);

        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 10);
        foreach (var stats in UnitCatalog.All)
        {
            grid.AddChild(new Label { Text = stats.Name, CustomMinimumSize = new Vector2(84, 0) });
            var spin = new SpinBox { MinValue = 0, MaxValue = SquadRoster.MaxSquadSize, Step = 1, CustomMinimumSize = new Vector2(90, 0) };
            spin.ValueChanged += _ => UpdateTotal();
            grid.AddChild(spin);
            _counts[stats.Key] = spin;
        }
        box.AddChild(grid);

        _total = new Label();
        box.AddChild(_total);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        _save = new Button { Text = "저장" };
        _save.Pressed += () => Save(apply: false);
        _saveApply = new Button { Text = "저장 후 이 부대에 적용" };
        _saveApply.Pressed += () => Save(apply: true);
        _delete = new Button { Text = "삭제" };
        _delete.Pressed += Delete;
        var cancel = new Button { Text = "취소" };
        cancel.Pressed += Hide;
        buttons.AddChild(_save);
        buttons.AddChild(_saveApply);
        buttons.AddChild(_delete);
        buttons.AddChild(cancel);
        box.AddChild(buttons);
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        ResetSize();
        Position = ((GetViewportRect().Size - Size) / 2f).Floor();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            Hide();
            AcceptEvent();
        }
    }

    /// <summary>프리셋 창을 연다. preset 이 null 이면 새로 만들기. squad 는 "저장 후 적용"할 부대 (0 = F1).</summary>
    public void Open(SquadPreset? preset, int squad)
    {
        _editingName = preset?.Name;
        _squad = squad;
        _heading.Text = preset is null ? $"새 프리셋 (F{squad + 1} 부대)" : $"프리셋 편집: {preset.Name}";
        _name.Text = preset?.Name ?? "";
        foreach (var (key, spin) in _counts) spin.SetValueNoSignal(preset?.CountFor(key) ?? 0);
        _delete.Visible = preset is not null;
        UpdateTotal();
        Show();
        _name.GrabFocus();
    }

    /// <summary>지금 입력한 구성 (자동 테스트도 쓴다).</summary>
    public SquadPreset Current()
    {
        var slots = UnitCatalog.All.Select(s => new SquadSlot(s.Key, (int)_counts[s.Key].Value)).Where(s => s.Count > 0).ToArray();
        string name = string.IsNullOrWhiteSpace(_name.Text) ? SquadPreset.NameFor(slots) : _name.Text.Trim();
        return new SquadPreset(name, slots);
    }

    private void UpdateTotal()
    {
        var preset = Current();
        string? error = preset.Validate();
        _total.Text = error is null ? $"합계 {preset.Total}/{SquadRoster.MaxSquadSize}기" : $"합계 {preset.Total}/{SquadRoster.MaxSquadSize}기 — {error}";
        _total.AddThemeColorOverride("font_color", error is null ? new Color(0.75f, 0.9f, 0.75f) : new Color(1f, 0.6f, 0.6f));
        _save.Disabled = _saveApply.Disabled = error is not null;
    }

    private void Save(bool apply)
    {
        var preset = Current();
        if (preset.Validate() is not null) return;
        if (_editingName is not null && _editingName != preset.Name) _library.Remove(_editingName);
        _library.Save(preset);
        _persist();
        if (apply && _squad >= 0) _apply(_squad, preset);
        Hide();
    }

    private void Delete()
    {
        if (_editingName is not null && _library.Remove(_editingName)) _persist();
        Hide();
    }
}
