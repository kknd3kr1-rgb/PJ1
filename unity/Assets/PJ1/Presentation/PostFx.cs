using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PJ1.Presentation
{
    /// <summary>
    /// 후처리 (그래픽 2단계, docs/graphics-redesign.md): 톤매핑, 색 보정(밝은 곳 따뜻하게·그림자 차갑게·채도 조금 낮춤), 약한 비네트.
    /// 프로필을 코드로 만들어 전역 Volume 하나에 담는다 (에셋 YAML 을 손으로 고치지 않게). 화면 하나에 한 번.
    /// </summary>
    public static class PostFx
    {
        public static void Apply(Camera cam)
        {
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            if (GameObject.Find("PJ1 PostFx") != null) return;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "PJ1 PostFx";
            // 사용자 확인 2026-12-20 "안개 낀 듯 탁하고 어둡다" → 톤매핑·스플릿 토닝(푸른 그림자 막) 빼고, 채도는 조금 올리고, 비네트는 아주 약하게.
            // 푸른 그림자·따뜻한 햇빛은 셰이더 빛(PJ1Common SunShade)이 이미 준다.
            var color = profile.Add<ColorAdjustments>(true);
            color.saturation.Override(8f);
            color.contrast.Override(6f);
            color.postExposure.Override(0.75f);   // 풀밭 목표 0.45~0.50: 0 일 때 0.37, 0.35 일 때 0.415 (8-bright) → 화면 명도 ≈ 선형^0.5 로 잡아 0.75
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.1f);
            vignette.smoothness.Override(0.5f);
            var volume = new GameObject("PJ1 PostFx").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
        }
    }
}
