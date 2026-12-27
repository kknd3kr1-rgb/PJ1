using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// ESC 메뉴와 설정 창 (사용자 요청 2026-12-20, 나눔 2026-12-27). 메뉴는 OptionsMenuGame.cs. 설정: [그래픽] 화면·해상도·품질·그림자·가려진 유닛, [소리], [마우스] 화면 속도, [단축키] (13-21), [접근성] 색약용 색·글자 크기.
    /// 첫 화면에서도 연다 (2026-12-25): 게임 중이 아니면 메뉴 없이 설정만.
    /// 다듬기 (사용자 결정 2026-12-26 "옵션창·메뉴 다듬기"): 모든 탭이 같은 창 크기(작은 화면에서는 화면에 맞게 줄임), 나무·청동 탭(<see cref="HudArt.Tab"/>)과 소제목(<see cref="HudArt.Section"/>),
    /// 고른 단추는 눌린 그림, 아래 줄은 모든 탭에서 같은 자리 — 왼쪽 아래 "닫기"(ESC), 오른쪽 아래 "기본값으로"(그 탭만). 바꾼 값은 누르는 즉시 적용·저장된다 (적용·취소 단추 없음).
    /// 일시정지는 Time.timeScale = 0 (시뮬레이션은 PlayGame 이 Time.deltaTime 으로 돈다). 창이 떠 있는 동안 HUD 가 클릭을 가져간다.
    /// </summary>
    public sealed partial class OptionsMenu : MonoBehaviour
    {
        public static bool IsOpen => _instance != null && _instance._open;
        public static bool Paused => Time.timeScale == 0f;
        private static OptionsMenu _instance;
        private bool _open;
        private bool _saving, _loading;   // 저장 목록을 보는 중 (메뉴의 "저장"·"불러오기"), 불러오는 쪽인지
        private readonly SaveListPanel _saves = new();
        private int _tab;   // 0 메뉴, 1 그래픽, 2 소리, 3 단축키, 4 접근성, 5 마우스
        private GUIStyle _title, _label, _small, _button, _on, _track, _thumb, _bar, _center, _smallCenter, _help, _menuTitle, _ask, _askSmall;
        private float _styleScale = -1f;

        /// <summary>기본값 (각 옵션 파일이 PlayerPrefs 에 값이 없을 때 쓰는 값과 같다).</summary>
        private const int DefaultQuality = 2;
        private const float DefaultMaster = 0.8f, DefaultEffects = 0.8f, DefaultMusic = 0.5f;

        /// <summary>설정 탭 (놓인 차례대로).</summary>
        private static readonly (int Tab, string Name)[] Tabs = { (1, "그래픽"), (2, "소리"), (5, "마우스"), (3, "단축키"), (4, "접근성") };

        /// <summary>창 크기 (기준 1080 줄 화면에서). 조작 탭 네 줄기가 들어가는 크기를 모든 탭에 쓴다.</summary>
        private const float BaseW = 900f, BaseH = 700f;

        public static void Toggle()
        {
            if (_instance == null) _instance = new GameObject("PJ1 Options").AddComponent<OptionsMenu>();
            if (_instance._open && _instance._saving) { _instance.CloseSaves(); return; }   // 저장 목록에서 ESC: 옵션창으로
            if (_instance._open && PlayGame.Current != null)   // 하위 화면에서 ESC: 메뉴로
            {
                if (_instance._leave != Leave.None) { _instance._leave = Leave.None; return; }
                if (_instance._tab != 0) { KeyBindings.CancelCapture(); _instance._tab = 0; return; }
            }
            _instance._open = !_instance._open;
            _instance._leave = Leave.None;
            if (_instance._open) _instance._tab = PlayGame.Current != null ? 0 : 1;
            KeyBindings.CancelCapture();
        }

        public static void SetPaused(bool paused) => Time.timeScale = paused ? 0f : 1f;

        private void CloseSaves()
        {
            _saves.Cancel();
            _saving = false;
        }

        private void OnDestroy() { _saves.Cancel(); if (_instance == this) { _instance = null; Time.timeScale = 1f; } }

        /// <summary>창 배율: 화면 높이 배율(0.75~1.6)이되 창이 화면 안에 들어가게 (640×480 창 크기에서도).</summary>
        private static float K => Mathf.Min(AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight),
            Mathf.Min(GameHud.ScreenWidth / (BaseW + 40f), GameHud.ScreenHeight / (BaseH + 40f)));

        private void OnGUI()
        {
            if (Paused && !_open)   // 일시정지 중임을 화면 위에 알린다
            {
                Styles();
                HudArt.FloatingLabel(new Rect(0, 44f * K, GameHud.ScreenWidth, 40f * K), Lang.T("일시정지 — Pause 키로 풀기, ESC 로 메뉴"), _center);
            }
            if (!_open) return;
            Styles();
            GUI.depth = -100;
            GUI.color = new Color(0, 0, 0, 0.45f);
            GUI.DrawTexture(new Rect(0, 0, GameHud.ScreenWidth, GameHud.ScreenHeight), Texture2D.whiteTexture);
            GUI.color = Color.white;

            bool inGame = PlayGame.Current != null;
            if (_saving && !inGame) CloseSaves();
            if (!inGame && _tab == 0) _tab = 1;
            if (_tab == 0 && !_saving) { DrawMenu(); return; }
            float w = BaseW * K, h = BaseH * K;
            var r = new Rect(Mathf.Round((GameHud.ScreenWidth - w) / 2f), Mathf.Round((GameHud.ScreenHeight - h) / 2f), w, h);
            HudArt.Panel(r, K);
            float pad = 22f * K, x = r.x + pad, y = r.y + pad * 0.8f, cw = r.width - 2 * pad, rowH = 40f * K;
            GUI.Label(new Rect(x, y, cw, 40f * K), !_saving ? Lang.T("설정") : _loading ? Lang.T("불러오기") : Lang.T("저장"), _title);
            if (_saving) { DrawSaves(new Rect(x, y + 50f * K, cw, r.yMax - pad - y - 50f * K), rowH); return; }
            y += 46f * K;

            int count = Tabs.Length, before = _tab;
            float gap = 8f * K, tw = Mathf.Min(170f * K, (cw - gap * (count - 1)) / count);
            for (int i = 0; i < count; i++)
            {
                if (HudArt.Tab(new Rect(x + i * (tw + gap), y, tw, rowH), Lang.T(Tabs[i].Name), _tab == Tabs[i].Tab, K)) _tab = Tabs[i].Tab;
            }
            if (_tab != before) KeyBindings.CancelCapture();
            y += rowH + 4f * K;
            Line(new Rect(x, y, cw, 2f * K));
            y += 18f * K;

            float footY = r.yMax - pad - rowH;
            string hint = null;
            System.Action reset = null;
            if (_tab == 1) { Graphics(x, y, cw, rowH); reset = ResetGraphics; hint = Lang.T("바꾼 값은 바로 적용되고 저장됩니다"); }
            else if (_tab == 2) { Sound(x, y, cw, rowH); reset = ResetSound; hint = Lang.T("바꾼 값은 바로 적용되고 저장됩니다"); }
            else if (_tab == 4) { Access(x, y, cw, rowH); reset = ResetAccess; hint = Lang.T("바꾼 값은 바로 적용되고 저장됩니다"); }
            else if (_tab == 5) { MouseTab(x, y, cw, rowH); reset = ResetMouse; hint = Lang.T("바꾼 값은 바로 적용되고 저장됩니다"); }
            else { Keys(x, y, cw, footY - 8f * K); reset = KeyBindings.ResetAll; hint = KeyBindings.Message ?? Lang.T("바꿀 칸을 누른 뒤 새 키를 누르세요 (ESC: 그만두기). 마우스 버튼은 바꿀 수 없습니다"); }

            // 아래 줄: 왼쪽 닫기 · (게임 중에는 메뉴로 뒤로) · 가운데 안내 · 오른쪽 기본값으로 (모든 탭 같은 자리, 세션 7 메뉴와 같은 배치)
            Line(new Rect(x, footY - 10f * K, cw, 2f * K));
            float bw = 150f * K;
            if (GUI.Button(new Rect(x, footY, bw, rowH), inGame ? Lang.T("뒤로") : Lang.T("닫기"), _button)) { if (inGame) _tab = 0; else _open = false; KeyBindings.CancelCapture(); }
            float hintX = x + bw + 12f * K, hintW = cw - 2f * bw - 24f * K;
            if (hint != null) GUI.Label(new Rect(hintX, footY, hintW, rowH), hint, HudArt.Fit(_small, hint, hintW));
            if (reset != null && GUI.Button(new Rect(x + cw - bw, footY, bw, rowH), Lang.T("기본값으로"), _button)) reset();
        }

        // ── 탭 내용 ──────────────────────────────────────────

        /// <summary>저장 목록: 새 칸에 이름 붙여 저장하거나 있던 칸에 덮어쓴다 (사용자 결정 2026-12-26). 아래 줄 배치는 탭과 같다.</summary>
        private void DrawSaves(Rect r, float rowH)
        {
            float bw = 180f * K, footY = r.yMax - rowH;
            if (GUI.Button(new Rect(r.x, footY, 150f * K, rowH), Lang.T("뒤로"), _button)) { if (!_saves.Cancel()) CloseSaves(); return; }
            var open = _saves.Draw(new Rect(r.x, r.y, r.width, footY - r.y - 14f * K), slot => new Rect(r.xMax - slot * bw - (slot - 1) * 10f * K, footY, bw, rowH), K, PlayGame.Current.Session);
            if (open == null) return;
            CloseSaves();   // 메뉴에서 한 번 더 묻는다 (판이 끝났으면 잃을 것이 없으니 바로)
            if (PlayGame.Current.Battlefield.GameOver) { _open = false; PresentationBootstrap.LoadFromGame(open); return; }
            (_leave, _leaveTo) = (Leave.Load, open);
        }

        /// <summary>그래픽 탭: [화면] 화면·해상도, [그림] 품질·그림자·가려진 유닛 + 설명.</summary>
        private void Graphics(float x, float y, float cw, float rowH)
        {
            float colW = Mathf.Min(cw, 680f * K), cx = x + (cw - colW) / 2f, labelW = 170f * K, gap = 8f * K, step = rowH + 10f * K;
            float left = cx + labelW, rest = colW - labelW;
            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("화면"), K);
            y += 42f * K;
            bool windowed = ScreenOptions.Windowed;
            Choice2(cx, y, labelW, rest, rowH, Lang.T("화면"), Lang.T("전체 화면"), Lang.T("창", "window"), !windowed, () => ScreenOptions.SetWindowed(false), () => ScreenOptions.SetWindowed(true));
            y += step;
            GUI.Label(new Rect(cx, y, labelW, rowH), windowed ? Lang.T("창 크기") : Lang.T("해상도"), _label);
            if (GUI.Button(new Rect(left, y, rowH, rowH), "<", _button)) ScreenOptions.Step(-1);
            if (GUI.Button(new Rect(cx + colW - rowH, y, rowH, rowH), ">", _button)) ScreenOptions.Step(1);
            GUI.Label(new Rect(left + rowH, y, rest - 2f * rowH, rowH), $"{ScreenOptions.Current.x} × {ScreenOptions.Current.y}", _center);
            y += step + 8f * K;

            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("그림"), K);
            y += 42f * K;
            GUI.Label(new Rect(cx, y, labelW, rowH), Lang.T("품질"), _label);
            int n = GraphicsOptions.QualityNames.Length;
            float qw = (rest - gap * (n - 1)) / n;
            for (int q = 0; q < n; q++)
                if (GUI.Button(new Rect(left + q * (qw + gap), y, qw, rowH), Lang.T(GraphicsOptions.QualityNames[q], "quality"), GraphicsOptions.Quality == q ? _on : _button))
                    GraphicsOptions.SetQuality(q);
            y += step;
            Choice2(cx, y, labelW, rest, rowH, Lang.T("그림자"), Lang.T("켜기"), Lang.T("끄기"), GraphicsOptions.Shadows, () => GraphicsOptions.SetShadows(true), () => GraphicsOptions.SetShadows(false));
            y += step;
            Choice2(cx, y, labelW, rest, rowH, Lang.T("가려진 유닛"), Lang.T("켜기"), Lang.T("끄기"), GraphicsOptions.Silhouettes, () => GraphicsOptions.SetSilhouettes(true), () => GraphicsOptions.SetSilhouettes(false));
            y += step + 4f * K;
            var help = Lang.T("품질 낮음: 후처리를 끄고 가볍게 그립니다 · 높음: 가장자리를 부드럽게(MSAA)\n그림자 끄기: 유닛 발밑·산·숲 그림자를 모두 끕니다\n가려진 유닛: 나무·건물 뒤에 가린 유닛을 팀 색으로 비춥니다");
            GUI.Label(new Rect(cx, y, colW, 80f * K), help, new GUIStyle(_small) { wordWrap = true, alignment = TextAnchor.UpperLeft });
        }

        /// <summary>둘 중 하나를 고르는 줄: 이름 · [첫째] [둘째]. firstOn 이면 첫째가 눌린 그림.</summary>
        private void Choice2(float x, float y, float labelW, float rest, float rowH, string name, string a, string b, bool firstOn, System.Action onA, System.Action onB)
        {
            float gap = 8f * K, bw = (rest - gap) / 2f;
            GUI.Label(new Rect(x, y, labelW, rowH), name, _label);
            if (GUI.Button(new Rect(x + labelW, y, bw, rowH), a, firstOn ? _on : _button)) onA();
            if (GUI.Button(new Rect(x + labelW + bw + gap, y, bw, rowH), b, firstOn ? _button : _on)) onB();
        }

        private static void ResetGraphics()
        {
            GraphicsOptions.SetQuality(DefaultQuality);
            GraphicsOptions.SetShadows(true);
            GraphicsOptions.SetSilhouettes(true);
        }

        /// <summary>소리 탭: 크기 막대 세 줄.</summary>
        private void Sound(float x, float y, float cw, float rowH)
        {
            float colW = Mathf.Min(cw, 680f * K), cx = x + (cw - colW) / 2f;
            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("소리 크기"), K);
            y += 42f * K;
            float master = Volume(Lang.T("전체"), SoundOptions.Master, cx, ref y, colW, rowH);
            float effects = Volume(Lang.T("효과음"), SoundOptions.Effects, cx, ref y, colW, rowH);
            float music = Volume(Lang.T("음악"), SoundOptions.Music, cx, ref y, colW, rowH);
            SoundOptions.Set(master, effects, music);
        }

        private static void ResetSound() => SoundOptions.Set(DefaultMaster, DefaultEffects, DefaultMusic);

        /// <summary>소리 크기 한 줄: 이름 · 나무·청동 막대 · 퍼센트.</summary>
        private float Volume(string name, float value, float x, ref float y, float cw, float rowH) => Slider(name, value, Percent, x, ref y, cw, rowH);

        /// <summary>0~1 막대 한 줄. show 는 오른쪽에 보일 글.</summary>
        private float Slider(string name, float value, System.Func<float, string> show, float x, ref float y, float cw, float rowH)
        {
            float labelW = 170f * K, pctW = 70f * K;
            GUI.Label(new Rect(x, y, labelW, rowH), name, HudArt.Fit(_label, name, labelW - 8f * K));
            var slot = new Rect(x + labelW, y + (rowH - _thumb.fixedHeight) / 2f, cw - labelW - pctW - 12f * K, _thumb.fixedHeight);
            if (Event.current.type == EventType.Repaint)
            {
                float barH = Mathf.Round(12f * K), half = _thumb.fixedWidth / 2f;
                var bar = new Rect(slot.x, slot.center.y - barH / 2f, slot.width, barH);
                _bar.Draw(bar, false, false, false, false);
                var old = GUI.color;
                GUI.color = HudArt.Gui(new Color(0.85f, 0.68f, 0.33f, 0.9f));   // 채운 부분: 청동빛
                float fill = (slot.width - 2f * half) * value + half;
                GUI.DrawTexture(new Rect(bar.x + 3f, bar.y + 3f, Mathf.Max(0f, fill - 3f), bar.height - 6f), Texture2D.whiteTexture);
                GUI.color = old;
            }
            value = GUI.HorizontalSlider(slot, value, 0f, 1f, _track, _thumb);
            GUI.Label(new Rect(x + cw - pctW, y, pctW, rowH), show(value), new GUIStyle(_label) { alignment = TextAnchor.MiddleRight });
            y += rowH + 12f * K;
            return value;
        }

        private static readonly (string Title, GameKey First, int Count)[] KeyColumns =
        {
            ("스킬·후퇴·속도", GameKey.Skill1, 8), ("부대", GameKey.Squad1, 9), ("특수 칸 (` 다음)", GameKey.Scout1, 9), ("건설 판", GameKey.Farm, 13),
        };

        /// <summary>단축키 탭: 네 줄기로 늘어놓은 키. 칸을 누르고 새 키를 누르면 바뀐다. 가장 긴 줄기(13줄)가 bottom 안에 들어가게 줄 높이를 정한다.</summary>
        private void Keys(float x, float y, float cw, float bottom)
        {
            float gap = 16f * K, colW = (cw - 3f * gap) / 4f, keyW = Mathf.Min(110f * K, colW * 0.45f);
            float titleH = 34f * K, row = Mathf.Min(36f * K, (bottom - y - titleH) / 13f);
            for (int c = 0; c < KeyColumns.Length; c++)
            {
                var (title, first, count) = KeyColumns[c];
                float cx = x + c * (colW + gap);
                HudArt.Section(new Rect(cx, y, colW, titleH - 6f * K), Lang.T(title), K);
                for (int i = 0; i < count; i++)
                {
                    var key = first + i;
                    float cy = y + titleH + i * row;
                    bool waiting = KeyBindings.IsCapturing(key);
                    string name = KeyMap.NameOf(key), label = waiting ? Lang.T("키 누름…") : KeyBindings.Label(key);
                    float nameW = colW - keyW - 6f * K;
                    GUI.Label(new Rect(cx, cy, nameW, row - 4f * K), name, HudArt.Fit(_label, name, nameW));
                    if (GUI.Button(new Rect(cx + colW - keyW, cy, keyW, row - 4f * K), label, HudArt.Fit(waiting ? _on : _button, label, keyW - 8f * K)))
                    {
                        if (waiting) KeyBindings.CancelCapture();
                        else KeyBindings.StartCapture(key);
                    }
                }
            }
        }

        // ── 모양 ─────────────────────────────────────────────

        /// <summary>청동 가는 선 (탭 줄 아래·아래 줄 위).</summary>
        private static void Line(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = HudArt.Gui(new Color(0.66f, 0.52f, 0.3f, 0.7f));
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, Mathf.Max(1f, r.height * 0.5f)), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, K)) return;
            float k = _styleScale = K;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(26f * k), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _title.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(17f * k), alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _label.normal.textColor = Color.white;
            _center = new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter };
            _small = new GUIStyle(_label) { fontSize = Mathf.Max(11, Mathf.RoundToInt(15f * k)) };
            _small.normal.textColor = new Color(0.86f, 0.82f, 0.72f);
            _smallCenter = new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter };
            _menuTitle = new GUIStyle(_title) { alignment = TextAnchor.MiddleCenter };
            _ask = new GUIStyle(_center) { fontSize = Mathf.RoundToInt(20f * k), wordWrap = true };
            _askSmall = new GUIStyle(_smallCenter) { wordWrap = true };
            _help = new GUIStyle(_small) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17f * k), alignment = TextAnchor.MiddleCenter, wordWrap = false });
            _on = HudArt.Selected(_button);
            _thumb = HudArt.Button(new GUIStyle(GUI.skin.horizontalSliderThumb));
            _thumb.fixedWidth = Mathf.Round(18f * k);
            _thumb.fixedHeight = Mathf.Round(26f * k);
            _thumb.border = new RectOffset(5, 5, 5, 5);
            // 막대: 홈(_bar)·채운 부분은 따로 그리고, 슬라이더 자체 바탕은 비운다
            _track = new GUIStyle { fixedHeight = Mathf.Round(26f * k) };
            _bar = new GUIStyle { border = new RectOffset(6, 6, 6, 6) };
            _bar.normal.background = _button.normal.background;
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
