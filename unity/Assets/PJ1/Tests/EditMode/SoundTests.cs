using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>소리 (설계 13-7): 합성 결과가 성한지, 소음 층 고르기, 크기 규칙.</summary>
    public class SoundTests
    {
        static readonly Dictionary<Tune, float[]> Songs = new();
        /// <summary>곡은 길어서 만드는 데 몇 초 걸리므로 시험끼리 나눠 쓴다.</summary>
        static float[] Song(Tune tune) => Songs.TryGetValue(tune, out var b) ? b : Songs[tune] = SoundSynth.Music(tune);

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
                .Concat(Enum.GetValues(typeof(Tune)).Cast<Tune>().Select(t => (t.ToString(), Song(t), SoundSynth.MusicSeconds(t))));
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
        public void 음악은_몇_분_길이고_도막마다_크기가_고르다()
        {
            foreach (Tune tune in Enum.GetValues(typeof(Tune)))
            {
                Assert.That(SoundSynth.MusicSeconds(tune), Is.GreaterThanOrEqualTo(120f), tune + ": 2분 넘게");
                var b = Song(tune);
                int n = (int)(SoundSynth.PartSeconds * SoundSynth.Rate);
                Assert.That(b.Length % n, Is.EqualTo(0), tune + ": 도막이 딱 떨어짐");
                var loud = Enumerable.Range(0, b.Length / n).Select(p => Math.Sqrt(b.Skip(p * n).Take(n).Average(v => (double)v * v))).ToArray();
                Assert.That(loud.Max(), Is.LessThan(loud.Min() * 2), tune + ": 도막 사이 크기가 두 배 넘게 뛰지 않음");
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
