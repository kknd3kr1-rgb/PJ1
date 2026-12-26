using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace PJ1.Presentation
{
    /// <summary>
    /// 이름 한 줄 적는 칸. 이 게임은 새 입력 방식(Input System)만 켜 두어서 GUI.TextField 대신
    /// 키보드의 글자·한글 조합 신호를 직접 받는다. 글자는 끝에 붙고 Backspace 로 끝에서 지운다.
    /// </summary>
    public sealed class NameField
    {
        public string Text { get; private set; } = "";
        /// <summary>조합 중인 글자까지 붙인 글.</summary>
        public string Shown => Text + _composing;

        private string _composing = "";
        private Keyboard _keyboard;
        private int _composedFrame = -10;
        private float _nextErase;

        public void Begin(string text)
        {
            End();
            Text = text ?? "";
            _keyboard = Keyboard.current;
            if (_keyboard == null) return;
            _keyboard.onTextInput += Typed;
            _keyboard.onIMECompositionChange += Composing;
            _keyboard.SetIMEEnabled(true);
        }

        public void End()
        {
            if (_keyboard != null)
            {
                _keyboard.onTextInput -= Typed;
                _keyboard.onIMECompositionChange -= Composing;
                _keyboard.SetIMEEnabled(false);
            }
            _keyboard = null;
            _composing = "";
        }

        private void Typed(char c)
        {
            if (Text.Length < SaveList.MaxName && SaveList.Typable(c)) Text += c;
        }

        private void Composing(IMECompositionString s)
        {
            if (_composing.Length > 0) _composedFrame = Time.frameCount;
            _composing = s.Count == 0 ? "" : s.ToString();
        }

        /// <summary>프레임마다 한 번. Enter 를 눌러 다 적었으면 true (조합 중인 글자를 마치는 Enter 는 빼고).</summary>
        public bool Poll()
        {
            if (_keyboard == null || _composing.Length > 0 || Time.frameCount - _composedFrame <= 1) return false;
            var erase = _keyboard.backspaceKey;
            float now = Time.unscaledTime;
            if (erase.wasPressedThisFrame || (erase.isPressed && now >= _nextErase))
            {
                _nextErase = now + (erase.wasPressedThisFrame ? 0.45f : 0.05f);   // 누르고 있으면 이어서 지운다
                if (Text.Length > 0) Text = Text.Substring(0, Text.Length - 1);
            }
            return _keyboard.enterKey.wasPressedThisFrame || _keyboard.numpadEnterKey.wasPressedThisFrame;
        }

        /// <summary>한글 조합 창이 뜰 자리 (화면 좌표).</summary>
        public void PlaceIme(Vector2 at) => _keyboard?.SetIMECursorPosition(at);
    }
}
