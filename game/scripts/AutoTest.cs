using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 자동 검증용 노드. 실행 인자 "-- --autotest" 가 있을 때만 생성된다.
/// 실제 입력 이벤트를 흉내 내 ① 화면 드래그 선택 ② 우클릭 이동 ③ F2 전군 선택
/// ④ 미니맵 Ctrl+우클릭 공격 이동 ⑤ Q 카메라 회전을 수행하고, 전투가 끝날 때까지 경과·성능을 로그로 남긴 뒤
/// 결과 문구(승리/패배/무승부)가 실제와 맞는지 확인한다.
/// </summary>
public partial class AutoTest : Node
{
    /// <summary>전투 제한 시간 (게임 시간, 초). 느린 프레임에서는 게임 시간이 실제보다 느리게 흐른다.</summary>
    private const float BattleTimeLimit = 400f;

    /// <summary>실제 시간 안전 한도 (초). 너무 느려 게임 시간이 거의 안 흐르는 경우 끝내기 위함.</summary>
    private const float RealTimeLimit = 1500f;
    private const float MoveTimeLimit = 25f;
    private const float ReportInterval = 5f;

    /// <summary>전투 중 대기 유닛에게 공격 이동을 다시 내리는 간격 (게임 시간, 초). 플레이어·AI 흉내.</summary>
    private const float ReorderInterval = 15f;

    private Main _main = null!;
    private float _time;
    private float _stepStart;
    private float _nextReport;
    private int _step;
    private bool _hotkeyStopPending;
    private bool _failed;
    private NVec2 _moveTarget;
    private List<int> _movedIds = new();
    private Dictionary<int, int> _startCounts = new();
    private double _battleTickMs;
    private int _battleTicks;
    private double _battleMaxTickMs;
    private float _yawBefore;
    private double _battleGameStart;
    private float _nextReorder;
    private float _battleRealStart;
    private int _minimapCommandsBefore;
    private bool _minimapChecked;

    public static bool Requested => OS.GetCmdlineUserArgs().Contains("--autotest");

    private GameWorld World => _main.World;
    private RtsCamera Camera => _main.Camera;
    private SelectionController Selection => _main.Selection;

    public void Init(Main main) => _main = main;

    public override void _Ready()
    {
        // 헤드리스 실행에서도 프로젝트 기준 해상도로 맞춘다 (창이 작으면 미니맵이 화면 대부분을 덮는다)
        // 창 모드에서는 Main.FitWindowToScreen 이 모니터에 맞춰 다시 줄일 수 있다
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 900);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;

