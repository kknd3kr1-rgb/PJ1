using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PJ1.Presentation
{
    /// <summary>
    /// 성능 측정 모드(<see cref="BenchMode"/>)의 계산과 결과 글. 화면·유니티에 기대지 않는 정적 함수만 둔다.
    /// </summary>
    public static class BenchReport
    {
        /// <summary>한 구간(줌·카메라 움직임 하나)의 기록.</summary>
        public sealed class Section
        {
            public string Name;
            /// <summary>프레임마다 걸린 실제 시간 (ms).</summary>
            public readonly List<double> FrameMs = new List<double>();
            /// <summary>돌린 틱 수, 틱에 든 시간 합 (ms), 가장 느린 틱 (ms).</summary>
            public int Ticks;
            public double TickMsSum, TickMsMax;
            /// <summary>느려서 따라잡지 못하고 버린 게임 시간 (초).</summary>
            public double Dropped;
            /// <summary>구간이 끝날 때 살아 있는 유닛 수.</summary>
            public int Units;
            /// <summary>화면에 그린 유닛 수의 합 (평균용).</summary>
            public long DrawnSum;

            public void AddFrame(double ms, int ticks, double tickMsSum, double tickMsMax, double dropped, int drawn)
            {
                FrameMs.Add(ms);
                Ticks += ticks;
                TickMsSum += tickMsSum;
                TickMsMax = Math.Max(TickMsMax, tickMsMax);
                Dropped += dropped;
                DrawnSum += drawn;
            }
        }

        /// <summary>평균 fps = 프레임 수 ÷ 걸린 시간 (프레임마다의 fps 를 평균하면 실제보다 높게 나온다).</summary>
        public static double AverageFps(IReadOnlyCollection<double> frameMs)
        {
            double sum = frameMs.Sum();
            return sum > 0 ? frameMs.Count * 1000.0 / sum : 0;
        }

        /// <summary>1% 낮은 fps = 가장 느린 1% 프레임(적어도 한 장)의 평균 시간을 fps 로 바꾼 값.</summary>
        public static double LowFps(IReadOnlyCollection<double> frameMs, double share = 0.01)
        {
            if (frameMs.Count == 0) return 0;
            int n = Math.Max(1, (int)Math.Ceiling(frameMs.Count * share));
            double slow = frameMs.OrderByDescending(ms => ms).Take(n).Average();
            return slow > 0 ? 1000.0 / slow : 0;
        }

        public static double MaxMs(IReadOnlyCollection<double> frameMs) => frameMs.Count == 0 ? 0 : frameMs.Max();
        public static double AverageTickMs(Section s) => s.Ticks > 0 ? s.TickMsSum / s.Ticks : 0;

        /// <summary>모든 구간을 합친 것.</summary>
        public static Section Total(IEnumerable<Section> sections)
        {
            var all = new Section { Name = "전체" };
            foreach (var s in sections)
            {
                all.FrameMs.AddRange(s.FrameMs);
                all.Ticks += s.Ticks;
                all.TickMsSum += s.TickMsSum;
                all.TickMsMax = Math.Max(all.TickMsMax, s.TickMsMax);
                all.Dropped += s.Dropped;
                all.DrawnSum += s.DrawnSum;
                all.Units = s.Units;
            }
            return all;
        }

        /// <summary>결과 파일 글. machine 은 컴퓨터·설정 (이름, 값), notes 는 결과를 믿기 어렵게 하는 일 (일시정지 등).</summary>
        public static string Text(IReadOnlyList<(string Name, string Value)> machine, IReadOnlyList<Section> sections, IReadOnlyList<string> notes)
        {
            var b = new StringBuilder("PJ1 성능 측정 결과\r\n\r\n[컴퓨터와 설정]\r\n");
            foreach (var (name, value) in machine) b.Append(name).Append(": ").Append(value).Append("\r\n");
            b.Append("\r\n[결과]\r\n");
            foreach (var s in new[] { Total(sections) }.Concat(sections)) b.Append(Line(s)).Append("\r\n");
            if (notes.Count > 0)
            {
                b.Append("\r\n[주의: 이 결과는 정확하지 않을 수 있음]\r\n");
                foreach (string n in notes) b.Append("- ").Append(n).Append("\r\n");
            }
            b.Append("\r\n[설명]\r\n1% 낮은 fps: 가장 느린 1% 프레임의 평균. 순간순간 끊기는 정도를 나타냄\r\n"
                + "틱: 게임 규칙 계산 한 번. 1초에 60번 돌아야 해서 평균이 16.7ms 보다 작아야 게임이 제 속도로 감\r\n"
                + "버린 시간: 컴퓨터가 느려 따라잡지 못한 게임 시간. 0 에 가까워야 함\r\n");
            return b.ToString();
        }

        public static string Line(Section s)
        {
            string N(double v, string f = "F1") => v.ToString(f, CultureInfo.InvariantCulture);
            int frames = s.FrameMs.Count;
            return $"{s.Name}: 평균 {N(AverageFps(s.FrameMs))} fps, 1% 낮은 {N(LowFps(s.FrameMs))} fps, 가장 긴 프레임 {N(MaxMs(s.FrameMs))}ms, "
                + $"틱 평균 {N(AverageTickMs(s), "F2")}ms·최대 {N(s.TickMsMax)}ms, 버린 시간 {N(s.Dropped, "F2")}초, "
                + $"유닛 {s.Units}기, 화면에 그린 유닛 평균 {(frames > 0 ? s.DrawnSum / frames : 0)}기, 프레임 {frames}장";
        }
    }
}
