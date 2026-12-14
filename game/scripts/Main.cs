using System.Diagnostics;
using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 테스트 장면 진입점. 랜덤 지형·카메라·각 팀 군대·UI(미니맵 포함)를 코드로 구성하고
/// 매 프레임 Core 규칙을 진행시킨다.
///
/// 실행 인자 (예: -- --teams=4 --units=2000 --seed=7):
///   --teams=N  팀 수 2~4 (기본 2)
///   --units=N  팀당 유닛 수 (기본 2000, 자동 테스트 기본 100)
///   --seed=N   맵 시드 (기본 무작위, 자동 테스트 기본 12345)
///   --hgt=경로  실제 고도 자료(SRTM .hgt)로 맵 생성 (--hgt-size=128 --hgt-x= --hgt-y= --hgt-mode=absolute)
/// </summary>
public partial class Main : Node3D
{
    public const int PlayerTeam = 0;
    private const int MapCells = 512;            // 512칸 × 2m = 1024m (넓이는 이전 256칸 맵의 4배)
    private const float FormationSpacing = 1.1f;   // 유닛 크기(반지름)에 맞춘 시작 대열 간격
    private const int AutoTestSeed = 12345;
    private const int DefaultUnits = 2000;
    private const int AutoTestDefaultUnits = 200;
    private const float TickStep = 1f / 60f;       // 규칙 진행 고정 간격 (실제 시간, 결정성·재현성)

    /// <summary>게임 속도 배율. 틱 수는 그대로 두고 틱마다 게임 시간을 이만큼 더 진행한다 (계산량은 같음).</summary>
    public const float GameSpeed = 1.2f;
    private const int MaxTicksPerFrame = 4;        // 느린 프레임에서 따라잡는 최대 틱 수

    private static readonly Color[] TeamColors =
    {
        new(0.12f, 0.28f, 0.85f),   // 파랑 (플레이어)
        new(0.8f, 0.15f, 0.15f),    // 빨강
        new(0.85f, 0.72f, 0.1f),    // 노랑
        new(0.55f, 0.2f, 0.75f),    // 보라
    };

    /// <summary>Ctrl+F5 로 새 맵을 만들 때 다음 장면에 넘길 시드.</summary>
    private static int? _nextSeed;

    private readonly Dictionary<int, UnitView> _views = new();
    private readonly Stopwatch _tickWatch = new();
    private TerrainView _terrainView = null!;
    private UnitRenderer _renderer = null!;
    private Label _hud = null!;
    private Label _result = null!;
    private float _startOffset;
    private float _tickAccumulator;

    public GameWorld World { get; private set; } = null!;
    public RtsCamera Camera { get; private set; } = null!;
    public SelectionController Selection { get; private set; } = null!;
    public Minimap Minimap { get; private set; } = null!;
    public UnitCardBar UnitCards { get; private set; } = null!;
    public SquadBar SquadCards { get; private set; } = null!;
    public SquadRoster Squads { get; private set; } = null!;
    public SquadPresetLibrary Presets { get; private set; } = null!;
    public GameMenu Menu { get; private set; } = null!;
    public PlayerSight Sight { get; private set; } = null!;
    private int _fogVersion = -1;
    public IReadOnlyDictionary<int, UnitView> Views => _views;
    public int Seed { get; private set; }
    public int TeamCount { get; private set; }

    /// <summary>플레이어가 아닌 팀의 기본 AI (autotest 는 전투 시작 때 플레이어 팀 AI 도 붙인다).</summary>
    public List<TeamAi> Ais { get; } = new();

    /// <summary>
    /// 실제 게임 모드 (전장의 안개, AI 도 맵이 안 보이고 요충지를 확보). 시뮬레이터(자동 테스트·--reveal)는 false: 맵 전체 공개, 단순한 AI.
    /// 자동 테스트에서도 --fog 를 주면 실제 게임 모드.
    /// </summary>
    public static bool RealGame => !(HasArg("--reveal") || (AutoTest.Requested && !HasArg("--fog")));

