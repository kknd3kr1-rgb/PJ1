using System;

namespace PJ1.Simulation
{
    /// <summary>
    /// 시드를 준 System.Random 과 같은 수열 (Knuth 빼기 방식, .NET 의 시드 호환 구현을 그대로 옮김).
    /// 런타임(Mono·IL2CPP·.NET)과 상관없이 같은 시드면 같은 맵이 나오게 맵 생성에서 쓴다.
    /// </summary>
    public sealed class LegacyRandom
    {
        private const int MBig = int.MaxValue;
        private const int MSeed = 161803398;

        private readonly int[] _seedArray = new int[56];
        private int _inext;
        private int _inextp = 21;

        public LegacyRandom(int seed)
        {
            int subtraction = seed == int.MinValue ? int.MaxValue : Math.Abs(seed);
            int mj = MSeed - subtraction;
            _seedArray[55] = mj;
            int mk = 1;
            for (int i = 1; i < 55; i++)
            {
                int ii = 21 * i % 55;
                _seedArray[ii] = mk;
                mk = mj - mk;
                if (mk < 0) mk += MBig;
                mj = _seedArray[ii];
            }
            for (int k = 1; k < 5; k++)
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55) n -= 55;
                    _seedArray[i] -= _seedArray[1 + n];
                    if (_seedArray[i] < 0) _seedArray[i] += MBig;
                }
        }

        private int InternalSample()
        {
            int locINext = _inext;
            if (++locINext >= 56) locINext = 1;
            int locINextp = _inextp;
            if (++locINextp >= 56) locINextp = 1;

            int retVal = _seedArray[locINext] - _seedArray[locINextp];
            if (retVal == MBig) retVal--;
            if (retVal < 0) retVal += MBig;

            _seedArray[locINext] = retVal;
            _inext = locINext;
            _inextp = locINextp;
            return retVal;
        }

        /// <summary>0 이상 1 미만.</summary>
        public double NextDouble() => InternalSample() * (1.0 / MBig);

        /// <summary>0 이상 maxValue 미만.</summary>
        public int Next(int maxValue) => (int)(NextDouble() * maxValue);

        /// <summary>minValue 이상 maxValue 미만 (범위는 int 안이어야 한다).</summary>
        public int Next(int minValue, int maxValue)
        {
            if (minValue > maxValue) throw new ArgumentOutOfRangeException(nameof(minValue));
            long range = (long)maxValue - minValue;
            if (range > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(maxValue), "범위가 너무 큽니다.");
            return (int)(NextDouble() * range) + minValue;
        }
    }
}
