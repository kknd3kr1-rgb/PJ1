using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>화면 넘김·게임 중 화면 부드럽게 (사용자 요청 2026-12-27).</summary>
    public class SmoothTests
    {
        const float Frame = 1f / 60f;

        [Test]
        public void 까만_화면이_그려진_다음_프레임에_할_일을_부른다()
        {
            var fade = new FadeState();
            int called = 0;
            fade.Out(0.2f, () => called++);
            int frames = 0;
            while (fade.Alpha < 1f && frames < 100) { fade.Advance(Frame); frames++; }
            Assert.That(frames, Is.InRange(11, 14), "0.2초");
            Assert.That(called, Is.EqualTo(0), "까매진 그 프레임에는 아직");
            fade.Advance(Frame);
            fade.Advance(Frame);
            Assert.That(called, Is.EqualTo(1), "한 번만");
            Assert.That(fade.Alpha, Is.EqualTo(1f), "밝히라고 할 때까지 까맘");
        }

        [Test]
        public void 길게_멈춘_프레임에도_밝아지는_모습을_건너뛰지_않는다()
        {
            var fade = new FadeState();
            fade.Out(0.2f, null);
            for (int i = 0; i < 30; i++) fade.Advance(Frame);
            fade.In(0.3f, hold: 2);
            fade.Advance(2f);
            fade.Advance(2f);
            Assert.That(fade.Alpha, Is.EqualTo(1f), "두 프레임은 까만 채로");
            fade.Advance(2f);
            Assert.That(fade.Alpha, Is.InRange(0.85f, 0.95f), "2초 멈춘 프레임도 조금만 밝아짐");
            for (int i = 0; i < 30; i++) fade.Advance(Frame);
            Assert.That(fade.Alpha, Is.EqualTo(0f));
            Assert.That(fade.Darkening, Is.False);
        }

        [Test]
        public void 알림은_나타나고_사라지며_이어지는_알림은_깜빡이지_않는다()
        {
            Assert.That(HudMotion.Alpha(0f, 5f), Is.EqualTo(0f));
            Assert.That(HudMotion.Alpha(0.1f, 5f), Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(HudMotion.Alpha(2f, 5f), Is.EqualTo(1f));
            Assert.That(HudMotion.Alpha(4.9f, 5f), Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(HudMotion.Alpha(99f, 5f), Is.EqualTo(0f));
            Assert.That(HudMotion.Alpha(HudMotion.Restart(2f, 5f), 5f), Is.EqualTo(1f), "보이는 중이면 그대로 이어짐");
            Assert.That(HudMotion.Restart(99f, 5f), Is.EqualTo(0f), "안 보이면 처음부터");
            Assert.That(HudMotion.Tint("#ff9060", 0.5f), Is.EqualTo("#ff906080"));
            Assert.That(HudMotion.Tint("#ff9060", 1f), Is.EqualTo("#ff9060"));
        }

        [Test]
        public void 카드는_고를_때만_움직이고_되돌리면_그_자리에서_돌아간다()
        {
            var glow = new CardGlow();
            Assert.That(glow.Left(3, true), Is.EqualTo(0f), "처음 보는 카드는 바로");
            Assert.That(glow.Left(3, false), Is.EqualTo(1f));
            glow.Advance(HudMotion.CardSeconds * 0.25f);
            Assert.That(glow.Left(3, false), Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(glow.Left(3, true), Is.EqualTo(0.25f).Within(0.001f));
            glow.Advance(1f);
            Assert.That(glow.Left(3, true), Is.EqualTo(0f));
        }

        [Test]
        public void 결과_창은_열릴_때마다_나타나고_시간을_세지_않으면_다_보인다()
        {
            var screen = new ResultScreen();
            Assert.That(screen.Shown, Is.EqualTo(1f), "미리보기처럼 시간을 세지 않는 곳");
            screen.Advance(false, Frame);
            screen.Advance(true, Frame);
            Assert.That(screen.Shown, Is.EqualTo(0f), "판이 끝난 그 프레임");
            for (int i = 0; i < 9; i++) screen.Advance(true, Frame);
            Assert.That(screen.Shown, Is.EqualTo(0.5f).Within(0.01f));
            for (int i = 0; i < 20; i++) screen.Advance(true, Frame);
            Assert.That(screen.Shown, Is.EqualTo(1f));
            screen.Dismiss();
            screen.Advance(true, Frame);
            screen.Reopen();
            screen.Advance(true, Frame);
            Assert.That(screen.Shown, Is.EqualTo(0f), "다시 열어도 나타난다");
        }

        [Test]
        public void 카메라는_짧게_미끄러져_정한_자리에_선다()
        {
            float2 at = float2.zero, to = new float2(300f, -200f);
            float all = math.length(to), time = 0f;
            while (math.any(at != to) && time < 2f)
            {
                var next = RtsCameraController.GlideStep(at, to, Frame);
                Assert.That(math.distance(next, to), Is.LessThan(math.distance(at, to)), "늘 가까워짐");
                at = next;
                time += Frame;
                if (time >= 0.2f && time < 0.2f + Frame) Assert.That(math.distance(at, to), Is.LessThan(all * 0.03f), "0.2초면 거의 다 옴");
            }
            Assert.That(time, Is.LessThan(0.5f), "꼭 그 자리에 멈춤");
            Assert.That(RtsCameraController.GlideStep(float2.zero, to, 1f), Is.EqualTo(to), "길게 멈춘 프레임은 바로 도착");
        }
    }

    /// <summary>로딩 중 지형을 나누어 만들어도 한 번에 만든 것과 같은지.</summary>
    public class SmoothTerrainTests
    {
        [Test]
        public void 기다리며_구운_그림자가_한_번에_구운_것과_같다()
        {
            const int N = 80;
            var map = new TerrainMap(N, N, 2f, TerrainType.Field);
            for (int y = 30; y < 44; y++)
                for (int x = 20; x < 32; x++) map[x, y] = TerrainType.Forest;
            var corner = new NativeArray<float>((N + 1) * (N + 1), Allocator.Persistent);
            for (int i = 0; i < corner.Length; i++) corner[i] = math.max(0f, 10f - math.distance(new float2(i % (N + 1), i / (N + 1)), new float2(34, 52)));
            var once = new TerrainShadows(map); var waited = new TerrainShadows(map); var left = new TerrainShadows(map);
            try
            {
                once.BakeAll(corner, null);
                waited.BeginAll(corner, null);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!waited.AllReady && clock.Elapsed.TotalSeconds < 20) System.Threading.Thread.Sleep(1);
                Assert.That(waited.AllReady, Is.True, "작업 스레드가 스스로 끝낸다");
                waited.FinishAll(null);
                Assert.That(waited.Pending, Is.EqualTo(0));
                var a = once.Texture.GetPixelData<byte>(0); var b = waited.Texture.GetPixelData<byte>(0);
                int shaded = 0, different = 0;
                for (int i = 0; i < a.Length; i++) { if (a[i] < 250) shaded++; if (a[i] != b[i]) different++; }
                Assert.That(shaded, Is.GreaterThan(100), "그림자가 있다");
                Assert.That(different, Is.EqualTo(0));
                left.BeginAll(corner, null);   // 굽는 중에 닫아도 (아래 Dispose) 안전
            }
            finally { once.Dispose(); waited.Dispose(); left.Dispose(); corner.Dispose(); }
        }
    }
}
