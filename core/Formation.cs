using System.Numerics;

namespace PJ1.Core;

/// <summary>여러 유닛에 이동 명령을 내릴 때 쓰는 대열 계산.</summary>
public static class Formation
{
    /// <summary>
    /// 정사각형에 가까운 격자 대열의 슬롯 오프셋을 만든다.
    /// 첫 줄이 진행 방향(forward) 앞쪽이고, 마지막 줄은 가운데 정렬된다.
    /// </summary>
    public static List<Vector2> Grid(int count, float spacing, Vector2 forward)
    {
        var result = new List<Vector2>(count);
        if (count <= 0) return result;

        forward = forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
        var right = new Vector2(-forward.Y, forward.X);

        int cols = (int)MathF.Ceiling(MathF.Sqrt(count));
        int rows = (int)MathF.Ceiling(count / (float)cols);

        for (int i = 0; i < count; i++)
        {
            int row = i / cols;
            int col = i % cols;
            int inRow = row == rows - 1 ? count - row * cols : cols;

            float x = (col - (inRow - 1) / 2f) * spacing;
            float y = -(row - (rows - 1) / 2f) * spacing;
            result.Add(right * x + forward * y);
        }
        return result;
    }
}
