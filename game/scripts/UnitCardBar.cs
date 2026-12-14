using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 화면 하단(미니맵 오른쪽)에 선택한 유닛의 병종별 카드를 보여 준다.
/// 카드: 병종 이름·선택 수, 체력(평균/최대), 갑옷, 피해·종류·공격 간격, 사거리·시야, 속도, 강점·약점.
/// 카드는 항상 화면 맨 아래 한 줄에만 놓는다 (두 줄로 올라가 전장을 가리지 않게). 병종이 많아 폭이 모자라면
/// 카드 폭을 나눠 줄이고, 좁은 카드는 핵심 수치만 보이는 요약 카드로 바꾼다 (전체 내용은 마우스를 올리면 툴팁).
/// 선택 구성·체력·카드 폭이 바뀔 때만 다시 만든다. 카드 위 클릭은 뒤의 맵으로 넘기지 않는다.
/// </summary>
public partial class UnitCardBar : Control
{
    private const float CardWidth = 150f;      // 넓은 카드 폭 (최대)
    private const float CompactBelow = 140f;   // 이보다 좁으면 요약 카드
    private const float MinCardWidth = 56f;
    private const int Separation = 6;
    private const float Margin = 10f;
    private const float RefreshInterval = 0.25f;

    private static readonly Color CardColor = new(0.08f, 0.09f, 0.11f, 0.88f);
    private static readonly Color MutedText = new(0.72f, 0.74f, 0.78f);
    private static readonly Color GoodText = new(0.55f, 0.8f, 1f);
    private static readonly Color BadText = new(1f, 0.6f, 0.6f);

    private GameWorld _world = null!;
    private SelectionController _selection = null!;
    private Minimap _minimap = null!;
    private Func<int, Color> _teamColor = null!;
    private HBoxContainer _flow = null!;
    private float _cardWidth = CardWidth;
    private string _shownKey = "";

    /// <summary>
    /// 카드 한 장과 숫자만 바뀌는 줄. 카드는 병종별로 한 번 만들어 계속 쓰고 숫자 줄과 폭만 고친다.
    /// 카드를 통째로 다시 만들면 한글 글자 배치를 다시 계산해 교전 중 0.25초마다 20~48ms 씩 멈췄다 (2026-12-13 측정).
    /// </summary>
    private sealed record CardParts(UnitStats Stats, PanelContainer Card, Label Count, Label Hp, bool Compact, List<Label> Lines, int Pad);
    private readonly Dictionary<UnitStats, CardParts> _cards = new();
    private float _refresh;

    /// <summary>화면 아래에서 띄울 높이 (아래에 부대 카드 줄이 있음).</summary>
    public float BottomInset { get; set; }

    /// <summary>지금 보이는 카드 수 (자동 테스트 확인용).</summary>
    public int CardCount => _flow.GetChildCount();

    /// <summary>카드가 차지한 줄 수 (자동 테스트 확인용, 항상 1 이어야 함).</summary>
    public int RowCount => _flow.GetChildCount() == 0 ? 0
        : _flow.GetChildren().OfType<Control>().Select(c => Mathf.RoundToInt(c.Position.Y)).Distinct().Count();

    /// <summary>카드 한 장의 폭 (자동 테스트 확인용).</summary>
    public float CardWidthNow => _cardWidth;

    /// <summary>카드에 적힌 병종 이름들 (자동 테스트 확인용).</summary>
    public IEnumerable<string> CardNames => _flow.GetChildren().Select(c => c.Name.ToString());