    /// <summary>플레이어 팀 정찰 정보 (요충지·적 마지막 목격).</summary>
    public IntelState Intel { get; private set; } = null!;

    /// <summary>팀별 정찰대 자동 탐색 (X 로 켠 정찰대만 움직임).</summary>
    public List<ScoutExplorer> Explorers { get; } = new();

    /// <summary>AI 판단을 진행할지. autotest 는 앞쪽 조작 확인이 끝날 때까지 꺼 둔다.</summary>
    public bool AiEnabled { get; set; } = !AutoTest.Requested;
    public int UnitsPerTeam { get; private set; }
    public string ResultText => _result.Text;

    /// <summary>프레임당 Core Tick 시간 합 (ms). 성능 확인용.</summary>
    public double LastTickMs { get; private set; }
    public double MaxTickMs { get; private set; }
    public double TotalTickMs { get; private set; }
    public int TickCount { get; private set; }

    /// <summary>게임 안에서 흐른 시간 (초, 고정 스텝 누적). 느린 프레임에서는 실제 시간보다 느리게 흐른다.</summary>
    public double GameTime { get; private set; }

    /// <summary>느린 프레임에서 따라잡기 상한(<see cref="MaxTicksPerFrame"/>)을 넘어 버린 실제 시간 (초). 그만큼 게임이 느려진다.</summary>
    public double DroppedRealTime { get; private set; }

    /// <summary>유닛 그리기 시간 (ms, 마지막 프레임).</summary>
    public double RenderMs => _renderer.LastMs;

    /// <summary>그리기 내역 (자세 ms, 올리기 ms, 화면 유닛 수, 부품 수).</summary>
    public string RenderBreakdown => $"자세 {_renderer.PoseMs:F1} [갱신 {_renderer.UpdateMs:F1}·자세 {_renderer.RebuildMs:F1}·곱 {_renderer.EmitMs:F1}] + 올리기 {_renderer.UploadMs:F1}ms, 화면 유닛 {_renderer.VisibleUnits}, 부품 {_renderer.PartCount}, 캐시 자세 {UnitView.CachedPoseCount}";

    public static Color TeamColor(int team) => TeamColors[team % TeamColors.Length];

