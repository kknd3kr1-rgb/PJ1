using Godot;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>Core 좌표(지면 2D)와 Godot 3D 좌표 사이 변환.</summary>
public static class Conv
{
    public static Vector3 ToGodot(NVec2 v, float height = 0f) => new(v.X, height, v.Y);

    public static NVec2 ToCore(Vector3 v) => new(v.X, v.Z);
}
