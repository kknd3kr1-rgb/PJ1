using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 화면 하단(미니맵 오른쪽) 부대 카드 줄: [미지정] [F1] … [F9].
/// · 카드 좌클릭: 그 부대 유닛만 선택 (Shift 추가). 병력이 없는 카드는 "+" 가 붙고, 누르면 프리셋 불러오기 메뉴.
/// · 카드 우클릭: 프리셋 바꾸기·새로 만들기·편집·해제.
/// · 미지정 카드는 맨 앞에 고정: 어느 부대 프리셋에도 자리가 없는 유닛.
/// 0.25초마다 죽은 부대원을 빼고(빈자리는 미지정 유닛으로 채움) 숫자만 고친다 (카드를 다시 만들지 않음).
/// </summary>
public partial class SquadBar : Control
{
    private const float CardWidth = 92f;
    private const float CardHeight = 56f;
    private const int Separation = 4;
    private const float Margin = 10f;
    private const float RefreshInterval = 0.25f;
    private const int MenuNew = 1000, MenuEdit = 1001, MenuClear = 1002;

    private static readonly Color CardColor = new(0.08f, 0.09f, 0.11f, 0.88f);
    private static readonly Color UnassignedColor = new(0.14f, 0.12f, 0.08f, 0.88f);
    private static readonly Color MutedText = new(0.72f, 0.74f, 0.78f);

    private sealed record CardParts(PanelContainer Panel, Label Title, Label Count, Label Plus);

    private SquadRoster _roster = null!;
    private SelectionController _selection = null!;
    private Minimap _minimap = null!;
    private SquadPresetLibrary _library = null!;
    private SquadPresetEditor _editor = null!;
    private HBoxContainer _row = null!;
    private PopupMenu _menu = null!;
    private readonly List<CardParts> _cards = new();   // 0 = 미지정, i+1 = 부대 i
    private int _menuSquad = -1;
    private float _refresh;

    /// <summary>카드 줄 높이 (병종 카드 막대를 이만큼 위로 올린다).</summary>
    public float BarHeight => CardHeight;

    public void Init(SquadRoster roster, SelectionController selection, Minimap minimap, SquadPresetLibrary library, SquadPresetEditor editor)
    {
        _roster = roster;
        _selection = selection;
        _minimap = minimap;
        _library = library;
        _editor = editor;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _row.AddThemeConstantOverride("separation", Separation);
        AddChild(_row);
        for (int i = 0; i <= SquadRoster.DefaultSquadCount; i++) _cards.Add(BuildCard(i));

        _menu = new PopupMenu { Name = "SquadMenu" };
        AddChild(_menu);
        _menu.IdPressed += OnMenu;
    }

    public override void _Process(double delta)
    {
        long t0 = UiProfile.Start();
        _refresh -= (float)delta;
        if (_refresh <= 0)
        {
            _refresh = RefreshInterval;
            _roster.Prune();
            UpdateCards();
        }
        var viewport = GetViewportRect().Size;
        var size = _row.GetCombinedMinimumSize();
        _row.Size = size;
        Size = size;
        Position = new Vector2(_minimap.GetGlobalRect().End.X + Margin, viewport.Y - Margin - CardHeight);
        UiProfile.Squads = Math.Max(UiProfile.Squads, UiProfile.Since(t0));
    }