        switch (_step)
        {
            case 0 when _time > 0.3f:
            {
                foreach (int t in Enumerable.Range(0, _main.TeamCount)) _startCounts[t] = World.CountAlive(t);
                Log($"시작: 시드 {_main.Seed}, 팀 {_main.TeamCount}, 팀당 {_main.UnitsPerTeam}기, 전체 {World.Units.Count}기");

                // 화면 가운데 영역을 드래그. 미니맵(입력을 가로채는 Control)과 겹치지 않게 오른쪽으로 비킨다.
                var size = GetViewport().GetVisibleRect().Size;
                var minimapRect = _main.Minimap.GetGlobalRect();
                Log($"화면 {size.X:F0}×{size.Y:F0}, 미니맵 위치 ({minimapRect.Position.X:F0}, {minimapRect.Position.Y:F0}) 크기 {minimapRect.Size.X:F0}");
                Check(new Rect2(Vector2.Zero, size).Encloses(minimapRect), "미니맵이 화면 안에 있어야 함");
                var min = size * 0.3f;
                var max = size * 0.7f;
                if (new Rect2(min, max - min).Intersects(minimapRect)) min.X = Mathf.Min(max.X - 4f, minimapRect.End.X + 4f);
                var rect = new Rect2(min, max - min);
                Check(!rect.Intersects(minimapRect), "드래그 영역이 미니맵과 겹치지 않아야 함");
                _movedIds = PlayerViews()
                    .Where(v => !Camera.Camera.IsPositionBehind(v.BodyPosition)
                                && rect.HasPoint(Camera.Camera.UnprojectPosition(v.BodyPosition)))
                    .Select(v => v.Unit.Id).ToList();

                SendMouse(MouseButton.Left, true, min);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = max, GlobalPosition = max });
                SendMouse(MouseButton.Left, false, max);
                Next();
                break;
            }
            case 1 when _time > 0.5f:
            {
                // 입력 이벤트는 다음 프레임에 처리되므로 여기서 선택 결과를 확인한다
                int expected = _movedIds.Count;
                int selected = Selection.SelectedCount;
                Log($"드래그 선택 결과: {selected}명 (화면 영역 안 아군 {expected}명)");
                Check(expected > 0, "화면 가운데에 아군이 보여야 함");
                Check(selected > 0 && Math.Abs(selected - expected) <= Math.Max(2, expected / 50),
                      "드래그 영역 안의 아군이 선택되어야 함");
                _movedIds = Selection.Selected.ToList();

                // 맵 중심 쪽으로 12m 이동
                var start = _main.StartOf(Main.PlayerTeam);
                _moveTarget = start + NVec2.Normalize(-start) * 12f;
                var screen = Camera.Camera.UnprojectPosition(Conv.ToGodot(_moveTarget));
                SendMouse(MouseButton.Right, true, screen);
                SendMouse(MouseButton.Right, false, screen);
                Next();
                break;
            }
            case 2 when _time - _stepStart > 1f:
            {
                var movers = _movedIds.Select(World.Find).OfType<Unit>().ToList();
                if (movers.Count == 0)
                {
                    Check(false, "이동 확인 대상(선택된 아군)이 0명");
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.F2, Pressed = true });
                    Next();
                    break;
                }
                bool stopped = movers.All(u => !u.IsMoving);
                if (!stopped && _time - _stepStart < MoveTimeLimit) break;

                float side = MathF.Ceiling(MathF.Sqrt(Math.Max(1, movers.Count))) * 1.1f;
                float allowed = side * 0.71f + 6f;
                float maxDist = movers.Count == 0 ? 0 : movers.Max(u => NVec2.Distance(u.Position, _moveTarget));
                Log($"이동 확인 ({_time - _stepStart:F1}초): 목표와 최대 거리 {maxDist:F1}m (허용 {allowed:F1}m), 이동 중 {movers.Count(u => u.IsMoving)}명");
                Check(stopped && maxDist <= allowed, "선택한 아군이 목표 근처에 도착해 멈춰야 함");

                // 단축키 P(순찰) → 좌클릭으로 지점 지정
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.P, Pressed = true });
                Next();
                break;
            }
            case 3 when _time - _stepStart > 0.2f:
            {
                Check(Selection.Pending == PendingCommand.Patrol, "P 를 누르면 순찰 지점 지정 대기여야 함");
                var start = _main.StartOf(Main.PlayerTeam);
                var patrolPoint = start + NVec2.Normalize(-start) * 20f;
                var screen = Camera.Camera.UnprojectPosition(Conv.ToGodot(patrolPoint));
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                Next();
                break;
            }
            case 4 when _time - _stepStart > 0.5f:
            {
                var movers = _movedIds.Select(World.Find).OfType<Unit>().ToList();
                int patrolling = movers.Count(u => u.IsPatrolling);
                Log($"단축키 P 순찰: {patrolling}/{movers.Count}명 순찰 중, 선택 유지 {Selection.SelectedCount}명");
                Check(Selection.Pending == PendingCommand.None, "좌클릭 후 대기 상태가 풀려야 함");
                Check(movers.Count > 0 && patrolling == movers.Count, "선택한 아군이 모두 순찰해야 함 (좌클릭이 선택을 바꾸지 않아야 함)");

                // 단축키 S(정지)
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.S, Pressed = true });
                _hotkeyStopPending = true;
                Next();
                break;
            }
            case 5 when _time - _stepStart > 0.2f:
            {
                if (_hotkeyStopPending)
                {
                    // S 처리 확인 후 F2 전군 선택
                    var movers = _movedIds.Select(World.Find).OfType<Unit>().ToList();
                    int patrolling = movers.Count(u => u.IsPatrolling);
                    Log($"단축키 S 정지: 순찰 중 {patrolling}명");
                    Check(patrolling == 0, "S 를 누르면 순찰이 끝나야 함");
                    _hotkeyStopPending = false;
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.F2, Pressed = true });
                    _stepStart = _time;
                    break;
                }
                int alive = World.CountAlive(Main.PlayerTeam);
                Log($"F2 전군 선택: {Selection.SelectedCount}/{alive}명");
                Check(Selection.SelectedCount == alive, "F2 로 살아 있는 아군 전체가 선택되어야 함");

                // 단축키 A → 가장 가까운 적 시작 지점을 미니맵에서 좌클릭 → 공격 이동
                var me = _main.StartOf(Main.PlayerTeam);
                var target = Enumerable.Range(0, _main.TeamCount).Where(t => t != Main.PlayerTeam)
                    .Select(_main.StartOf).MinBy(p => NVec2.Distance(p, me));
                var screen = _main.Minimap.MapToScreen(target);
                _minimapCommandsBefore = _main.Minimap.CommandsReceived;
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.A, Pressed = true });
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                Log($"단축키 A + 미니맵 좌클릭 공격 이동 명령: ({target.X:F0}, {target.Y:F0}) → 화면 ({screen.X:F0}, {screen.Y:F0})");

                // 다른 팀은 AI 가 없으므로 맵 중심으로 공격 이동시켜 난전을 만든다
                foreach (int t in Enumerable.Range(0, _main.TeamCount).Where(t => t != Main.PlayerTeam))
                    World.IssueAttackMove(World.Units.Where(u => u.Team == t).Select(u => u.Id).ToList(), NVec2.Zero);

                _nextReport = ReportInterval;
                _nextReorder = ReorderInterval;
                _battleGameStart = _main.GameTime;
                _battleRealStart = _time;
                World.Profile.Reset();
                Next();
                break;
            }
            case 6:
            {
                float realElapsed = _time - _stepStart;
                float elapsed = (float)(_main.GameTime - _battleGameStart);   // 게임 시간
                if (!_minimapChecked && elapsed > 0.2f)
                {
                    _minimapChecked = true;
                    Check(_main.Minimap.CommandsReceived > _minimapCommandsBefore, "미니맵이 A 단축키 명령을 받아야 함");
                }
                _battleTickMs += _main.LastTickMs;
                _battleMaxTickMs = Math.Max(_battleMaxTickMs, _main.LastTickMs);
                _battleTicks++;

                // 화면은 아군 중심을 따라간다 (프레임 기록 확인용)
                var mine = World.Units.Where(u => u.Team == Main.PlayerTeam).ToList();
                var follow = mine.Count > 0 ? mine : World.Units.ToList();
                if (follow.Count > 0)
                {
                    var c = follow.Aggregate(NVec2.Zero, (s, u) => s + u.Position) / follow.Count;
                    Camera.CenterOn(Camera.Position.Lerp(Conv.ToGodot(c), 0.05f));
                }

                if (elapsed > 0.5f && elapsed < 1f && !World.Units.Any(u => u.Team == Main.PlayerTeam && u.IsMoving))
                {
                    Check(false, "미니맵 공격 이동 명령 후 아군이 움직여야 함");
                    Next();
                    break;
                }

                if (elapsed >= _nextReorder)
                {
                    _nextReorder += ReorderInterval;
                    ReorderIdleUnits();
                }

                if (elapsed >= _nextReport)
                {
                    _nextReport += ReportInterval;
                    Log($"게임 {elapsed:F0}초 (실제 {realElapsed:F0}초): {Counts()} | 프레임당 Tick 평균 {_battleTickMs / Math.Max(1, _battleTicks):F2}ms 최대 {_battleMaxTickMs:F2}ms, 그리기 {_main.RenderMs:F1}ms, FPS {Engine.GetFramesPerSecond()}");
                    Log($"  대기(대상 없음·정지): {Idle()}");
                    Log($"  단계별: {World.Profile.Report()}");
                    World.Profile.Reset();
                }

                int teamsLeft = Enumerable.Range(0, _main.TeamCount).Count(t => World.CountAlive(t) > 0);
                if (teamsLeft <= 1 || elapsed > BattleTimeLimit || realElapsed > RealTimeLimit) Next();
                break;
            }
            case 7:
            {
                Log($"전투 결과 (게임 {_main.GameTime - _battleGameStart:F1}초, 실제 {_time - _battleRealStart:F1}초): {Counts()}");
                foreach (int t in Enumerable.Range(0, _main.TeamCount))
                    Log($"생존 팀{t}: {Survivors(t)}");

                int teamsLeft = Enumerable.Range(0, _main.TeamCount).Count(t => World.CountAlive(t) > 0);
                Check(teamsLeft <= 1, $"게임 시간 {BattleTimeLimit}초 안에 한 팀만 남거나 모두 전멸해야 함");

                // 결과 문구가 실제 결과와 맞는지 (Main 이 이전 프레임에 갱신해 둠)
                int player = World.CountAlive(Main.PlayerTeam);
                int others = Enumerable.Range(0, _main.TeamCount).Where(t => t != Main.PlayerTeam).Sum(World.CountAlive);
                string expected = player == 0 && others == 0 ? "무승부" : others == 0 ? "승리!" : player == 0 ? "패배" : "";
                Log($"결과 문구: \"{_main.ResultText}\" (기대: \"{expected}\")");
                Check(_main.ResultText == expected, "결과 문구가 실제 결과와 같아야 함");

                Log($"성능: 전투 중 Tick 평균 {_battleTickMs / Math.Max(1, _battleTicks):F2}ms, 최대 {_battleMaxTickMs:F2}ms ({_battleTicks}프레임), 전체 평균 {_main.TotalTickMs / Math.Max(1, _main.TickCount):F2}ms");

                // 카메라 회전: 기본 45°(-45) 에서 Q 한 번 → 0°
                Check(Mathf.IsEqualApprox(Camera.Yaw, -45f), $"카메라 기본 각도는 -45° 여야 함 (현재 {Camera.Yaw:F1})");
                _yawBefore = Camera.Yaw;
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Q, Pressed = true });
                Next();
                break;
            }
            case 8 when _time - _stepStart > 0.6f:
            {
                Log($"카메라 회전: {_yawBefore:F1}° → {Camera.Yaw:F1}° (Q)");
                Check(Mathf.IsEqualApprox(Camera.Yaw, _yawBefore + 45f), "Q 를 누르면 카메라가 45° 돌아야 함");
                GD.Print(_failed ? "[autotest] 실패" : "[autotest] 통과");
                GetTree().Quit(_failed ? 1 : 0);
                _step++;
                break;
            }
        }
    }

    /// <summary>대상이 없고 멈춰 있는 유닛 (교전하지 않고 서 있는 유닛).</summary>
    private static bool IsIdle(Unit u) => u.AttackTargetId is null && !u.IsMoving;

    private string Idle()
        => string.Join(", ", Enumerable.Range(0, _main.TeamCount)
            .Select(t => $"팀{t} {World.Units.Count(u => u.Team == t && IsIdle(u))}/{World.CountAlive(t)}"));

    /// <summary>
    /// 팀마다 대기 유닛을 모아, 그 무리 중심에서 가장 가까운 적 유닛 위치로 공격 이동시킨다.
    /// 명령을 다시 내리는 플레이어·AI 가 없으면 목적지에 도착한 뒤 시야 밖 적을 찾아가지 않기 때문.
    /// </summary>
    private void ReorderIdleUnits()
    {
        for (int t = 0; t < _main.TeamCount; t++)
        {
            int team = t;
            var idle = World.Units.Where(u => u.Team == team && IsIdle(u)).ToList();
            if (idle.Count == 0) continue;
            var center = idle.Aggregate(NVec2.Zero, (s, u) => s + u.Position) / idle.Count;
            var enemy = World.Units.Where(u => u.Team != team).MinBy(u => NVec2.DistanceSquared(u.Position, center));
            if (enemy is null) continue;
            World.IssueAttackMove(idle.Select(u => u.Id).ToList(), enemy.Position);
            Log($"재명령: 팀{team} 대기 {idle.Count}기 → 가장 가까운 적 ({enemy.Position.X:F0}, {enemy.Position.Y:F0})");
        }
    }

    private void Next()
    {
        _step++;
        _stepStart = _time;
    }

    private IEnumerable<UnitView> PlayerViews()
        => _main.Views.Values.Where(v => v.Unit.Team == Main.PlayerTeam && !v.Unit.IsDead);

    private string Counts()
        => string.Join(", ", Enumerable.Range(0, _main.TeamCount).Select(t => $"팀{t} {World.CountAlive(t)}/{_startCounts.GetValueOrDefault(t)}"));

    private string Survivors(int team)
    {
        var groups = World.Units.Where(u => u.Team == team).GroupBy(u => u.Stats.Name).Select(g => $"{g.Key} {g.Count()}");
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
