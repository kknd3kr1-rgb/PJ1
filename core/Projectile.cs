using System.Numerics;

namespace PJ1.Core;

/// <summary>날아가는 화살·볼트. 대상을 따라가다 닿으면 피해를 준다 (대상이 죽으면 사라짐).</summary>
public sealed class Projectile
{
    internal Projectile(int ownerId, int targetId, Vector2 start, Vector2 targetPosition, float speed, float damage)
    {
        OwnerId = ownerId;
        TargetId = targetId;
        Start = start;
        Position = start;
        TargetPosition = targetPosition;
        Speed = speed;
        Damage = damage;
    }

    public int OwnerId { get; }
    public int TargetId { get; }
    public Vector2 Start { get; }
    public Vector2 Position { get; internal set; }

    /// <summary>대상의 마지막 위치.</summary>
    public Vector2 TargetPosition { get; internal set; }

    public float Speed { get; }
    public float Damage { get; }

    /// <summary>비행 진행도 0~1 (포물선 표현용).</summary>
    public float Progress
    {
        get
        {
            float travelled = Vector2.Distance(Start, Position);
            float remaining = Vector2.Distance(Position, TargetPosition);
            float total = travelled + remaining;
            return total > 1e-4f ? travelled / total : 1f;
        }
    }

    internal bool Done { get; set; }
}