    public override void _Ready()
    {
        Seed = ChooseSeed();
        TeamCount = Math.Clamp(IntArg("--teams=") ?? 2, 2, 4);
        UnitsPerTeam = Math.Max(1, IntArg("--units=") ?? (AutoTest.Requested ? AutoTestDefaultUnits : DefaultUnits));

        // 시작 위치: 맵 중심에서 같은 거리의 모서리 방향. 군대 크기에 맞춰 평지 반경과 거리를 정한다.
        float half = MapCells * 2f / 2f;
        float side = MathF.Ceiling(MathF.Sqrt(UnitsPerTeam)) * FormationSpacing;
        float flatRadius = side * 0.71f + 10f;
        _startOffset = MathF.Min(half - flatRadius - 8f, MathF.Max(flatRadius + 30f, half * 0.3f));   // 넓은 맵에서도 너무 멀지 않게

        var startWatch = Stopwatch.StartNew();
        var flatZones = Enumerable.Range(0, TeamCount).Select(t => (StartOf(t), flatRadius)).ToArray();
        var map = (StringArg("--hgt=") is { } hgtPath ? LoadRealTerrain(hgtPath, flatZones) : null)
            ?? MapGenerator.Generate(new MapGenOptions
            {
                Width = MapCells,
                Height = MapCells,
                Seed = Seed,
                MountainStepCells = 3,   // 넓은 맵: 산 한 단계 폭 6m
                FlatZones = flatZones,
            });
        double mapMs = startWatch.Elapsed.TotalMilliseconds;
        GD.Print($"맵 시드: {Seed}, 팀 {TeamCount}, 팀당 {UnitsPerTeam}기");
        World = new GameWorld(map);

        BuildEnvironment();
        _terrainView = new TerrainView { Name = "Terrain" };
        AddChild(_terrainView);
        startWatch.Restart();
        _terrainView.Init(map);
        GD.Print($"[시작] 맵 생성 {mapMs:F0}ms, 지형 메시 {startWatch.Elapsed.TotalMilliseconds:F0}ms");
        FitWindowToScreen();
        ApplyRenderArgs();

        Camera = new RtsCamera { Name = "RtsCamera", Bound = map.HalfWidth, HeightAt = _terrainView.HeightAt };
        AddChild(Camera);
        Camera.CenterOn(Conv.ToGodot(StartOf(PlayerTeam)));

        _renderer = new UnitRenderer { Name = "Units" };
        AddChild(_renderer);
        _renderer.Init(Camera);
        for (int t = 0; t < TeamCount; t++) SpawnArmy(t);
        for (int t = 0; t < TeamCount; t++)
            if (t != PlayerTeam) Ais.Add(new TeamAi(World, t) { UseFog = RealGame, SeizeStrategicPoints = RealGame });
        for (int t = 0; t < TeamCount; t++) Explorers.Add(new ScoutExplorer(World, t));

        var projectiles = new ProjectileView { Name = "Projectiles" };
        AddChild(projectiles);
        projectiles.Init(World, _terrainView, Camera);

        var ui = new CanvasLayer { Name = "UI" };
        AddChild(ui);
        var intelOverlay = new IntelOverlay { Name = "Intel" };
        ui.AddChild(intelOverlay);   // 체력바·선택 표시 아래
        var hpBars = new HpBarOverlay { Name = "HpBars" };
        ui.AddChild(hpBars);
        var overlay = new SelectionOverlay { Name = "SelectionOverlay" };
        ui.AddChild(overlay);

        Selection = new SelectionController { Name = "Selection", PlayerTeam = PlayerTeam };
        AddChild(Selection);
        Selection.Init(World, Camera, _terrainView, overlay, this, _views);
        hpBars.Init(Camera, _views, TeamColor);

        Minimap = new Minimap { Name = "Minimap" };
        ui.AddChild(Minimap);
        Minimap.Init(World, Camera, Selection, TeamColor);

        // 부대 카드 (F1~F9): 플레이어 팀만. 프리셋은 파일에 저장해 다음 게임에서도 쓴다.
        Presets = SquadPresetStore.Load();
        Squads = new SquadRoster(World, PlayerTeam);
        Squads.EnlistAllUnassigned();
        var presetEditor = new SquadPresetEditor { Name = "SquadPresetEditor" };
        SquadCards = new SquadBar { Name = "SquadCards" };
        presetEditor.Init(Presets, () => SquadPresetStore.Save(Presets), SquadCards.ApplyPreset);
        SquadCards.Init(Squads, Selection, Minimap, Presets, presetEditor);
        ui.AddChild(SquadCards);
        Selection.Squads = SquadCards;

        UnitCards = new UnitCardBar { Name = "UnitCards", BottomInset = SquadCards.BarHeight + 6f };
        ui.AddChild(UnitCards);
        UnitCards.Init(World, Selection, Minimap, TeamColor);
        ui.AddChild(presetEditor);   // 카드 위에 덮이도록 뒤에 추가

        // 전장의 안개: 실제 게임은 맵 전체 미탐색에서 시작, 시뮬레이터(자동 테스트·--reveal)는 모두 공개.
        // 자동 테스트에서도 --fog 를 주면 안개를 켠다.
        Sight = new PlayerSight(World.VisionOf(PlayerTeam), PlayerTeam, fogEnabled: RealGame);
        _renderer.Sight = projectiles.Sight = hpBars.Sight = Selection.Sight = Minimap.Sight = Sight;

        // 정찰 정보: 요충지(맵마다 한 번 찾음)와 적 마지막 목격
        startWatch.Restart();
        var strategic = StrategicPoints.Find(map);
        World.Strategic = strategic;   // 주둔 팀·보너스를 틱마다 주기적으로 갱신
        GD.Print($"[시작] 요충지 {strategic.Points.Count}곳 (고지 {strategic.Points.Count(p => p.Kind == StrategicKind.HighGround)} · 협로 {strategic.Points.Count(p => p.Kind == StrategicKind.Pass)} · 협곡 {strategic.Points.Count(p => p.Kind == StrategicKind.Canyon)}) 찾기 {startWatch.Elapsed.TotalMilliseconds:F0}ms");
        Intel = new IntelState(World, strategic, new EnemySightings(World, World.VisionOf(PlayerTeam)), Sight);
        intelOverlay.Init(Intel, Camera, _terrainView.HeightAt, TeamColor);
        Minimap.Intel = Intel;
        if (Sight.FogEnabled) UpdateFog();
        GD.Print($"전장의 안개: {(Sight.FogEnabled ? "켜짐 (실제 게임)" : "꺼짐 (시뮬레이터)")}");

        BuildLabels(ui);

        // F10 메뉴는 HUD 위에 덮이도록 마지막에 추가
        Menu = new GameMenu { Name = "Menu" };
        ui.AddChild(Menu);

        if (AutoTest.Requested)
        {
            var autoTest = new AutoTest { Name = "AutoTest" };
            AddChild(autoTest);
            autoTest.Init(this);
        }
    }

