namespace PJ1.Core;

/// <summary>유닛 종류별 기본 능력치.</summary>
/// <param name="Name">표시 이름</param>
/// <param name="MoveSpeed">이동 속도 (m/초)</param>
/// <param name="Radius">충돌 반경 (m)</param>
/// <param name="MaxHp">최대 체력</param>
public sealed record UnitStats(string Name, float MoveSpeed, float Radius, int MaxHp)
{
    /// <summary>검과 방패를 든 기본 보병.</summary>
    public static readonly UnitStats Swordsman = new("검병", 4.0f, 0.45f, 100);
}
