using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 접근성 설정 (ESC 옵션창 접근성 탭, 사용자 결정 2026-12-27). PlayerPrefs 에 저장해 다음 실행에도 유지한다.
    /// 색약용 색: 팀 색 묶음(<see cref="UnitRenderer.Palette"/>)·선택 고리·체력 막대를 적록·청황 색약에서도 갈리는 색으로.
    /// 글자 크기: 글자만 키우면 칸에서 잘리므로 HUD·메뉴의 칸과 단추를 함께 키운다. 화면에 다 들어가는 만큼까지만.
    /// </summary>
    public static class AccessibilityOptions
    {
        public static readonly float[] TextSizes = { 1f, 1.15f, 1.3f };

        public static bool SafeColors { get; private set; } = PlayerPrefs.GetInt(OptionPrefs.SafeColors, 0) == 1;
        public static int TextSize { get; private set; } = Mathf.Clamp(PlayerPrefs.GetInt(OptionPrefs.TextSize, 0), 0, TextSizes.Length - 1);
        private static float Text => TextSizes[TextSize];

        public static void SetSafeColors(bool on)
        {
            PlayerPrefs.SetInt(OptionPrefs.SafeColors, on ? 1 : 0);
            UseForNow(on, TextSize);
        }

        public static void SetTextSize(int size)
        {
            UseForNow(SafeColors, size);
            PlayerPrefs.SetInt(OptionPrefs.TextSize, TextSize);
        }

        /// <summary>저장하지 않고 이번 실행에만 바꾼다 (미리보기·시험).</summary>
        public static void UseForNow(bool safeColors, int textSize)
        {
            TextSize = Mathf.Clamp(textSize, 0, TextSizes.Length - 1);
            if (SafeColors == safeColors) return;
            SafeColors = safeColors;
            UnitRenderer.RefreshTeamColors();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot() => UnitRenderer.RefreshTeamColors();

        /// <summary>HUD 가 겹치지 않는 가장 좁은 화면 (배율 1 기준 px): 미니맵 + 부대 카드 11칸 + 명령판. 높이는 결과 창 기준.</summary>
        public const float HudWidth = 1450f, HudHeight = 660f;

        /// <summary>HUD 배율: 화면 높이 배율(0.75~1.6)에 글자 크기를 곱하되 화면에 들어가는 만큼까지. 100% 는 예전과 같다.</summary>
        public static float HudScale(float width, float height) => Scale(width, height, 1.6f, HudWidth, HudHeight);

        /// <summary>첫 화면 메뉴 배율. needHeight 는 그 화면의 내용이 들어가는 높이 (배율 1 기준 px).</summary>
        public static float MenuScale(float width, float height, float needHeight) => Scale(width, height, 2f, 1240f, needHeight);

        private static float Scale(float width, float height, float max, float needWidth, float needHeight)
        {
            float normal = Mathf.Clamp(height / 1080f, 0.75f, max);
            return Mathf.Max(normal, Mathf.Min(normal * Text, Mathf.Min(width / needWidth, height / needHeight)));
        }
    }
}
