using Godot;
using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 자동 검증용 노드. 실행 인자 "-- --autotest" 가 있을 때만 생성된다.
/// 실제 마우스 이벤트를 흉내 내 드래그 선택 → 우클릭 이동을 수행하고 결과를 로그로 남긴다.
/// </summary>
public partial class AutoTest : Node
{
    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private SelectionController _selection = null!;
    private float _time;
    private int _step;
    private Vector3 _moveTarget;

    public static bool Requested => OS.GetCmdlineUserArgs().Contains("--autotest");

    public void Init(GameWorld world, RtsCamera camera, SelectionController selection)
    {
        _world = world;
        _camera = camera;
        _selection = selection;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;

        if (_step == 0 && _time > 0.2f)
        {
            // 아군 전체를 감싸는 사각형으로 드래그
            var points = _world.Units.Where(u => u.Team == _selection.PlayerTeam)
                .Select(u => _camera.Camera.UnprojectPosition(Conv.ToGodot(u.Position, 1f))).ToList();
            var min = new Vector2(points.Min(p => p.X), points.Min(p => p.Y)) - new Vector2(30, 30);
            var max = new Vector2(points.Max(p => p.X), points.Max(p => p.Y)) + new Vector2(30, 30);
            SendMouse(MouseButton.Left, true, min);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = max });
            SendMouse(MouseButton.Left, false, max);
            _step++;
        }
        else if (_step == 1 && _time > 0.4f)
        {
            // 입력 이벤트는 다음 프레임에 처리되므로 여기서 선택 결과를 확인한다
            GD.Print($"[autotest] 드래그 선택 결과: {_selection.SelectedCount}명");
            var screen = GetViewport().GetVisibleRect().Size * new Vector2(0.75f, 0.35f);
            _moveTarget = _camera.GroundPointFromScreen(screen) ?? Vector3.Zero;
            SendMouse(MouseButton.Right, true, screen);
            SendMouse(MouseButton.Right, false, screen);
            GD.Print($"[autotest] 이동 명령 지점: {_moveTarget}");
            _step++;
        }
        else if (_step == 2 && _time > 1.6f)
        {
            int moving = _world.Units.Count(u => u.IsMoving);
            GD.Print($"[autotest] 1.2초 후 이동 중인 유닛: {moving}명");
            _step++;
        }
        else if (_step == 3 && _time > 8f)
        {
            var players = _world.Units.Where(u => u.Team == _selection.PlayerTeam).ToList();
            var target = Conv.ToCore(_moveTarget);
            float maxDist = players.Max(u => System.Numerics.Vector2.Distance(u.Position, target));
            int stillMoving = players.Count(u => u.IsMoving);
            GD.Print($"[autotest] 도착 확인: 목표와 최대 거리 {maxDist:F2}m, 아직 이동 중 {stillMoving}명");
            GD.Print(maxDist < 3f && stillMoving == 0 ? "[autotest] 통과" : "[autotest] 실패");
            GetTree().Quit();
        }
    }

    private static void SendMouse(MouseButton button, bool pressed, Vector2 position)
    {
        Input.ParseInputEvent(new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = pressed,
            Position = position,
            GlobalPosition = position,
        });
    }
}
