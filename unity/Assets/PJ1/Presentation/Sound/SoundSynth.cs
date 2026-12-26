using System;

namespace PJ1.Presentation
{
    /// <summary>개별 효과음 종류.</summary>
    public enum SoundKind : byte { Move, Attack, Built, Destroyed, Charge, SquadLost, Warning, Click, Achievement }

    /// <summary>전투 소음 층 (고리 소리).</summary>
    public enum NoiseLayer : byte { Clash, Shout, Hooves, Bows }

    /// <summary>
    /// 소리를 식으로 만든다 (설계 13-7). 외부 음원을 쓰지 않으므로 라이선스가 없다. 같은 종류는 늘 같은 소리.
    /// UnityEngine 을 쓰지 않아 다른 스레드에서 돌릴 수 있다. 고리 소리·음악은 끝을 넘친 꼬리를 앞에 더해 이음매가 없다.
    /// </summary>
    public static class SoundSynth
    {
        public const int Rate = 22050;
        public const float NoiseSeconds = 4f, MusicSeconds = 32f;
        const double Tau = Math.PI * 2;

        /// <summary>5음계 (라 단조 계열: 라·도·레·미·솔), 반음 수.</summary>
        static readonly int[] Scale = { 0, 3, 5, 7, 10 };

        public static float[] Effect(SoundKind kind)
        {
            var rng = new Random(100 + (int)kind);
            float seconds = kind switch
            {
                SoundKind.Move => 0.35f, SoundKind.Attack => 0.55f, SoundKind.Built => 1.4f, SoundKind.Destroyed => 1.8f,
                SoundKind.Charge => 1.5f, SoundKind.SquadLost => 2.2f, SoundKind.Warning => 1.4f, SoundKind.Achievement => 2f, _ => 0.08f,
            };
            var b = new float[(int)(seconds * Rate)];
            switch (kind)
            {
                case SoundKind.Move: Drum(b, 0f, 120, 0.25f, 0.8f, rng, false); break;
                case SoundKind.Attack: Drum(b, 0f, 105, 0.22f, 0.8f, rng, false); Drum(b, 0.16f, 130, 0.3f, 1f, rng, false); break;
                case SoundKind.Built: Bell(b, 0f, 660, 0.8f, 0.6f, false); Bell(b, 0.18f, 990, 1.1f, 0.6f, false); break;
                case SoundKind.Destroyed:
                    Noise(b, 0f, 1.7f, 0.06f, 0.9f, rng, false);
                    for (int i = 0; i < 9; i++) Drum(b, (float)rng.NextDouble() * 0.7f, 50 + rng.Next(50), 0.3f, 0.5f, rng, false);
                    break;
                case SoundKind.Charge: Horn(b, 0f, 220, 0.5f, 0.6f, false); Horn(b, 0.45f, 330, 1f, 0.8f, false); break;
                case SoundKind.SquadLost: Bell(b, 0f, 98, 2f, 0.9f, false); Horn(b, 0.1f, 147, 1.2f, 0.3f, false); break;
                case SoundKind.Warning: for (int i = 0; i < 3; i++) { Bell(b, i * 0.24f, 520, 0.6f, 0.7f, false); Drum(b, i * 0.24f, 90, 0.2f, 0.5f, rng, false); } break;
                case SoundKind.Achievement: Bell(b, 0f, 523, 0.7f, 0.5f, false); Bell(b, 0.16f, 659, 0.8f, 0.5f, false); Bell(b, 0.32f, 784, 1.4f, 0.6f, false); break;   // 밝게 올라가는 종 셋
                default: Noise(b, 0f, 0.05f, 0.5f, 0.5f, rng, false); break;
            }
            FadeEnd(b);
            return Normalize(b, 0.8f);
        }

