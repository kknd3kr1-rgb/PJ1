using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>대기 중인 명령 단축키 (A·M·P 를 누른 뒤 좌클릭할 지점을 기다리는 상태).</summary>
public enum PendingCommand { None, Attack, Move, Patrol }

/// <summary>
/// 마우스·키 입력 처리.
/// 좌클릭·드래그: 화면 안 아군 선택 (Shift 추가) / ` (숫자 1 왼쪽): 전군 선택 / F1~F9: 부대 카드 선택 (Shift 추가) /
/// 우클릭: 이동, 적 우클릭: 공격 / Ctrl+우클릭: 공격 이동 /
/// 단축키: A 공격 · M 이동 · P 순찰 (누른 뒤 좌클릭으로 지점 지정, 우클릭·Esc 취소) / S 정지 /
/// X: 선택한 정찰대 자동 탐색 켜기·끄기 (직접 명령하면 꺼짐).
/// 부대 지정 (스타크래프트 방식): Ctrl+숫자 지정 · 숫자 선택 · Shift+숫자 추가 · 같은 숫자 두 번 → 그 부대로 화면 이동.
/// 미니맵 명령은 <see cref="CommandAtMap"/> 으로 들어온다.
/// </summary>
public partial class SelectionController : Node
{
    private const float DragThreshold = 6f;     // 이 이상 움직여야 드래그 선택으로 본다 (픽셀)
    private const float ClickPickRadius = 16f;  // 클릭으로 유닛을 고르는 허용 거리 (픽셀)

    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private TerrainView _terrain = null!;
    private SelectionOverlay _overlay = null!;
    private Node3D _markerParent = null!;
    private Dictionary<int, UnitView> _views = null!;
    private readonly HashSet<int> _selected = new();

    private const ulong DoubleTapMs = 350;       // 같은 숫자를 이 시간 안에 두 번 누르면 화면 이동

    /// <summary>부대 번호(0~9) → 유닛 번호 목록.</summary>
    private readonly Dictionary<int, List<int>> _groups = new();
    private int _lastGroupKey = -1;
    private ulong _lastGroupTime;

    private bool _dragging;
    private Vector2 _dragStart;

    public int PlayerTeam { get; set; }

    /// <summary>플레이어 팀 부대 카드 (F1~F9). 없으면 F 키는 무시.</summary>
    public SquadBar? Squads { get; set; }

    public GameWorld World => _world;

    /// <summary>A·M·P 단축키로 지점 지정을 기다리는 명령.</summary>
    public PendingCommand Pending { get; private set; }

    public IReadOnlyCollection<int> Selected => _selected;

    public int SelectedCount => _selected.Count;

    public void Init(GameWorld world, RtsCamera camera, TerrainView terrain, SelectionOverlay overlay, Node3D markerParent, Dictionary<int, UnitView> views)
    {
        _world = world;
        _camera = camera;
        _terrain = terrain;
        _overlay = overlay;
        _markerParent = markerParent;
        _views = views;
    }

