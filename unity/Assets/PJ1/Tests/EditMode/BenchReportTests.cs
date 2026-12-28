using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>성능 측정 모드의 계산과 결과 글 (실제 측정은 출시 빌드로).</summary>
    public class BenchReportTests
    {
        [Test]
        public void 평균_fps는_걸린_시간으로_나눈다()
        {
            // 10ms 한 장 + 90ms 한 장 = 0.1초에 2장 → 20 fps (프레임별 fps 평균인 55.6 이 아님)
            Assert.AreEqual(20.0, BenchReport.AverageFps(new List<double> { 10, 90 }), 1e-6);
            Assert.AreEqual(0.0, BenchReport.AverageFps(new List<double>()));
        }

        [Test]
        public void 낮은_1퍼센트는_가장_느린_프레임들의_평균이다()
        {
            var ms = Enumerable.Repeat(10.0, 198).Concat(new[] { 40.0, 60.0 }).ToList();   // 200장의 1% = 2장, 평균 50ms
            Assert.AreEqual(20.0, BenchReport.LowFps(ms), 1e-6);
            Assert.AreEqual(60.0, BenchReport.MaxMs(ms));
            Assert.AreEqual(100.0, BenchReport.LowFps(new List<double> { 10 }), 1e-6, "한 장뿐이어도 됨");
            Assert.AreEqual(0.0, BenchReport.LowFps(new List<double>()));
        }

        private static List<BenchReport.Section> Two()
        {
            var a = new BenchReport.Section { Name = "가", Units = 8000 };
            a.AddFrame(20, 1, 4, 4, 0, 1000);
            a.AddFrame(20, 2, 11, 9, 0.5, 2000);
            var b = new BenchReport.Section { Name = "나", Units = 7900 };
            b.AddFrame(60, 0, 0, 0, 0, 600);
            return new List<BenchReport.Section> { a, b };
        }

        [Test]
        public void 구간을_합치면_틱과_프레임이_모두_들어간다()
        {
            var s = Two();
            Assert.AreEqual(5.0, BenchReport.AverageTickMs(s[0]), 1e-6);
            Assert.AreEqual(0.0, BenchReport.AverageTickMs(s[1]), "틱이 없던 구간");
            var all = BenchReport.Total(s);
            Assert.AreEqual(3, all.FrameMs.Count);
            Assert.AreEqual(3, all.Ticks);
            Assert.AreEqual(9.0, all.TickMsMax);
            Assert.AreEqual(0.5, all.Dropped);
            Assert.AreEqual(30.0, BenchReport.AverageFps(all.FrameMs), 1e-6);
            Assert.AreEqual(7900, all.Units, "마지막 구간의 유닛 수");
        }

        [Test]
        public void 품질_단계를_쉼표로_이어_적은_차례대로_잰다()
        {
            Assert.AreEqual("0 1 2 2m", string.Join(" ", BenchReport.Stages("0, 1,2,2m", 2).Select(x => x.Code)));
            Assert.AreEqual("1", string.Join(" ", BenchReport.Stages(null, 1).Select(x => x.Code)), "적지 않으면 지금 품질 하나");
            Assert.Throws<System.ArgumentException>(() => BenchReport.Stages("0,3", 2));
        }

        [Test]
        public void 여러_단계를_재도_자동_저장_전에_끝난다()
        {
            for (int stages = 1; stages <= 6; stages++)
            {
                float s = BenchReport.MaxSectionSeconds(stages, 4, 10f, 5f, 285f);
                Assert.LessOrEqual(s, 60f);
                Assert.LessOrEqual(10f + 5f * (stages - 1) + s * 4 * stages, 285.01f, $"{stages}단계");
                if (stages <= 4) Assert.GreaterOrEqual(s, 15f, $"{stages}단계도 기본 길이 15초를 쓸 수 있다");
            }
        }

        [Test]
        public void 견준_표에_단계마다_한_줄()
        {
            var stages = new (string, IReadOnlyList<BenchReport.Section>)[] { ("낮음", Two()), ("높음", Two()) };
            string text = BenchReport.Compare(new[] { ("CPU", "시험 CPU") }, stages, 1, new[] { "낮음: 일시정지됨" });
            StringAssert.Contains("- CPU: 시험 CPU", text);
            StringAssert.Contains("| 낮음 | 50.0 | 50.0 | 30.0 | 16.7 | 60.0ms | 5.00ms | 0.50초 | 7900 |", text);
            StringAssert.Contains("| 높음 | 50.0", text);
            StringAssert.Contains("- 낮음: 일시정지됨", text);
        }

        [Test]
        public void 결과_글에_컴퓨터와_모든_구간이_있다()
        {
            var machine = new[] { ("CPU", "시험 CPU"), ("해상도", "1920x1080") };
            string text = BenchReport.Text(machine, Two(), new string[0]);
            StringAssert.Contains("CPU: 시험 CPU", text);
            StringAssert.Contains("전체: 평균 30.0 fps", text);
            StringAssert.Contains("가: 평균 50.0 fps", text);
            StringAssert.Contains("나: 평균 16.7 fps", text);
            StringAssert.DoesNotContain("[주의", text);
            StringAssert.Contains("- 일시정지됨", BenchReport.Text(machine, Two(), new[] { "일시정지됨" }));
        }
    }
}
