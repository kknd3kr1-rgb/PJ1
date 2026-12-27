using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>옵션창의 접근성 탭 (사용자 결정 2026-12-27): 색약용 색, 글자 크기.</summary>
    public sealed partial class OptionsMenu
    {
        private void Access(float x, float y, float cw, float rowH)
        {
            float colW = Mathf.Min(cw, 680f * K), cx = x + (cw - colW) / 2f, labelW = 170f * K, gap = 8f * K, step = rowH + 10f * K;
            float left = cx + labelW, rest = colW - labelW;
            Choice2(cx, y, labelW, rest, rowH, LangOptions.Label, LangOptions.Names[0], LangOptions.Names[1], !Lang.IsEnglish,
                () => LangOptions.Set(Language.Korean), () => LangOptions.Set(Language.English));   // "기본값으로"는 언어를 바꾸지 않는다
            y += step + 8f * K;
            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("색"), K);
            y += 42f * K;
            Choice2(cx, y, labelW, rest, rowH, Lang.T("팀 색"), Lang.T("기본"), Lang.T("색약용"), !AccessibilityOptions.SafeColors,
                () => AccessibilityOptions.SetSafeColors(false), () => AccessibilityOptions.SetSafeColors(true));
            y += step;
            // 고른 묶음의 여덟 색
            var palette = UnitRenderer.Palette;
            float sw = (rest - gap * (palette.Length - 1)) / palette.Length, sh = 26f * K, nameH = 24f * K;
            for (int i = 0; i < palette.Length; i++)
            {
                var r = new Rect(left + i * (sw + gap), y, sw, sh);
                Swatch(r, new Color(0.66f, 0.52f, 0.3f));   // 청동 테두리
                Swatch(new Rect(r.x + 2f, r.y + 2f, r.width - 4f, r.height - 4f), palette[i].Color);
                GUI.Label(new Rect(r.x - gap / 2f, r.yMax + 2f * K, sw + gap, nameH), Lang.T(palette[i].Name), _smallCenter);
            }
            y += sh + nameH + 10f * K;
            GUI.Label(new Rect(cx, y, colW, 50f * K), Lang.T("색약용: 적록·청황 색약에서도 팀이 갈리는 색입니다. 유닛·깃발·미니맵과 선택 고리, 체력 막대에 함께 쓰입니다"), _help);
            y += 62f * K;

            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("글자"), K);
            y += 42f * K;
            GUI.Label(new Rect(cx, y, labelW, rowH), Lang.T("글자 크기"), _label);
            int n = AccessibilityOptions.TextSizes.Length;
            float bw = (rest - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
                if (GUI.Button(new Rect(left + i * (bw + gap), y, bw, rowH), $"{Mathf.RoundToInt(AccessibilityOptions.TextSizes[i] * 100f)}%", AccessibilityOptions.TextSize == i ? _on : _button))
                    AccessibilityOptions.SetTextSize(i);
            y += step;
            GUI.Label(new Rect(cx, y, colW, 50f * K), Lang.T("글자와 함께 단추·미니맵도 커집니다. 작은 화면에서는 화면에 다 들어가는 만큼만 커집니다"), _help);
        }

        private static void ResetAccess()
        {
            AccessibilityOptions.SetSafeColors(false);
            AccessibilityOptions.SetTextSize(0);
        }

        private static void Swatch(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = HudArt.Gui(c);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
