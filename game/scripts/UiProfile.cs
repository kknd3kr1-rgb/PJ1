using System.Diagnostics;

namespace PJ1.Game;

/// <summary>
/// 화면 끊김 원인 확인용: UI 구간별로 한 프레임에 걸린 시간의 최대값 (ms).
/// 자동 테스트가 5초마다 찍고 비운다.
/// </summary>
public static class UiProfile
{
    public static double Cards, Squads, Intel, HpBars, Minimap, Hud, Process;

    public static long Start() => Stopwatch.GetTimestamp();

    public static double Since(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    public static string Report()
        => $"UI 최대: 카드 {Cards:F1} · 부대카드 {Squads:F1} · 정찰표시 {Intel:F1} · 체력바 {HpBars:F1} · 미니맵 {Minimap:F1} · HUD {Hud:F1} · Main 전체 {Process:F1}ms";

    public static void Reset() => Cards = Squads = Intel = HpBars = Minimap = Hud = Process = 0;
}
