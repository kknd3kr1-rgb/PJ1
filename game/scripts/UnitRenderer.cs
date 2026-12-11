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
    private const int Stride = 16;   // 인스턴스당 float 수: 변환 12 + 색 4

    private readonly List<UnitView> _views = new();
    private readonly PartSink _sink = new();
    private MultiMeshInstance3D[] _instances = null!;
    private float[][] _buffers = null!;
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
        };

        _instances = new MultiMeshInstance3D[PartSink.KindCount];
        _buffers = new float[PartSink.KindCount][];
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
            _buffers[k] = Array.Empty<float>();
        }
    }

    public void Add(UnitView view) => _views.Add(view);

    public override void _Process(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        float dt = (float)delta;
        var visible = _camera.VisibleRegion(VisibleMargin);
        _sink.Clear();
        int drawn = 0;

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
            if (!visible.Contains(p.X, p.Y))
            {
                view.MarkHidden();
                continue;
            }
            if (!view.Unit.IsDead) view.Update(dt);
            view.Emit(_sink);
            drawn++;
        }
        VisibleUnits = drawn;

        for (int k = 0; k < PartSink.KindCount; k++) Upload(k, _sink.Get((PartMesh)k));
        LastMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    private void Upload(int kind, List<PartSink.Instance> parts)
    {
        var multiMesh = _instances[kind].Multimesh;
        int count = parts.Count;

        // 버퍼는 용량 전체를 매 프레임 올려야 하므로(크기가 InstanceCount 와 같아야 함) 용량을 쓰는 만큼에 가깝게 둔다.
        // 늘릴 때는 2배, 쓰는 양이 용량의 1/4 아래로 떨어지면 절반으로 (InstanceCount 변경은 재할당이라 자주 하지 않음)
        int current = multiMesh.InstanceCount;
        if (count > current || (current > 256 && count < current / 4))
        {
            int capacity = Math.Max(256, count > current ? Math.Max(count, current * 2) : current / 2);
            multiMesh.InstanceCount = capacity;
            _buffers[kind] = new float[capacity * Stride];
        }

        var buffer = _buffers[kind];
        for (int i = 0; i < count; i++)
        {
            var t = parts[i].Transform;
            var c = parts[i].Color;
            int o = i * Stride;
            // MultiMesh 버퍼 형식: 행 우선 3x4 변환 (basis 의 행 + origin) 다음 색
            buffer[o + 0] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
            buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
            buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;
            buffer[o + 12] = c.R; buffer[o + 13] = c.G; buffer[o + 14] = c.B; buffer[o + 15] = c.A;
        }

        if (multiMesh.InstanceCount > 0) RenderingServer.MultimeshSetBuffer(multiMesh.GetRid(), buffer);
        multiMesh.VisibleInstanceCount = count;
    }
}
