using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 마우스 입력 처리: 좌클릭·드래그로 아군 선택, 우클릭으로 이동 또는 공격 명령,
/// Ctrl+우클릭으로 공격 이동 (A 는 카메라 이동 키와 겹쳐서 Ctrl 사용).
/// Shift 를 누른 채 선택하면 기존 선택에 추가한다. H 키는 정지.
/// </summary>
public partial class SelectionController : Node
{
    private const float DragThreshold = 6f;     // 이 이상 움직여야 드래그 선택으로 본다 (픽셀)
    private const float ClickPickRadius = 28f;  // 클릭으로 유닛을 고르는 허용 거리 (픽셀)

    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private SelectionOverlay _overlay = null!;
    private Node3D _markerParent = null!;
    private Dictionary<int, UnitView> _views = null!;
    private readonly HashSet<int> _selected = new();

    private bool _dragging;
    private Vector2 _dragStart;

    public int PlayerTeam { get; set; }

    public IReadOnlyCollection<int> Selected => _selected;

    public int SelectedCount => _selected.Count;

    public void Init(GameWorld world, RtsCamera camera, SelectionOverlay overlay, Node3D markerParent, Dictionary<int, UnitView> views)
    {
        _world = world;
        _camera = camera;
        _overlay = overlay;
        _markerParent = markerParent;
        _views = views;
    }

    public override void _Process(double delta)
    {
        // 죽은 유닛은 선택에서 뺀다
        _selected.RemoveWhere(id => _world.Find(id) is null);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                if (mb.Pressed)
                {
                    _dragging = true;
                    _dragStart = mb.Position;
                }
                else if (_dragging)
                {
                    _dragging = false;
                    _overlay.Hide();
                    FinishSelection(_dragStart, mb.Position, mb.ShiftPressed);
                }
                break;

            case InputEventMouseMotion mm when _dragging:
                if (_dragStart.DistanceTo(mm.Position) >= DragThreshold)
                    _overlay.ShowRect(new Rect2(_dragStart, Vector2.Zero).Expand(mm.Position));
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } mb:
                if (mb.CtrlPressed) CommandAttackMove(mb.Position);
                else Command(mb.Position);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.H }:
                _world.Stop(_selected);
                break;
        }
    }

    private void FinishSelection(Vector2 start, Vector2 end, bool additive)
    {
        if (!additive) _selected.Clear();

        IEnumerable<int> picked;
        if (start.DistanceTo(end) < DragThreshold)
        {
            var nearest = PickNearest(end, PlayerViews());
            picked = nearest is null ? Enumerable.Empty<int>() : new[] { nearest.Unit.Id };
        }
        else
        {
            var rect = new Rect2(start, Vector2.Zero).Expand(end);
            picked = PlayerViews().Where(v => rect.HasPoint(ScreenPos(v))).Select(v => v.Unit.Id).ToList();
        }

        foreach (var id in picked) _selected.Add(id);
        RefreshSelectionVisuals();
    }

    /// <summary>적을 우클릭하면 공격, 땅을 우클릭하면 이동.</summary>
    private void Command(Vector2 screen)
    {
        if (_selected.Count == 0) return;

        var enemy = PickNearest(screen, AliveViews().Where(v => v.Unit.Team != PlayerTeam));
        if (enemy is not null)
        {
            _world.IssueAttack(_selected, enemy.Unit.Id);
            _markerParent.AddChild(ClickMarker.Create(enemy.GlobalPosition, attack: true));
            return;
        }

        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;
        _world.IssueMove(_selected, Conv.ToCore(ground));
        _markerParent.AddChild(ClickMarker.Create(ground, attack: false));
    }

    /// <summary>Ctrl+우클릭: 공격 이동 (가는 길의 적과 싸우며 이동).</summary>
    private void CommandAttackMove(Vector2 screen)
    {
        if (_selected.Count == 0) return;
        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;
        _world.IssueAttackMove(_selected, Conv.ToCore(ground));
        _markerParent.AddChild(ClickMarker.Create(ground, attack: true));
    }

    private UnitView? PickNearest(Vector2 screen, IEnumerable<UnitView> candidates)
    {
        UnitView? best = null;
        float bestDist = ClickPickRadius;
        foreach (var view in candidates)
        {
            float d = ScreenPos(view).DistanceTo(screen);
            if (d < bestDist)
            {
                bestDist = d;
                best = view;
            }
        }
        return best;
    }

    public void RefreshSelectionVisuals()
    {
        foreach (var (id, view) in _views)
            view.Selected = _selected.Contains(id);
    }

    private IEnumerable<UnitView> AliveViews() => _views.Values.Where(v => !v.Unit.IsDead);

    private IEnumerable<UnitView> PlayerViews() => AliveViews().Where(v => v.Unit.Team == PlayerTeam);

    private Vector2 ScreenPos(UnitView view) => _camera.Camera.UnprojectPosition(view.BodyPosition);
}
