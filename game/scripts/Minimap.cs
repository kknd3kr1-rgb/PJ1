using Godot;
using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 왼쪽 아래 미니맵 (스타크래프트 방식). 전체 지형과 유닛을 팀 색 점으로, 현재 화면 범위를 흰 테두리로 보여준다.
/// 좌클릭·드래그: 카메라 이동 / 우클릭: 선택 유닛 이동 (Ctrl+우클릭: 공격 이동).
/// </summary>
public partial class Minimap : Control
{
    public const float SizePx = 220f;
    private const float MarginPx = 10f;
    private const float RefreshInterval = 0.1f;   // 유닛 점 갱신 간격 (초)

    private GameWorld _world = null!;
    private RtsCamera _camera = null!;
    private SelectionController _selection = null!;
    private Func<int, Color> _teamColor = null!;
    private ImageTexture _terrainTexture = null!;
    private Image _terrainImage = null!;
    private byte[] _basePixels = Array.Empty<byte>();
    private byte[] _fogPixels = Array.Empty<byte>();
    private int _fogVersion = -1;

    /// <summary>전장의 안개 (없으면 모두 보임).</summary>
    public PlayerSight? Sight { get; set; }

    /// <summary>정찰 정보 (요충지·적 마지막 목격). 없으면 그리지 않는다.</summary>
    public IntelState? Intel { get; set; }
    private int _dot = 2;
    private ImageTexture _unitTexture = null!;
    private Image _unitImage = null!;
    private byte[] _unitPixels = Array.Empty<byte>();
    private float _refresh;
    private bool _dragging;

    /// <summary>미니맵 우클릭 명령을 받은 횟수 (자동 테스트 확인용).</summary>
    public int CommandsReceived { get; private set; }

