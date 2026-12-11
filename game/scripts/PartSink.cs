using Godot;

namespace PJ1.Game;

/// <summary>유닛을 이루는 부품의 모양 종류. 종류마다 MultiMesh 하나로 한꺼번에 그린다.</summary>
public enum PartMesh { Bone, Head, Box, Shield, Ring }

/// <summary>한 프레임 동안 그릴 부품(전역 변환 + 색)을 모양별로 모으는 버퍼.</summary>
public sealed class PartSink
{
    public readonly struct Instance
    {
        public Instance(Transform3D transform, Color color)
        {
            Transform = transform;
            Color = color;
        }

        public Transform3D Transform { get; }
        public Color Color { get; }
    }

    public static readonly int KindCount = Enum.GetValues<PartMesh>().Length;

    private readonly List<Instance>[] _lists;

    public PartSink()
    {
        _lists = new List<Instance>[KindCount];
        for (int i = 0; i < KindCount; i++) _lists[i] = new List<Instance>(1024);
    }

    public void Add(PartMesh kind, Transform3D transform, Color color) => _lists[(int)kind].Add(new Instance(transform, color));

    public List<Instance> Get(PartMesh kind) => _lists[(int)kind];

    public void Clear()
    {
        foreach (var list in _lists) list.Clear();
    }
}
