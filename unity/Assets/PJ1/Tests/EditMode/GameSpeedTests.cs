using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>게임 속도 조절 (사용자 결정 2026-12-26, docs/game-design.md 13-20): 단계, 자동 낮춤, 프레임당 틱 수만 바뀜.</summary>
    public class GameSpeedTests
    {
        [Test]
        public void 단계는_반_1_1점5_2_이고_끝에서_멈춘다()
        {
            var speed = new GameSpeed(allowed: true);
            Assert.That(speed.Factor, Is.EqualTo(1f));
            Assert.IsTrue(speed.Faster());
            Assert.That(speed.Factor, Is.EqualTo(1.5f));
            Assert.IsTrue(speed.Faster());
            Assert.IsFalse(speed.Faster(), "×2 위로는 없음");
            Assert.That(speed.Factor, Is.EqualTo(2f));
            speed.Slower(); speed.Slower();
            Assert.IsTrue(speed.Slower());
            Assert.That(speed.Factor, Is.EqualTo(0.5f));
            Assert.IsFalse(speed.Slower(), "×0.5 아래로는 없음");
            Assert.That(GameSpeed.FactorText(1.5f), Is.EqualTo("×1.5"));
            Assert.That(GameSpeed.FactorText(2f), Is.EqualTo("×2"));
        }

        [Test]
        public void 대전처럼_막힌_판에서는_바뀌지_않는다()
        {
            var speed = new GameSpeed(allowed: false);
            Assert.IsFalse(speed.Faster());
            Assert.IsFalse(speed.Slower());
            Assert.That(speed.Factor, Is.EqualTo(1f));
        }

        [Test]
        public void 버리는_시간이_많으면_한_단계씩_낮추고_1배_아래로는_내리지_않는다()
        {
            var speed = new GameSpeed(allowed: true);
            speed.Faster(); speed.Faster();   // ×2
            const float dt = 1f / 20f;        // 20fps: ×2 면 프레임마다 0.1초 = 6틱이 필요한데 4틱만 돎
            bool lowered = false;
            for (int i = 0; i < 50 && !lowered; i++)
            {
                float game = speed.GameDt(dt);
                lowered = speed.Observe(dt, game, game - PlaySession.MaxTicksPerFrame * SimTime.TickSeconds);
            }
            Assert.IsTrue(lowered, "2초 안에 낮춤");
            Assert.That(speed.Factor, Is.EqualTo(1.5f));
            Assert.IsTrue(speed.AutoLowered);
            Assert.That(GameHud.SpeedText(speed), Does.Contain("낮춤"));

            for (int i = 0; i < 400; i++) speed.Observe(dt, speed.GameDt(dt), speed.GameDt(dt) * 0.9f);   // 계속 느려도
            Assert.That(speed.Factor, Is.EqualTo(1f), "×1 아래로는 자동으로 내리지 않음");

            speed.Faster();
            Assert.IsFalse(speed.AutoLowered, "사람이 바꾸면 표시를 지움");
        }

        [Test]
        public void 빠른_프레임에서는_낮추지_않는다()
        {
            var speed = new GameSpeed(allowed: true);
            speed.Faster(); speed.Faster();
            for (int i = 0; i < 600; i++) Assert.IsFalse(speed.Observe(1f / 60f, speed.GameDt(1f / 60f), 0f));
            Assert.That(speed.Factor, Is.EqualTo(2f));
        }

        [Test]
        public void 두_배면_같은_실제_시간에_틱이_두_배_틱_길이는_그대로()
        {
            using var normal = new PlaySession(new PlaySession.Options { MapCells = 200 });
            using var fast = new PlaySession(new PlaySession.Options { MapCells = 200 });
            var x1 = new GameSpeed(allowed: true);
            var x2 = new GameSpeed(allowed: true);
            x2.Faster(); x2.Faster();
            const float dt = 1f / 60f;
            for (int i = 0; i < 120; i++)   // 실제 2초
            {
                normal.Advance(x1.GameDt(dt));
                fast.Advance(x2.GameDt(dt));
            }
            Assert.That(normal.Battlefield.TickNumber, Is.InRange(119, 121));
            Assert.That(fast.Battlefield.TickNumber, Is.InRange(238, 242));
            Assert.That(fast.GameTime, Is.EqualTo(fast.Battlefield.TickNumber * SimTime.TickSeconds).Within(1e-4f), "게임 시간 = 틱 수 × 틱 길이");
        }
    }
}