    public void Init(GameWorld world, RtsCamera camera, SelectionController selection, Func<int, Color> teamColor)
    {
        _world = world;
        _camera = camera;
        _selection = selection;
        _teamColor = teamColor;

        var map = world.Terrain;
        var pixels = new byte[map.Width * map.Height * 4];
        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                var c = TerrainView.ColorOf(map, x, y);
                int o = (y * map.Width + x) * 4;
                pixels[o] = (byte)(c.R * 255); pixels[o + 1] = (byte)(c.G * 255); pixels[o + 2] = (byte)(c.B * 255); pixels[o + 3] = 255;
            }
        }
        _basePixels = pixels;
        _fogPixels = (byte[])pixels.Clone();
        _terrainImage = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgba8, pixels);
        _terrainTexture = ImageTexture.CreateFromImage(_terrainImage);

        _unitPixels = new byte[map.Width * map.Height * 4];
        _dot = Math.Max(2, map.Width / 128);
        _unitImage = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgba8, _unitPixels);
        _unitTexture = ImageTexture.CreateFromImage(_unitImage);
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = " ";   // 비어 있으면 _GetTooltip 이 불리지 않는다
        TextureFilter = TextureFilterEnum.Nearest;
        Layout();
    }

    /// <summary>
    /// 뷰포트 왼쪽 아래에 직접 배치한다. 앵커는 부모(CanvasLayer) 크기 계산 시점에 따라 어긋날 수 있어 쓰지 않는다.
    /// 화면이 작으면 세로의 35% 까지만 차지한다.
    /// </summary>
    private void Layout()
    {
        var viewport = GetViewportRect().Size;
        float side = Mathf.Min(SizePx, viewport.Y * 0.35f);
        Size = new Vector2(side, side);
        Position = new Vector2(MarginPx, viewport.Y - MarginPx - side);
    }

    public override void _Process(double delta)
    {
        long t0 = UiProfile.Start();
        Layout();
        _refresh -= (float)delta;
        if (_refresh <= 0)
        {
            _refresh = RefreshInterval;
            RefreshUnits();
        }
        QueueRedraw();   // 카메라 범위 테두리는 매 프레임
        UiProfile.Minimap = System.Math.Max(UiProfile.Minimap, UiProfile.Since(t0));
    }

    private void RefreshUnits()
    {
        var map = _world.Terrain;
        RefreshFog();
        Array.Clear(_unitPixels);
        foreach (var unit in _world.Units)
        {
            if (Sight is not null && !Sight.IsShown(unit)) continue;   // 시야 밖 적은 점도 숨긴다
            var c = _teamColor(unit.Team);
            var (cx, cy) = map.CellOf(unit.Position);
            // 맵 크기에 비례한 점 (화면에서 약 1.5픽셀 이상)
            for (int dy = 0; dy < _dot; dy++)
            {
                for (int dx = 0; dx < _dot; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (!map.InBounds(x, y)) continue;
                    int o = (y * map.Width + x) * 4;
                    _unitPixels[o] = (byte)(c.R * 255); _unitPixels[o + 1] = (byte)(c.G * 255); _unitPixels[o + 2] = (byte)(c.B * 255); _unitPixels[o + 3] = 255;
                }
            }
        }
        _unitImage.SetData(map.Width, map.Height, false, Image.Format.Rgba8, _unitPixels);
        _unitTexture.Update(_unitImage);
    }

    /// <summary>미탐색 = 검정, 탐색됨 = 회색 음영, 보임 = 원래 색. 시야가 바뀌었을 때만 다시 만든다.</summary>
    private void RefreshFog()
    {
        if (Sight is not { FogEnabled: true } sight || sight.Vision.Version == _fogVersion) return;
        _fogVersion = sight.Vision.Version;
        var states = sight.Vision.States;
        for (int c = 0; c < states.Length; c++)
        {
            int o = c * 4;
            switch ((Visibility)states[c])
            {
                case Visibility.Unexplored:
                    _fogPixels[o] = _fogPixels[o + 1] = _fogPixels[o + 2] = 0;
                    break;
                case Visibility.Explored:
                    byte grey = (byte)((_basePixels[o] * 0.3f + _basePixels[o + 1] * 0.59f + _basePixels[o + 2] * 0.11f) * 0.55f);
                    _fogPixels[o] = _fogPixels[o + 1] = _fogPixels[o + 2] = grey;
                    break;
                default:
                    _fogPixels[o] = _basePixels[o]; _fogPixels[o + 1] = _basePixels[o + 1]; _fogPixels[o + 2] = _basePixels[o + 2];
                    break;
            }
        }
        var map = _world.Terrain;
        _terrainImage.SetData(map.Width, map.Height, false, Image.Format.Rgba8, _fogPixels);
        _terrainTexture.Update(_terrainImage);
    }

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size);
        DrawRect(rect, Colors.Black);
        DrawTextureRect(_terrainTexture, rect, false);
        DrawTextureRect(_unitTexture, rect, false);
        DrawIntel();

        var corners = _camera.GroundCorners().Select(c => MapToLocal(new NVec2(c.X, c.Z))).ToList();
        corners.Add(corners[0]);
        DrawPolyline(corners.ToArray(), Colors.White, 1.5f);
        DrawRect(rect, new Color(0.6f, 0.6f, 0.6f), false, 2f);
    }

    /// <summary>아는 요충지(▲·◆)와 적 마지막 목격(점선 원)을 미니맵에 작게 그린다.</summary>
    private void DrawIntel()
    {
        if (Intel is null) return;
        foreach (var s in Intel.StaleSightings)
            IntelMarks.DrawSighting(this, MapToLocal(s.Position), 4f, IntelMarks.SightingColor(_teamColor(s.Team), Intel.Sightings.AgeOf(s)));
        foreach (var p in Intel.Strategic.Points)
        {
            if (!Intel.Knows(p)) continue;
            int holder = Intel.HolderOf(p);
            IntelMarks.DrawPoint(this, MapToLocal(p.Position), p.Kind, 3.5f, holder < 0 ? null : _teamColor(holder));
        }
    }

    /// <summary>미니맵의 요충지 마크에 마우스를 올리면 이름·주둔 팀·주둔 시 능력치를 보여 준다.</summary>
    public override string _GetTooltip(Vector2 atPosition)
    {
        if (Intel is null) return "";
        StrategicPoint? best = null;
        float bestD = 8f;
        foreach (var p in Intel.Strategic.Points)
        {
            if (!Intel.Knows(p)) continue;
            float d = MapToLocal(p.Position).DistanceTo(atPosition);
            if (d < bestD) { bestD = d; best = p; }
        }
        if (best is null) return "";
        int holder = Intel.HolderOf(best);
        return $"{best.Label}{(holder < 0 ? "" : $" · {Main.TeamName(holder)} 주둔")}\n{best.BonusLabel} (반경 {StrategicPoints.HoldRadius:0}m 안 {StrategicPoints.HoldMinUnits}기 이상)";
    }

    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb when _selection.Pending != PendingCommand.None:
                // A·M·P 단축키 다음 미니맵 좌클릭 = 그 지점으로 명령
                _selection.ExecutePendingAtMap(LocalToMap(mb.Position));
                CommandsReceived++;
                GD.Print($"[minimap] 단축키 명령 수신: 지면 {LocalToMap(mb.Position)}");
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                _dragging = mb.Pressed;
                if (mb.Pressed) _camera.CenterOn(Conv.ToGodot(LocalToMap(mb.Position)));
                AcceptEvent();
                break;
            case InputEventMouseMotion mm when _dragging:
                _camera.CenterOn(Conv.ToGodot(LocalToMap(mm.Position)));
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } mb:
                _selection.CommandAtMap(LocalToMap(mb.Position), mb.CtrlPressed);
                CommandsReceived++;
                GD.Print($"[minimap] 우클릭 명령 수신: 지면 {LocalToMap(mb.Position)}, Ctrl={mb.CtrlPressed}");
                AcceptEvent();
                break;
        }
    }

    /// <summary>지면 좌표 → 미니맵 안 좌표.</summary>
    public Vector2 MapToLocal(NVec2 p)
    {
        var map = _world.Terrain;
        return new Vector2((p.X + map.HalfWidth) / (map.HalfWidth * 2) * Size.X, (p.Y + map.HalfHeight) / (map.HalfHeight * 2) * Size.Y);
    }

    /// <summary>지면 좌표 → 화면(뷰포트) 좌표. 자동 테스트에서 미니맵 클릭에 쓴다.</summary>
    public Vector2 MapToScreen(NVec2 p) => GlobalPosition + MapToLocal(p);

    private NVec2 LocalToMap(Vector2 local)
    {
        var map = _world.Terrain;
        return new NVec2(local.X / Size.X * map.HalfWidth * 2 - map.HalfWidth, local.Y / Size.Y * map.HalfHeight * 2 - map.HalfHeight);
    }
}
