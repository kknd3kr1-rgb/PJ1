using System.Linq;
using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 마우스 입력 처리: 좌클릭·드래그로 아군 선택, 우클릭으로 이동 명령.
/// Shift 를 누른 채 선택하면 기존 선택에 추가한다.
/// </summary>
public partial class SelectionController : Node
{
    private const float DragThreshold = 6f;     // 이 이상 움직여야 드래그 선택으로 본다 (픽셀)
    private const float ClickPickRadius = 28f;  // 단일 클릭 선택 허용 거리 (픽셀)
    private const float PickHeight = 1.0f;      // 화면 판정에 쓰는 유닛 가슴 높이

    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private SelectionOverlay _overlay = null!;
    private Node3D _markerParent = null!;
    private Dictionary<int, UnitView> _views = null!;
    private readonly HashSet<int> _selected = new();

    private bool _dragging;
    private Vector2 _dragStart;

    public int PlayerTeam { get; set; }

    public int SelectedCount => _selected.Count;

    public void Init(GameWorld world, RtsCamera camera, SelectionOverlay overlay, Node3D markerParent, Dictionary<int, UnitView> views)
    {
        _world = world;
        _camera = camera;
        _overlay = overlay;
        _markerParent = markerParent;
        _views = views;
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
                CommandMove(mb.Position);
                break;
        }
    }

    private void FinishSelection(Vector2 start, Vector2 end, bool additive)
    {
        if (!additive) SetSelection(Enumerable.Empty<int>());

        var picked = start.DistanceTo(end) < DragThreshold
            ? PickNearest(end)
            : PickInRect(new Rect2(start, Vector2.Zero).Expand(end));

        foreach (var id in picked) _selected.Add(id);
        RefreshSelectionVisuals();
    }

    private IEnumerable<int> PickNearest(Vector2 screen)
    {
        UnitView? best = null;
        float bestDist = ClickPickRadius;
        foreach (var view in PlayerViews())
        {
            float d = ScreenPos(view).DistanceTo(screen);
            if (d < bestDist)
            {
                bestDist = d;
                best = view;
            }
        }
        return best is null ? Enumerable.Empty<int>() : new[] { best.Unit.Id };
    }

    private IEnumerable<int> PickInRect(Rect2 rect)
        => PlayerViews().Where(v => rect.HasPoint(ScreenPos(v))).Select(v => v.Unit.Id).ToList();

    private void CommandMove(Vector2 screen)
    {
        if (_selected.Count == 0) return;
        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;

        _world.IssueMove(_selected, Conv.ToCore(ground));
        _markerParent.AddChild(ClickMarker.Create(ground));
    }

    private void SetSelection(IEnumerable<int> ids)
    {
        _selected.Clear();
        foreach (var id in ids) _selected.Add(id);
        RefreshSelectionVisuals();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (var (id, view) in _views)
            view.Selected = _selected.Contains(id);
    }

    private IEnumerable<UnitView> PlayerViews() => _views.Values.Where(v => v.Unit.Team == PlayerTeam);

    private Vector2 ScreenPos(UnitView view)
        => _camera.Camera.UnprojectPosition(Conv.ToGodot(view.Unit.Position, PickHeight));
}