    /// <summary>
    /// 창이 모니터 작업 영역보다 크면(화면 배율 150% 등) 작업 영역 안으로 줄이고 가운데에 둔다.
    /// 창이 화면 밖으로 나가면 왼쪽 아래 미니맵과 HUD 가 잘려 보인다.
    /// </summary>
    private void FitWindowToScreen()
    {
        if (DisplayServer.GetName() == "headless") return;
        // 프레임 저장(--write-movie) 중에는 창 크기를 바꾸지 않는다 (저장 해상도와 화면 배치가 어긋남)
        if (OS.GetCmdlineArgs().Any(a => a.StartsWith("--write-movie"))) return;
        var window = GetWindow();
        if (window.Mode != Window.ModeEnum.Windowed) return;
        var usable = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
        var size = window.Size;
        // 제목 표시줄 몫을 남긴다
        var limit = new Vector2I(usable.Size.X - 16, usable.Size.Y - 48);
        if (size.X > limit.X || size.Y > limit.Y)
        {
            float scale = MathF.Min(limit.X / (float)size.X, limit.Y / (float)size.Y);
            size = new Vector2I((int)(size.X * scale), (int)(size.Y * scale));
            window.Size = size;
        }
        window.Position = usable.Position + (usable.Size - size) / 2 + new Vector2I(0, 16);
    }

    /// <summary>팀의 시작 위치. 0: 왼쪽 아래, 1: 오른쪽 위, 2: 왼쪽 위, 3: 오른쪽 아래 (화면 위 = 북쪽 -Z).</summary>
    public NVec2 StartOf(int team) => team switch
    {
        0 => new NVec2(-_startOffset, _startOffset),
        1 => new NVec2(_startOffset, -_startOffset),
        2 => new NVec2(-_startOffset, -_startOffset),
        _ => new NVec2(_startOffset, _startOffset),
    };

    /// <summary>시드 결정 순서: Ctrl+F5 로 넘긴 값 → 실행 인자 --seed=N → 자동 테스트 고정값 → 무작위.</summary>
    private static int ChooseSeed()
    {
        if (_nextSeed is { } next)
        {
            _nextSeed = null;
            return next;
        }
        return IntArg("--seed=") ?? (AutoTest.Requested ? AutoTestSeed : (int)(GD.Randi() & 0x7fffffff));
    }

    private static bool HasArg(string flag) => OS.GetCmdlineUserArgs().Contains(flag);

