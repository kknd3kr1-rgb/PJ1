using System;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 플레이어의 키 설정 (옵션창 "조작" 탭, 설계 13-21). 규칙은 <see cref="KeyMap"/>, 여기서는 Input System 에 묶고 PlayerPrefs 에 저장한다
    /// (창 모드 옵션과 같은 방식). 게임 코드는 <see cref="Pressed"/> 로 묻고, 화면 글은 <see cref="Label(GameKey)"/> 로 지금 키를 적는다.
    /// </summary>
    public static class KeyBindings
    {
        static KeyMap _map;
        static InputAction[] _actions;
        static InputActionRebindingExtensions.RebindingOperation _capture;
        static GameKey _capturing;
        static int _captureEndFrame = -1;

        /// <summary>마지막으로 바꾼 결과 (조작 탭 아래 줄에 보인다).</summary>
        public static string Message { get; private set; }

        public static KeyMap Map => _map ??= KeyMap.Parse(PlayerPrefs.GetString(OptionPrefs.Keys, ""));

        /// <summary>새 키를 기다리는 중 (그 키를 받은 프레임까지). 이때는 게임이 키를 받지 않는다.</summary>
        public static bool Capturing => _capture != null || Time.frameCount == _captureEndFrame || Time.frameCount - _heldFrame <= 1;

        static int _heldFrame = -10;

        /// <summary>이름을 적는 칸이나 확인 창이 떠 있는 동안 프레임마다 부른다: 게임이 키를 받지 않는다 (다음 프레임까지).</summary>
        public static void HoldKeys() => _heldFrame = Time.frameCount;

        public static bool IsCapturing(GameKey key) => _capture != null && _capturing == key;

        /// <summary>편집기에서 도메인을 다시 불러오지 않고 재생해도 지난 판의 묶음이 남지 않게.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Clear()
        {
            CancelCapture();
            if (_actions != null) foreach (var a in _actions) a.Dispose();
            _actions = null;
            _map = null;
            Message = null;
            _captureEndFrame = -1;
            _heldFrame = -10;
        }

        static string PathOf(string key) => key == "" ? "" : $"<Keyboard>/{key}";

        static InputAction[] Actions()
        {
            if (_actions != null) return _actions;
            _actions = new InputAction[KeyMap.Count];
            for (int i = 0; i < _actions.Length; i++)
            {
                var key = (GameKey)i;
                var action = new InputAction(key.ToString(), InputActionType.Button, PathOf(KeyMap.DefaultOf(key)));
                if (key == GameKey.Faster) action.AddBinding("<Keyboard>/numpadPlus");   // 숫자판 + · - 는 늘 듣는다
                if (key == GameKey.Slower) action.AddBinding("<Keyboard>/numpadMinus");
                action.ApplyBindingOverride(0, PathOf(Map[key]));
                action.Enable();
                _actions[i] = action;
            }
            return _actions;
        }

        /// <summary>이번 프레임에 눌렸는지.</summary>
        public static bool Pressed(GameKey key) => !Capturing && Actions()[(int)key].WasPressedThisFrame();

        public static string Label(GameKey key) => KeyMap.Label(Map[key]);

        /// <summary>부대 이름 (0부터): 고르는 키로 부른다 ("F1"). 키가 없으면 "1번".</summary>
        public static string SquadName(int index) => SquadName(Map, index);

        public static string SquadName(KeyMap map, int index)
        {
            string key = index < 9 ? map[GameKey.Squad1 + index] : "";
            return key == "" ? Lang.F($"{index + 1}번") : KeyMap.Label(key);
        }

        /// <summary>건물을 짓는 키 (건설 판에 없는 건물은 null).</summary>
        public static GameKey? BuildKey(BuildingKind kind) => Enum.TryParse(kind.ToString(), out GameKey key) && KeyMap.WhenOf(key) == KeyMap.When.Build ? key : (GameKey?)null;

        /// <summary>새 키를 기다린다 (ESC 면 그만둔다). 규칙에 맞으면 바꾸고 저장한다.</summary>
        public static void StartCapture(GameKey key)
        {
            CancelCapture();
            Message = null;
            _capturing = key;
            var action = Actions()[(int)key];
            action.Disable();   // 켜진 채로는 다시 묶을 수 없다
            _capture = action.PerformInteractiveRebinding(0)
                .WithControlsHavingToMatchPath("<Keyboard>")
                .WithControlsExcluding("<Keyboard>/anyKey")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnApplyBinding((_, path) =>
                {
                    if (Map.Bind(key, path.Substring(path.LastIndexOf('/') + 1), out var message)) Save();
                    Message = message;
                })
                .OnComplete(_ => EndCapture())
                .OnCancel(_ => EndCapture())
                .Start();
        }

        public static void CancelCapture() => _capture?.Cancel();

        static void EndCapture()
        {
            _capture?.Dispose();
            _capture = null;
            _captureEndFrame = Time.frameCount;
            Rebind();
        }

        public static void ResetAll()
        {
            CancelCapture();
            Map.Reset();
            Save();
            Rebind();
            Message = Lang.T("모든 키를 기본값으로 되돌렸습니다");
        }

        static void Rebind()
        {
            var actions = Actions();
            for (int i = 0; i < actions.Length; i++)
            {
                actions[i].Disable();
                actions[i].ApplyBindingOverride(0, PathOf(Map[(GameKey)i]));
                actions[i].Enable();
            }
        }

        static void Save()
        {
            PlayerPrefs.SetString(OptionPrefs.Keys, Map.Serialize());
            PlayerPrefs.Save();
        }
    }
}
