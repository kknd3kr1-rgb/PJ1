using System.Collections.Generic;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>게임 중 화면의 짧은 움직임 계산 (알림 나타나고 사라지기, 부대 카드 고르기).</summary>
    public static class HudMotion
    {
        /// <summary>알림이 나타나고 사라지는 시간, 부대 카드 테두리가 바뀌는 시간 (초).</summary>
        public const float NoticeSeconds = 0.2f, CardSeconds = 0.15f;

        /// <summary>나타난 지 age 초인, 모두 total 초 보이는 알림의 진하기 (0~1).</summary>
        public static float Alpha(float age, float total) => Mathf.Clamp01(Mathf.Min(age, total - age) / NoticeSeconds);

        /// <summary>새 알림의 시작 시각: 이미 보이는 중이면 깜빡이지 않게 지금 진하기에서 이어 간다.</summary>
        public static float Restart(float age, float total) => Alpha(age, total) * NoticeSeconds;

        /// <summary>진하기를 넣은 색 표시 ("#ff9060" → "#ff906080"). 글 안의 색은 GUI.color 의 진하기를 따르지 않을 수 있다.</summary>
        public static string Tint(string rgb, float alpha) => alpha >= 1f ? rgb : $"{rgb}{Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f):x2}";
    }

    /// <summary>
    /// 부대 카드마다 "고름" 이 바뀐 뒤 아직 덜 바뀐 정도 (1 = 막 바뀜 → 0 = 다 바뀜). 시간은 프레임마다 한 번만 센다
    /// (OnGUI 는 한 프레임에 여러 번 불린다). 처음 보는 카드는 움직이지 않는다.
    /// </summary>
    public sealed class CardGlow
    {
        private readonly List<(bool On, float Left)> _cards = new();

        public void Advance(float dt)
        {
            for (int i = 0; i < _cards.Count; i++)
                if (_cards[i].Left > 0f) _cards[i] = (_cards[i].On, Mathf.Max(0f, _cards[i].Left - dt / HudMotion.CardSeconds));
        }

        /// <summary>카드 i 가 지금 골라졌는지 알리고, 덜 바뀐 정도를 받는다. 바뀌는 도중에 되돌리면 그 자리에서 되돌아간다.</summary>
        public float Left(int i, bool on)
        {
            while (_cards.Count <= i) _cards.Add((on, 0f));
            if (_cards[i].On != on) _cards[i] = (on, 1f - _cards[i].Left);
            return _cards[i].Left;
        }
    }
}
