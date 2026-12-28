using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 첫 게임 안내 화면 (설계 13-9): 위 줄 바로 아래 왼쪽에 지금 할 일 한 줄과 하는 방법, "건너뛰기"·"안내 끄기" 버튼.
    /// 할 일 판정은 <see cref="FirstGameGuide"/> 가 하고 여기서는 읽어 그리기만 한다. 첫 화면 "처음 하기" 로 시작한 판에만 붙인다.
    /// </summary>
    public sealed class GuideOverlay : MonoBehaviour
    {
        private const float DoneSeconds = 8f, FlashSeconds = 1.5f;

        private static GuideOverlay _instance;
        private FirstGameGuide _guide;
        private GUIStyle _title, _text, _button;
        private float _styleScale, _doneTimer = DoneSeconds, _flash;

        /// <summary>안내를 시작한다 (게임을 차린 뒤 한 번).</summary>
        public static GuideOverlay Attach(PlayGame game)
        {
            var overlay = new GameObject("PJ1 Guide").AddComponent<GuideOverlay>();
            overlay._guide = new FirstGameGuide(game.Battlefield, game.PlayerTeam);
            overlay._guide.Completed += _ => overlay._flash = FlashSeconds;
            _instance = overlay;
            return overlay;
        }

        /// <summary>안내 창 위인지 (GUI 좌표). 이 자리의 클릭은 전장 명령이 되지 않는다.</summary>
        public static bool Contains(Vector2 gui) => _instance != null && _instance.Box.Contains(gui);

        private static float S => AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight);
        private Rect Box => new Rect(10f * S, AccessibilityOptions.GuideTop * S, 520f * S, 118f * S);

        private void Update()
        {
            if (_flash > 0f) _flash -= Time.unscaledDeltaTime;
            if (!_guide.Finished) return;
            _doneTimer -= Time.unscaledDeltaTime;
            if (_doneTimer <= 0f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            _guide?.Dispose();
            if (_instance == this) _instance = null;
        }

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, S)) return;
            _styleScale = S;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(19f * S), fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };   // 작은 화면에서 한글 아래가 잘리지 않게
            _title.normal.textColor = new Color(1f, 0.85f, 0.45f);
            _text = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(16f * S), wordWrap = true };
            _text.normal.textColor = new Color(0.94f, 0.93f, 0.88f);
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(14f * S) });
        }

        private void OnGUI()
        {
            if (_guide == null) return;
            Styles();
            var r = Box;
            HudArt.Panel(r, S);
            var (title, how) = FirstGameGuide.Text(_guide.Step, k => KeyBindings.BuildKey(k) is { } key ? KeyBindings.Label(key) : "", KeyBindings.SquadName(0));
            float pad = 12f * S, bw = 86f * S, bh = 24f * S;
            string head = _guide.Finished ? title : Lang.F($"할 일 {(int)_guide.Step + 1}/{FirstGameGuide.StepCount}  {title}");
            if (_flash > 0f && !_guide.Finished) head = Lang.T("<color=#9be08a>해냈습니다!</color>  ") + head;
            GUI.Label(new Rect(r.x + pad, r.y + 8f * S, r.width - 2f * pad, 28f * S), head, _title);
            GUI.Label(new Rect(r.x + pad, r.y + 36f * S, r.width - 2f * pad, 48f * S), how, _text);
            float y = r.yMax - bh - 8f * S;
            if (!_guide.Finished && GUI.Button(new Rect(r.xMax - pad - 2f * bw - 8f * S, y, bw, bh), Lang.T("건너뛰기"), _button)) _guide.Skip();
            if (GUI.Button(new Rect(r.xMax - pad - bw, y, bw, bh), _guide.Finished ? Lang.T("닫기") : Lang.T("안내 끄기"), _button)) Destroy(gameObject);
        }
    }
}
