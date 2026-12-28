using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>연습 미션 화면: 안개 걷기 그리기, 표시한 곳, 마친 미션 기억, 끝 화면 단추.</summary>
    public class MissionScreenTests
    {
        [Test]
        public void 안개를_걷은_팀은_칸_상태_없이_그린다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var none = new NativeArray<byte>(0, Allocator.Temp);
            var vision = field.VisionOf(0);
            Assert.That(UnitRenderer.SightCells(field, 0, none).Length, Is.EqualTo(100 * 100), "평소에는 안개를 따른다");
            vision.RevealAll = true;
            Assert.That(UnitRenderer.SightCells(field, 0, none).Length, Is.Zero, "걷으면 모두 보인다");
            Assert.That(UnitRenderer.SightCells(field, 1, none).Length, Is.EqualTo(100 * 100), "다른 팀은 그대로");
            Assert.That(UnitRenderer.SightCells(field, -1, none).Length, Is.Zero, "관전");
        }

        [Test]
        public void 표시한_곳은_미니맵에_찍히고_지난_곳은_찍히지_않는다()
        {
            var map = new TerrainMap(100, 100, 2f);
            const int size = 256;
            var px = new Color32[size * size];
            float2 here = new(40f, -20f), passed = new(-60f, 50f);
            MissionMarkers.DrawMinimap(px, size, map, new[] { new MissionMark(here, 10f), new MissionMark(passed, 10f, reached: true) });
            var a = MinimapImage.PixelOf(map, size, here);
            var b = MinimapImage.PixelOf(map, size, passed);
            Assert.That(px[a.y * size + a.x], Is.EqualTo((Color32)MissionMarkers.MarkColor));
            Assert.That(px[b.y * size + b.x].a, Is.Zero);
        }

        [Test]
        public void 고리_조각_수는_정한_범위_안이고_멀리서_볼수록_적다()
        {
            foreach (float r in new[] { 1f, 10f, 12f, 100f })
                foreach (float zoom in new[] { 1f, 2.5f })
                    Assert.That(MissionMarkers.DashesFor(r, zoom), Is.InRange(MissionMarkers.MinDashes, MissionMarkers.MaxDashes));
            Assert.That(MissionMarkers.DashesFor(10f, 2.5f), Is.LessThan(MissionMarkers.DashesFor(10f, 1f)));
        }

        [Test]
        public void 마친_미션을_번호마다_기억하고_안_마친_첫_미션을_권한다()
        {
            int bits = 0;
            Assert.That(MissionProgress.Next(bits), Is.EqualTo(1));
            bits = MissionProgress.With(MissionProgress.With(bits, 1), 3);
            Assert.That(new[] { 1, 2, 3, 4 }.Select(n => MissionProgress.IsDone(bits, n)), Is.EqualTo(new[] { true, false, true, false }));
            Assert.That(MissionProgress.Next(bits), Is.EqualTo(2));
            Assert.That(MissionProgress.Next(MissionProgress.With(MissionProgress.With(bits, 2), 4)), Is.Zero);
        }

        [Test]
        public void 끝_화면은_이기면_다음으로_지면_다시_하기를_앞에_둔다()
        {
            Assert.That(MissionEndScreen.Actions(1, true)[0], Is.EqualTo(MissionEndAction.Next));
            Assert.That(MissionEndScreen.Actions(MissionInfo.Count, true)[0], Is.EqualTo(MissionEndAction.FirstGame));
            Assert.That(MissionEndScreen.Actions(2, false), Is.EqualTo(new[] { MissionEndAction.Retry, MissionEndAction.Title }));
            var all = MissionInfo.All();
            Assert.That(all.Select(m => m.Number), Is.EqualTo(Enumerable.Range(1, MissionInfo.Count)));
            Assert.That(all.All(m => m.Lessons.Length == 3), Is.True);
        }

        [Test]
        public void 끝_화면은_열릴_때마다_처음부터_나타난다()
        {
            var end = new MissionEndScreen();
            end.Advance(true, 1f);
            Assert.That(end.Shown, Is.Zero);
            for (int i = 0; i < 100; i++) end.Advance(true, 0.05f);
            Assert.That(end.Shown, Is.EqualTo(1f));
            end.Advance(false, 0.05f);
            end.Advance(true, 0.05f);
            Assert.That(end.Shown, Is.Zero);
        }
    }
}
