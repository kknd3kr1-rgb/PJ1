using System.Collections.Generic;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 창 모드·해상도 (옵션창 그래픽 탭, 스팀 출시 준비 2026-12-25).
    /// 지금 상태는 늘 Screen 에서 읽는다 (Alt+Enter 로 바꿔도 맞게). 다음 실행에 되살리는 것은 유니티 플레이어가 스스로 한다.
    /// 창 크기만 PlayerPrefs 에 따로 적어, 전체 화면에 다녀와도 전에 쓰던 창 크기로 돌아온다.
    /// </summary>
    public static class ScreenOptions
    {
        /// <summary>고를 수 있는 크기 (작은 것부터). 화면 자체의 크기는 <see cref="Sizes"/> 가 더한다.</summary>
        static readonly Vector2Int[] Common =
        {
            new(1280, 720), new(1280, 800), new(1366, 768), new(1600, 900), new(1680, 1050), new(1920, 1080), new(1920, 1200),
            new(2560, 1080), new(2560, 1440), new(2560, 1600), new(3440, 1440), new(3840, 2160),
        };

        public static Vector2Int Display => new Vector2Int(Screen.mainWindowDisplayInfo.width, Screen.mainWindowDisplayInfo.height);
        public static bool Windowed => !Screen.fullScreen;
        public static Vector2Int Current => new Vector2Int(Screen.width, Screen.height);

        /// <summary>
        /// 이 화면에서 고를 수 있는 크기. 창 모드 = 화면보다 작은 것 (제목 줄·작업 표시줄 자리로 세로 80 을 남김).
        /// 전체 화면 = 화면과 가로세로 비가 같은 것과 화면 크기 그대로 (작게 고르면 늘려 보여 그래픽 카드가 덜 바쁘다).
        /// </summary>
        public static List<Vector2Int> Sizes(Vector2Int display, bool windowed)
        {
            var list = new List<Vector2Int>();
            foreach (var s in Common)
            {
                bool fits = windowed ? s.x <= display.x && s.y <= display.y - 80
                    : s.x < display.x && s.y < display.y && Mathf.Abs((float)s.x / s.y - (float)display.x / display.y) < 0.02f;
                if (fits) list.Add(s);
            }
            if (!windowed) list.Add(display);
            else if (list.Count == 0) list.Add(new Vector2Int(display.x * 4 / 5, display.y * 4 / 5));   // 아주 작은 화면
            return list;
        }

        /// <summary>목록에서 이 크기에 가장 가까운 칸.</summary>
        public static int Nearest(List<Vector2Int> sizes, Vector2Int size)
        {
            int best = 0;
            for (int i = 1; i < sizes.Count; i++)
                if ((sizes[i] - size).sqrMagnitude < (sizes[best] - size).sqrMagnitude) best = i;
            return best;
        }

        public static void SetWindowed(bool windowed)
        {
            if (windowed == Windowed) return;
            var sizes = Sizes(Display, windowed);
            var want = windowed ? new Vector2Int(PlayerPrefs.GetInt(OptionPrefs.WindowWidth, 1600), PlayerPrefs.GetInt(OptionPrefs.WindowHeight, 900)) : Display;
            Set(sizes[Nearest(sizes, want)], windowed);
        }

        /// <summary>게임 이름이 바뀐 뒤 첫 실행: 옛 창 모드와 가장 가까운 크기로 (<see cref="OptionPrefs"/>).</summary>
        internal static void Restore(bool windowed, Vector2Int size)
        {
            var sizes = Sizes(Display, windowed);
            Set(sizes[Nearest(sizes, size)], windowed);
        }

        /// <summary>한 단계 작게(-1)·크게(+1).</summary>
        public static void Step(int by)
        {
            var sizes = Sizes(Display, Windowed);
            int now = Nearest(sizes, Current), next = Mathf.Clamp(now + by, 0, sizes.Count - 1);
            if (next != now) Set(sizes[next], Windowed);
        }

        static void Set(Vector2Int size, bool windowed)
        {
            if (windowed)
            {
                PlayerPrefs.SetInt(OptionPrefs.WindowWidth, size.x);
                PlayerPrefs.SetInt(OptionPrefs.WindowHeight, size.y);
            }
            Screen.SetResolution(size.x, size.y, windowed ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);
        }
    }
}