    public override void _Process(double delta)
    {
        // 죽은 유닛은 선택과 부대에서 뺀다
        _selected.RemoveWhere(id => _world.Find(id) is null);
        foreach (var group in _groups.Values) group.RemoveAll(id => _world.Find(id) is null);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb when Pending != PendingCommand.None:
                // 단축키 명령의 지점 지정
                ExecutePending(mb.Position);
                break;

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
                if (Pending != PendingCommand.None) SetPending(PendingCommand.None);   // 우클릭은 단축키 명령 취소
                else if (mb.CtrlPressed) CommandAttackMove(mb.Position);
                else Command(mb.Position);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.A }:
                SetPending(PendingCommand.Attack);
                break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.M }:
                SetPending(PendingCommand.Move);
                break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.P }:
                SetPending(PendingCommand.Patrol);
                break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }:
                SetPending(PendingCommand.None);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.S }:
                SetPending(PendingCommand.None);
                StopExplore();
                _world.Stop(_selected);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.X }:
                ToggleExplore();
                break;

            case InputEventKey { Pressed: true, Echo: false } key when GroupNumber(key.Keycode) is int number:
                if (key.CtrlPressed) AssignGroup(number);
                else if (key.ShiftPressed) AddToGroup(number);
                else RecallGroup(number);
                break;

            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Quoteleft }:
                SelectAllArmy();
                break;

            case InputEventKey { Pressed: true, Echo: false, CtrlPressed: false } key when Squads is not null && SquadNumber(key.Keycode) is int squad:
                Squads.SelectSquad(squad, key.ShiftPressed);
                break;
        }
    }

    /// <summary>숫자 키 → 부대 번호 (1~9, 0). 숫자 키가 아니면 null.</summary>
    private static int? GroupNumber(Key key) => key switch
    {
        >= Key.Key0 and <= Key.Key9 => (int)(key - Key.Key0),
        >= Key.Kp0 and <= Key.Kp9 => (int)(key - Key.Kp0),
        _ => null,
    };

    /// <summary>F1~F9 → 부대 카드 번호 (0~8). F10 은 메뉴라 제외.</summary>
    private static int? SquadNumber(Key key) => key is >= Key.F1 and <= Key.F9 ? (int)(key - Key.F1) : null;

    /// <summary>부대에 든 살아 있는 유닛 수.</summary>
    public int GroupCount(int number) => _groups.TryGetValue(number, out var g) ? g.Count : 0;

    /// <summary>지정된 부대 번호들 (오름차순, 1~9 다음 0).</summary>
    public IEnumerable<int> GroupNumbers => _groups.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).OrderBy(n => n == 0 ? 10 : n);

    /// <summary>Ctrl+숫자: 지금 선택을 그 부대로 지정 (원래 구성은 바뀐다). 선택이 비어 있으면 그대로 둔다.</summary>
    public void AssignGroup(int number)
    {
        if (_selected.Count == 0) return;
        _groups[number] = _selected.ToList();
    }

    /// <summary>Shift+숫자: 지금 선택을 그 부대에 더한다.</summary>
    public void AddToGroup(int number)
    {
        if (_selected.Count == 0) return;
        if (!_groups.TryGetValue(number, out var group)) _groups[number] = group = new List<int>();
        foreach (var id in _selected) if (!group.Contains(id)) group.Add(id);
    }

    /// <summary>숫자: 그 부대를 선택. 같은 숫자를 빠르게 두 번 누르면 부대가 있는 곳으로 화면 이동.</summary>
    public void RecallGroup(int number)
    {
        if (_groups.TryGetValue(number, out var group)) SelectIds(group, add: false, tapKey: number);
    }

    /// <summary>
    /// 주어진 유닛들을 선택한다 (add 면 지금 선택에 더함). 같은 tapKey 로 빠르게 두 번 부르면 그 유닛들이 있는 곳으로 화면 이동.
    /// 부대 번호(0~9)·부대 카드(100~) 가 같이 쓴다. 유닛이 없으면 아무것도 하지 않는다.
    /// </summary>
    public void SelectIds(IReadOnlyCollection<int> ids, bool add, int tapKey)
    {
        if (ids.Count == 0) return;
        ulong now = Time.GetTicksMsec();
        bool doubleTap = _lastGroupKey == tapKey && now - _lastGroupTime <= DoubleTapMs;
        _lastGroupKey = tapKey;
        _lastGroupTime = now;

        if (!add) _selected.Clear();
        foreach (var id in ids) _selected.Add(id);
        RefreshSelectionVisuals();

        if (doubleTap)
        {
            var units = ids.Select(_world.Find).OfType<Unit>().ToList();
            if (units.Count == 0) return;
            var center = units.Aggregate(NVec2.Zero, (sum, u) => sum + u.Position) / units.Count;
            _camera.CenterOn(Conv.ToGodot(center));
        }
    }

    /// <summary>
    /// X: 선택한 정찰대의 자동 탐색을 켜거나 끈다. 하나라도 꺼져 있으면 모두 켜고, 모두 켜져 있으면 모두 끈다.
    /// 정찰대가 아닌 유닛은 건드리지 않는다.
    /// </summary>
    public void ToggleExplore()
    {
        var scouts = _selected.Select(_world.Find).OfType<Unit>().Where(ScoutExplorer.CanExplore).ToList();
        if (scouts.Count == 0) return;
        bool on = scouts.Any(u => !u.AutoExplore);
        foreach (var u in scouts) u.AutoExplore = on;
        if (!on) _world.Stop(scouts.Select(u => u.Id));
    }

    /// <summary>직접 명령을 받은 선택 유닛은 자동 탐색을 끈다.</summary>
    private void StopExplore()
    {
        foreach (var id in _selected)
            if (_world.Find(id) is { AutoExplore: true } u) u.AutoExplore = false;
    }

    /// <summary>` 키: 살아 있는 아군 전체 선택.</summary>
    public void SelectAllArmy()
    {
        _selected.Clear();
        foreach (var view in PlayerViews()) _selected.Add(view.Unit.Id);
        RefreshSelectionVisuals();
    }

    /// <summary>미니맵 우클릭: 지면 좌표로 이동 또는 공격 이동.</summary>
    public void CommandAtMap(NVec2 point, bool attackMove)
        => IssueAt(point, attackMove ? PendingCommand.Attack : PendingCommand.Move);

    /// <summary>미니맵 좌클릭으로 단축키 명령의 지점을 지정.</summary>
    public void ExecutePendingAtMap(NVec2 point)
    {
        var command = Pending;
        SetPending(PendingCommand.None);
        IssueAt(point, command);
    }

    /// <summary>단축키 명령 대기 상태를 바꾼다. 선택한 아군이 없으면 대기하지 않는다. 대기 중에는 십자 커서.</summary>
    public void SetPending(PendingCommand command)
    {
        if (_selected.Count == 0) command = PendingCommand.None;
        Pending = command;
        Input.SetDefaultCursorShape(command == PendingCommand.None ? Input.CursorShape.Arrow : Input.CursorShape.Cross);
    }

    /// <summary>A·M·P 다음 좌클릭: A 는 적을 찍으면 그 적을 공격, 땅이면 공격 이동.</summary>
    private void ExecutePending(Vector2 screen)
    {
        var command = Pending;
        SetPending(PendingCommand.None);
        if (_selected.Count == 0) return;

        if (command == PendingCommand.Attack)
        {
            var enemy = PickNearest(screen, AliveViews().Where(v => v.Unit.Team != PlayerTeam));
            if (enemy is not null)
            {
                StopExplore();
            _world.IssueAttack(_selected, enemy.Unit.Id);
                _markerParent.AddChild(ClickMarker.Create(enemy.WorldPosition, attack: true));
                return;
            }
        }
        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;
        IssueAt(Conv.ToCore(ground), command);
    }

    private void IssueAt(NVec2 point, PendingCommand command)
    {
        if (_selected.Count == 0 || command == PendingCommand.None) return;
        switch (command)
        {
            case PendingCommand.Attack: StopExplore(); _world.IssueAttackMove(_selected, point); break;
            case PendingCommand.Move: StopExplore(); _world.IssueMove(_selected, point); break;
            case PendingCommand.Patrol: StopExplore(); _world.IssuePatrol(_selected, point); break;
        }
        _markerParent.AddChild(ClickMarker.Create(Conv.ToGodot(point, _terrain.HeightAt(point)), attack: command != PendingCommand.Move));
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
            StopExplore();
            _world.IssueAttack(_selected, enemy.Unit.Id);
            _markerParent.AddChild(ClickMarker.Create(enemy.WorldPosition, attack: true));
            return;
        }

        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;
        StopExplore();
        _world.IssueMove(_selected, Conv.ToCore(ground));
        _markerParent.AddChild(ClickMarker.Create(ground, attack: false));
    }

    /// <summary>Ctrl+우클릭: 공격 이동 (가는 길의 적과 싸우며 이동).</summary>
    private void CommandAttackMove(Vector2 screen)
    {
        if (_selected.Count == 0) return;
        if (_camera.GroundPointFromScreen(screen) is not { } ground) return;
        StopExplore();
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

    /// <summary>전장의 안개 (없으면 모두 보임). 보이지 않는 적은 클릭으로 고를 수 없다.</summary>
    public PlayerSight? Sight { get; set; }

    private IEnumerable<UnitView> AliveViews() => _views.Values.Where(v => !v.Unit.IsDead && (Sight is null || Sight.IsShown(v.Unit)));

    private IEnumerable<UnitView> PlayerViews() => AliveViews().Where(v => v.Unit.Team == PlayerTeam);

    private Vector2 ScreenPos(UnitView view) => _camera.Camera.UnprojectPosition(view.BodyPosition);
}
