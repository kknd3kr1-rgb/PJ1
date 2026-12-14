namespace PJ1.Simulation
{
    /// <summary>
    /// 시뮬레이션 시간. 결정적 결과를 위해 화면 프레임과 상관없이 고정 틱(1/60초)으로 진행한다.
    /// </summary>
    public static class SimTime
    {
        public const float TickSeconds = 1f / 60f;
    }
}
