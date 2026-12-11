using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 게임 세계의 유닛 하나. 좌표는 지면 평면 기준 (X, Y) 이며
/// 엔진 쪽에서 3D 의 (X, 0, Z) 로 옮겨 그린다.
/// </summary>
public sealed class Unit
{
    internal Unit(int id, int team, UnitStats stats, Vector2 position)
    {
        Id = id;
        Team = team;
        Stats = stats;
        Position = position;
        Hp = stats.MaxHp;
    }

    public int Id { get; }

    /// <summary>소속 진영. 0 = 플레이어.</summary>
    public int Team { get; }

    public UnitStats Stats { get; }

    public Vector2 Position { get; internal set; }

    /// <summary>바라보는 방향 (단위 벡터). 기본은 +Y.</summary>
    public Vector2 Facing { get; internal set; } = Vector2.UnitY;

    /// <summary>이동 목표 지점. null 이면 정지 상태.</summary>
    public Vector2? MoveTarget { get; internal set; }

    public int Hp { get; internal set; }

    /// <summary>지금까지 걸은 누적 거리. 걷기 애니메이션 위상 계산에 쓴다.</summary>
    public float DistanceTravelled { get; internal set; }

    public bool IsMoving => MoveTarget.HasValue;
}