        public static float[] Loop(NoiseLayer layer)
        {
            var rng = new Random(200 + (int)layer);
            var b = new float[(int)(NoiseSeconds * Rate)];
            float At() => (float)rng.NextDouble() * NoiseSeconds;
            switch (layer)
            {
                case NoiseLayer.Clash:
                    for (int i = 0; i < 46; i++)
                    {
                        float t = At(), g = 0.25f + 0.75f * (float)rng.NextDouble();
                        Bell(b, t, 1500 + rng.Next(2300), 0.1f + 0.16f * (float)rng.NextDouble(), 0.5f * g, true);
                        Noise(b, t, 0.04f, 0.7f, 0.5f * g, rng, true);
                    }
                    break;
                case NoiseLayer.Shout:
                    for (int i = 0; i < 60; i++) Voice(b, At(), 110 + rng.Next(130), 0.5f + 0.7f * (float)rng.NextDouble(), 0.3f, rng);
                    break;
                case NoiseLayer.Hooves:
                    for (int i = 0; i < 22; i++)   // 말마다 따그닥 세 번 묶음
                    {
                        float t = At(); int f = 70 + rng.Next(50); float g = 0.4f + 0.6f * (float)rng.NextDouble();
                        for (int k = 0; k < 6; k++) Drum(b, t + (k / 3) * 0.42f + (k % 3) * 0.1f, f, 0.07f, g, rng, true);
                    }
                    break;
                default:
                    for (int i = 0; i < 26; i++)
                    {
                        float t = At(), g = 0.3f + 0.7f * (float)rng.NextDouble();
                        Pluck(b, t, 150 + rng.Next(120), 0.12f, 0.6f * g);
                        Noise(b, t + 0.03f, 0.3f, 0.35f, 0.3f * g, rng, true);
                    }
                    break;
            }
            return Normalize(b, 0.7f);
        }

        /// <summary>배경 음악 고리: 평시(느린 피리·뜯는 현·드문 북) / 전투(빠른 북·낮은 나팔).</summary>
        public static float[] Music(bool battle)
        {
            var rng = new Random(battle ? 302 : 301);
            var b = new float[(int)(MusicSeconds * Rate)];
            float beat = battle ? 0.5f : 1f;
            int beats = (int)(MusicSeconds / beat);
            int step = 5;
            if (battle)
            {
                for (int i = 0; i < beats; i++)
                {
                    float t = i * beat;
                    Drum(b, t, i % 4 == 0 ? 62 : 88, 0.35f, i % 4 == 0 ? 1f : 0.55f, rng, true);
                    if (i % 4 == 3) { Drum(b, t + beat * 0.5f, 120, 0.15f, 0.45f, rng, true); Drum(b, t + beat * 0.75f, 120, 0.15f, 0.5f, rng, true); }
                    if (i % 8 == 0) Horn(b, t, Note(-12 + (i % 32 == 24 ? 7 : i % 32 == 16 ? 5 : 0)), beat * 7f, 0.3f, true);
                    if (i % 2 == 0) { step = Walk(step, rng); Pluck(b, t, Note(Degree(step)), 0.5f, 0.35f); }
                }
            }
            else
            {
                for (int i = 0; i < beats; i += 2)
                {
                    float t = i * beat;
                    Pluck(b, t, Note(Degree(rng.Next(5)) - 12), 1.8f, 0.35f);
                    Pluck(b, t + beat, Note(Degree(2 + rng.Next(4)) - 12), 1.4f, 0.22f);
                    if (i % 8 == 0) Drum(b, t, 60, 0.7f, 0.35f, rng, true);
                    if (i % 8 == 6) continue;   // 숨 쉬는 자리
                    step = Walk(step, rng);
                    Flute(b, t, Note(Degree(step)), beat * (rng.Next(3) == 0 ? 1.1f : 2.1f), 0.4f, rng);
                }
            }
            return Normalize(b, 0.6f);
        }

        static int Walk(int step, Random rng) => Math.Max(2, Math.Min(9, step + rng.Next(5) - 2));
        static int Degree(int step) => Scale[step % 5] + 12 * (step / 5);
        static double Note(int semitones) => 220.0 * Math.Pow(2, semitones / 12.0);

        /// <summary>소리 한 알을 더한다. wrap 이면 끝을 넘친 꼬리를 앞으로 돌린다.</summary>
        static void Add(float[] b, float at, float seconds, bool wrap, Func<double, double> f)
        {
            int start = (int)(at * Rate), n = (int)(seconds * Rate);
            for (int i = 0; i < n; i++)
            {
                int k = start + i;
                if (k >= b.Length) { if (!wrap) return; k %= b.Length; }
                double edge = Math.Min(1.0, Math.Min(i / 40.0, (n - i) / 200.0));   // 딱 소리 막기
                b[k] += (float)(f(i / (double)Rate) * edge);
            }
        }

