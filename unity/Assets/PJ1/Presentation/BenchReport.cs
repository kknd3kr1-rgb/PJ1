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

        /// <summary>잴 품질 단계 하나. Msaa = 가장자리 부드럽게(MSAA 4배)를 켠 높음 (켤지 정하려고 비용만 잰다).</summary>
        public readonly struct Stage
        {
            public readonly int Quality;
            public readonly bool Msaa;
            public Stage(int quality, bool msaa) { Quality = quality; Msaa = msaa; }
            /// <summary>파일 이름·명령줄에 쓰는 짧은 이름 (0, 1, 2, 2m).</summary>
            public string Code => Quality + (Msaa ? "m" : "");
        }

        /// <summary>"-pj1bench-quality=" 뒤의 글 ("0,1,2,2m") 을 잴 차례로 바꾼다. 비어 있으면 지금 품질 하나. 모르는 글이면 예외 (잘못 잰 결과를 남기지 않게).</summary>
        public static List<Stage> Stages(string text, int current)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<Stage> { new Stage(current, false) };
            return text.Split(',').Select(t => t.Trim() switch
            {
                "0" => new Stage(0, false), "1" => new Stage(1, false), "2" => new Stage(2, false), "2m" => new Stage(2, true),
                _ => throw new ArgumentException($"품질은 0(낮음)·1(보통)·2(높음)·2m(높음+MSAA)을 쉼표로 이어 적어야 합니다: {text}"),
            }).ToList();
        }

        /// <summary>한 구간의 가장 긴 길이 (초): 준비까지 모두 더해 limit 을 넘지 않게 (자동 저장이 측정에 끼지 않게).</summary>
        public static float MaxSectionSeconds(int stages, int sections, float warmup, float between, float limit)
            => Math.Min(60f, (limit - warmup - between * (stages - 1)) / (stages * sections));

        /// <summary>여러 단계를 견준 표 (docs/steam-requirements.md 의 기록 양식에 그대로 옮긴다). mainSections = 앞에서부터 기본 줌 구간 수.</summary>
        public static string Compare(IReadOnlyList<(string Name, string Value)> machine, IReadOnlyList<(string Quality, IReadOnlyList<Section> Sections)> stages, int mainSections, IReadOnlyList<string> notes)
        {
            string N(double v, string f = "F1") => v.ToString(f, CultureInfo.InvariantCulture);
            var b = new StringBuilder("PJ1 성능 측정 결과 (품질 단계 견주기, 잰 차례대로)\r\n\r\n");
            foreach (var (name, value) in machine) b.Append("- ").Append(name).Append(": ").Append(value).Append("\r\n");
            b.Append("\r\n| 품질 | 기본 줌 평균 fps | 기본 줌 1% 낮은 fps | 전체 평균 fps | 전체 1% 낮은 fps | 가장 긴 프레임 | 틱 평균 | 버린 시간 | 끝 유닛 |\r\n|---|---|---|---|---|---|---|---|---|\r\n");
            foreach (var (quality, sections) in stages)
            {
                Section main = Total(sections.Take(mainSections)), all = Total(sections);
                b.Append($"| {quality} | {N(AverageFps(main.FrameMs))} | {N(LowFps(main.FrameMs))} | {N(AverageFps(all.FrameMs))} | {N(LowFps(all.FrameMs))} | {N(MaxMs(all.FrameMs))}ms | {N(AverageTickMs(all), "F2")}ms | {N(all.Dropped, "F2")}초 | {all.Units} |\r\n");
            }
            if (notes.Count > 0)
            {
                b.Append("\r\n주의: 이 결과는 정확하지 않을 수 있음\r\n");
                foreach (string n in notes) b.Append("- ").Append(n).Append("\r\n");
            }
            return b.ToString();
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
