using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부대 지정 (Godot 때와 같은 방식): Ctrl+숫자(1~9, 0) = 지금 선택을 그 번호로 지정, 숫자 = 그 번호 선택 (Shift: 더하기),
    /// 같은 숫자를 곧바로 두 번 누르면 그 무리로 화면을 옮긴다.
    /// 병영·기마병영을 고른 동안의 숫자는 훈련 단축키라 선택하지 않는다 (Ctrl+숫자 지정은 된다).
    /// 고른 병력은 HUD 가 부대(F1~F9) 전체로 넓힌다 (부대 단위 운용). 판단은 공개 메서드라 자동 테스트가 키 없이 부른다.
    /// </summary>
    public sealed class ControlGroups : MonoBehaviour
    {
        public const int Count = 10;
        /// <summary>같은 숫자를 이 시간(초) 안에 다시 누르면 화면을 옮긴다.</summary>
        public const float DoubleTapSeconds = 0.4f;

        private static readonly Key[] DigitKeys =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0,
        };

        private readonly List<Entity>[] _groups = Enumerable.Range(0, Count).Select(_ => new List<Entity>()).ToArray();
        private PlayGame _game;
        private int _lastKey = -1;
        private float _lastKeyTime = -10f;

        public void Init(PlayGame game) => _game = game;

        private Battlefield Field => _game != null ? _game.Battlefield : null;

        /// <summary>번호 칸 (0 = 1번 키, … 9 = 0번 키)의 살아 있는 유닛.</summary>
        public IReadOnlyList<Entity> Group(int index)
        {
            _groups[index].RemoveAll(e => !Field.IsAlive(e));
            return _groups[index];
        }

        /// <summary>지금 선택을 이 번호로 지정한다 (있던 것은 지운다). 지정한 수를 돌려준다.</summary>
        public int Assign(int index)
        {
            var list = _groups[index];
            list.Clear();
            list.AddRange(_game.Selection.Selected.Where(Field.IsAlive));
            return list.Count;
        }

        /// <summary>
        /// 이 번호를 고른다 (additive 면 더한다). 같은 번호를 <see cref="DoubleTapSeconds"/> 안에 다시 고르면 그 무리 가운데로 화면을 옮기고 true.
        /// </summary>
        public bool Recall(int index, bool additive, float now)
        {
            var members = Group(index);
            if (members.Count == 0) return false;
            var selection = _game.Selection;
            selection.SetSelection(additive ? selection.Selected.Concat(members).Distinct().ToList() : members.ToList());
            bool doubleTap = _lastKey == index && now - _lastKeyTime < DoubleTapSeconds;
            _lastKey = index;
            _lastKeyTime = now;
            if (!doubleTap) return false;
            var center = members.Aggregate(float2.zero, (s, e) => s + Field.PositionOf(e)) / members.Count;
            var rts = selection.Camera != null ? selection.Camera.GetComponent<RtsCameraController>() : null;
            if (rts != null) rts.CenterOn(center);
            return true;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || Field == null || _game.Selection == null) return;
            if (OptionsMenu.Paused || KeyBindings.Capturing) return;   // 일시정지 중에는 보기만 (13-20): 부대 고르기·카메라 점프 안 함
            bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            for (int i = 0; i < Count; i++)
            {
                if (!kb[DigitKeys[i]].wasPressedThisFrame) continue;
                if (ctrl) Assign(i);
                else if (!GameHud.UsesDigitKeys) Recall(i, shift, Time.unscaledTime);
            }
        }
    }
}
