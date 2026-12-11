using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 화면 하단(미니맵 오른쪽)에 선택한 유닛의 병종별 카드를 보여 준다.
/// 카드: 병종 이름·선택 수, 체력(평균/최대), 갑옷, 피해·종류·공격 간격, 사거리·시야, 속도, 강점·약점.
/// 선택 구성이나 체력이 바뀔 때만 다시 만든다. 카드 위 클릭은 뒤의 맵으로 넘기지 않는다.
/// </summary>
public partial class UnitCardBar : Control
{
    private const float CardWidth = 150f;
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
    private HFlowContainer _flow = null!;
    private string _shownKey = "";
    private float _refresh;

    /// <summary>지금 보이는 카드 수 (자동 테스트 확인용).</summary>
    public int CardCount => _flow.GetChildCount();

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
        _flow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        _flow.AddThemeConstantOverride("h_separation", 6);
        _flow.AddThemeConstantOverride("v_separation", 6);
        AddChild(_flow);
    }

    public override void _Process(double delta)
    {
        _refresh -= (float)delta;
        if (_refresh <= 0)
        {
            _refresh = RefreshInterval;
            Rebuild();
        }
        Layout();
    }

    /// <summary>미니맵 오른쪽에서 화면 오른쪽 끝까지, 아래에 붙여 둔다 (카드가 많으면 위로 줄이 늘어난다).</summary>
    private void Layout()
    {
        var viewport = GetViewportRect().Size;
        var minimapRect = _minimap.GetGlobalRect();
        float left = minimapRect.End.X + Margin;
        float width = Mathf.Max(CardWidth, viewport.X - left - Margin);
        _flow.Size = new Vector2(width, 0);
        float height = _flow.GetCombinedMinimumSize().Y;
        _flow.Size = new Vector2(width, height);
        Position = new Vector2(left, viewport.Y - Margin - height);
        Size = _flow.Size;
    }

    private void Rebuild()
    {
        var groups = _selection.Selected
            .Select(_world.Find).OfType<Unit>()
            .GroupBy(u => u.Stats)
            .OrderBy(g => UnitCatalog.All.ToList().IndexOf(g.Key))
            .Select(g => (Stats: g.Key, Count: g.Count(), AvgHp: g.Average(u => u.Hp), Team: g.First().Team))
            .ToList();

        // 구성·체력(정수)이 같으면 다시 만들지 않는다
        string key = string.Join("|", groups.Select(g => $"{g.Stats.Key}:{g.Count}:{(int)g.AvgHp}"));
        if (key == _shownKey) return;
        _shownKey = key;

        foreach (var child in _flow.GetChildren()) child.QueueFree();
        foreach (var child in _flow.GetChildren()) _flow.RemoveChild(child);
        foreach (var g in groups) _flow.AddChild(MakeCard(g.Stats, g.Count, g.AvgHp, _teamColor(g.Team)));
    }

    private static PanelContainer MakeCard(UnitStats s, int count, double avgHp, Color team)
    {
        var style = new StyleBoxFlat
        {
            BgColor = CardColor,
            BorderColor = team,
            BorderWidthTop = 3,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6,
        };
        var card = new PanelContainer
        {
            Name = s.Name,
            CustomMinimumSize = new Vector2(CardWidth, 0),
            MouseFilter = MouseFilterEnum.Stop,   // 카드 위 클릭이 뒤의 맵으로 새지 않게
        };
        card.AddThemeStyleboxOverride("panel", style);

        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 1);
        card.AddChild(lines);

        lines.AddChild(Line($"{s.Name}  ×{count}", 14, Colors.White));
        lines.AddChild(Line($"{s.Class.Korean()} · {s.Armor.Korean()}{(s.HasShield ? " · 방패" : "")}", 11, MutedText));
        lines.AddChild(Line($"체력 {avgHp:0} / {s.MaxHp}", 12, Colors.White));
        lines.AddChild(Line($"피해 {s.Damage:0} {s.DamageType.Korean()} · {s.AttackCooldown:0.0#}초", 12, Colors.White));
        lines.AddChild(Line($"사거리 {s.AttackRange:0.#}m · 시야 {s.SightRange:0}m", 12, Colors.White));
        lines.AddChild(Line($"속도 {s.MoveSpeed:0.0#} m/s", 12, Colors.White));
        if (s.Strength.Length > 0) lines.AddChild(Line("강점 " + s.Strength, 11, GoodText));
        if (s.Weakness.Length > 0) lines.AddChild(Line("약점 " + s.Weakness, 11, BadText));
        return card;
    }

    private static Label Line(string text, int size, Color color)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(CardWidth - 16, 0),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
