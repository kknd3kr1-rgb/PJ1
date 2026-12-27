using System.Linq;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 중 부대 프리셋 창: "대기" 카드를 누르거나 P 로 연다. 고치는 동안은 부대가 그대로이고 "적용"을 눌러야 한 번에 바뀐다
    /// (프리셋을 바꾸면 자리가 없는 부대원이 곧바로 빠지므로). 이 판에만 쓰고, 게임 시작 전 기본 프리셋은 바꾸지 않는다.
    /// </summary>
    public sealed partial class GameHud
    {
        private readonly SquadPresetPanel _presetPanel = new();
        private SquadPreset[] _presetDraft;      // 창이 열려 있으면 고치는 중인 프리셋
        private bool[] _presetChanged;

        public bool PresetsOpen => _presetDraft != null;

        private Rect PresetRect
        {
            get
            {
                float w = Mathf.Min(900f * Scale, ScreenWidth - 20f), h = Mathf.Min(640f * Scale, ScreenHeight - TopRect.height - 20f);
                return new Rect((ScreenWidth - w) * 0.5f, Mathf.Max(TopRect.height + 8f, (ScreenHeight - h) * 0.4f), w, h);
            }
        }

        private bool OverPresets(Vector2 gui) => PresetsOpen && PresetRect.Contains(gui);

        /// <summary>프리셋 창을 열거나 (고친 것을 버리고) 닫는다.</summary>
        public void TogglePresets()
        {
            if (PresetsOpen) { _presetDraft = null; return; }
            _presetDraft = Roster.Squads.Select(s => s.Preset).ToArray();
            _presetChanged = new bool[_presetDraft.Length];
        }

        private void HandlePresetKey()
        {
            var kb = Keyboard.current;
            if (kb != null && !OptionsMenu.IsOpen && kb.pKey.wasPressedThisFrame) TogglePresets();
        }

        /// <summary>고친 부대에만 프리셋을 건다. 바꾼 부대 수를 돌려준다.</summary>
        public int ApplyPresets()
        {
            if (!PresetsOpen) return 0;
            int n = 0;
            for (int i = 0; i < _presetDraft.Length; i++)
            {
                if (!_presetChanged[i]) continue;
                Roster.SetPreset(i, _presetDraft[i]);
                n++;
            }
            _presetDraft = null;
            if (n > 0) Notice(Lang.F($"부대 프리셋 {n}개 적용"));
            return n;
        }

        private void DrawPresetWindow()
        {
            if (!PresetsOpen) return;
            var r = PresetRect;
            Panel(r);
            float edge = 5f * Scale;   // 뒤의 유닛·카드가 비쳐 글자를 가리지 않게 안쪽을 한 번 더 어둡게
            Fill(new Rect(r.x + edge, r.y + edge, r.width - 2f * edge, r.height - 2f * edge), HudArt.Gui(new Color(0.09f, 0.07f, 0.05f, 0.85f)));
            float pad = 16f * Scale, bh = 34f * Scale, bw = 110f * Scale;
            GUI.Label(new Rect(r.x + pad, r.y + 8f * Scale, r.width - 2f * pad, 28f * Scale), Lang.T("부대 프리셋 (P)   적용하면 자리가 없는 부대원은 다른 부대나 대기로 옮겨집니다"), _label);
            int changed = _presetPanel.Draw(new Rect(r.x + pad, r.y + 42f * Scale, r.width - 2f * pad, r.height - 58f * Scale - bh), _presetDraft, Scale);
            if (changed >= 0) _presetChanged[changed] = true;
            float y = r.yMax - bh - 8f * Scale;
            GUI.enabled = _presetChanged.Any(c => c);
            if (GUI.Button(new Rect(r.xMax - pad - 2f * bw - 8f * Scale, y, bw, bh), Lang.T("적용"))) ApplyPresets();
            GUI.enabled = true;
            if (GUI.Button(new Rect(r.xMax - pad - bw, y, bw, bh), Lang.T("닫기"))) _presetDraft = null;
        }
    }
}
