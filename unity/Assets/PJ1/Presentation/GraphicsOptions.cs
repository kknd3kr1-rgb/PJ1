using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PJ1.Presentation
{
    /// <summary>
    /// 그래픽 설정 (ESC 옵션창 그래픽 탭, 사용자 요청 2026-12-20). PlayerPrefs 에 저장해 다음 실행에도 유지한다.
    /// 품질: 0 낮음 / 1 보통 / 2 높음. 단계마다 줄이는 것은 <see cref="GraphicsLevel"/>. 낮음은 해상도도 0.8배(Mobile 품질 단계).
    /// 후처리는 늘 켠다: 끄면 밝기 보정(PostFx 노출 +0.75)까지 빠져 낮음 화면만 어두워진다 (2026-12-27).
    /// 그림자 끔: 유닛 발밑 그림자를 그리지 않고 지형의 구운 산·숲 그림자도 끈다 (전역 _PJ1ShadowsOff).
    /// 실루엣: 나무·건물·언덕에 가려진 유닛을 팀 색으로 비춘다 (R10 ②, 유닛 정점 처리가 두 배라 끌 수 있게).
    /// </summary>
    public static class GraphicsOptions
    {
        public static readonly string[] QualityNames = { "낮음", "보통", "높음" };
        public static int Quality { get; private set; } = PlayerPrefs.GetInt(OptionPrefs.Quality, 2);
        public static bool Shadows { get; private set; } = PlayerPrefs.GetInt(OptionPrefs.Shadows, 1) == 1;
        public static bool Silhouettes { get; private set; } = PlayerPrefs.GetInt(OptionPrefs.Silhouettes, 1) == 1;

        /// <summary>지금 품질 단계에서 줄이는 것 (그리는 쪽이 프레임마다 읽는다).</summary>
        public static GraphicsLevel Level => GraphicsLevel.Of(Quality);

        public static void SetQuality(int q) { Quality = Mathf.Clamp(q, 0, QualityNames.Length - 1); PlayerPrefs.SetInt(OptionPrefs.Quality, Quality); Apply(); }
        /// <summary>저장하지 않고 이번 실행에만 품질을 바꾼다 (성능 측정 <see cref="BenchMode"/>).</summary>
        public static void UseForNow(int q) { Quality = Mathf.Clamp(q, 0, QualityNames.Length - 1); Apply(); }
        public static void SetShadows(bool on) { Shadows = on; PlayerPrefs.SetInt(OptionPrefs.Shadows, on ? 1 : 0); Apply(); }
        public static void SetSilhouettes(bool on) { Silhouettes = on; PlayerPrefs.SetInt(OptionPrefs.Silhouettes, on ? 1 : 0); }   // UnitRenderer 가 그릴 때마다 읽는다

        /// <summary>지금 설정을 화면에 넣는다 (게임 시작 때 PresentationBootstrap 이, 바꿀 때마다 옵션창이 부른다).</summary>
        public static void Apply()
        {
            int level = Quality == 0 ? 0 : 1;   // ProjectSettings 품질 단계: 0 Mobile, 1 PC
            if (level < QualitySettings.names.Length && QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
            Shader.SetGlobalFloat("_PJ1ShadowsOff", Shadows ? 0f : 1f);
            // 화면 해상도 배율 (보통·높음이 같은 설정 파일을 쓰므로 여기서 나눈다)
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline && pipeline.renderScale != Level.RenderScale) pipeline.renderScale = Level.RenderScale;
            if (Level.SimpleTerrain) Shader.EnableKeyword(GraphicsLevel.SimpleTerrainKeyword); else Shader.DisableKeyword(GraphicsLevel.SimpleTerrainKeyword);
            var cam = Camera.main;
            if (cam == null) return;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        }
    }
}