    /// <summary>
    /// 끊김 원인 비교용 실행 옵션: --msaa=0|2|4|8 (3D 안티앨리어싱 배수, 0 이면 끄고 FXAA),
    /// --vsync=on|off|adaptive. 주지 않으면 project.godot 설정 그대로. 렌더러는 Godot 옵션 --rendering-method mobile.
    /// </summary>
    private void ApplyRenderArgs()
    {
        var viewport = GetViewport();
        if (IntArg("--msaa=") is int msaa)
        {
            viewport.Msaa3D = msaa switch { 0 => Viewport.Msaa.Disabled, 2 => Viewport.Msaa.Msaa2X, 8 => Viewport.Msaa.Msaa8X, _ => Viewport.Msaa.Msaa4X };
            viewport.ScreenSpaceAA = msaa == 0 ? Viewport.ScreenSpaceAAEnum.Fxaa : Viewport.ScreenSpaceAAEnum.Disabled;
        }
        var vsyncArg = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--vsync="));
        if (vsyncArg is not null)
            DisplayServer.WindowSetVsyncMode(vsyncArg["--vsync=".Length..] switch
            {
                "off" => DisplayServer.VSyncMode.Disabled,
                "adaptive" => DisplayServer.VSyncMode.Adaptive,
                _ => DisplayServer.VSyncMode.Enabled,
            });
        GD.Print($"[시작] 렌더: {RenderingServer.GetCurrentRenderingMethod()}, MSAA {viewport.Msaa3D}, 화면 AA {viewport.ScreenSpaceAA}, VSync {DisplayServer.WindowGetVsyncMode()}, 화면 {viewport.GetVisibleRect().Size}");
    }

    /// <summary>플레이어 시야가 바뀌었으면 지형 안개 텍스처를 갱신한다.</summary>
    private void UpdateFog()
    {
        if (!Sight.FogEnabled || Sight.Vision.Version == _fogVersion) return;
        _fogVersion = Sight.Vision.Version;
        _terrainView.UpdateFog(Sight.Vision.States);
    }

    /// <summary>
    /// 실제 고도 자료(SRTM .hgt)로 맵을 만든다. 원본 가운데 --hgt-size 칸(기본 128)을 잘라 쓰며,
    /// --hgt-x/--hgt-y 로 왼쪽 위 칸을, --hgt-mode=absolute 로 실제 높이 방식을 고른다. 실패하면 null (랜덤 맵으로 대신함).
    /// </summary>
    private static TerrainMap? LoadRealTerrain(string path, (NVec2, float)[] flatZones)
    {
        try
        {
            var heights = RealTerrainImport.ReadHgt(System.IO.File.ReadAllBytes(ProjectSettings.GlobalizePath(path)), out int size);
            int crop = Math.Clamp(IntArg("--hgt-size=") ?? 128, 2, size);
            int x0 = Math.Clamp(IntArg("--hgt-x=") ?? (size - crop) / 2, 0, size - crop);
            int y0 = Math.Clamp(IntArg("--hgt-y=") ?? (size - crop) / 2, 0, size - crop);
            var mode = StringArg("--hgt-mode=") == "absolute" ? RealTerrainLevelMode.Absolute : RealTerrainLevelMode.Rank;
            var map = RealTerrainImport.FromHeights(heights, size, size, new RealTerrainOptions
            {
                Width = MapCells,
                Height = MapCells,
                SourceX = x0,
                SourceY = y0,
                SourceWidth = crop,
                SourceHeight = crop,
                SourceCellMeters = size > 2000 ? 30f : 90f,   // SRTM1(3601) 30m, SRTM3(1201) 90m
                Mode = mode,
                FlatZones = flatZones,
            });
            GD.Print($"[지형] 실제 고도 자료: {path} ({size}×{size}, 영역 {x0},{y0} 크기 {crop}, {mode})");
            return map;
        }
        catch (Exception e)
        {
            GD.PushError($"[지형] 고도 자료를 읽지 못해 랜덤 맵으로 대신함: {path} ({e.Message})");
            return null;
        }
    }

