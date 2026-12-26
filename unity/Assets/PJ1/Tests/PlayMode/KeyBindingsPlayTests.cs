using System.Collections;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 키 설정 (13-21) 을 실제 입력 흐름으로 확인한다: 가짜 키보드를 눌러 새 키를 받고, 바뀐 키만 듣는지.
    /// 입력 묶기는 재생 중에만 돌아서 EditMode 시험으로는 볼 수 없다 (규칙 시험은 KeyMapTests).
    /// </summary>
    public class KeyBindingsPlayTests
    {
        const string PrefsKey = "pj1.keys";
        string _saved;
        Keyboard _keyboard;
        InputSettings.BackgroundBehavior _background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode _editorInput;
#endif

        [SetUp]
        public void SetUp()
        {
            _saved = PlayerPrefs.GetString(PrefsKey, "");   // 플레이어가 저장한 키는 끝나면 되돌린다
            // 창에 초점이 없는 실행(batchmode)에서도 입력을 받게
            _background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _keyboard.MakeCurrent();
            KeyBindings.ResetAll();
        }

        [TearDown]
        public void TearDown()
        {
            KeyBindings.ResetAll();
            PlayerPrefs.SetString(PrefsKey, _saved);
            PlayerPrefs.Save();
            InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.backgroundBehavior = _background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
#endif
        }

        /// <summary>키를 눌렀다 뗀다. 누른 동안 어느 프레임에든 action 이 눌렸다고 나오면 heard[0] = true.</summary>
        IEnumerator Press(Key key, GameKey action, bool[] heard)
        {
            heard[0] = false;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            for (int i = 0; i < 3; i++) { yield return null; heard[0] |= KeyBindings.Pressed(action); }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            for (int i = 0; i < 2; i++) yield return null;
        }

        /// <summary>새 키 기다리기가 끝날 때까지 (최대 2초).</summary>
        static IEnumerator WaitCapture()
        {
            float until = Time.realtimeSinceStartup + 2f;
            while (KeyBindings.Capturing && Time.realtimeSinceStartup < until) yield return null;
        }

        [UnityTest]
        public IEnumerator 새_키를_누르면_바뀌고_옛_키는_듣지_않는다()
        {
            var heard = new bool[1];
            yield return Press(Key.F, GameKey.Farm, heard);
            Assert.That(heard[0], Is.True, "기본 키 F");

            KeyBindings.StartCapture(GameKey.Farm);
            Assert.That(KeyBindings.IsCapturing(GameKey.Farm), Is.True);
            yield return Press(Key.Z, GameKey.Farm, heard);
            Assert.That(heard[0], Is.False, "새 키를 받는 동안은 게임이 듣지 않음");
            yield return WaitCapture();
            Assert.That(KeyBindings.Capturing, Is.False);
            Assert.That(KeyBindings.Map[GameKey.Farm], Is.EqualTo("z"));
            Assert.That(PlayerPrefs.GetString(PrefsKey), Is.EqualTo("Farm=z"), "바로 저장됨");

            yield return Press(Key.Z, GameKey.Farm, heard);
            Assert.That(heard[0], Is.True, "새 키 Z");
            yield return Press(Key.F, GameKey.Farm, heard);
            Assert.That(heard[0], Is.False, "옛 키 F");
        }

        [UnityTest]
        public IEnumerator ESC_는_그만두고_바꿀_수_없는_키는_거절한다()
        {
            var heard = new bool[1];
            KeyBindings.StartCapture(GameKey.Farm);
            yield return Press(Key.Escape, GameKey.Farm, heard);
            yield return WaitCapture();
            Assert.That(KeyBindings.Capturing, Is.False);
            Assert.That(KeyBindings.Map[GameKey.Farm], Is.EqualTo("f"));

            KeyBindings.StartCapture(GameKey.Farm);
            yield return Press(Key.P, GameKey.Farm, heard);
            yield return WaitCapture();
            Assert.That(KeyBindings.Map[GameKey.Farm], Is.EqualTo("f"));
            Assert.That(KeyBindings.Message, Does.Contain("부대 프리셋"));
            yield return Press(Key.F, GameKey.Farm, heard);
            Assert.That(heard[0], Is.True, "거절한 뒤에도 옛 키는 그대로 들음");
        }

        [UnityTest]
        public IEnumerator 숫자판_더하기는_빠르게_키를_바꿔도_듣는다()
        {
            var heard = new bool[1];
            KeyBindings.StartCapture(GameKey.Faster);
            yield return Press(Key.PageUp, GameKey.Faster, heard);
            yield return WaitCapture();
            Assert.That(KeyBindings.Map[GameKey.Faster], Is.EqualTo("pageUp"));
            yield return Press(Key.PageUp, GameKey.Faster, heard);
            Assert.That(heard[0], Is.True);
            yield return Press(Key.NumpadPlus, GameKey.Faster, heard);
            Assert.That(heard[0], Is.True);
            yield return Press(Key.Equals, GameKey.Faster, heard);
            Assert.That(heard[0], Is.False);
        }
    }
}
