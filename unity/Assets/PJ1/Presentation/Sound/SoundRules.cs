using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Presentation
{
    /// <summary>소리 크기·개수 규칙 (설계 13-7, 화면과 상관없는 계산).</summary>
    public static class SoundRules
    {
        /// <summary>동시에 나는 개별 효과음 상한.</summary>
        public const int MaxVoices = 16;
        public const int LayerCount = 4;

        /// <summary>한 틱에 살펴볼 맞음 수 상한. 더 많으면 건너뛰며 보고 배율로 맞춘다.</summary>
        public const int MaxHitSamples = 128;

        /// <summary>화면 안 초당 맞음이 이만큼이면 전투 소음이 가장 크다.</summary>
        public const float FullHitsPerSecond = 120f;

        /// <summary>같은 효과음을 다시 내기까지의 최소 간격 (초).</summary>
        public static float MinGap(SoundKind kind) => kind switch
        {
            SoundKind.Warning => 3f, SoundKind.SquadLost => 1f, SoundKind.Charge => 1f,
            SoundKind.Built => 0.5f, SoundKind.Destroyed => 0.25f, _ => 0.08f,
        };

        /// <summary>초당 맞음 수 → 크기 0~1 (제곱근이라 작은 싸움도 들린다).</summary>
        public static float Intensity(float hitsPerSecond) => math.sqrt(math.saturate(hitsPerSecond / FullHitsPerSecond));

        /// <summary>때린 병종의 소음 층 (병종을 모르면 칼 부딪침).</summary>
        public static NoiseLayer LayerOf(int typeId)
        {
            if (typeId < 0 || typeId >= UnitCatalog.All.Count) return NoiseLayer.Clash;
            var s = UnitCatalog.All[typeId].Stats;
            return s.IsRanged ? NoiseLayer.Bows : s.Mounted ? NoiseLayer.Hooves : NoiseLayer.Clash;
        }

        /// <summary>목표로 부드럽게 다가간다. 커질 때는 빠르고(rise 초) 작아질 때는 느리다(fall 초).</summary>
        public static float Approach(float now, float target, float dt, float rise, float fall)
            => math.lerp(now, target, 1f - math.exp(-dt / (target > now ? rise : fall)));

        /// <summary>평시·전투 음악 섞기 (합친 세기가 일정). x = 평시, y = 전투.</summary>
        public static float2 MusicMix(float battle)
        {
            math.sincos(math.saturate(battle) * math.PI * 0.5f, out float s, out float c);
            return new float2(c, s);
        }

        /// <summary>줌인할수록 전투 소음이 크다 (기본 줌 0.6 → 가장 가까이 1).</summary>
        public static float ZoomGain(float size, float min, float max) => math.lerp(1f, 0.6f, math.saturate((size - min) / math.max(0.01f, max - min)));
    }
}