    public void Init(GameWorld world, SelectionController selection, Minimap minimap, Func<int, Color> teamColor)
    {
        _world = world;
        _selection = selection;
        _minimap = minimap;
        _teamColor = teamColor;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;   // 카드 사이 빈 곳은 맵 클릭으로 통과
        _flow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Begin };
        _flow.AddThemeConstantOverride("separation", Separation);
        AddChild(_flow);
    }

    public override void _Process(double delta)
    {
        long t0 = UiProfile.Start();
        _refresh -= (float)delta;
        if (_refresh <= 0)
        {
            _refresh = RefreshInterval;
            Rebuild();
        }
        Layout();
        UiProfile.Cards = Math.Max(UiProfile.Cards, UiProfile.Since(t0));
    }

    /// <summary>미니맵 오른쪽에서 화면 오른쪽 끝까지 쓸 수 있는 폭.</summary>
    private float AvailableWidth()
        => Mathf.Max(MinCardWidth, GetViewportRect().Size.X - (_minimap.GetGlobalRect().End.X + Margin) - Margin);

    /// <summary>병종 수에 맞춘 카드 폭: 한 줄에 다 들어가게 나눈다.</summary>
    private float WidthFor(int cards)
        => cards == 0 ? CardWidth
            : Mathf.Clamp(Mathf.Floor((AvailableWidth() - Separation * (cards - 1)) / cards), MinCardWidth, CardWidth);

    /// <summary>미니맵 오른쪽, 부대 카드 줄 바로 위에 한 줄로 붙여 둔다.</summary>
    private void Layout()
    {
        var viewport = GetViewportRect().Size;
        float left = _minimap.GetGlobalRect().End.X + Margin;
        var size = _flow.GetCombinedMinimumSize();
        _flow.Size = size;
        Position = new Vector2(left, viewport.Y - Margin - BottomInset - size.Y);
        Size = size;
    }

    private void Rebuild()
    {
        var groups = _selection.Selected
            .Select(_world.Find).OfType<Unit>()
            .GroupBy(u => u.Stats)
            .OrderBy(g => UnitCatalog.All.ToList().IndexOf(g.Key))
            .Select(g => (Stats: g.Key, Count: g.Count(), AvgHp: g.Average(u => u.Hp), Team: g.First().Team))
            .ToList();

        // 구성·체력(정수)·카드 폭이 같으면 아무것도 하지 않는다
        float width = WidthFor(groups.Count);
        string key = $"{width}#" + string.Join("|", groups.Select(g => $"{g.Stats.Key}:{g.Count}:{(int)g.AvgHp}"));
        if (key == _shownKey) return;
        _shownKey = key;
        _cardWidth = width;

        // 선택에서 빠진 병종의 카드만 지운다
        var keep = groups.Select(g => g.Stats).ToHashSet();
        foreach (var gone in _cards.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _flow.RemoveChild(_cards[gone].Card);
            _cards[gone].Card.QueueFree();
            _cards.Remove(gone);
        }

        // 좁아지면 요약 카드로 바꾸지만, 교전 중 병종이 줄어 넓어졌다고 자세한 카드로 되돌리지는 않는다
        // (모든 카드를 다시 만들어 한 번에 70ms 멈췄다). 선택을 새로 하면 다시 고른다.
        bool compact = width < CompactBelow || _cards.Values.Any(c => c.Compact);

        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (_cards.TryGetValue(g.Stats, out var parts) && parts.Compact == compact)
            {
                UpdateCard(parts, g.Count, g.AvgHp);
                SetWidth(parts, width);
            }
            else
            {
                // 새 병종이거나 요약·자세히 모양이 바뀐 카드만 새로 만든다
                if (parts is not null) { _flow.RemoveChild(parts.Card); parts.Card.QueueFree(); }
                parts = MakeCard(g.Stats, g.Count, g.AvgHp, _teamColor(g.Team), width);
                _cards[g.Stats] = parts;
                _flow.AddChild(parts.Card);
            }
            _flow.MoveChild(parts.Card, i);
        }
    }

    private static void SetWidth(CardParts c, float width)
    {
        if (Mathf.IsEqualApprox(c.Card.CustomMinimumSize.X, width)) return;
        c.Card.CustomMinimumSize = new Vector2(width, 0);
        foreach (var line in c.Lines) line.CustomMinimumSize = new Vector2(width - c.Pad * 2, 0);
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private static void UpdateCard(CardParts c, int count, double avgHp)
    {
        var s = c.Stats;
        SetText(c.Count, c.Compact ? $"×{count}" : $"{s.Name}  ×{count}");
        SetText(c.Hp, c.Compact ? $"체 {avgHp:0}/{s.MaxHp}" : $"체력 {avgHp:0} / {s.MaxHp}");
        c.Card.TooltipText = FullText(s, count, avgHp);
    }

    /// <summary>카드 전체 내용 (넓은 카드 본문, 요약 카드의 툴팁).</summary>
    private static string FullText(UnitStats s, int count, double avgHp)
        => $"{s.Name}  ×{count}\n{s.Class.Korean()} · {s.Armor.Korean()}{(s.HasShield ? " · 방패" : "")}\n"
         + $"체력 {avgHp:0} / {s.MaxHp}\n피해 {s.Damage:0} {s.DamageType.Korean()} · {s.AttackCooldown:0.0#}초\n"
         + $"사거리 {s.AttackRange:0.#}m · 시야 {s.SightRange:0}m\n속도 {s.MoveSpeed:0.0#} m/s"
         + (s.Strength.Length > 0 ? "\n강점 " + s.Strength : "")
         + (s.Weakness.Length > 0 ? "\n약점 " + s.Weakness : "");

    private static CardParts MakeCard(UnitStats s, int count, double avgHp, Color team, float width)
    {
        bool compact = width < CompactBelow;
        int pad = compact ? 4 : 8;
        var style = new StyleBoxFlat
        {
            BgColor = CardColor,
            BorderColor = team,
            BorderWidthTop = 3,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = compact ? 4 : 6, ContentMarginBottom = compact ? 4 : 6,
        };
        var card = new PanelContainer
        {
            Name = s.Name,
            CustomMinimumSize = new Vector2(width, 0),
            SizeFlagsVertical = SizeFlags.ShrinkEnd,   // 카드 높이가 달라도 아래 끝을 맞춘다
            MouseFilter = MouseFilterEnum.Stop,         // 카드 위 클릭이 뒤의 맵으로 새지 않게
            TooltipText = FullText(s, count, avgHp),
        };
        card.AddThemeStyleboxOverride("panel", style);

        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 1);
        card.AddChild(lines);

        float textWidth = width - pad * 2;
        if (compact)
        {
            // 요약 카드: 한 줄씩 잘라 높이를 고정 (자세한 내용은 툴팁)
            lines.AddChild(Line(s.Name, 12, Colors.White, textWidth, clip: true));
            var compactCount = Line($"×{count}", 12, Colors.White, textWidth, clip: true);
            lines.AddChild(compactCount);
            var compactHp = Line($"체 {avgHp:0}/{s.MaxHp}", 11, Colors.White, textWidth, clip: true);
            lines.AddChild(compactHp);
            lines.AddChild(Line($"피 {s.Damage:0} · {s.AttackCooldown:0.0#}초", 11, Colors.White, textWidth, clip: true));
            lines.AddChild(Line($"사 {s.AttackRange:0.#} · 속 {s.MoveSpeed:0.#}", 11, Colors.White, textWidth, clip: true));
            return new CardParts(s, card, compactCount, compactHp, true, lines.GetChildren().OfType<Label>().ToList(), pad);
        }

        var countLine = Line($"{s.Name}  ×{count}", 14, Colors.White, textWidth);
        lines.AddChild(countLine);
        lines.AddChild(Line($"{s.Class.Korean()} · {s.Armor.Korean()}{(s.HasShield ? " · 방패" : "")}", 11, MutedText, textWidth));
        var hpLine = Line($"체력 {avgHp:0} / {s.MaxHp}", 12, Colors.White, textWidth);
        lines.AddChild(hpLine);
        lines.AddChild(Line($"피해 {s.Damage:0} {s.DamageType.Korean()} · {s.AttackCooldown:0.0#}초", 12, Colors.White, textWidth));
        lines.AddChild(Line($"사거리 {s.AttackRange:0.#}m · 시야 {s.SightRange:0}m", 12, Colors.White, textWidth));
        lines.AddChild(Line($"속도 {s.MoveSpeed:0.0#} m/s", 12, Colors.White, textWidth));
        if (s.Strength.Length > 0) lines.AddChild(Line("강점 " + s.Strength, 11, GoodText, textWidth));
        if (s.Weakness.Length > 0) lines.AddChild(Line("약점 " + s.Weakness, 11, BadText, textWidth));
        return new CardParts(s, card, countLine, hpLine, false, lines.GetChildren().OfType<Label>().ToList(), pad);
    }

    private static Label Line(string text, int size, Color color, float width, bool clip = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = clip ? TextServer.AutowrapMode.Off : TextServer.AutowrapMode.WordSmart,
            ClipText = clip,
            CustomMinimumSize = new Vector2(width, 0),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
