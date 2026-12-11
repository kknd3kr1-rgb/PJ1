using System.Diagnostics;

namespace PJ1.Core;

/// <summary>
/// GameWorld.Tick 의 단계별 소요 시간과 비싼 작업 횟수를 모은다 (성능 확인용).
/// <see cref="Report"/> 로 마지막 초기화 이후 틱당 평균을 문자열로 받고 <see cref="Reset"/> 으로 비운다.
/// </summary>
public sealed class TickProfile
{
    public int Ticks;
    public double UnitsMs, ProjectilesMs, DamageMs, GridMs, SeparationMs, CleanupMs, VisionMs, TotalMs, MaxTickMs;
    public long AStarCalls, AStarExpansions, NearestChecks, DirectChecks;
    public int FlowBuilds;
    public double FlowMs;

    internal static long Now() => Stopwatch.GetTimestamp();

    internal static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    public void Reset()
    {
        Ticks = 0;
        UnitsMs = ProjectilesMs = DamageMs = GridMs = SeparationMs = CleanupMs = VisionMs = TotalMs = MaxTickMs = 0;
        AStarCalls = AStarExpansions = NearestChecks = DirectChecks = 0;
        FlowBuilds = 0;
        FlowMs = 0;
    }

    /// <summary>틱당 평균 (ms·횟수). 예: "틱 3.2ms(최대 9.1) = 유닛 2.1 + 투사체 0.1 + …".</summary>
    public string Report()
    {
        double n = Math.Max(1, Ticks);
        return $"틱 {TotalMs / n:F2}ms(최대 {MaxTickMs:F1}) = 유닛 {UnitsMs / n:F2} + 투사체 {ProjectilesMs / n:F2} + 피해 {DamageMs / n:F2}"
             + $" + 격자 {GridMs / n:F2} + 밀어내기 {SeparationMs / n:F2} + 정리 {CleanupMs / n:F2} + 시야 {VisionMs / n:F2}"
             + $" | 틱당 A* {AStarCalls / n:F1}회·{AStarExpansions / n:F0}칸, 근접검사 {NearestChecks / n:F0}, 직선확인 {DirectChecks / n:F1}"
             + $" | 흐름장 {FlowBuilds}개 {FlowMs:F1}ms ({Ticks}틱)";
    }
}
