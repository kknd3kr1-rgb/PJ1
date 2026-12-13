using Godot;

namespace PJ1.Game;

/// <summary>
/// RTS 쿼터뷰 카메라. 기본 크기(가장 넓은 화면)에서 마우스 휠로 줌인만 할 수 있다 (줌아웃은 기본 크기까지).
/// 이 노드는 지면 위 초점 위치이고 Y축으로 돌아가며(수평 회전), 자식 직교 카메라가 내려다본다.
/// 기본 방향은 45° (화면 위 = 북동쪽). Q/E 로 45°씩 부드럽게 회전.
/// 방향키·화면 가장자리로 이동(화면 기준 방향, WASD 는 명령 단축키라 쓰지 않음), 미니맵 클릭으로 바로 이동(<see cref="CenterOn"/>).
/// </summary>
public partial class RtsCamera : Node3D
{
    private const float Pitch = 35f;        // 내려다보는 각도 (도)
    private const float Distance = 100f;    // 초점에서 카메라까지 거리
    public const float ViewSize = 54f;      // 화면 세로에 보이는 크기 (m). 가장 넓은 화면 = 기본값, 이보다 줌아웃하지 않는다
    public const float MinViewSize = 18f;   // 가장 줌인한 크기 (3배 확대)
    private const float ZoomStep = 0.85f;   // 휠 한 칸에 바뀌는 크기 비율
    private const float ZoomSpeed = 10f;    // 목표 크기로 따라가는 빠르기 (1/초)
    private const float PanSpeed = 68f;     // 이동 속도 (m/초)
    private const int EdgeMargin = 8;       // 가장자리 스크롤 감지 폭 (픽셀)

    /// <summary>화면 가장자리 스크롤 사용 여부. 자동 테스트는 끈다.</summary>
    public bool EdgeScrollEnabled { get; set; } = true;
    private const float DefaultYaw = -45f;  // 기본 수평 각도 (도). 화면 위가 북동쪽(+X, -Z)
    private const float YawStep = 45f;      // Q/E 한 번에 도는 각도
    private const float YawSpeed = 240f;    // 회전 속도 (도/초)

    /// <summary>지형 높이 범위 (m). 화면에 보이는 범위를 계산할 때 쓴다.</summary>
    private const float MinGroundY = -1.5f, MaxGroundY = TerrainView.MaxHeight + 0.5f;

    private float _yaw = DefaultYaw;
    private float _targetYaw = DefaultYaw;
    private float _targetSize = ViewSize;

    /// <summary>지금 화면 세로에 보이는 크기 (m).</summary>
    public float CurrentViewSize => Camera.Size;

    /// <summary>휠 위: 줌인 (최대 <see cref="MinViewSize"/>).</summary>
    public void ZoomIn() => _targetSize = Mathf.Max(MinViewSize, _targetSize * ZoomStep);

    /// <summary>휠 아래: 줌아웃. 기본 크기(<see cref="ViewSize"/>)보다 넓어지지 않는다.</summary>
    public void ZoomOut() => _targetSize = Mathf.Min(ViewSize, _targetSize / ZoomStep);

    /// <summary>줌을 바로 적용한다 (테스트용, 부드러운 전환 없이).</summary>
    public void SnapZoom() => Camera.Size = _targetSize;

    public Camera3D Camera { get; private set; } = null!;

    /// <summary>초점이 벗어나지 않을 범위 (맵 절반 크기).</summary>
    public float Bound { get; set; } = 50f;

    /// <summary>지형 높이 조회 함수. 없으면 지면을 y=0 평면으로 본다.</summary>
    public Func<Vector3, float>? HeightAt { get; set; }

    public override void _Ready()
    {
        Camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = ViewSize,
            Near = 1f,
            Far = 400f,
        };
        AddChild(Camera);

