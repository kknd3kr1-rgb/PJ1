using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 마우스·카메라 속도 (설정 창 [마우스] 탭, 사용자 요청 2026-12-27 "마우스속도"): 화면 이동·돌리기·확대의 배율 50~200%, 화면 가장자리로 이동할지.
    /// PlayerPrefs 에 저장해 다음 실행에도 유지한다. 마우스 화살표 자체의 빠르기는 윈도우 설정이라 건드리지 않는다.
    /// </summary>
    public static class CameraOptions
    {
        public const float Min = 0.5f, Max = 2f;

        public static float Pan { get; private set; } = Read(OptionPrefs.CameraPan);
        public static float Rotate { get; private set; } = Read(OptionPrefs.CameraRotate);
        public static float Zoom { get; private set; } = Read(OptionPrefs.CameraZoom);
        public static bool EdgeScroll { get; private set; } = PlayerPrefs.GetInt(OptionPrefs.EdgeScroll, 1) == 1;

        private static float Read(string name) => Snap(PlayerPrefs.GetFloat(name, 1f));

        /// <summary>5% 단위로, 범위 안으로.</summary>
        public static float Snap(float factor) => float.IsNaN(factor) ? 1f : Mathf.Clamp(Mathf.Round(factor * 20f) / 20f, Min, Max);

        /// <summary>막대 자리(0~1) ↔ 배율: 가운데가 100%, 왼쪽 끝 50%, 오른쪽 끝 200%.</summary>
        public static float ToSlider(float factor) => Mathf.Log(factor, 2f) * 0.5f + 0.5f;
        public static float FromSlider(float slider) => Snap(Mathf.Pow(2f, (slider - 0.5f) * 2f));

        public static void Set(float pan, float rotate, float zoom)
        {
            pan = Snap(pan); rotate = Snap(rotate); zoom = Snap(zoom);
            if (pan == Pan && rotate == Rotate && zoom == Zoom) return;
            PlayerPrefs.SetFloat(OptionPrefs.CameraPan, Pan = pan);
            PlayerPrefs.SetFloat(OptionPrefs.CameraRotate, Rotate = rotate);
            PlayerPrefs.SetFloat(OptionPrefs.CameraZoom, Zoom = zoom);
        }

        public static void SetEdgeScroll(bool on) => PlayerPrefs.SetInt(OptionPrefs.EdgeScroll, (EdgeScroll = on) ? 1 : 0);

        /// <summary>휠 한 번의 확대 배율 (안쪽으로 굴리면 1보다 작음 = 가까이).</summary>
        public static float ZoomStep(float wheel) => Mathf.Pow(0.85f, wheel > 0f ? Zoom : -Zoom);
    }
}