    private CardParts BuildCard(int index)
    {
        var panel = new PanelContainer
        {
            Name = index == 0 ? "Unassigned" : $"Squad{index}",
            CustomMinimumSize = new Vector2(CardWidth, CardHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        var style = new StyleBoxFlat { BgColor = index == 0 ? UnassignedColor : CardColor };
        style.SetCornerRadiusAll(4);
        style.SetContentMarginAll(4);
        panel.AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 0);
        panel.AddChild(box);
        var title = new Label { MouseFilter = MouseFilterEnum.Ignore, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        title.AddThemeFontSizeOverride("font_size", 12);
        title.AddThemeColorOverride("font_color", MutedText);
        var count = new Label { MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
        count.AddThemeFontSizeOverride("font_size", 17);
        var plus = new Label { Text = "+", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
        plus.AddThemeFontSizeOverride("font_size", 24);
        box.AddChild(title);
        box.AddChild(count);
        box.AddChild(plus);

        panel.GuiInput += e => OnCardInput(index, e);
        _row.AddChild(panel);
        return new CardParts(panel, title, count, plus);
    }

    private void UpdateCards()
    {
        int unassigned = _roster.UnassignedCount;
        SetText(_cards[0].Title, "미지정");
        SetText(_cards[0].Count, unassigned.ToString());
        SetTooltip(_cards[0].Panel, $"미지정 {unassigned}기: 어느 부대 프리셋에도 자리가 없는 유닛\n좌클릭: 선택 (Shift 추가)");

        foreach (var squad in _roster.Squads)
        {
            var card = _cards[squad.Index + 1];
            var preset = squad.Preset;
            SetText(card.Title, $"F{squad.Index + 1} {preset?.Name ?? "빈 부대"}");
            SetText(card.Count, $"{squad.Count}/{preset?.Total ?? SquadRoster.MaxSquadSize}");
            bool empty = squad.Count == 0;
            card.Plus.Visible = empty;
            card.Count.Visible = !empty;
            SetTooltip(card.Panel, Tooltip(squad));
        }
    }

    private string Tooltip(Squad squad)
    {
        string head = $"F{squad.Index + 1} 부대 ({squad.Count}/{SquadRoster.MaxSquadSize}기)";
        if (squad.Preset is null) return $"{head}\n프리셋 없음 — 좌클릭: 프리셋 불러오기";
        var have = squad.UnitIds.Select(id => _selection.World.Find(id)?.Stats.Key).GroupBy(k => k).ToDictionary(g => g.Key ?? "", g => g.Count());
        var lines = squad.Preset.Slots.Where(s => s.Count > 0).Select(s =>
            $"  {UnitCatalog.All.First(u => u.Key == s.UnitKey).Name} {have.GetValueOrDefault(s.UnitKey)}/{s.Count}");
        return $"{head}\n프리셋 {squad.Preset.Name}\n{string.Join("\n", lines)}\n좌클릭·F{squad.Index + 1}: 선택 (Shift 추가) · 우클릭: 프리셋";
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private static void SetTooltip(Control control, string text)
    {
        if (control.TooltipText != text) control.TooltipText = text;
    }

    private void OnCardInput(int index, InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            if (index == 0) _selection.SelectIds(_roster.Unassigned.ToList(), mb.ShiftPressed, tapKey: 100);
            else if (_roster.Squads[index - 1].Count == 0) OpenMenu(index - 1);
            else SelectSquad(index - 1, mb.ShiftPressed);
            AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Right && index > 0)
        {
            OpenMenu(index - 1);
            AcceptEvent();
        }
    }

    /// <summary>F 키·카드 클릭: 그 부대 유닛만 선택.</summary>
    public void SelectSquad(int squad, bool add)
        => _selection.SelectIds(_roster.Squads[squad].UnitIds.ToList(), add, tapKey: 101 + squad);

    private void OpenMenu(int squad)
    {
        _menuSquad = squad;
        var current = _roster.Squads[squad].Preset;
        _menu.Clear();
        for (int i = 0; i < _library.Presets.Count; i++)
        {
            _menu.AddRadioCheckItem($"{_library.Presets[i].Name} ({_library.Presets[i].Total}기)", i);
            _menu.SetItemChecked(_menu.GetItemIndex(i), current == _library.Presets[i]);
        }
        _menu.AddSeparator();
        _menu.AddItem("새 프리셋 만들기…", MenuNew);
        if (current is not null)
        {
            _menu.AddItem("이 프리셋 편집…", MenuEdit);
            _menu.AddItem("프리셋 해제", MenuClear);
        }
        _menu.ResetSize();
        // 마우스 위쪽에 띄우되 화면 밖으로 나가지 않게
        var at = GetViewport().GetMousePosition();
        var screen = GetViewportRect().Size;
        int x = (int)Mathf.Clamp(at.X, 0, Mathf.Max(0, screen.X - _menu.Size.X));
        int y = (int)Mathf.Clamp(at.Y - _menu.Size.Y, 0, Mathf.Max(0, screen.Y - _menu.Size.Y));
        _menu.Popup(new Rect2I(x, y, 0, 0));
    }

    private void OnMenu(long id)
    {
        int squad = _menuSquad;
        if (squad < 0) return;
        switch (id)
        {
            case < MenuNew: ApplyPreset(squad, _library.Presets[(int)id]); break;
            case MenuNew: _editor.Open(null, squad); break;
            case MenuEdit: _editor.Open(_roster.Squads[squad].Preset, squad); break;
            case MenuClear: ApplyPreset(squad, null); break;
        }
    }

    /// <summary>부대에 프리셋을 불러온다 (null = 해제). 맞는 미지정 유닛이 바로 편입된다.</summary>
    public void ApplyPreset(int squad, SquadPreset? preset)
    {
        _roster.SetPreset(squad, preset);
        UpdateCards();
    }

    /// <summary>카드 가운데 화면 좌표 (자동 테스트용, 0 = 미지정).</summary>
    public Vector2 CardCenter(int index) => _cards[index].Panel.GetGlobalRect().GetCenter();

    /// <summary>카드에 "+" 가 보이는지 (자동 테스트용).</summary>
    public bool CardShowsPlus(int index) => _cards[index].Plus.Visible;
}
