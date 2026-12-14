using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 자동 검증용 노드. 실행 인자 "-- --autotest" 가 있을 때만 생성된다.
/// 실제 입력 이벤트를 흉내 내 ① 화면 드래그 선택 ② 우클릭 이동 ③ ` 전군 선택 (부대 카드 F1·미지정 카드 확인 포함)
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

    private Main _main = null!;
    private float _time;
    private float _stepStart;
    private float _nextReport;
    private double _frameMaxMs;      // 보고 구간 안에서 가장 긴 프레임 (ms)
    private int _slowFrames;         // 보고 구간 안에서 50ms 를 넘긴 프레임 수
    private int[] _gcBefore = new int[3];
    private int _step;
    private bool _hotkeyStopPending;
    private int _subStep;
    private int _groupSize;
    private int _squadExpect;
    private int _exploreTripsBefore;

    private static float Vector2Distance(Unit a, Unit b) => System.Numerics.Vector2.Distance(a.Position, b.Position);
    private int _exploreWaits;
    private NVec2 _minimapPoint;
    private bool _failed;
    private NVec2 _moveTarget;
    private List<int> _movedIds = new();
    private Dictionary<int, int> _startCounts = new();
    private double _battleTickMs;
    private int _battleTicks;
    private double _battleMaxTickMs;
    private float _yawBefore;
    private double _battleGameStart;
    private float _battleRealStart;
    private double _battleDroppedStart;
    private bool _followCamera = true;
    private Vector3? _lastFollowPos;
    private int _minimapCommandsBefore;
    private bool _minimapChecked;
    private bool _quitRequested;
    private double _menuGameTime = -1;
    private float _menuYaw;

    public static bool Requested => OS.GetCmdlineUserArgs().Contains("--autotest");

    private GameWorld World => _main.World;
    private RtsCamera Camera => _main.Camera;
    private SelectionController Selection => _main.Selection;

    public void Init(Main main)
    {
        _main = main;
        Camera.EdgeScrollEnabled = false;   // 실제 마우스가 화면 가장자리에 있으면 카메라가 흘러가 확인이 틀어진다
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        // GPU·CPU 렌더 시간 측정 (끊김 원인 확인용, 헤드리스에서는 0)
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);   // F10 메뉴로 일시 정지한 동안에도 확인을 이어 간다
        // 헤드리스 실행에서도 프로젝트 기준 해상도로 맞춘다 (창이 작으면 미니맵이 화면 대부분을 덮는다)
        // 창 모드에서는 Main.FitWindowToScreen 이 모니터에 맞춰 다시 줄일 수 있다
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 900);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _frameMaxMs = Math.Max(_frameMaxMs, delta * 1000);
        if (delta > 0.05) _slowFrames++;

        switch (_step)
        {
            case 0 when _time > 0.3f:
            {
                foreach (int t in Enumerable.Range(0, _main.TeamCount)) _startCounts[t] = World.CountAlive(t);
                Log($"시작: 시드 {_main.Seed}, 팀 {_main.TeamCount}, 팀당 {_main.UnitsPerTeam}기, 전체 {World.Units.Count}기, 나무 {_main.GetNodeOrNull<ForestView>("Terrain/Forest")?.TreeCount ?? -1}그루");

                // 시야: 시작 시 자기 진영은 보이고 적 진영은 미탐색 (화면 공개 여부와 별개로 Core 시야 격자는 계산됨)
                var vision = _main.Sight.Vision;
                var enemyStart = _main.StartOf(1);
                Log($"시야: 안개 {(_main.Sight.FogEnabled ? "켜짐" : "꺼짐")}, 자기 진영 {vision.At(_main.StartOf(Main.PlayerTeam))}, 적 진영 {vision.At(enemyStart)}");
                Check(vision.At(_main.StartOf(Main.PlayerTeam)) == Visibility.Visible, "자기 진영은 시작부터 보여야 함");
                Check(vision.At(enemyStart) == Visibility.Unexplored, "적 진영은 시작 시 미탐색이어야 함");
                if (_main.Sight.FogEnabled)
                {
                    var enemy = World.Units.First(u => u.Team == 1);
                    int shownEnemies = World.Units.Count(u => u.Team != Main.PlayerTeam && _main.Sight.IsShown(u));
                    Log($"안개: 화면에 보이는 적 {shownEnemies}기 / 적 전체 {World.Units.Count(u => u.Team != Main.PlayerTeam)}기");
                    Check(!_main.Sight.IsShown(enemy), "안개가 켜지면 시야 밖 적은 화면에 보이지 않아야 함");
                }

                // 요충지: 맵에 고지·협로·협곡이 있고, 안개가 켜져 있으면 시작 때는 일부만 안다
                var intel = _main.Intel;
                Log($"요충지: {string.Join(", ", intel.Strategic.Points.Select(p => p.Label))} | 아는 곳 {intel.KnownCount}/{intel.Strategic.Points.Count}");
                Check(intel.Strategic.Points.Count > 0, "생성된 맵에 요충지가 하나 이상 있어야 함");
                if (_main.Sight.FogEnabled)
                    Check(intel.KnownCount < intel.Strategic.Points.Count, "안개가 켜지면 시작 때 모든 요충지를 알면 안 됨");

                // 지형 생성: 산 단계는 가장자리 1단계부터 이어지고, 절벽은 드물고, 강·협곡이 있다
                CheckTerrain();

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
                Send(new InputEventMouseMotion { Position = max, GlobalPosition = max });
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
                    Send(new InputEventKey { Keycode = Key.Quoteleft, Pressed = true });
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
                Send(new InputEventKey { Keycode = Key.P, Pressed = true });
                Next();
                break;
            }
            case 3 when _time - _stepStart > 0.2f:
            {
                Check(Selection.Pending == PendingCommand.Patrol, "P 를 누르면 순찰 지점 지정 대기여야 함");

                // 하단 병종 카드: 선택한 유닛의 병종마다 한 장
                var selectedTypes = Selection.Selected.Select(World.Find).OfType<Unit>().Select(u => u.Stats.Name).Distinct().OrderBy(n => n).ToList();
                var cardNames = _main.UnitCards.CardNames.OrderBy(n => n).ToList();
                Log($"병종 카드: {cardNames.Count}장 ({string.Join(", ", cardNames)}), 선택 병종 {selectedTypes.Count}종");
                Check(selectedTypes.Count > 0 && cardNames.SequenceEqual(selectedTypes), "선택한 병종마다 하단 카드가 한 장씩 있어야 함");
                var cardsRect = _main.UnitCards.GetGlobalRect();
                Check(!cardsRect.Intersects(_main.Minimap.GetGlobalRect()), "병종 카드가 미니맵과 겹치면 안 됨");
                var screenSize = GetViewport().GetVisibleRect().Size;
                var cardTops = _main.UnitCards.GetChildren().OfType<Control>().SelectMany(c => c.GetChildren().OfType<Control>())
                    .Select(c => Mathf.RoundToInt(c.GlobalPosition.Y + c.Size.Y)).Distinct().Count();
                Log($"병종 카드 배치: 폭 {_main.UnitCards.CardWidthNow:F0}px, 영역 ({cardsRect.Position.X:F0}, {cardsRect.Position.Y:F0}) 크기 {cardsRect.Size.X:F0}×{cardsRect.Size.Y:F0} (화면 {screenSize.X:F0}×{screenSize.Y:F0}), 아래 끝 {cardTops}가지");
                Check(cardsRect.End.X <= screenSize.X + 0.5f, "병종 카드가 화면 오른쪽을 넘으면 안 됨 (한 줄에 다 들어가야 함)");
                Check(cardTops == 1, "병종 카드는 한 줄이어야 함");
                Check(cardsRect.Size.Y <= _main.Minimap.GetGlobalRect().Size.Y + 1f, "병종 카드 높이는 미니맵 높이를 넘지 않아야 함");

                // 줌: 휠 위로 줌인은 되고, 기본 크기보다 줌아웃은 안 된다
                for (int i = 0; i < 20; i++) Camera.ZoomIn();
                Camera.SnapZoom();
                float zoomedIn = Camera.CurrentViewSize;
                for (int i = 0; i < 20; i++) Camera.ZoomOut();
                Camera.SnapZoom();
                Log($"줌: 줌인 최대 {zoomedIn:F1}m, 줌아웃 최대 {Camera.CurrentViewSize:F1}m (기본 {RtsCamera.ViewSize}m)");
                Check(Mathf.IsEqualApprox(zoomedIn, RtsCamera.MinViewSize), "휠 위로 줌인되어야 함");
                Check(Mathf.IsEqualApprox(Camera.CurrentViewSize, RtsCamera.ViewSize), "줌아웃은 기본 화면 크기까지만 되어야 함");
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
                Send(new InputEventKey { Keycode = Key.S, Pressed = true });
                _hotkeyStopPending = true;
                Next();
                break;
            }
            case 5 when _time - _stepStart > 0.2f:
            {
                // 단축키 S → 부대 지정 → 미니맵 좌클릭 확인을 단계별로 (매 단계 사이에 한 프레임 이상 둔다)
                if (_subStep < 11)
                {
                    RunHotkeySubStep();
                    _stepStart = _time;
                    break;
                }
                int alive = World.CountAlive(Main.PlayerTeam);
                Log($"` 전군 선택: {Selection.SelectedCount}/{alive}명");
                Check(Selection.SelectedCount == alive, "` 키로 살아 있는 아군 전체가 선택되어야 함");

                // 단축키 A → 가장 가까운 적 시작 지점을 미니맵에서 좌클릭 → 공격 이동
                var me = _main.StartOf(Main.PlayerTeam);
                var target = Enumerable.Range(0, _main.TeamCount).Where(t => t != Main.PlayerTeam)
                    .Select(_main.StartOf).MinBy(p => NVec2.Distance(p, me));
                var screen = _main.Minimap.MapToScreen(target);
                _minimapCommandsBefore = _main.Minimap.CommandsReceived;
                Send(new InputEventKey { Keycode = Key.A, Pressed = true });
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                Log($"단축키 A + 미니맵 좌클릭 공격 이동 명령: ({target.X:F0}, {target.Y:F0}) → 화면 ({screen.X:F0}, {screen.Y:F0})");

                // 기본 AI 를 켠다: 다른 팀은 물론, 플레이어 팀도 도착 후 대기하는 유닛을 AI 가 다시 적에게 보낸다
                _main.Ais.Add(new TeamAi(World, Main.PlayerTeam));
                _main.AiEnabled = true;
                Log($"기본 AI 켬: 팀 {string.Join(", ", _main.Ais.Select(a => a.Team))}, {TeamAi.DefaultInterval}초마다 판단");

                _nextReport = ReportInterval;
                _battleGameStart = _main.GameTime;
                _battleRealStart = _time;
                _battleDroppedStart = _main.DroppedRealTime;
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

                // 화면은 아군 중심을 따라간다 (프레임 기록 확인용).
                // 사람이 창에서 카메라를 움직이면(미니맵 클릭·방향키 등) 그때부터 따라가지 않는다 — 끌어당기면 조작이 안 먹는 것처럼 보인다.
                if (_followCamera && _lastFollowPos is { } last && Camera.Position.DistanceTo(last) > 0.01f)
                {
                    _followCamera = false;
                    Log("사람이 카메라를 움직여 아군 따라가기를 멈춤");
                }
                var mine = World.Units.Where(u => u.Team == Main.PlayerTeam).ToList();
                var follow = mine.Count > 0 ? mine : World.Units.ToList();
                if (_followCamera && follow.Count > 0)
                {
                    var c = follow.Aggregate(NVec2.Zero, (s, u) => s + u.Position) / follow.Count;
                    Camera.CenterOn(Camera.Position.Lerp(Conv.ToGodot(c), 0.05f));
                    _lastFollowPos = Camera.Position;
                }

                if (elapsed > 0.5f && elapsed < 1f && !World.Units.Any(u => u.Team == Main.PlayerTeam && u.IsMoving))
                {
                    Check(false, "미니맵 공격 이동 명령 후 아군이 움직여야 함");
                    Next();
                    break;
                }


                if (elapsed >= _nextReport)
                {
                    _nextReport += ReportInterval;
                    Log($"게임 {elapsed:F0}초 (실제 {realElapsed:F0}초): {Counts()} | 프레임당 Tick 평균 {_battleTickMs / Math.Max(1, _battleTicks):F2}ms 최대 {_battleMaxTickMs:F2}ms, 그리기 {_main.RenderMs:F1}ms ({_main.RenderBreakdown}), FPS {Engine.GetFramesPerSecond()}");
                    LogFrameStats();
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

                // 게임 속도: 느린 프레임에서 따라잡기 상한 때문에 버린 실제 시간을 빼면 게임 시간은 정확히 실제 시간의 GameSpeed 배여야 한다.
                // 버린 시간 비율은 성능 지표로 따로 남긴다 (CPU 경합·흐름장 생성 순간에 늘어남).
                double real = _time - _battleRealStart;
                double dropped = _main.DroppedRealTime - _battleDroppedStart;
                double game = _main.GameTime - _battleGameStart;
                double rawRatio = game / Math.Max(1e-3, real);
                double speedRatio = game / Math.Max(1e-3, real - dropped);
                Log($"게임 속도: 게임/실제 시간 = {rawRatio:F2}, 느린 프레임에서 버린 {dropped:F1}초({dropped / Math.Max(1e-3, real) * 100:F0}%)를 빼면 {speedRatio:F3} (설정 ×{Main.GameSpeed})");
                Check(Math.Abs(speedRatio - Main.GameSpeed) < 0.02, "게임 시간이 설정한 게임 속도로 흘러야 함");

                foreach (var ai in _main.Ais)
                    Log($"AI 팀{ai.Team}: 판단 {ai.Thinks}회, 그룹 명령 {ai.OrdersIssued}회, 명령한 유닛 {ai.UnitsOrdered}기, 정찰 보냄 {ai.ScoutsSent}기, 적 정찰대 사냥꾼 {ai.HuntersSent}기");
                Log($"정찰 정보: 아는 요충지 {_main.Intel.KnownCount}/{_main.Intel.Strategic.Points.Count}, 적 마지막 목격 {_main.Intel.Sightings.StaleCount}곳 (보이는 중 포함 {_main.Intel.Sightings.Count})");
                Check(_main.Ais.Where(a => a.Team != Main.PlayerTeam).All(a => a.ScoutsSent > 0), "다른 팀 AI 는 정찰대를 자동 탐색에 보내야 함");

                // 정찰 다듬기: 주둔 보너스·숲 은신·AI 실제 게임 모드·자동 탐색 회피 (기능 확인)
                int heldUnits = World.Units.Count(u => !u.IsDead && u.HeldPoint is not null);
                int concealed = World.Units.Count(u => !u.IsDead && u.Concealed);
                Log($"정찰 다듬기: 실제 게임 모드 {Main.RealGame}, 주둔 보너스 받는 유닛 {heldUnits}기, 숲 은신 {concealed}기, 주둔 팀 [{string.Join(",", World.StrategicHolders)}], " +
                    $"AI 요충지 확보 보낸 유닛 [{string.Join(",", _main.Ais.Select(a => $"팀{a.Team} {a.GarrisonUnitsSent}"))}], 아는 적 무리 [{string.Join(",", _main.Ais.Select(a => $"팀{a.Team} {a.KnownEnemyGroups}"))}], " +
                    $"탐색 회피 {_main.Explorers.Sum(e => e.Evasions)}회");
                Check(World.StrategicHolders.Length == _main.Intel.Strategic.Points.Count, "주둔 판정이 GameWorld 에서 돌아야 함");
                Check(_main.Ais.Where(a => a.Team != Main.PlayerTeam).All(a => a.UseFog == Main.RealGame && a.SeizeStrategicPoints == Main.RealGame),
                    "실제 게임 모드에서만 AI 가 안개를 따르고 요충지를 확보해야 함");
                if (Main.RealGame)
                    Check(_main.Ais.Where(a => a.Team != Main.PlayerTeam).All(a => a.GarrisonUnitsSent > 0), "실제 게임 AI 는 아는 요충지에 주둔 병력을 보내야 함");
                Check(_main.Ais.Count == _main.TeamCount, "모든 팀에 기본 AI 가 있어야 함");
                Check(_main.Ais.All(a => a.Thinks > 0), "기본 AI 가 전투 중 판단해야 함");
                Check(_main.Ais.Where(a => a.Team != Main.PlayerTeam).All(a => a.OrdersIssued > 0), "다른 팀 AI 는 적에게 공격 이동 명령을 내려야 함");

                int teamsLeft = Enumerable.Range(0, _main.TeamCount).Count(t => World.CountAlive(t) > 0);
                // 전투 끝까지 확인은 시뮬레이터에서만 (실제 게임 AI 는 안개 속에서 요충지를 지키므로 다르게 흘러간다. 전투 테스트는 밸런스 조정 때)
                if (!Main.RealGame)
                    Check(teamsLeft <= 1, $"게임 시간 {BattleTimeLimit}초 안에 한 팀만 남거나 모두 전멸해야 함");
                if (teamsLeft > 1)
                {
                    // 끝나지 않았으면 가장 적게 남은 팀의 유닛이 무엇을 하는지 남긴다 (원인 확인용)
                    int weakest = Enumerable.Range(0, _main.TeamCount).Where(t => World.CountAlive(t) > 0).MinBy(t => World.CountAlive(t));
                    foreach (var u in World.Units.Where(u => u.Team == weakest && !u.IsDead).Take(10))
                    {
                        var target = u.AttackTargetId is int tid ? World.Find(tid) : null;
                        string targetText = target is null ? "-" : $"#{target.Id}(팀{target.Team} {target.Stats.Name} {Vector2Distance(u, target):F1}m, {World.Terrain.InfoAt(target.Position).Name}, 체력 {target.Hp:F0} 예약피해 {target.IncomingDamage:F0}, 대상 {target.AttackTargetId?.ToString() ?? "-"})";
                        Log($"    #{u.Id} 체력 {u.Hp:F0}/{u.Stats.MaxHp:F0} 예약피해 {u.IncomingDamage:F0}");
                        var nearestEnemy = World.Units.Where(e => !e.IsDead && e.Team != weakest).MinBy(e => Vector2Distance(u, e));
                        Log($"  남은 팀{weakest} {u.Stats.Name} #{u.Id}: 위치 {u.Position:F0}, 탐색 {u.AutoExplore}, 이동 {u.MoveTarget?.ToString("F0") ?? "-"}, 공격대상 {targetText}, 움직이는 중 {u.IsMoving}, 지형 {World.Terrain.InfoAt(u.Position).Name}, 가장 가까운 적 {(nearestEnemy is null ? "-" : $"#{nearestEnemy.Id} {Vector2Distance(u, nearestEnemy):F0}m 대상 {nearestEnemy.AttackTargetId?.ToString() ?? "-"} 이동 {nearestEnemy.MoveTarget?.ToString("F0") ?? "-"} 움직임 {nearestEnemy.IsMoving}")}");
                    }
                }

                // 결과 문구가 실제 결과와 맞는지 (Main 이 이전 프레임에 갱신해 둠)
                int player = World.CountAlive(Main.PlayerTeam);
                int others = Enumerable.Range(0, _main.TeamCount).Where(t => t != Main.PlayerTeam).Sum(World.CountAlive);
                string expected = player == 0 && others == 0 ? "무승부" : others == 0 ? "승리!" : player == 0 ? "패배" : "";
                Log($"결과 문구: \"{_main.ResultText}\" (기대: \"{expected}\")");
                Check(_main.ResultText == expected, "결과 문구가 실제 결과와 같아야 함");

                Log($"성능: 전투 중 Tick 평균 {_battleTickMs / Math.Max(1, _battleTicks):F2}ms, 최대 {_battleMaxTickMs:F2}ms ({_battleTicks}프레임), 전체 평균 {_main.TotalTickMs / Math.Max(1, _main.TickCount):F2}ms");

                // 카메라 회전: 기본 45°(-45) 에서 Q 한 번 → 0°
                Check(SameAngle(Camera.Yaw, -45f), $"카메라 기본 각도는 -45° 여야 함 (현재 {Camera.Yaw:F1})");
                _yawBefore = Camera.Yaw;
                Send(new InputEventKey { Keycode = Key.Q, Pressed = true });
                Next();
                break;
            }
            case 8 when _time - _stepStart > 0.6f:
            {
                Log($"카메라 회전: {_yawBefore:F1}° → {Camera.Yaw:F1}° (Q)");
                Check(SameAngle(Camera.Yaw, _yawBefore + 45f), "Q 를 누르면 카메라가 45° 돌아야 함");

                // F10 메뉴: 열면 일시 정지
                _main.Menu.QuitAction = () => _quitRequested = true;   // 실제 종료 대신 기록
                Send(new InputEventKey { Keycode = Key.F10, Pressed = true });
                Next();
                break;
            }
            case 9 when _time - _stepStart > 0.2f:
            {
                if (_menuGameTime < 0)
                {
                    Log($"F10 메뉴: 열림 {_main.Menu.IsOpen}, 일시 정지 {GetTree().Paused}");
                    Check(_main.Menu.IsOpen && GetTree().Paused, "F10 을 누르면 메뉴가 열리고 게임이 멈춰야 함");
                    _menuGameTime = _main.GameTime;
                    _stepStart = _time;
                    break;
                }
                Log($"메뉴가 열린 동안 게임 시간 변화 {_main.GameTime - _menuGameTime:F3}초");
                Check(_main.GameTime == _menuGameTime, "메뉴가 열린 동안 게임 시간이 멈춰야 함");
                _menuYaw = Camera.Yaw;
                // 메뉴에서 Q → 종료 (카메라 회전으로 가지 않아야 함)
                Send(new InputEventKey { Keycode = Key.Q, Pressed = true });
                Next();
                break;
            }
            case 10 when _time - _stepStart > 0.2f:
            {
                Log($"메뉴에서 Q: 종료 요청 {_quitRequested}, 카메라 각도 {_menuYaw:F1}° → {Camera.Yaw:F1}°");
                Check(_quitRequested, "메뉴에서 Q 를 누르면 게임이 끝나야 함");
                Check(SameAngle(Camera.Yaw, _menuYaw), "메뉴가 열린 동안 Q 가 카메라를 돌리면 안 됨");
                // F10 다시 → 닫히고 이어 감
                Send(new InputEventKey { Keycode = Key.F10, Pressed = true });
                Next();
                break;
            }
            case 11 when _time - _stepStart > 0.2f:
            {
                Log($"F10 다시: 열림 {_main.Menu.IsOpen}, 일시 정지 {GetTree().Paused}");
                Check(!_main.Menu.IsOpen && !GetTree().Paused, "F10 을 다시 누르면 메뉴가 닫히고 게임이 이어져야 함");
                GD.Print(_failed ? "[autotest] 실패" : "[autotest] 통과");
                GetTree().Quit(_failed ? 1 : 0);
                _step++;
                break;
            }
        }
    }

    /// <summary>
    /// 5단계 안의 작은 단계: S 정지 확인 → Ctrl+1 부대 지정 → ` → 1 두 번(부대 선택·화면 이동) →
    /// 미니맵 좌클릭(화면 이동, 뒤의 맵으로 클릭이 새지 않는지) → 부대 카드 F1 프리셋·F1 선택 → 미지정 카드 클릭 → F1 카드 클릭 → ` → X 자동 탐색 켜기·이동 확인 → X 끄기 → `.
    /// </summary>
    private void RunHotkeySubStep()
    {
        switch (_subStep++)
        {
            case 0:
            {
                var movers = _movedIds.Select(World.Find).OfType<Unit>().ToList();
                int patrolling = movers.Count(u => u.IsPatrolling);
                Log($"단축키 S 정지: 순찰 중 {patrolling}명");
                Check(patrolling == 0, "S 를 누르면 순찰이 끝나야 함");
                _hotkeyStopPending = false;
                _groupSize = Selection.SelectedCount;
                Send(new InputEventKey { Keycode = Key.Key1, Pressed = true, CtrlPressed = true });
                break;
            }
            case 1:
                Log($"Ctrl+1 부대 지정: 1번 부대 {Selection.GroupCount(1)}명 (선택 {_groupSize}명)");
                Check(_groupSize > 0 && Selection.GroupCount(1) == _groupSize, "Ctrl+1 로 선택한 유닛이 1번 부대가 되어야 함");
                Send(new InputEventKey { Keycode = Key.Quoteleft, Pressed = true });
                break;
            case 2:
            {
                Check(Selection.SelectedCount == World.CountAlive(Main.PlayerTeam), "` 키로 전군이 선택되어야 함");
                // 부대에서 먼 곳으로 화면을 옮겨 둔 뒤 1 을 두 번 → 부대 선택 + 부대로 화면 이동
                Camera.CenterOn(Vector3.Zero);
                Send(new InputEventKey { Keycode = Key.Key1, Pressed = true });
                Send(new InputEventKey { Keycode = Key.Key1, Pressed = false });
                Send(new InputEventKey { Keycode = Key.Key1, Pressed = true });
                break;
            }
            case 3:
            {
                var group = Selection.Selected.Select(World.Find).OfType<Unit>().ToList();
                var center = group.Count == 0 ? NVec2.Zero : group.Aggregate(NVec2.Zero, (sum, u) => sum + u.Position) / group.Count;
                float camDist = NVec2.Distance(new NVec2(Camera.Position.X, Camera.Position.Z), center);
                Log($"1 두 번: 선택 {Selection.SelectedCount}명, 화면 중심과 부대 중심 거리 {camDist:F1}m");
                Check(Selection.SelectedCount == _groupSize, "1 을 누르면 1번 부대가 선택되어야 함");
                Check(camDist < 3f, "1 을 두 번 누르면 화면이 1번 부대로 이동해야 함");

                // 미니맵 좌클릭 (명령 대기 없음) → 그 지점으로 화면 이동, 선택은 그대로
                var start = _main.StartOf(Main.PlayerTeam);
                _minimapPoint = start + NVec2.Normalize(-start) * 80f;
                var screen = _main.Minimap.MapToScreen(_minimapPoint);
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                break;
            }
            case 4:
            {
                // 미니맵 한 칸(약 4.7m)만큼의 오차는 허용
                float cell = World.Terrain.HalfWidth * 2 / _main.Minimap.Size.X;
                float camDist = NVec2.Distance(new NVec2(Camera.Position.X, Camera.Position.Z), _minimapPoint);
                Log($"미니맵 좌클릭: 화면 중심과 클릭 지점 거리 {camDist:F1}m (허용 {cell * 1.5f:F1}m), 선택 {Selection.SelectedCount}명");
                Check(camDist <= cell * 1.5f, "미니맵을 좌클릭하면 그 위치로 화면이 이동해야 함");
                Check(Selection.SelectedCount == _groupSize, "미니맵 좌클릭이 뒤의 맵으로 새어 선택이 바뀌면 안 됨");

                // 부대 카드: F1 카드에 첫 프리셋(검병100+궁병100) 불러오기 → F1 로 선택
                var preset = _main.Presets.Presets[0];
                _squadExpect = preset.Slots.Sum(slot => Math.Min(slot.Count,
                    World.Units.Count(u => u.Team == Main.PlayerTeam && !u.IsDead && u.Stats.Key == slot.UnitKey)));
                _main.SquadCards.ApplyPreset(0, preset);
                Send(new InputEventKey { Keycode = Key.F1, Pressed = true });
                break;
            }
            case 5:
            {
                var squad = _main.Squads.Squads[0];
                Log($"부대 카드 F1 프리셋 '{squad.Preset?.Name}': {squad.Count}/{SquadRoster.MaxSquadSize}기 (기대 {_squadExpect}), F1 선택 {Selection.SelectedCount}명, 미지정 {_main.Squads.UnassignedCount}명");
                Check(_squadExpect > 0 && squad.Count == _squadExpect, "프리셋을 불러오면 맞는 병종이 프리셋 수만큼 부대에 편입되어야 함");
                Check(squad.Count <= SquadRoster.MaxSquadSize, "부대는 200기를 넘으면 안 됨");
                Check(Selection.SelectedCount == squad.Count && squad.UnitIds.All(Selection.Selected.Contains), "F1 을 누르면 F1 부대 유닛만 선택되어야 함");
                Check(_main.SquadCards.CardShowsPlus(2) && !_main.SquadCards.CardShowsPlus(1), "병력 없는 카드(F2)에만 + 가 보여야 함");
                Check(squad.Count + _main.Squads.UnassignedCount == World.CountAlive(Main.PlayerTeam), "부대원 + 미지정 = 살아 있는 아군");
                var screen = _main.SquadCards.CardCenter(0);
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                break;
            }
            case 6:
            {
                Log($"미지정 카드 클릭: 선택 {Selection.SelectedCount}명 (미지정 {_main.Squads.UnassignedCount}명)");
                Check(Selection.SelectedCount == _main.Squads.UnassignedCount, "미지정 카드를 누르면 미지정 유닛만 선택되어야 함");
                var screen = _main.SquadCards.CardCenter(1);
                SendMouse(MouseButton.Left, true, screen);
                SendMouse(MouseButton.Left, false, screen);
                break;
            }
            case 7:
            {
                var squad = _main.Squads.Squads[0];
                Log($"F1 카드 클릭: 선택 {Selection.SelectedCount}명 (부대 {squad.Count}명)");
                Check(Selection.SelectedCount == squad.Count && squad.UnitIds.All(Selection.Selected.Contains), "F1 카드를 누르면 그 부대 유닛만 선택되어야 함");
                Send(new InputEventKey { Keycode = Key.Quoteleft, Pressed = true });
                break;
            }
            case 8:
                // 전군이 선택된 상태에서 X → 정찰대만 자동 탐색이 켜진다
                _exploreTripsBefore = _main.Explorers[Main.PlayerTeam].Trips;
                Send(new InputEventKey { Keycode = Key.X, Pressed = true });
                break;
            case 9:
            {
                var mine = World.Units.Where(u => u.Team == Main.PlayerTeam && !u.IsDead).ToList();
                int scouts = mine.Count(ScoutExplorer.CanExplore);
                int exploring = mine.Count(u => u.AutoExplore);
                int trips = _main.Explorers[Main.PlayerTeam].Trips - _exploreTripsBefore;
                if (trips == 0 && _exploreWaits++ < 10) { _subStep--; break; }   // 판단 주기(0.5초)를 기다린다
                Log($"X 자동 탐색: 정찰대 {scouts}기 중 {exploring}기 켜짐, 탐색 이동 {trips}회");
                Check(scouts > 0 && exploring == scouts, "X 를 누르면 선택한 정찰대가 모두 자동 탐색을 켜야 함 (다른 병종은 제외)");
                Check(trips > 0, "자동 탐색 정찰대가 스스로 탐색 이동을 시작해야 함");
                Send(new InputEventKey { Keycode = Key.X, Pressed = true });
                break;
            }
            case 10:
            {
                int exploring = World.Units.Count(u => u.Team == Main.PlayerTeam && !u.IsDead && u.AutoExplore);
                Log($"X 다시: 자동 탐색 {exploring}기");
                Check(exploring == 0, "X 를 다시 누르면 자동 탐색이 꺼져야 함");
                Send(new InputEventKey { Keycode = Key.Quoteleft, Pressed = true });
                break;
            }
        }
    }

    /// <summary>대상이 없고 멈춰 있는 유닛 (교전하지 않고 서 있는 유닛).</summary>
    private static bool IsIdle(Unit u) => u.AttackTargetId is null && !u.IsMoving;

    private string Idle()
        => string.Join(", ", Enumerable.Range(0, _main.TeamCount)
            .Select(t => $"팀{t} {World.Units.Count(u => u.Team == t && IsIdle(u))}/{World.CountAlive(t)}"));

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

    private void CheckTerrain()
    {
        var map = World.Terrain;
        var counts = new int[System.Enum.GetValues<TerrainType>().Length];
        var levels = new int[TerrainMap.MaxMountainLevel + 1];
        int steepNeighbors = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                counts[(int)map[x, y]]++;
                int level = map.MountainLevelAt(x, y);
                levels[level]++;
                if (level < 2) continue;
                // 2단계 이상 산 옆에 (협곡·절벽이 아닌) 두 단계 이상 낮은 칸이 있으면 단계가 끊긴 것
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (!map.InBounds(x + dx, y + dy) || map[x + dx, y + dy] is TerrainType.Canyon or TerrainType.Cliff) continue;
                        if (level - map.MountainLevelAt(x + dx, y + dy) > 1) steepNeighbors++;
                    }
            }
        float total = map.Width * map.Height;
        string Pct(TerrainType t) => $"{counts[(int)t] * 100f / total:F1}%";
        Log($"지형: 산 {Pct(TerrainType.Mountain)} (단계별 {string.Join("/", levels.Skip(1))}), 숲 {Pct(TerrainType.Forest)}, "
            + $"절벽 {Pct(TerrainType.Cliff)}, 강(계곡) {Pct(TerrainType.Valley)}, 협곡 {Pct(TerrainType.Canyon)}, 단계 끊김 {steepNeighbors}칸");
        Check(levels[1] > 0 && levels[2] > 0 && levels[3] > 0, "산이 1~3단계 이상으로 나뉘어야 함");
        Check(steepNeighbors == 0, "산 높이는 이웃 칸끼리 한 단계씩만 달라져야 함");
        Check(counts[(int)TerrainType.Cliff] <= total * 0.005f, "절벽은 전체의 0.5% 이하로 드물어야 함");
        Check(counts[(int)TerrainType.Valley] + counts[(int)TerrainType.Canyon] > 0, "강이나 협곡이 하나는 있어야 함");
    }

    private void Check(bool condition, string message)
    {
        if (condition) return;
        _failed = true;
        Log("확인 실패: " + message);
    }

    private static void Log(string message) => GD.Print($"[autotest] {message}");

    /// <summary>
    /// 끊김 원인 확인용: 렌더 시간(GPU·CPU), 보고 구간의 가장 긴 프레임과 50ms 넘는 프레임 수,
    /// 그리기 호출·면 수, 구간 동안의 GC 횟수(세대별). 측정 후 구간 값을 비운다.
    /// </summary>
    private void LogFrameStats()
    {
        var rid = GetViewport().GetViewportRid();
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
        double cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid);
        double draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        double prims = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        var gc = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
        Log($"  프레임: 렌더 GPU {gpu:F1}ms · CPU {cpu:F1}ms, 가장 긴 프레임 {_frameMaxMs:F0}ms, 50ms 넘는 프레임 {_slowFrames}개, "
            + $"그리기 호출 {draws:F0}, 면 {prims / 1000:F0}천, GC 0/1/2세대 +{gc[0] - _gcBefore[0]}/+{gc[1] - _gcBefore[1]}/+{gc[2] - _gcBefore[2]}");
        Log($"  {UiProfile.Report()}");
        UiProfile.Reset();
        _gcBefore = gc;
        _frameMaxMs = 0;
        _slowFrames = 0;
    }

    /// <summary>자동 테스트가 만든 입력 표시. 이 장치 번호가 아닌 입력(실제 마우스·키보드)은 테스트 중 무시한다.</summary>
    private const int TestDevice = 4242;

    /// <summary>자동 테스트 입력을 보낸다.</summary>
    private static void Send(InputEvent e)
    {
        e.Device = TestDevice;
        Input.ParseInputEvent(e);
    }

    /// <summary>
    /// 창·전체화면 실행에서 실제 마우스·키보드 입력이 가상 입력과 섞이지 않게 막는다
    /// (마우스를 움직이거나 F5·Q 를 누르면 선택·대기 명령·카메라가 바뀌어 확인이 틀어진다).
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (@event is (InputEventMouse or InputEventKey or InputEventJoypadButton or InputEventJoypadMotion) && @event.Device != TestDevice)
            GetViewport().SetInputAsHandled();
    }

    /// <summary>각도가 같은지 (315° 와 -45° 처럼 360° 차이는 같은 각도).</summary>
    private static bool SameAngle(float a, float b) => Mathf.Abs(Mathf.Wrap(a - b, -180f, 180f)) < 0.01f;

    private static void SendMouse(MouseButton button, bool pressed, Vector2 position, bool ctrl = false)
    {
        Send(new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = pressed,
            Position = position,
            GlobalPosition = position,
            CtrlPressed = ctrl,
        });
    }
}
