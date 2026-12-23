using System;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>소리 (설계 13-7): 합성 결과가 성한지, 소음 층 고르기, 크기 규칙.</summary>
    public class SoundTests
    {
        static void Healthy(float[] b, string name)
        {
            Assert.That(b.Length, Is.GreaterThan(0), name);
            Assert.That(b.All(v => !float.IsNaN(v) && Math.Abs(v) <= 1f), name + ": 값이 -1~1");
            Assert.That(b.Max(v => Math.Abs(v)), Is.GreaterThan(0.3f), name + ": 들리는 크기");
        }

        [Test]
        public void 효과음은_성하고_끝이_조용하다()
        {
            foreach (SoundKind k in Enum.GetValues(typeof(SoundKind)))
            {
                var b = SoundSynth.Effect(k);
                Healthy(b, k.ToString());
                Assert.That(Math.Abs(b[b.Length - 1]), Is.LessThan(0.01f), k + ": 끝에서 딱 소리 없음");
                Assert.That(SoundSynth.Effect(k), Is.EqualTo(b), k + ": 늘 같은 소리");
            }
        }

        [Test]
        public void 고리_소리와_음악은_길이가_맞고_이음매가_튀지_않는다()
        {
            var loops = Enum.GetValues(typeof(NoiseLayer)).Cast<NoiseLayer>().Select(l => (l.ToString(), SoundSynth.Loop(l), SoundSynth.NoiseSeconds))
                .Concat(new[] { ("평시", SoundSynth.Music(false), SoundSynth.MusicSeconds), ("전투", SoundSynth.Music(true), SoundSynth.MusicSeconds) });
            foreach (var (name, b, seconds) in loops)
            {
                Healthy(b, name);
                Assert.That(b.Length, Is.EqualTo((int)(seconds * SoundSynth.Rate)), name);
                float jump = Math.Abs(b[0] - b[b.Length - 1]), biggest = 0f;
                for (int i = 1; i < b.Length; i++) biggest = Math.Max(biggest, Math.Abs(b[i] - b[i - 1]));
                Assert.That(jump, Is.LessThanOrEqualTo(biggest), name + ": 이음매가 안쪽 변화보다 크지 않음");
            }
        }

        [Test]
        public void 병종마다_소음_층이_맞다()
        {
            Assert.That(SoundRules.LayerOf(UnitCatalog.Swordsman.Id), Is.EqualTo(NoiseLayer.Clash));
            Assert.That(SoundRules.LayerOf(UnitCatalog.Archer.Id), Is.EqualTo(NoiseLayer.Bows));
            Assert.That(SoundRules.LayerOf(UnitCatalog.HorseArcher.Id), Is.EqualTo(NoiseLayer.Bows));
            Assert.That(SoundRules.LayerOf(UnitCatalog.Lancer.Id), Is.EqualTo(NoiseLayer.Hooves));
            Assert.That(SoundRules.LayerOf(-1), Is.EqualTo(NoiseLayer.Clash));
        }

        [Test]
        public void 크기_규칙()
        {
            Assert.That(SoundRules.Intensity(0f), Is.EqualTo(0f));
            Assert.That(SoundRules.Intensity(30f), Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(SoundRules.Intensity(10000f), Is.EqualTo(1f), "아무리 큰 전투도 1 을 넘지 않음");
            Assert.That(SoundRules.MusicMix(0f).x, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(SoundRules.MusicMix(1f).y, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(SoundRules.MusicMix(1f).x, Is.EqualTo(0f).Within(1e-3f));
            float up = SoundRules.Approach(0f, 1f, 0.1f, 0.4f, 1.2f), down = 1f - SoundRules.Approach(1f, 0f, 0.1f, 0.4f, 1.2f);
            Assert.That(up, Is.GreaterThan(down), "커질 때가 더 빠름");
            Assert.That(SoundRules.ZoomGain(12f, 12f, 40f), Is.GreaterThan(SoundRules.ZoomGain(40f, 12f, 40f)));
        }
    }
}
