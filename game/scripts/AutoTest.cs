using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 자동 검증용 노드. 실행 인자 "-- --autotest" 가 있을 때만 생성된다.
/// 실제 마우스 이벤트를 흉내 내 ① 드래그 선택 ② 우클릭 이동 ③ Ctrl+우클릭 공격 이동을 수행하고
/// 전투가 끝날 때까지 결과를 로그로 남긴 뒤, 결과 문구(승리/패배)가 실제와 맞는지 확인한다.
/// </summary>
public partial class AutoTest : Node
{
    private const float BattleTimeLimit = 120f;

    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private SelectionController _selection = null!;
    private Dictionary<int, UnitView> _views = null!;
    private Func<string> _resultText = null!;
    private float _time;
    private float _battleStart;
    private int _step;
    private bool _failed;
    private NVec2 _moveTarget;
    private int _playerStartCount, _enemyStartCount;

    public static bool Requested => OS.GetCmdlineUserArgs().Contains("--autotest");

    public void Init(GameWorld world, RtsCamera camera, SelectionController selection, Dictionary<int, UnitView> views, Func<string> resultText)
    {
        _world = world;
        _camera = camera;
        _selection = selection;
        _views = views;
        _resultText = resultText;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;

        switch (_step)
        {
            case 0 when _time > 0.3f:
            {
                _playerStartCount = _world.CountAlive(Main.PlayerTeam);
                _enemyStartCount = _world.CountAlive(Main.EnemyTeam);
                var points = PlayerViews().Select(v => _camera.Camera.UnprojectPosition(v.BodyPosition)).ToList();
                var min = new Vector2(points.Min(p => p.X), points.Min(p => p.Y)) - new Vector2(30, 30);
                var max = new Vector2(points.Max(p => p.X), points.Max(p => p.Y)) + new Vector2(30, 30);
                SendMouse(MouseButton.Left, true, min);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = max });
                SendMouse(MouseButton.Left, false, max);
                _step++;
                break;
            }
            case 1 when _time > 0.5f:
            {
                // 입력 이벤트는 다음 프레임에 처리되므로 여기서 선택 결과를 확인한다
                Log($"드래그 선택 결과: {_selection.SelectedCount}/{_playerStartCount}명");
                Check(_selection.SelectedCount == _playerStartCount, "아군 전체가 선택되어야 함");

                _moveTarget = Main.PlayerStart + new NVec2(6, 8);
                var screen = _camera.Camera.UnprojectPosition(Conv.ToGodot(_moveTarget));
                SendMouse(MouseButton.Right, true, screen);
                SendMouse(MouseButton.Right, false, screen);
                _step++;
                break;
            }
            case 2 when _time > 7f:
            {
                var players = _world.Units.Where(u => u.Team == Main.PlayerTeam).ToList();
                float maxDist = players.Max(u => NVec2.Distance(u.Position, _moveTarget));
                int moving = players.Count(u => u.IsMoving);
                Log($"이동 확인: 목표와 최대 거리 {maxDist:F1}m, 이동 중 {moving}명");
                Check(maxDist < 8f && moving == 0, "아군이 목표 근처에 도착해 멈춰야 함");

                // 적 쪽으로 카메라를 옮긴다
                var enemyCenter = Center(Main.EnemyTeam);
                _camera.Position = Conv.ToGodot(enemyCenter);
                _step++;
                break;
            }
            case 3 when _time > 7.3f:
            {
                // 적 진영 중심 땅을 Ctrl+우클릭 → 공격 이동
                var enemyCenter = Center(Main.EnemyTeam);
                var screen = _camera.Camera.UnprojectPosition(Conv.ToGodot(enemyCenter));
                SendMouse(MouseButton.Right, true, screen, ctrl: true);
                SendMouse(MouseButton.Right, false, screen, ctrl: true);
                Log($"공격 이동 명령: 적 진영 중심 ({enemyCenter.X:F0}, {enemyCenter.Y:F0})");
                _battleStart = _time;
                _step++;
                break;
            }
            case 4:
            {
                // 화면은 전장 중심을 따라간다 (프레임 기록 확인용)
                if (_world.Units.Count > 0)
                {
                    var c = _world.Units.Aggregate(NVec2.Zero, (s, u) => s + u.Position) / _world.Units.Count;
                    _camera.Position = _camera.Position.Lerp(Conv.ToGodot(c), 0.05f);
                }

                if (_time - _battleStart < 0.5f) break;
                if (_time - _battleStart < 1f && !_world.Units.Any(u => u.Team == Main.PlayerTeam && u.IsMoving))
                {
                    Check(false, "공격 이동 명령 후 아군이 움직여야 함");
                    _step = 5;
                    break;
                }

                bool finished = _world.CountAlive(Main.PlayerTeam) == 0 || _world.CountAlive(Main.EnemyTeam) == 0;
                if (finished || _time - _battleStart > BattleTimeLimit) _step = 5;
                break;
            }
            case 5:
            {
                int playerAlive = _world.CountAlive(Main.PlayerTeam);
                int enemyAlive = _world.CountAlive(Main.EnemyTeam);
                Log($"전투 결과 ({_time - _battleStart:F1}초): 아군 {playerAlive}/{_playerStartCount}, 적 {enemyAlive}/{_enemyStartCount}");
                Log("생존 아군: " + Survivors(Main.PlayerTeam));
                Log("생존 적군: " + Survivors(Main.EnemyTeam));
                Check(playerAlive == 0 || enemyAlive == 0, $"{BattleTimeLimit}초 안에 한쪽이 전멸해야 함");

                // 결과 문구가 실제 결과와 맞는지 (Main 이 이전 프레임에 갱신해 둠)
                string expected = enemyAlive == 0 ? "승리!" : playerAlive == 0 ? "패배" : "";
                Log($"결과 문구: \"{_resultText()}\" (기대: \"{expected}\")");
                Check(_resultText() == expected, "결과 문구가 실제 승패와 같아야 함");
                GD.Print(_failed ? "[autotest] 실패" : "[autotest] 통과");
                GetTree().Quit(_failed ? 1 : 0);
                _step++;
                break;
            }
        }
    }

    private IEnumerable<UnitView> PlayerViews()
        => _views.Values.Where(v => v.Unit.Team == Main.PlayerTeam && !v.Unit.IsDead);

    private NVec2 Center(int team)
    {
        var units = _world.Units.Where(u => u.Team == team).ToList();
        return units.Aggregate(NVec2.Zero, (s, u) => s + u.Position) / units.Count;
    }

    private string Survivors(int team)
    {
        var groups = _world.Units.Where(u => u.Team == team).GroupBy(u => u.Stats.Name).Select(g => $"{g.Key} {g.Count()}");
        string text = string.Join(", ", groups);
        return text.Length > 0 ? text : "없음";
    }

    private void Check(bool condition, string message)
    {
        if (condition) return;
        _failed = true;
        Log("확인 실패: " + message);
    }

    private static void Log(string message) => GD.Print($"[autotest] {message}");

    private static void SendMouse(MouseButton button, bool pressed, Vector2 position, bool ctrl = false)
    {
        Input.ParseInputEvent(new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = pressed,
            Position = position,
            GlobalPosition = position,
            CtrlPressed = ctrl,
        });
    }
}
