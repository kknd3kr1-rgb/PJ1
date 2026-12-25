using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 게임 속도 (사용자 결정 2026-12-26, docs/game-design.md 13-20): ×0.5·×1·×1.5·×2, 일시정지는 따로 (Time.timeScale, 옵션창).
    /// 틱 길이(<see cref="SimTime.TickSeconds"/>)는 그대로 두고 실제 시간에 배율을 곱해 한 프레임에 도는 틱 수만 바꾼다 → 규칙 결과는 속도와 무관하다.
    /// 프레임이 느려 한 프레임 최대 틱 수(<see cref="PlaySession.MaxTicksPerFrame"/>)를 넘겨 버리는 시간이 많으면 한 단계씩 자동으로 낮춘다 (×1 아래로는 내리지 않음).
    /// AI 상대 판에서만 바꿀 수 있다 (<see cref="Allowed"/>, 대전이 생기면 끔).
    /// </summary>
    public sealed class GameSpeed
    {
        public static readonly float[] Steps = { 0.5f, 1f, 1.5f, 2f };
        public const int NormalIndex = 1;

        /// <summary>자동 낮춤을 판단하는 실제 시간 구간 (초).</summary>
        public const float WatchSeconds = 2f;
        /// <summary>구간 안에서 버린 게임 시간이 흘려야 할 게임 시간의 이 비율을 넘으면 한 단계 낮춘다.</summary>
        public const float DropLimit = 0.2f;

        public bool Allowed { get; }
        public int Index { get; private set; } = NormalIndex;
        public float Factor => Steps[Index];
        /// <summary>마지막 변경이 자동 낮춤이었는지 (사람이 다시 바꾸면 지움, 화면 표시용).</summary>
        public bool AutoLowered { get; private set; }

        float _watched, _wanted, _dropped;

        public GameSpeed(bool allowed) { Allowed = allowed; }

        /// <summary>한 단계 빠르게 (바뀌었으면 true).</summary>
        public bool Faster() => Set(Index + 1);

        /// <summary>한 단계 느리게 (바뀌었으면 true).</summary>
        public bool Slower() => Set(Index - 1);

        bool Set(int index)
        {
            if (!Allowed) return false;
            index = math.clamp(index, 0, Steps.Length - 1);
            if (index == Index) return false;
            Index = index;
            AutoLowered = false;
            ResetWatch();
            return true;
        }

        /// <summary>이번 프레임 실제 시간에 배율을 곱한 게임 시간.</summary>
        public float GameDt(float realDt) => math.max(0f, realDt) * Factor;

        /// <summary>
        /// 프레임마다 부른다: 실제 시간, 흘리려 한 게임 시간, 따라잡지 못해 버린 게임 시간(<see cref="PlaySession.DroppedTime"/>).
        /// 구간마다 버린 비율이 <see cref="DropLimit"/> 를 넘고 ×1 보다 빠르면 한 단계 낮추고 true.
        /// </summary>
        public bool Observe(float realDt, float gameDt, float dropped)
        {
            _watched += math.max(0f, realDt);
            _wanted += math.max(0f, gameDt);
            _dropped += math.max(0f, dropped);
            if (_watched < WatchSeconds) return false;
            bool tooSlow = _wanted > 0f && _dropped / _wanted > DropLimit && Index > NormalIndex;
            ResetWatch();
            if (!tooSlow) return false;
            Index--;
            AutoLowered = true;
            return true;
        }

        void ResetWatch() => _watched = _wanted = _dropped = 0f;

        /// <summary>배율 글자: ×0.5, ×1, ×1.5, ×2.</summary>
        public static string FactorText(float factor) => "×" + factor.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    }
}