        static void Drum(float[] b, float at, double hz, float decay, float gain, Random rng, bool wrap)
            => Add(b, at, decay * 4f, wrap, t => gain * (Math.Sin(Tau * (hz * t + hz * 0.04 * (1 - Math.Exp(-t * 25)))) * Math.Exp(-t / decay)
                                                         + (rng.NextDouble() * 2 - 1) * 0.35 * Math.Exp(-t * 90)));

        static void Bell(float[] b, float at, double hz, float decay, float gain, bool wrap)
            => Add(b, at, decay * 2.5f, wrap, t => gain * Math.Exp(-t * 2.2 / decay) * (Math.Sin(Tau * hz * t) + 0.5 * Math.Sin(Tau * hz * 2.41 * t) * Math.Exp(-t * 4)
                                                                                       + 0.3 * Math.Sin(Tau * hz * 1.51 * t)) / 1.8);

        static void Horn(float[] b, float at, double hz, float seconds, float gain, bool wrap)
            => Add(b, at, seconds, wrap, t =>
            {
                double env = Math.Min(1, t / 0.08) * Math.Min(1, (seconds - t) / 0.2), s = 0;
                for (int h = 1; h <= 6; h++) s += Math.Sin(Tau * hz * h * t) / h;
                return gain * env * s * 0.5;
            });

        static void Flute(float[] b, float at, double hz, float seconds, float gain, Random rng)
            => Add(b, at, seconds, true, t =>
            {
                double env = Math.Min(1, t / 0.12) * Math.Min(1, (seconds - t) / 0.3);
                double phase = Tau * hz * t + 0.5 * Math.Min(1, t) * Math.Sin(Tau * 5 * t);
                return gain * env * (Math.Sin(phase) + 0.25 * Math.Sin(2 * phase) + 0.08 * Math.Sin(3 * phase) + (rng.NextDouble() * 2 - 1) * 0.05);
            });

        static void Pluck(float[] b, float at, double hz, float decay, float gain)
            => Add(b, at, decay * 3f, true, t =>
            {
                double s = 0;
                for (int h = 1; h <= 5; h++) s += Math.Sin(Tau * hz * h * t) * Math.Exp(-t * h / decay) / h;
                return gain * s;
            });

        /// <summary>외침 하나: 배음을 "아" 모음 자리(700·1200Hz)에서 키운다.</summary>
        static void Voice(float[] b, float at, double hz, float seconds, float gain, Random rng)
        {
            double wobble = 4 + rng.NextDouble() * 3;
            var amp = new double[10];
            for (int h = 0; h < amp.Length; h++)
            {
                double f = hz * (h + 1);
                amp[h] = Math.Exp(-Math.Pow((f - 700) / 220, 2)) + 0.6 * Math.Exp(-Math.Pow((f - 1200) / 260, 2)) + 0.12 / (h + 1);
            }
            Add(b, at, seconds, true, t =>
            {
                double env = Math.Sin(Math.PI * Math.Min(1, t / seconds)), s = 0, phase = Tau * hz * t + 0.6 * Math.Sin(Tau * wobble * t);
                for (int h = 0; h < amp.Length; h++) s += amp[h] * Math.Sin((h + 1) * phase);
                return gain * env * s;
            });
        }

        /// <summary>거른 잡음. cut = 0~1 (작을수록 둔한 소리).</summary>
        static void Noise(float[] b, float at, float seconds, double cut, float gain, Random rng, bool wrap)
        {
            double low = 0;
            Add(b, at, seconds, wrap, t =>
            {
                low += cut * (rng.NextDouble() * 2 - 1 - low);
                return gain * low * Math.Exp(-t * 4 / seconds) / Math.Sqrt(cut);
            });
        }

        static void FadeEnd(float[] b)
        {
            int n = Math.Min(b.Length, Rate / 50);
            for (int i = 0; i < n; i++) b[b.Length - 1 - i] *= i / (float)n;
        }

        static float[] Normalize(float[] b, float peak)
        {
            float max = 0f;
            foreach (float v in b) max = Math.Max(max, Math.Abs(v));
            if (max > 0f) for (int i = 0; i < b.Length; i++) b[i] *= peak / max;
            return b;
        }
    }
}
