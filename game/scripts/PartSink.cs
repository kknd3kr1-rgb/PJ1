using Godot;

namespace PJ1.Game;

/// <summary>유닛을 이루는 부품의 모양 종류. 종류마다 MultiMesh 하나로 한꺼번에 그린다.</summary>
public enum PartMesh { Bone, Head, Box, Shield, Ring }

/// <summary>
/// 한 프레임 동안 그릴 부품을 모양별로 모으는 버퍼.
/// 중간 목록 없이 MultiMesh 버퍼 형식(행 우선 3x4 변환 12 + 색 4 = float 16개)으로 바로 적는다.
/// </summary>
public sealed class PartSink
{
    public const int Stride = 16;

    public static readonly int KindCount = Enum.GetValues<PartMesh>().Length;

    private readonly float[][] _buffers;
    private readonly int[] _counts;

    public PartSink()
    {
        _buffers = new float[KindCount][];
        _counts = new int[KindCount];
        for (int i = 0; i < KindCount; i++) _buffers[i] = new float[256 * Stride];
    }

    /// <summary>
    /// root(행 우선 3x4, float 12개) × local(같은 형식, locals[lo..lo+12]) 을 바로 버퍼에 적는다.
    /// Godot 의 Transform3D 연산자보다 빠르다 (화면 안 부품 수만 개를 매 프레임 곱하므로).
    /// </summary>
    public void AddProduct(PartMesh kind, float[] root, float[] locals, int lo, in Color c)
    {
        int k = (int)kind;
        var buffer = _buffers[k];
        int o = _counts[k] * Stride;
        if (o + Stride > buffer.Length)
        {
            Array.Resize(ref _buffers[k], buffer.Length * 2);
            buffer = _buffers[k];
        }
        for (int row = 0; row < 3; row++)
        {
            float a0 = root[row * 4], a1 = root[row * 4 + 1], a2 = root[row * 4 + 2], a3 = root[row * 4 + 3];
            int d = o + row * 4;
            buffer[d + 0] = a0 * locals[lo + 0] + a1 * locals[lo + 4] + a2 * locals[lo + 8];
            buffer[d + 1] = a0 * locals[lo + 1] + a1 * locals[lo + 5] + a2 * locals[lo + 9];
            buffer[d + 2] = a0 * locals[lo + 2] + a1 * locals[lo + 6] + a2 * locals[lo + 10];
            buffer[d + 3] = a0 * locals[lo + 3] + a1 * locals[lo + 7] + a2 * locals[lo + 11] + a3;
        }
        buffer[o + 12] = c.R; buffer[o + 13] = c.G; buffer[o + 14] = c.B; buffer[o + 15] = c.A;
        _counts[k]++;
    }

    /// <summary>Transform3D → 행 우선 3x4 (float 12개).</summary>
    public static void ToRows(in Transform3D t, float[] dst, int o)
    {
        dst[o + 0] = t.Basis.X.X; dst[o + 1] = t.Basis.Y.X; dst[o + 2] = t.Basis.Z.X; dst[o + 3] = t.Origin.X;
        dst[o + 4] = t.Basis.X.Y; dst[o + 5] = t.Basis.Y.Y; dst[o + 6] = t.Basis.Z.Y; dst[o + 7] = t.Origin.Y;
        dst[o + 8] = t.Basis.X.Z; dst[o + 9] = t.Basis.Y.Z; dst[o + 10] = t.Basis.Z.Z; dst[o + 11] = t.Origin.Z;
    }

    public void Add(PartMesh kind, in Transform3D t, in Color c)
    {
        int k = (int)kind;
        var buffer = _buffers[k];
        int o = _counts[k] * Stride;
        if (o + Stride > buffer.Length)
        {
            Array.Resize(ref _buffers[k], buffer.Length * 2);
            buffer = _buffers[k];
        }
        buffer[o + 0] = t.Basis.X.X; buffer[o + 1] = t.Basis.Y.X; buffer[o + 2] = t.Basis.Z.X; buffer[o + 3] = t.Origin.X;
        buffer[o + 4] = t.Basis.X.Y; buffer[o + 5] = t.Basis.Y.Y; buffer[o + 6] = t.Basis.Z.Y; buffer[o + 7] = t.Origin.Y;
        buffer[o + 8] = t.Basis.X.Z; buffer[o + 9] = t.Basis.Y.Z; buffer[o + 10] = t.Basis.Z.Z; buffer[o + 11] = t.Origin.Z;
        buffer[o + 12] = c.R; buffer[o + 13] = c.G; buffer[o + 14] = c.B; buffer[o + 15] = c.A;
        _counts[k]++;
    }

    /// <summary>이번 프레임에 쌓인 부품 수.</summary>
    public int Count(PartMesh kind) => _counts[(int)kind];

    /// <summary>버퍼 (앞쪽 Count × Stride 만 유효).</summary>
    public float[] Buffer(PartMesh kind) => _buffers[(int)kind];

    public void Clear() => Array.Clear(_counts);

    /// <summary>쓰는 양이 용량의 1/4 아래면 용량을 절반으로 (최소 256개). 내용은 다음 프레임에 다시 채운다.</summary>
    public void ShrinkIfSparse(PartMesh kind)
    {
        int k = (int)kind;
        int capacity = _buffers[k].Length / Stride;
        if (capacity > 256 && _counts[k] < capacity / 4) _buffers[k] = new float[capacity / 2 * Stride];
    }
}
