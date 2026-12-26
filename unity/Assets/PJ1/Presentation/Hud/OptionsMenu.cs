using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// ESC 옵션창 (사용자 요청 2026-12-20): [게임] 일시정지·계속·종료, [그래픽] 화면·해상도·품질 3단계·그림자 켜기/끄기, [소리], [조작] 키 바꾸기 (13-21).
    /// 첫 화면에서도 연다 (2026-12-25): 게임 중이 아니면 [게임] 탭 없이.
    /// 일시정지는 Time.timeScale = 0 (시뮬레이션은 PlayGame 이 Time.deltaTime 으로 돈다). 창이 떠 있는 동안 HUD 가 클릭을 가져간다.
    /// </summary>
    public sealed class OptionsMenu : MonoBehaviour
    {
        public static bool IsOpen => _instance != null && _instance._open;
        public static bool Paused => Time.timeScale == 0f;
        private static OptionsMenu _instance;
        private bool _open;
        private bool _saved;   // 이번에 창을 연 뒤 저장했는지 (창을 다시 열면 지움)
        private int _tab;   // 0 게임, 1 그래픽, 2 소리, 3 조작
        private GUIStyle _title, _label, _button, _on, _on2;
        private float _styleScale = -1f;

        public static void Toggle()
        {
            if (_instance == null) _instance = new GameObject("PJ1 Options").AddComponent<OptionsMenu>();
            _instance._open = !_instance._open;
            _instance._saved = false;
            KeyBindings.CancelCapture();
        }

        public static void SetPaused(bool paused) => Time.timeScale = paused ? 0f : 1f;

        private void OnDestroy() { if (_instance == this) { _instance = null; Time.timeScale = 1f; } }

        private void OnGUI()
        {
            if (Paused && !_open)   // 일시정지 중임을 화면 위에 알린다
            {
                Styles();
                GUI.Label(new Rect(0, 40f * S, GameHud.ScreenWidth, 40f * S), "일시정지 — Pause 키로 풀기, ESC 로 옵션", new GUIStyle(_title) { alignment = TextAnchor.MiddleCenter });
            }
            if (!_open) return;
            Styles();
            GUI.depth = -100;
            GUI.color = new Color(0, 0, 0, 0.45f);
            GUI.DrawTexture(new Rect(0, 0, GameHud.ScreenWidth, GameHud.ScreenHeight), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float w = (_tab == 3 ? 900f : 520f) * S, h = (_tab == 3 ? 700f : 494f) * S;
            var r = new Rect((GameHud.ScreenWidth - w) / 2f, (GameHud.ScreenHeight - h) / 2f, w, h);
            HudArt.Panel(r, S);
            float pad = 18f * S, x = r.x + pad, y = r.y + pad, cw = r.width - 2 * pad, rowH = 40f * S;
            GUI.Label(new Rect(x, y, cw, 36f * S), "옵션", _title);
            y += 46f * S;
            float tw = (cw - 24f * S) / 4f;
            int tab = _tab;
            if (PlayGame.Current == null)   // 첫 화면: 게임 탭 자리에 닫기
            {
                if (_tab == 0) _tab = 1;
                if (GUI.Button(new Rect(x, y, tw, rowH), "닫기", _button)) _open = false;
            }
            else if (GUI.Button(new Rect(x, y, tw, rowH), "게임", _tab == 0 ? _on : _button)) _tab = 0;
            if (GUI.Button(new Rect(x + tw + 8f * S, y, tw, rowH), "그래픽", _tab == 1 ? _on : _button)) _tab = 1;
            if (GUI.Button(new Rect(x + 2f * (tw + 8f * S), y, tw, rowH), "소리", _tab == 2 ? _on : _button)) _tab = 2;
            if (GUI.Button(new Rect(x + 3f * (tw + 8f * S), y, tw, rowH), "조작", _tab == 3 ? _on : _button)) _tab = 3;
            if (_tab != tab) { KeyBindings.CancelCapture(); return; }   // 창 크기가 달라지므로 다음 그리기부터
            y += rowH + 16f * S;
            if (_tab == 0)
            {
                if (GUI.Button(new Rect(x, y, cw, rowH), Paused ? "다시 시작 (일시정지 풀기)" : "일시정지", _button)) SetPaused(!Paused);
                y += rowH + 8f * S;
                if (GUI.Button(new Rect(x, y, cw, rowH), "계속하기 (창 닫기)", _button)) _open = false;
                y += rowH + 8f * S;
                var game = PlayGame.Current;
                GUI.enabled = game != null && game.Session != null && !game.Battlefield.GameOver;
                if (GUI.Button(new Rect(x, y, cw, rowH), "저장", _button))
                {
                    SaveFiles.Save(game.Session, auto: false);
                    _saved = true;
                }
                GUI.enabled = true;
                y += rowH + 8f * S;
                if (GUI.Button(new Rect(x, y, cw, rowH), "게임 종료", _button)) Quit();
                y += rowH + 4f * S;
                GUI.Label(new Rect(x, y, cw, 30f * S), _saved ? SaveFiles.LastResult : "5분마다 자동 저장됩니다", _label);
            }
            else if (_tab == 3) Keys(x, y, cw);
            else if (_tab == 2)
            {
                float master = Volume("전체", SoundOptions.Master, x, ref y, cw, rowH);
                float effects = Volume("효과음", SoundOptions.Effects, x, ref y, cw, rowH);
                float music = Volume("음악", SoundOptions.Music, x, ref y, cw, rowH);
                SoundOptions.Set(master, effects, music);
            }
            else
            {
                float left = x + 120f * S, bw = (cw - 120f * S - 8f * S) / 2f;
                bool windowed = ScreenOptions.Windowed;
                GUI.Label(new Rect(x, y, 120f * S, rowH), "화면", _label);
                if (GUI.Button(new Rect(left, y, bw, rowH), "전체 화면", windowed ? _button : _on)) ScreenOptions.SetWindowed(false);
                if (GUI.Button(new Rect(left + bw + 8f * S, y, bw, rowH), "창", windowed ? _on : _button)) ScreenOptions.SetWindowed(true);
                y += rowH + 12f * S;
                GUI.Label(new Rect(x, y, 120f * S, rowH), windowed ? "창 크기" : "해상도", _label);
                if (GUI.Button(new Rect(left, y, rowH, rowH), "<", _button)) ScreenOptions.Step(-1);
                if (GUI.Button(new Rect(x + cw - rowH, y, rowH, rowH), ">", _button)) ScreenOptions.Step(1);
                GUI.Label(new Rect(left + rowH, y, cw - 120f * S - 2f * rowH, rowH), $"{ScreenOptions.Current.x} × {ScreenOptions.Current.y}", new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
                y += rowH + 12f * S;
                GUI.Label(new Rect(x, y, 120f * S, rowH), "품질", _label);
                bw = (cw - 120f * S - 16f * S) / 3f;
                for (int q = 0; q < GraphicsOptions.QualityNames.Length; q++)
                    if (GUI.Button(new Rect(x + 120f * S + q * (bw + 8f * S), y, bw, rowH), GraphicsOptions.QualityNames[q], GraphicsOptions.Quality == q ? _on : _button))
                        GraphicsOptions.SetQuality(q);
                y += rowH + 12f * S;
                GUI.Label(new Rect(x, y, 120f * S, rowH), "그림자", _label);
                bw = (cw - 120f * S - 8f * S) / 2f;
                if (GUI.Button(new Rect(x + 120f * S, y, bw, rowH), "켜기", GraphicsOptions.Shadows ? _on : _button)) GraphicsOptions.SetShadows(true);
                if (GUI.Button(new Rect(x + 120f * S + bw + 8f * S, y, bw, rowH), "끄기", GraphicsOptions.Shadows ? _button : _on)) GraphicsOptions.SetShadows(false);
                y += rowH + 12f * S;
                GUI.Label(new Rect(x, y, 120f * S, rowH), "가려진 유닛", _label);
                if (GUI.Button(new Rect(x + 120f * S, y, bw, rowH), "켜기", GraphicsOptions.Silhouettes ? _on : _button)) GraphicsOptions.SetSilhouettes(true);
                if (GUI.Button(new Rect(x + 120f * S + bw + 8f * S, y, bw, rowH), "끄기", GraphicsOptions.Silhouettes ? _button : _on)) GraphicsOptions.SetSilhouettes(false);
                y += rowH + 12f * S;
                GUI.Label(new Rect(x, y, cw, 80f * S), "낮음: 후처리 끔·가벼운 렌더 설정  ·  높음: 가장자리 부드럽게(MSAA)\n그림자 끄기: 유닛 발밑·산·숲 그림자를 모두 끕니다\n가려진 유닛: 나무·건물 뒤 유닛을 팀 색으로 비춥니다", new GUIStyle(_label) { fontSize = Mathf.RoundToInt(13f * S), wordWrap = true });
            }
        }

        private static readonly (string Title, GameKey First, int Count)[] KeyColumns =
        {
            ("스킬·후퇴·속도", GameKey.Skill1, 7), ("부대", GameKey.Squad1, 9), ("특수 칸 (` 다음)", GameKey.Scout1, 9), ("건설 판", GameKey.Farm, 13),
        };

        /// <summary>조작 탭: 네 줄기로 늘어놓은 키. 칸을 누르고 새 키를 누르면 바뀐다.</summary>
        private void Keys(float x, float y, float cw)
        {
            float gap = 16f * S, colW = (cw - 3f * gap) / 4f, row = 36f * S, keyW = 96f * S;
            for (int c = 0; c < KeyColumns.Length; c++)
            {
                var (title, first, count) = KeyColumns[c];
                float cx = x + c * (colW + gap);
                GUI.Label(new Rect(cx, y, colW, 28f * S), title, _on2);
                for (int i = 0; i < count; i++)
                {
                    var key = first + i;
                    float cy = y + 32f * S + i * row;
                    bool waiting = KeyBindings.IsCapturing(key);
                    GUI.Label(new Rect(cx, cy, colW - keyW, row - 4f * S), KeyMap.NameOf(key), _label);
                    if (GUI.Button(new Rect(cx + colW - keyW, cy, keyW, row - 4f * S), waiting ? "키 누름…" : KeyBindings.Label(key), waiting ? _on : _button))
                    {
                        if (waiting) KeyBindings.CancelCapture();
                        else KeyBindings.StartCapture(key);
                    }
                }
            }
            float by = y + 32f * S + 13f * row + 8f * S;
            if (GUI.Button(new Rect(x + cw - 150f * S, by, 150f * S, 36f * S), "기본값으로", _button)) KeyBindings.ResetAll();
            GUI.Label(new Rect(x, by, cw - 170f * S, 36f * S), KeyBindings.Message ?? "바꿀 칸을 누른 뒤 새 키를 누르세요 (ESC: 그만두기). 마우스 버튼은 바꿀 수 없습니다", _label);
        }

        /// <summary>소리 크기 한 줄: 이름·막대·퍼센트.</summary>
        private float Volume(string name, float value, float x, ref float y, float cw, float rowH)
        {
            GUI.Label(new Rect(x, y, 120f * S, rowH), name, _label);
            value = GUI.HorizontalSlider(new Rect(x + 120f * S, y + rowH * 0.35f, cw - 190f * S, rowH), value, 0f, 1f);
            GUI.Label(new Rect(x + cw - 60f * S, y, 60f * S, rowH), $"{Mathf.RoundToInt(value * 100f)}%", _label);
            y += rowH + 12f * S;
            return value;
        }

        private static float S => Mathf.Clamp(GameHud.ScreenHeight / 1080f, 0.75f, 1.6f);

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, S)) return;
            _styleScale = S;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(24f * S), fontStyle = FontStyle.Bold };
            _title.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(17f * S), alignment = TextAnchor.MiddleLeft };
            _label.normal.textColor = Color.white;
            _on2 = new GUIStyle(_label) { fontStyle = FontStyle.Bold };   // 조작 탭 줄기 제목
            _on2.normal.textColor = _title.normal.textColor;
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17f * S), alignment = TextAnchor.MiddleCenter });
            _on = new GUIStyle(_button);
            _on.normal.textColor = _on.hover.textColor = new Color(0.55f, 1f, 0.5f);
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
