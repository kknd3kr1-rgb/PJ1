using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 중 도전과제 달성 알림: 화면 오른쪽 위에 5초 동안, 종소리 하나와 함께. 경고 글자(가운데 위)·첫 게임 안내(왼쪽 위)와 자리가 겹치지 않고,
    /// 클릭을 받지 않아 뒤의 전장을 그대로 조작할 수 있다. 일시정지 중에도 시간이 흐른다.
    /// </summary>
    public sealed class AchievementToast : MonoBehaviour
    {
        private readonly AchievementQueue _queue = new();
        private GUIStyle _head, _name;
        private float _styleScale = -1f;

        private AchievementRecord _record;

        public void Init(AchievementRecord record)
        {
            _record = record;
            _record.Unlocked += Add;
        }

        private void OnDestroy() { if (_record != null) _record.Unlocked -= Add; }   // 기록은 판보다 오래 남으므로 꼭 푼다

        /// <summary>틱이 끝날 때 불린다: 차례에 넣기만 하고 소리와 그리기는 다음 프레임에 한다.</summary>
        private void Add(Achievement a) => _queue.Add(AchievementRow.Of(a, true, a.Goal));

        private void Update()
        {
            if (_queue.Advance(Time.unscaledDeltaTime)) GameSound.Play(SoundKind.Achievement);
        }

        private static float S => AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight);

        /// <summary>알림 자리: 위 줄(30) 바로 아래 오른쪽 끝.</summary>
        internal static Rect Box => new Rect(GameHud.ScreenWidth - 390f * S, 40f * S, 380f * S, 78f * S);

        private void OnGUI()
        {
            if (_queue.Current is not { } row || Event.current.type != EventType.Repaint) return;
            float s = S, pad = 14f * s, medal = 56f * s;
            Styles(s);
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, _queue.Alpha);
            var r = Box;
            HudArt.Panel(r, s);
            AchievementPanel.Icon(new Rect(r.x + pad, r.center.y - medal / 2f, medal, medal), row, s);
            float x = r.x + medal + 2f * pad, w = r.xMax - pad - x;
            GUI.Label(new Rect(x, r.y + 12f * s, w, 22f * s), Lang.T("도전과제 달성"), _head);
            GUI.Label(new Rect(x, r.y + 35f * s, w, 30f * s), row.Name, HudArt.Fit(_name, row.Name, w));
            GUI.color = old;
        }

        private void Styles(float s)
        {
            if (_head != null && Mathf.Approximately(_styleScale, s)) return;
            _styleScale = s;
            _head = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(15f * s), alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _head.normal.textColor = new Color(0.86f, 0.82f, 0.72f);
            _name = new GUIStyle(_head) { fontSize = Mathf.RoundToInt(21f * s), fontStyle = FontStyle.Bold };
            _name.normal.textColor = new Color(1f, 0.88f, 0.55f);
        }
    }
}
