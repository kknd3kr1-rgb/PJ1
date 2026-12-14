namespace PJ1.Core;

/// <summary>
/// 숲 은신 규칙 (사용자 결정 2026-12-14). 정찰대가 숲에서 멈춰 있고 싸우지 않으면 숨는다.
/// 숨은 유닛은 적이 <see cref="RevealRange"/> 안에 들어와야 보이고 공격 대상이 된다 — 요충지 근처 숲에 정찰병을 숨겨 감시하고,
/// 상대는 그 정찰병을 찾아 잡는다. 숨은 정찰대는 먼저 덤비지 않는다 (맞거나 명령을 받으면 움직이고, 그러면 은신이 풀린다).
/// </summary>
public static class ForestStealth
{
    /// <summary>숲에서 이만큼(초) 멈춰 있어야 숨는다. 공격한 뒤에도 이만큼 지나야 다시 숨는다.</summary>
    public const float ConcealDelay = 1.5f;

    /// <summary>숨은 유닛을 적이 보는 거리 (m).</summary>
    public const float RevealRange = 6f;

    /// <summary>숨을 수 있는 병종 (정찰대).</summary>
    public static bool CanConceal(UnitStats stats) => stats.IsScout;
}
