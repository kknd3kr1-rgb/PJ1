using Godot;

namespace PJ1.Game;

/// <summary>
/// 모든 유닛을 부품 모양별 MultiMesh 로 한꺼번에 그린다.
/// 매 프레임 화면에 보이는 영역 안의 유닛만 부품을 만들어 GPU 로 올린다.
/// </summary>
public partial class UnitRenderer : Node3D
{
    /// <summary>화면 밖 여유 (m). 키 큰 유닛·말이 가장자리에서 잘리지 않게.</summary>
    private const float VisibleMargin = 6f;
    private const int Stride = PartSink.Stride;   // 인스턴스당 float 수: 변환 12 + 색 4

    private readonly List<UnitView> _views = new();
    private readonly PartSink _sink = new();
    private MultiMeshInstance3D[] _instances = null!;
    private RtsCamera _camera = null!;

    /// <summary>지난 프레임에 그린 유닛 수 (성능 확인용).</summary>
    public int VisibleUnits { get; private set; }

    /// <summary>마지막 프레임의 갱신·부품 생성·업로드 시간 (ms, 성능 확인용).</summary>
    public double LastMs { get; private set; }

    public void Init(RtsCamera camera)
    {
        _camera = camera;
        var meshes = new Mesh[PartSink.KindCount];
        meshes[(int)PartMesh.Bone] = new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.035f, Height = 1f, RadialSegments = 6, Rings = 1 };
        meshes[(int)PartMesh.Head] = new SphereMesh { Radius = 0.14f, Height = 0.28f, RadialSegments = 10, Rings = 5 };
        meshes[(int)PartMesh.Box] = new BoxMesh { Size = Vector3.One };
        meshes[(int)PartMesh.Shield] = new CylinderMesh { TopRadius = 0.28f, BottomRadius = 0.28f, Height = 0.04f, RadialSegments = 12, Rings = 1 };
        meshes[(int)PartMesh.Ring] = new TorusMesh { InnerRadius = 0.55f, OuterRadius = 0.62f, Rings = 20, RingSegments = 4 };

        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,   // 인스턴스 색을 그대로 쓴다
            VertexColorIsSrgb = true,        // 색 값은 sRGB 로 적었으므로 선형으로 바꿔 지정한 색 그대로 보이게 (안 하면 옅게 바래 풀밭에 묻힌다)
        };

        _instances = new MultiMeshInstance3D[PartSink.KindCount];
        for (int k = 0; k < PartSink.KindCount; k++)
        {
            var multiMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = meshes[k],
            };
            _instances[k] = new MultiMeshInstance3D
            {
                Multimesh = multiMesh,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // 인스턴스가 맵 전체에 흩어지므로 컬링 범위를 맵보다 크게
                CustomAabb = new Aabb(new Vector3(-2000, -100, -2000), new Vector3(4000, 200, 4000)),
            };
            AddChild(_instances[k]);
        }
    }

    /// <summary>전장의 안개 (없으면 모두 그림).</summary>
    public PlayerSight? Sight { get; set; }

    public void Add(UnitView view) => _views.Add(view);

    /// <summary>마지막 프레임의 자세 계산·부품 생성 시간, 버퍼 올리기 시간 (ms), 부품 수.</summary>
    public double PoseMs { get; private set; }
    public double UploadMs { get; private set; }

    /// <summary>자세 시간 세부: 상태 갱신(높이·회전), 자세 다시 계산, 부품 행렬 곱 (ms).</summary>
    public double UpdateMs { get; private set; }
    public double RebuildMs { get; private set; }
    public double EmitMs { get; private set; }
    public int PartCount { get; private set; }

    public override void _Process(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        float dt = (float)delta * Main.GameSpeed;   // 걷기·사망 연출도 게임 속도에 맞춘다
        UnitView.AdvanceClock(dt);
        var visible = _camera.VisibleRegion(VisibleMargin);
        _sink.Clear();
        int drawn = 0;
        long updateTicks = 0, poseTicks = 0, emitTicks = 0;

        for (int i = _views.Count - 1; i >= 0; i--)
        {
            var view = _views[i];
            view.UpdateDeath(dt);
            if (view.Finished)
            {
                // 순서는 상관없으므로 마지막 것과 바꿔 지운다 (수천 개 목록에서 RemoveAt 중간 삭제는 느림)
                _views[i] = _views[^1];
                _views.RemoveAt(_views.Count - 1);
                continue;
            }

            // 화면 밖은 자세 계산·부품 생성을 건너뛴다
            var p = view.Unit.Position;
            if (!visible.Contains(p.X, p.Y) || (Sight is not null && !Sight.IsShown(view.Unit)))
            {
                view.MarkHidden();
                continue;
            }
            long a = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!view.Unit.IsDead) view.Update(dt);
            long b = System.Diagnostics.Stopwatch.GetTimestamp();
            // 자세는 공유 캐시에서 고른다 (매 프레임, 처음 나온 동작 단계만 새로 계산)
            view.RebuildPose();
            long c = System.Diagnostics.Stopwatch.GetTimestamp();
            view.Emit(_sink);
            long d = System.Diagnostics.Stopwatch.GetTimestamp();
            updateTicks += b - a;
            poseTicks += c - b;
            emitTicks += d - c;
            drawn++;
        }
        VisibleUnits = drawn;
        // 다음 프레임 자세에 반영. 기준선 근처에서 깜빡이지 않게 끌 때는 기준보다 200 적을 때
        UnitView.Crowded = drawn >= (UnitView.Crowded ? UnitView.CrowdedThreshold - 200 : UnitView.CrowdedThreshold);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();

        for (int k = 0; k < PartSink.KindCount; k++) Upload(k);
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        PoseMs = (t1 - t0) * f;
        UpdateMs = updateTicks * f;
        RebuildMs = poseTicks * f;
        EmitMs = emitTicks * f;
        UploadMs = (t2 - t1) * f;
        LastMs = (t2 - t0) * f;
        PartCount = 0;
        for (int k = 0; k < PartSink.KindCount; k++) PartCount += _sink.Count((PartMesh)k);
    }

    private void Upload(int kind)
    {
        var multiMesh = _instances[kind].Multimesh;
        var buffer = _sink.Buffer((PartMesh)kind);
        int count = _sink.Count((PartMesh)kind);

        // 버퍼 길이는 InstanceCount × Stride 와 같아야 한다. 부품 버퍼 용량이 바뀔 때만 InstanceCount 를 바꾼다 (재할당).
        int capacity = buffer.Length / Stride;
        if (multiMesh.InstanceCount != capacity) multiMesh.InstanceCount = capacity;
        RenderingServer.MultimeshSetBuffer(multiMesh.GetRid(), buffer);
        multiMesh.VisibleInstanceCount = count;

        // 쓰는 양이 용량의 1/4 아래면 다음 프레임부터 절반 용량 (GPU 로 올리는 양을 줄인다)
        _sink.ShrinkIfSparse((PartMesh)kind);
    }
}