    private static string? StringArg(string prefix)
        => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(prefix))?[prefix.Length..];

    private static int? IntArg(string prefix)
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith(prefix) && int.TryParse(arg[prefix.Length..], out int value))
                return value;
        return null;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // Ctrl+F5: 새 랜덤 맵으로 다시 시작 (F1~F9 는 부대 카드)
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F5, CtrlPressed: true })
        {
            _nextSeed = (int)(GD.Randi() & 0x7fffffff);
            GetTree().ReloadCurrentScene();
        }
    }

    public override void _Process(double delta)
    {
        long processStart = UiProfile.Start();
        // 프레임 시간과 상관없이 실제 1/60초마다 한 틱, 틱마다 게임 시간 1/60 × 게임 속도만큼 진행 (같은 입력이면 같은 결과)
        float pending = _tickAccumulator + (float)delta;
        _tickAccumulator = Mathf.Min(pending, TickStep * MaxTicksPerFrame);
        DroppedRealTime += pending - _tickAccumulator;
        _tickWatch.Restart();
        while (_tickAccumulator >= TickStep)
        {
            if (AiEnabled)
                foreach (var ai in Ais) ai.Update(TickStep * GameSpeed);
            foreach (var explorer in Explorers) explorer.Update(TickStep * GameSpeed);   // 플레이어 스킬이라 AI 와 상관없이
            Intel.Sightings.Update(TickStep * GameSpeed);
            World.Tick(TickStep * GameSpeed);
            _tickAccumulator -= TickStep;
            GameTime += TickStep * GameSpeed;
        }
        _tickWatch.Stop();
        LastTickMs = _tickWatch.Elapsed.TotalMilliseconds;
        MaxTickMs = Math.Max(MaxTickMs, LastTickMs);
        TotalTickMs += LastTickMs;
        TickCount++;

        // 사망 연출이 시작된 유닛은 선택 목록에서 뺀다 (그리기는 UnitRenderer 가 연출 끝까지)
        foreach (var id in _views.Where(kv => kv.Value.Unit.IsDead).Select(kv => kv.Key).ToList())
            _views.Remove(id);

        UpdateFog();
        long hudStart = UiProfile.Start();
        Intel.Refresh(delta);
        UpdateHud();
        UiProfile.Hud = Math.Max(UiProfile.Hud, UiProfile.Since(hudStart));
        UiProfile.Process = Math.Max(UiProfile.Process, UiProfile.Since(processStart));
    }

    /// <summary>모든 병종을 고르게 섞어 UnitsPerTeam 기. 보병이 앞줄, 기병이 가운데, 궁병이 뒷줄.</summary>
    private void SpawnArmy(int team)
    {
        var types = UnitCatalog.All
            .OrderBy(s => s.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
            .ToList();
        var order = Enumerable.Range(0, UnitsPerTeam)
            .Select(i => types[(int)((long)i * types.Count / UnitsPerTeam)])
            .ToList();

        var center = StartOf(team);
        var forward = -center;   // 맵 중심을 바라본다
        var offsets = Formation.Grid(order.Count, FormationSpacing, forward);

        for (int i = 0; i < order.Count; i++)
        {
            var unit = World.Spawn(order[i], team, center + offsets[i], forward);
            var view = new UnitView(unit, TeamColor(team), _terrainView);
            _renderer.Add(view);
            _views[unit.Id] = view;
        }
    }

    private void UpdateHud()
    {
        var selected = Selection.Selected
            .Select(World.Find).OfType<Unit>()
            .GroupBy(u => u.Stats.Name)
            .Select(g => $"{g.Key} {g.Count()}");

        string terrainText = "";
        if (Camera.GroundPointFromScreen(GetViewport().GetMousePosition()) is { } ground)
        {
            var info = World.Terrain.InfoAt(Conv.ToCore(ground));
            terrainText = $"지형: {info.Name} — {info.Description}";
        }

        string armies = string.Join("  ", Enumerable.Range(0, TeamCount).Select(t => $"{TeamName(t)} {World.CountAlive(t)}"))
            + $"   요충지 {Intel.KnownCount}/{Intel.Strategic.Points.Count}" + (Sight.FogEnabled ? $"   적 목격 {Intel.Sightings.StaleCount}" : "");
        string pending = Selection.Pending switch
        {
            PendingCommand.Attack => "   ▶ 공격: 지점·적을 좌클릭 (우클릭·Esc 취소)",
            PendingCommand.Move => "   ▶ 이동: 지점을 좌클릭 (우클릭·Esc 취소)",
            PendingCommand.Patrol => "   ▶ 순찰: 지점을 좌클릭 (우클릭·Esc 취소)",
            _ => "",
        };
        _hud.Text = "좌클릭/드래그: 선택 (Shift 추가)   `: 전군 선택   F1~F9: 부대 카드 (카드 우클릭: 프리셋)   우클릭: 이동 · 적 우클릭: 공격   Ctrl+우클릭: 공격 이동\n"
                  + "A: 공격   M: 이동   P: 순찰   S: 정지   X: 정찰 자동 탐색   Ctrl+숫자: 부대 지정 · 숫자: 부대 선택(두 번: 화면 이동) · Shift+숫자: 부대에 추가" + pending + "\n"
                  + $"방향키·화면 가장자리: 카메라   Q/E: 회전   미니맵: 좌클릭 이동 · 우클릭 명령   Ctrl+F5: 새 맵 (시드 {Seed})   F10: 메뉴   게임 속도 ×{GameSpeed:0.0#}   {(Sight.FogEnabled ? "전장의 안개" : "시뮬레이터: 맵 전체 공개")}\n"
                  + $"{armies}   |   Tick {LastTickMs:F1}ms  FPS {Engine.GetFramesPerSecond()}  화면 유닛 {_renderer.VisibleUnits}\n"
                  + $"선택({Selection.SelectedCount}): {string.Join(", ", selected.Take(11))}\n"
                  + (Selection.GroupNumbers.Any() ? "부대: " + string.Join("  ", Selection.GroupNumbers.Select(n => $"{n}번({Selection.GroupCount(n)})")) + "\n" : "")
                  + terrainText;

        _result.Text = EvaluateResult();
    }

    /// <summary>승리: 플레이어만 남음 / 패배: 플레이어 전멸, 다른 팀 생존 / 무승부: 모두 전멸.</summary>
    private string EvaluateResult()
    {
        int player = World.CountAlive(PlayerTeam);
        int others = Enumerable.Range(0, TeamCount).Where(t => t != PlayerTeam).Sum(World.CountAlive);
        if (player == 0 && others == 0) return "무승부";
        if (others == 0) return "승리!";
        if (player == 0) return "패배";
        return "";
    }

    public static string TeamName(int team) => team switch
    {
        0 => "아군(파랑)",
        1 => "빨강",
        2 => "노랑",
        _ => "보라",
    };

    private void BuildLabels(CanvasLayer ui)
    {
        _hud = new Label { Position = new Vector2(10, 8), MouseFilter = Control.MouseFilterEnum.Ignore };
        Outline(_hud, 4);
        // 밝은 지형 위에서도 읽히도록 반투명 어두운 바탕을 깐다
        _hud.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.07f, 0.09f, 0.62f),
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 6, ContentMarginBottom = 6,
        });
        _hud.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.7f));
        _hud.AddThemeConstantOverride("shadow_offset_x", 1);
        _hud.AddThemeConstantOverride("shadow_offset_y", 2);
        ui.AddChild(_hud);

        _result = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _result.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _result.AddThemeFontSizeOverride("font_size", 72);
        Outline(_result, 10);
        ui.AddChild(_result);
    }

    private static void Outline(Label label, int size)
    {
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", size);
    }

    private void BuildEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.16f, 0.17f, 0.19f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.6f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 30, 0), LightEnergy = 0.8f });
    }
}
