namespace PJ1.Simulation
{
    /// <summary>
    /// 팀마다 되풀이하는 AI 일의 시작 시각 (순간 멈춤 줄이기 b①, 2026-12-27, TODO 50).
    /// 전에는 정찰 사냥(1초)·목격 기록(0.5초)·탐색(0.5초)이 모든 팀에서 0 으로 시작해 한 틱에 최대 12개가 몰렸다.
    /// 판단(0.5 + 0.37×팀, 주기 2.5·5·10초)과 겹치지 않게 0.5초(30틱) 안의 칸을 나눠 준다: 네 팀 × 네 일이 모두 다른 틱.
    /// 시각은 저장되므로 불러온 판은 저장 때의 시각을 그대로 쓴다. 팀은 0~3, 넘으면 되풀이.
    /// </summary>
    public static class SimPhase
    {
        static readonly int[] HuntTicks = { 3, 18, 33, 48 };       // 주기 60틱
        static readonly int[] SightingsTicks = { 10, 26, 12, 28 }; // 주기 30틱
        static readonly int[] ExplorerTicks = { 0, 16, 20, 24 };   // 주기 30틱 (팀 0 은 전처럼 바로)

        public static float HuntOffset(int team) => HuntTicks[team & 3] * SimTime.TickSeconds;
        public static float SightingsOffset(int team) => SightingsTicks[team & 3] * SimTime.TickSeconds;
        public static float ExplorerOffset(int team) => ExplorerTicks[team & 3] * SimTime.TickSeconds;
    }
}
