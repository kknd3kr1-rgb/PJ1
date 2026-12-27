using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부대 프리셋 편집 부품 (IMGUI). 그릴 자리와 부대별 프리셋 배열만 받으므로 게임 앞 설정 화면과 게임 중 창이 함께 쓴다.
    /// 왼쪽에서 부대(F1~F9)를 고르고, 오른쪽에서 병종 수를 바꾼다. 배열을 바로 고치고, 저장·적용은 부른 쪽이 한다.
    /// </summary>
    public sealed class SquadPresetPanel
    {
        private static readonly int[] Steps = { -10, -1, 1, 10 };
        private static readonly IReadOnlyList<SquadPreset> Quick = SquadPresetLibrary.CreateDefault().Presets;

        private GUIStyle _label, _center, _button, _twoLine, _item, _itemOn;
        private readonly GUIContent _content = new();
        private float _styleScale;

        /// <summary>고른 부대 번호 (0 = F1).</summary>
        public int Selected { get; set; }

        /// <summary>그리고 입력을 받는다. 프리셋이 바뀐 부대 번호를 돌려준다 (없으면 -1).</summary>
        public int Draw(Rect r, SquadPreset[] presets, float scale)
        {
            Styles(scale);
            int changed = -1;
            Selected = Mathf.Clamp(Selected, 0, presets.Length - 1);

            float listW = r.width * 0.36f, gap = 16f * scale;
            float itemH = Mathf.Min(44f * scale, r.height / presets.Length);
            for (int i = 0; i < presets.Length; i++)
                if (GUI.Button(new Rect(r.x, r.y + i * itemH, listW, itemH - 3f * scale), $"{KeyBindings.SquadName(i)}  {Lang.T(presets[i]?.Name) ?? Lang.T("정하지 않음")}", i == Selected ? _itemOn : _item))
                    Selected = i;

            float x = r.x + listW + gap, w = r.xMax - x;
            var preset = presets[Selected];
            var types = SquadPresetPlan.Types;
            float rowH = Mathf.Min(46f * scale, r.height / (types.Count + 2));
            GUI.Label(new Rect(x, r.y, w * 0.6f, rowH), Lang.F($"{KeyBindings.SquadName(Selected)} 부대   {preset?.Total ?? 0} / {SquadRoster.MaxSquadSize}기"), _label);
            GUI.enabled = preset != null;
            if (GUI.Button(new Rect(r.xMax - 110f * scale, r.y + 2f * scale, 110f * scale, rowH - 4f * scale), Lang.T("비우기"), _button))
            {
                presets[Selected] = null;
                changed = Selected;
            }
            GUI.enabled = true;

            float y = r.y + rowH, bw = 50f * scale, nameW = w - 4f * bw - 70f * scale;
            foreach (var type in types)
            {
                int count = preset?.CountFor(type.Key) ?? 0;
                GUI.Label(new Rect(x, y, nameW, rowH), type.Name, _label);
                float bx = x + nameW;
                for (int k = 0; k < Steps.Length; k++)
                {
                    if (k == 2)
                    {
                        GUI.Label(new Rect(bx, y, 70f * scale, rowH), count.ToString(), _center);
                        bx += 70f * scale;
                    }
                    int step = Steps[k];
                    GUI.enabled = step < 0 ? count > 0 : (preset?.Total ?? 0) < SquadRoster.MaxSquadSize;
                    if (GUI.Button(new Rect(bx + 2f * scale, y + 2f * scale, bw - 4f * scale, rowH - 4f * scale), step > 0 ? $"+{step}" : step.ToString(), _button))
                    {
                        presets[Selected] = SquadPresetPlan.Change(presets[Selected], type.Key, step);
                        changed = Selected;
                    }
                    GUI.enabled = true;
                    bx += bw;
                }
                y += rowH;
            }

            float qw = w / Quick.Count;   // 자주 쓰는 구성: 누르면 이 부대에 바로 넣는다
            for (int i = 0; i < Quick.Count; i++)
            {
                var cell = new Rect(x + i * qw, y + 2f * scale, qw - 4f * scale, rowH - 4f * scale);
                _content.text = Quick[i].Name;
                bool narrow = _button.CalcSize(_content).x > cell.width;   // 좁은 창(게임 중)에서는 병종마다 한 줄씩
                if (GUI.Button(cell, narrow ? Quick[i].Name.Replace('+', '\n') : Quick[i].Name, narrow ? _twoLine : _button))
                {
                    presets[Selected] = Quick[i];
                    changed = Selected;
                }
            }
            return changed;
        }

        private void Styles(float scale)
        {
            if (_label != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            int F(float px) => Mathf.RoundToInt(px * scale);
            _label = new GUIStyle(GUI.skin.label) { fontSize = F(18), alignment = TextAnchor.MiddleLeft };
            _label.normal.textColor = new Color(0.93f, 0.92f, 0.88f);
            _center = new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter };
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(14) });
            _twoLine = new GUIStyle(_button) { fontSize = F(13), padding = new RectOffset(2, 2, 0, 0) };
            _item = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(16), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Ellipsis, padding = new RectOffset(F(10), F(8), 0, 0) });
            _itemOn = HudArt.Selected(_item);
            _itemOn.fontStyle = FontStyle.Bold;
        }
    }
}
