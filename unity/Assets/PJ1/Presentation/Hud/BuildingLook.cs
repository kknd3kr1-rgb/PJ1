using Unity.Mathematics;

namespace PJ1.Presentation
{
    /// <summary>
    /// 체력 막대를 보지 않아도 읽히는 건물 상태 (기획 2026-12-27): 짓는 중에는 비계 안에서 진행만큼 벽·지붕이 올라가고,
    /// 손상은 두 단계(66%·33% 아래)로 지붕 구멍 → 내려앉은 지붕과 불씨. 여기는 값만 정하는 순수 함수, 그리기는 <see cref="BuildingRenderer"/>.
    /// </summary>
    public static class BuildingLook
    {
        /// <summary>벽이 올라가기 시작하는·꼭대기까지 다 오르는 진행 비율. 그 앞은 터 닦기, 그 뒤는 마무리(비계만 남음).</summary>
        public const float RiseFrom = 0.12f, RiseTo = 0.92f;
        /// <summary>셰이더(PJ1_CUT)에 넘기는 자르는 높이: 이 값이면 자르지 않는다. 그 아래면 짓는 중이라 윗단을 새 나무 색으로 칠한다.</summary>
        public const float NoCut = 1000f;
        /// <summary>셰이더가 2단계 손상으로 보는 그을림 값 (체력 33% 에서의 <see cref="Scorch"/>). Instanced.shader 의 PJ1_BROKEN 과 같다.</summary>
        public const float BrokenScorch = 0.675f;
        /// <summary>비계 한 층 높이·한 칸 너비 (m).</summary>
        public const float ScaffoldLevel = 2f, ScaffoldBay = 2.2f;
        /// <summary>비계 층 상한: 좁고 높은 건물은 끝까지 두르고, 넓은 건물(사령부 담장·병영)은 두 층만 (안쪽 지붕이 비계에 가리지 않게).</summary>
        public const int MaxScaffoldLevels = 4, WideScaffoldLevels = 2;
        public const float WideHalf = 4f;

        /// <summary>벽·지붕이 오른 정도 0~1.</summary>
        public static float Rise(float progress) => math.saturate((progress - RiseFrom) / (RiseTo - RiseFrom));

        /// <summary>자르는 높이 (m, 건물 바닥에서): 다 올랐으면 <see cref="NoCut"/>.</summary>
        public static float CutHeight(float progress, float top)
        {
            float rise = Rise(progress);
            return rise >= 1f ? NoCut : math.max(0.02f, rise * top);
        }

        /// <summary>지금 높이를 두르는 비계 층 수 (일하는 자리보다 한 뼘 높게).</summary>
        public static int ScaffoldLevels(float height, float top, float half)
            => math.clamp((int)math.ceil((math.min(height, top) + 0.5f) / ScaffoldLevel), 1, half > WideHalf ? WideScaffoldLevels : MaxScaffoldLevels);

        /// <summary>손상 단계: 0 멀쩡, 1 = 66% 아래, 2 = 33% 아래.</summary>
        public static int Stage(float health) => health < BuildingRenderer.SmokeBelow ? 2 : health < BuildingRenderer.ScorchBelow ? 1 : 0;

        /// <summary>그을림: 66% 에서 0.35, 다 부서질 때 1.</summary>
        public static float Scorch(float health)
            => health < BuildingRenderer.ScorchBelow ? 0.35f + 0.65f * (BuildingRenderer.ScorchBelow - health) / BuildingRenderer.ScorchBelow : 0f;

        /// <summary>둘레 성벽의 이 조각이 무너진 모양인지. 1단계에서 무너진 조각은 2단계에서도 무너져 있다.</summary>
        public static bool WallBroken(int piece, int stage)
            => stage > 0 && math.hash(new int2(piece, 71)) % 100 < (stage == 1 ? 22 : 50);

        /// <summary>건물 발치에 떨어진 기와·들보 더미 수.</summary>
        public static int DebrisPiles(int stage) => stage == 0 ? 0 : stage == 1 ? 3 : 7;

        /// <summary>그래픽 품질(0 낮음·1 보통·2 높음)마다 건물 하나의 연기 알 수. 2단계는 굵은 기둥, 1단계는 가는 김.</summary>
        public static int SmokePuffs(int stage, int quality)
            => stage == 2 ? (quality <= 0 ? 7 : quality == 1 ? 11 : 16) : stage == 1 ? (quality <= 0 ? 3 : quality == 1 ? 4 : 6) : 0;

        /// <summary>날아오르는 불티 수 (2단계만).</summary>
        public static int Sparks(int stage, int quality) => stage < 2 || quality <= 0 ? 0 : quality == 1 ? 3 : 6;
    }
}
