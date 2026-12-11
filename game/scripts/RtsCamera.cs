using Godot;

namespace PJ1.Game;

/// <summary>
/// 쿼터뷰 RTS 카메라. 이 노드는 지면 위 초점 위치이고,
/// 자식 직교 카메라가 비스듬히 내려다본다.
/// WASD/방향키·화면 가장자리로 이동, 마우스 휠로 줌.
/// </summary>
public partial class RtsCamera : Node3D
{
    private const float Yaw = 45f;          // 수평 회전 (도)
    private const float Pitch = 35f;        // 내려다보는 각도 (도)
    private const float Distance = 100f;    // 초점에서 카메라까지 거리
    private const float MinZoom = 10f;
    private const float MaxZoom = 60f;
    private const int EdgeMargin = 8;       // 가장자리 스크롤 감지 폭 (픽셀)

    private float _zoom = 20f;

    public Camera3D Camera { get; private set; } = null!;

    /// <summary>초점이 벗어나지 않을 범위 (맵 절반 크기).</summary>
    public float Bound { get; set; } = 50f;

    public override void _Ready()
    {
        RotationDegrees = new Vector3(0, Yaw, 0);

        Camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = _zoom,
            Near = 1f,
            Far = 400f,
        };
        AddChild(Camera);

        float pitch = Mathf.DegToRad(Pitch);
        Camera.Position = new Vector3(0, Mathf.Sin(pitch) * Distance, Mathf.Cos(pitch) * Distance);
        Camera.LookAt(GlobalPosition, Vector3.Up);
        Camera.MakeCurrent();
    }

    public override void _Process(double delta)
    {
        var input = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) input.Y += 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) input.Y -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) input.X += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) input.X -= 1;
        input += EdgeScrollInput();

        if (input == Vector2.Zero) return;

        // 카메라가 바라보는 방향 기준으로 지면 위에서 이동
        var forward = -GlobalBasis.Z;
        forward.Y = 0;
        forward = forward.Normalized();
        var right = GlobalBasis.X;
        right.Y = 0;
        right = right.Normalized();

        float speed = _zoom * 1.2f;
        var move = (right * input.X + forward * input.Y).Normalized() * speed * (float)delta;
        var p = Position + move;
        p.X = Mathf.Clamp(p.X, -Bound, Bound);
        p.Z = Mathf.Clamp(p.Z, -Bound, Bound);
        Position = p;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) SetZoom(_zoom * 0.9f);
            else if (mb.ButtonIndex == MouseButton.WheelDown) SetZoom(_zoom * 1.1f);
        }
    }

    /// <summary>지형 높이 조회 함수. 없으면 지면을 y=0 평면으로 본다.</summary>
    public Func<Vector3, float>? HeightAt { get; set; }

    /// <summary>화면 좌표가 가리키는 지형 위 지점. 지형을 가리키지 않으면 null.</summary>
    public Vector3? GroundPointFromScreen(Vector2 screen)
    {
        var origin = Camera.ProjectRayOrigin(screen);
        var normal = Camera.ProjectRayNormal(screen);
        if (HeightAt is null) return new Plane(Vector3.Up, 0).IntersectsRay(origin, normal);

        // 광선을 따라 조금씩 전진하며 처음 지형 아래로 들어가는 지점을 찾는다
        // 가장 높은 지형(절벽 4m)보다 위 구간은 건너뛴다
        const float step = 0.25f;
        float tStart = normal.Y < -1e-4f ? Mathf.Max(0, (origin.Y - 5f) / -normal.Y) : 0f;
        for (float t = tStart; t < Far(); t += step)
        {
            var p = origin + normal * t;
            float h = HeightAt(p);
            if (p.Y <= h) return new Vector3(p.X, h, p.Z);
        }
        return null;
    }

    private float Far() => Camera.Far;

    private void SetZoom(float zoom)
    {
        _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
        Camera.Size = _zoom;
    }

    private Vector2 EdgeScrollInput()
    {
        if (!DisplayServer.WindowIsFocused()) return Vector2.Zero;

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