        float pitch = Mathf.DegToRad(Pitch);
        Camera.Position = new Vector3(0, Mathf.Sin(pitch) * Distance, Mathf.Cos(pitch) * Distance);
        Camera.LookAt(GlobalPosition, Vector3.Up);
        Camera.MakeCurrent();
        RotationDegrees = new Vector3(0, _yaw, 0);
    }

    /// <summary>현재 수평 각도 (도).</summary>
    public float Yaw => _yaw;

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.Keycode == Key.Q) _targetYaw += YawStep;
            else if (key.Keycode == Key.E) _targetYaw -= YawStep;
        }
        else if (@event is InputEventMouseButton { Pressed: true } wheel)
        {
            if (wheel.ButtonIndex == MouseButton.WheelUp) ZoomIn();
            else if (wheel.ButtonIndex == MouseButton.WheelDown) ZoomOut();
        }
    }

    public override void _Process(double delta)
    {
        if (!Mathf.IsEqualApprox(_yaw, _targetYaw))
        {
            _yaw = Mathf.MoveToward(_yaw, _targetYaw, YawSpeed * (float)delta);
            RotationDegrees = new Vector3(0, _yaw, 0);
        }

        if (!Mathf.IsEqualApprox(Camera.Size, _targetSize))
        {
            float t = 1f - Mathf.Exp(-ZoomSpeed * (float)delta);
            Camera.Size = Mathf.Abs(Camera.Size - _targetSize) < 0.05f ? _targetSize : Mathf.Lerp(Camera.Size, _targetSize, t);
        }

        var input = Vector2.Zero;
        if (Input.IsKeyPressed(Key.Up)) input.Y += 1;
        if (Input.IsKeyPressed(Key.Down)) input.Y -= 1;
        if (Input.IsKeyPressed(Key.Right)) input.X += 1;
        if (Input.IsKeyPressed(Key.Left)) input.X -= 1;
        input += EdgeScrollInput();
        if (input == Vector2.Zero) return;

        // 화면 기준 방향을 회전된 지면 방향으로 바꾼다 (화면 위 = 이 노드의 -Z)
        var move = (Basis * new Vector3(input.X, 0, -input.Y)).Normalized() * PanSpeed * (Camera.Size / ViewSize) * (float)delta;   // 줌인하면 그만큼 천천히
        CenterOn(Position + move);
    }

    /// <summary>초점을 지면의 한 지점으로 옮긴다 (맵 범위 안으로 제한).</summary>
    public void CenterOn(Vector3 point)
        => Position = new Vector3(Mathf.Clamp(point.X, -Bound, Bound), 0, Mathf.Clamp(point.Z, -Bound, Bound));

    /// <summary>화면 좌표가 가리키는 지형 위 지점. 지형을 가리키지 않으면 null.</summary>
    public Vector3? GroundPointFromScreen(Vector2 screen)
    {
        var origin = Camera.ProjectRayOrigin(screen);
        var normal = Camera.ProjectRayNormal(screen);
        if (HeightAt is null) return new Plane(Vector3.Up, 0).IntersectsRay(origin, normal);

        // 광선을 따라 조금씩 전진하며 처음 지형 아래로 들어가는 지점을 찾는다 (가장 높은 지형 위 구간은 건너뜀)
        const float step = 0.25f;
        float tStart = normal.Y < -1e-4f ? Mathf.Max(0, (origin.Y - MaxGroundY) / -normal.Y) : 0f;
        for (float t = tStart; t < Camera.Far; t += step)
        {
            var p = origin + normal * t;
            float h = HeightAt(p);
            if (p.Y <= h) return new Vector3(p.X, h, p.Z);
        }
        return null;
    }

    /// <summary>화면 좌표를 높이 y 평면에 투영한 지점.</summary>
    public Vector3 ScreenToPlane(Vector2 screen, float y = 0f)
    {
        var origin = Camera.ProjectRayOrigin(screen);
        var normal = Camera.ProjectRayNormal(screen);
        return new Plane(Vector3.Up, y).IntersectsRay(origin, normal) ?? origin;
    }

    /// <summary>화면 네 모서리를 지면(y=0)에 투영한 점 (왼위, 오른위, 오른아래, 왼아래).</summary>
    public Vector3[] GroundCorners()
    {
        var size = GetViewport().GetVisibleRect().Size;
        return new[]
        {
            ScreenToPlane(Vector2.Zero),
            ScreenToPlane(new Vector2(size.X, 0)),
            ScreenToPlane(size),
            ScreenToPlane(new Vector2(0, size.Y)),
        };
    }

    /// <summary>화면에 보이는 지면 범위 (X, Z 좌표의 사각형). margin 만큼 넓힌다.</summary>
    public Rect2 VisibleGroundRect(float margin)
    {
        // 가장 낮은 지형과 가장 높은 지형 높이에 화면 모서리를 각각 투영해 모두 감싼다
        // (회전 각도와 상관없이 높은 산 위·낮은 계곡 속 유닛까지 포함)
        var size = GetViewport().GetVisibleRect().Size;
        var screens = new[] { Vector2.Zero, new Vector2(size.X, 0), size, new Vector2(0, size.Y) };
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (float y in new[] { MinGroundY, MaxGroundY })
            foreach (var s in screens)
            {
                var p = ScreenToPlane(s, y);
                minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
                minZ = Mathf.Min(minZ, p.Z); maxZ = Mathf.Max(maxZ, p.Z);
            }
        return new Rect2(minX - margin, minZ - margin, maxX - minX + margin * 2, maxZ - minZ + margin * 2);
    }

    /// <summary>
    /// 화면에 보이는 지면 영역을 카메라 방향에 맞춘 사각형으로 돌려준다.
    /// <see cref="VisibleGroundRect"/> 는 회전한 화면을 감싸는 축 정렬 사각형이라 45° 에서 실제보다 2배 가까이 넓다.
    /// </summary>
    public GroundView VisibleRegion(float margin)
    {
        var size = GetViewport().GetVisibleRect().Size;
        var screens = new[] { Vector2.Zero, new Vector2(size.X, 0), size, new Vector2(0, size.Y) };
        var basisX = Camera.GlobalBasis.X;
        var right = new Vector2(basisX.X, basisX.Z).Normalized();
        var forward = new Vector2(-right.Y, right.X);
        var origin = new Vector2(Position.X, Position.Z);

        float minR = float.MaxValue, maxR = float.MinValue, minF = float.MaxValue, maxF = float.MinValue;
        foreach (float y in new[] { MinGroundY, MaxGroundY })
            foreach (var s in screens)
            {
                var p3 = ScreenToPlane(s, y);
                var d = new Vector2(p3.X, p3.Z) - origin;
                float r = d.Dot(right), f = d.Dot(forward);
                minR = Mathf.Min(minR, r); maxR = Mathf.Max(maxR, r);
                minF = Mathf.Min(minF, f); maxF = Mathf.Max(maxF, f);
            }
        return new GroundView(origin, right, forward, minR - margin, maxR + margin, minF - margin, maxF + margin);
    }

    private Vector2 EdgeScrollInput()
    {
        if (!EdgeScrollEnabled || !DisplayServer.WindowIsFocused()) return Vector2.Zero;

        var viewport = GetViewport();
        var mouse = viewport.GetMousePosition();
        var size = viewport.GetVisibleRect().Size;
        if (mouse.X < 0 || mouse.Y < 0 || mouse.X > size.X || mouse.Y > size.Y) return Vector2.Zero;

        var result = Vector2.Zero;
        if (mouse.X <= EdgeMargin) result.X -= 1;
        if (mouse.X >= size.X - EdgeMargin) result.X += 1;
        if (mouse.Y <= EdgeMargin) result.Y += 1;
        if (mouse.Y >= size.Y - EdgeMargin) result.Y -= 1;
        return result;
    }
}

/// <summary>카메라 방향에 맞춘 지면 사각형 (X, Z 좌표). 화면 안 판정용.</summary>
public readonly struct GroundView
{
    private readonly Vector2 _origin, _right, _forward;
    private readonly float _minR, _maxR, _minF, _maxF;

    public GroundView(Vector2 origin, Vector2 right, Vector2 forward, float minR, float maxR, float minF, float maxF)
    {
        _origin = origin; _right = right; _forward = forward;
        _minR = minR; _maxR = maxR; _minF = minF; _maxF = maxF;
    }

    /// <summary>지면 좌표 (x, z) 가 영역 안인지.</summary>
    public bool Contains(float x, float z)
    {
        float dx = x - _origin.X, dz = z - _origin.Y;
        float r = dx * _right.X + dz * _right.Y;
        if (r < _minR || r > _maxR) return false;
        float f = dx * _forward.X + dz * _forward.Y;
        return f >= _minF && f <= _maxF;
    }
}
