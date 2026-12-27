using System;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 어두워지기 → 까만 동안 할 일 → 밝아지기의 시간 계산 (화면 없이 시험한다).
    /// 장면을 열거나 판을 차린 바로 뒤 프레임은 길게 멈추므로 한 프레임에 <see cref="MaxStep"/> 초까지만 센다.
    /// 그러지 않으면 밝아지는 모습이 통째로 건너뛰어진다.
    /// </summary>
    public sealed class FadeState
    {
        public const float MaxStep = 1f / 30f;

        private float _target, _seconds = 1f;
        private int _hold;
        private Action _whenBlack;

        /// <summary>검은 막의 진하기 (0 = 안 보임, 1 = 까맘).</summary>
        public float Alpha { get; private set; }

        /// <summary>어두워지는 중이거나 까만 동안 (이때 누른 것은 버린다).</summary>
        public bool Darkening => _target > 0f;

        /// <summary>어두워진다. 까만 화면이 한 번 그려진 다음 프레임에 whenBlack 을 부른다.</summary>
        public void Out(float seconds, Action whenBlack)
        {
            _target = 1f;
            _seconds = seconds;
            _whenBlack = whenBlack;
        }

        /// <summary>까만 화면을 hold 프레임 더 두었다가 밝아진다 (판을 막 차린 뒤 무거운 첫 프레임을 가린다).</summary>
        public void In(float seconds, int hold = 0)
        {
            _target = 0f;
            _seconds = seconds;
            _hold = hold;
        }

        public void Advance(float dt)
        {
            if (_target > 0f && Alpha >= 1f)
            {
                var then = _whenBlack;
                _whenBlack = null;
                then?.Invoke();
                return;
            }
            if (_target <= 0f && _hold > 0) { _hold--; return; }
            Alpha = Mathf.MoveTowards(Alpha, _target, Mathf.Min(dt, MaxStep) / Mathf.Max(0.01f, _seconds));
        }
    }

    /// <summary>큰 화면 넘김(게임 시작, 첫 화면으로)을 잇는 검은 막. 장면을 다시 열어도 남아 모든 화면 위에 그린다.</summary>
    public sealed class ScreenFade : MonoBehaviour
    {
        public const float OutSeconds = 0.2f, InSeconds = 0.3f;

        private static ScreenFade _instance;
        private readonly FadeState _state = new();

        public static bool Darkening => _instance != null && _instance._state.Darkening;

        /// <summary>어두워진 뒤 whenBlack 을 부른다. 그쪽에서 준비가 끝나면 <see cref="In"/> 을 불러야 밝아진다.</summary>
        public static void Out(Action whenBlack)
        {
            if (_instance == null)
            {
                _instance = new GameObject("PJ1 Screen Fade").AddComponent<ScreenFade>();
                DontDestroyOnLoad(_instance.gameObject);
            }
            _instance._state.Out(OutSeconds, whenBlack);
        }

        public static void In(int holdFrames = 0)
        {
            if (_instance != null) _instance._state.In(InSeconds, holdFrames);
        }

        private void Update()
        {
            try { _state.Advance(Time.unscaledDeltaTime); }
            catch (Exception e)   // 까만 채로 갇히지 않게
            {
                Debug.LogException(e);
                _state.In(InSeconds);
            }
        }

        private void OnGUI()
        {
            if (_state.Alpha <= 0f && !_state.Darkening) return;
            GUI.depth = -1000;   // 옵션창(-100)보다도 위
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, _state.Alpha);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = old;
            }
            else if (_state.Darkening && (e.isMouse || e.isKey)) e.Use();   // 두 번 누르기 막기
        }
    }
}
