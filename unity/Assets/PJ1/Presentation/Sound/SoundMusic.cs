using System;

namespace PJ1.Presentation
{
    /// <summary>배경 음악 곡.</summary>
    public enum Tune : byte { Peace, Battle, Menu }

    /// <summary>
    /// 배경 음악 (사용자 결정 2026-12-27 "지금 음악 늘리기"): 32초짜리 도막을 이어 몇 분 길이로 만든다. 가락은 이 게임을 위해 새로 지었다.
    /// 평시·전투의 첫 도막은 사용자가 듣고 고른 처음 곡 그대로다 (2026-12-24 "그대로 좋아").
    /// </summary>
    public static partial class SoundSynth
    {
        /// <summary>도막 하나의 길이. 모든 곡의 박이 1초에 맞아 섞어 틀어도 박이 어긋나지 않는다.</summary>
        public const float PartSeconds = 32f;

        static int Parts(Tune tune) => tune == Tune.Peace ? 6 : tune == Tune.Battle ? 5 : 4;
        public static float MusicSeconds(Tune tune) => Parts(tune) * PartSeconds;

        // 가락: (5음계 자리, 박). 자리 0 = 낮은 라, 5 = 라, 10 = 높은 라. -1 = 쉼. 한 도막은 모두 32박.
        static readonly (int Step, float Beats)[] PeaceTheme =
        {
            (5, 3), (6, 1), (8, 2), (7, 2), (6, 1), (5, 1), (4, 2), (3, 3), (-1, 1),
            (3, 1), (4, 1), (5, 2), (7, 2), (6, 1), (5, 1), (4, 1.5f), (3, 0.5f), (4, 1), (6, 1), (5, 3), (-1, 1),
        };
        static readonly (int Step, float Beats)[] PeaceAnswer =
        {
            (8, 2), (9, 1), (8, 1), (7, 3), (-1, 1), (6, 2), (7, 1), (6, 1), (5, 3), (-1, 1),
            (4, 2), (5, 1), (6, 1), (8, 3), (7, 1), (6, 1), (5, 1), (4, 2), (5, 3), (-1, 1),
        };
        static readonly (int Step, float Beats)[] PeaceLow =
        {
            (3, 5), (-1, 3), (2, 3), (3, 1), (5, 3), (-1, 1), (4, 5), (-1, 3), (3, 2), (2, 2), (3, 3), (-1, 1),
        };
        static readonly (int Step, float Beats)[] MenuTheme =
        {
            (5, 2), (8, 2), (7, 1), (6, 1), (7, 2), (5, 3), (4, 1), (5, 3), (-1, 1),
            (8, 2), (9, 2), (8, 1), (7, 1), (6, 2), (7, 1.5f), (6, 0.5f), (4, 2), (5, 3), (-1, 1),
        };
        /// <summary>나팔 가락 (전투는 0.5초 박이라 한 도막에 두 번).</summary>
        static readonly (int Step, float Beats)[] HornTheme =
        {
            (0, 3), (0, 1), (3, 4), (2, 2), (1, 2), (2, 4), (3, 3), (4, 1), (5, 4), (4, 2), (2, 2), (0, 4),
        };

        /// <summary>마디(4박)마다 받쳐 주는 낮은 음의 자리.</summary>
        static readonly int[] Ground = { 0, 0, 2, 3, 0, 2, 4, 0 };

        public static float[] Music(Tune tune)
        {
            var b = new float[(int)(MusicSeconds(tune) * Rate)];
            for (int part = 0; part < Parts(tune); part++)
            {
                float at = part * PartSeconds;
                var rng = new Random((tune == Tune.Battle ? 302 : tune == Tune.Peace ? 301 : 303) + part * 100);
                switch (tune)
                {
                    case Tune.Peace: Peace(b, part, at, rng); break;
                    case Tune.Battle: Battle(b, part, at, rng); break;
                    default: Menu(b, part, at, rng); break;
                }
            }
            return Normalize(b, 0.6f);
        }

        static void Peace(float[] b, int part, float at, Random rng)
        {
            switch (part)
            {
                case 0: FirstPeace(b, at, rng); break;
                case 1:   // 피리 가락, 뜯는 현이 물결처럼 받친다
                    Ripple(b, at, 0.2f, rng);
                    Blow(b, at, PeaceTheme, 1f, 0, 0.4f, rng);
                    SlowDrum(b, at, 8, 0.3f, rng);
                    break;
                case 2:   // 피리는 쉬고 현만: 같은 가락을 낮고 성기게, 가끔 종
                    PluckLine(b, at, PeaceTheme, 1f, 0, 0.42f);
                    Bass(b, at, 0.28f);
                    for (int i = 0; i < 4; i++) Bell(b, at + i * 8f + 7f, 880, 1.6f, 0.1f, true);
                    break;
                case 3:   // 답하는 가락, 낮은 피리가 따라온다
                    Ripple(b, at, 0.18f, rng);
                    Blow(b, at, PeaceAnswer, 1f, 0, 0.38f, rng);
                    Blow(b, at, PeaceAnswer, 1f, -3, 0.16f, rng);
                    SlowDrum(b, at, 4, 0.3f, rng);
                    break;
                case 4:   // 숨을 고르는 자리: 낮고 긴 피리와 먼 북
                    Bass(b, at, 0.32f);
                    Blow(b, at, PeaceLow, 1f, 0, 0.4f, rng);
                    SlowDrum(b, at, 8, 0.35f, rng);
                    break;
                default:   // 처음 가락으로 돌아오며 엷어져 첫 도막으로 이어진다
                    Bass(b, at, 0.3f);
                    PluckLine(b, at, PeaceAnswer, 1f, -5, 0.2f);
                    Blow(b, at, PeaceTheme, 1f, 0, 0.36f, rng);
                    break;
            }
        }

        static void Battle(float[] b, int part, float at, Random rng)
        {
            const float beat = 0.5f;
            switch (part)
            {
                case 0: FirstBattle(b, at, rng); break;
                case 1:   // 나팔 가락
                    WarDrum(b, at, 1f, false, rng);
                    for (int i = 0; i < 2; i++) HornLine(b, at + i * 16f, HornTheme, beat, 0, 0.34f);
                    break;
                case 2:   // 북만 주고받다가 끝에서 몰아친다
                    for (int bar = 0; bar < 16; bar++)
                    {
                        float t = at + bar * 4 * beat;
                        Drum(b, t, 55, 0.45f, 1f, rng, true);
                        Drum(b, t + 1.5f * beat, 70, 0.3f, 0.6f, rng, true);
                        Drum(b, t + 2f * beat, 70, 0.3f, 0.7f, rng, true);
                        if (bar % 2 == 1) for (int k = 0; k < 4; k++) Drum(b, t + (3f + k * 0.25f) * beat, 125, 0.12f, 0.3f + 0.1f * k, rng, true);
                        if (bar % 4 == 0) HornNote(b, t, -12, 7f * beat, 0.26f);
                        if (bar >= 14) for (int k = 0; k < 8; k++) Drum(b, t + k * 0.5f * beat, 95, 0.15f, 0.25f + 0.04f * (k + (bar - 14) * 8), rng, true);
                    }
                    break;
                case 3:   // 몰아치는 현과 높은 피리
                    WarDrum(b, at, 0.85f, false, rng);
                    Drive(b, at, 0.36f);
                    Blow(b, at, PeaceAnswer, 1f, 0, 0.2f, rng);
                    HornNote(b, at, -12, 7f, 0.2f);
                    HornNote(b, at + 16f, -12, 7f, 0.2f);
                    break;
                default:   // 모두 함께
                    WarDrum(b, at, 1f, true, rng);
                    Drive(b, at, 0.28f);
                    for (int i = 0; i < 2; i++)
                    {
                        HornLine(b, at + i * 16f, HornTheme, beat, 0, 0.3f);
                        HornLine(b, at + i * 16f, HornTheme, beat, -5, 0.16f);
                    }
                    break;
            }
        }

        static void Menu(float[] b, int part, float at, Random rng)
        {
            switch (part)
            {
                case 0:   // 먼 북과 낮은 울림, 현이 가락을 살짝 비춘다
                    SlowDrum(b, at, 4, 0.55f, rng);
                    Drone(b, at, 0.12f);
                    PluckLine(b, at, MenuTheme, 1f, 0, 0.36f);
                    break;
                case 1:   // 피리 가락
                    SlowDrum(b, at, 4, 0.5f, rng);
                    Drone(b, at, 0.1f);
                    Ripple(b, at, 0.2f, rng);
                    Blow(b, at, MenuTheme, 1f, 0, 0.42f, rng);
                    break;
                case 2:   // 나팔이 받아 당당하게, 북이 잦아진다
                    SlowDrum(b, at, 2, 0.6f, rng);
                    Ripple(b, at, 0.2f, rng);
                    HornLine(b, at, MenuTheme, 1f, -5, 0.3f);
                    Blow(b, at, MenuTheme, 1f, 0, 0.18f, rng);
                    for (int i = 0; i < 4; i++) for (int k = 0; k < 4; k++) Drum(b, at + i * 8f + 7f + k * 0.25f, 95, 0.2f, 0.2f + 0.08f * k, rng, true);
                    break;
                default:   // 잦아들며 처음으로
                    SlowDrum(b, at, 8, 0.45f, rng);
                    Bass(b, at, 0.3f);
                    Blow(b, at, PeaceLow, 1f, 0, 0.36f, rng);
                    for (int i = 0; i < 4; i++) Bell(b, at + i * 8f + 6f, 660, 1.6f, 0.1f, true);
                    break;
            }
        }

        /// <summary>처음 만든 평시 곡 (느린 피리·뜯는 현·드문 북).</summary>
        static void FirstPeace(float[] b, float at, Random rng)
        {
            int step = 5;
            for (int i = 0; i < 32; i += 2)
            {
                float t = at + i;
                Pluck(b, t, Note(Degree(rng.Next(5)) - 12), 1.8f, 0.35f);
                Pluck(b, t + 1f, Note(Degree(2 + rng.Next(4)) - 12), 1.4f, 0.22f);
                if (i % 8 == 0) Drum(b, t, 60, 0.7f, 0.35f, rng, true);
                if (i % 8 == 6) continue;   // 숨 쉬는 자리
                step = Walk(step, rng);
                Flute(b, t, Note(Degree(step)), rng.Next(3) == 0 ? 1.1f : 2.1f, 0.4f, rng);
            }
        }

        /// <summary>처음 만든 전투 곡 (빠른 북·낮은 나팔).</summary>
        static void FirstBattle(float[] b, float at, Random rng)
        {
            const float beat = 0.5f;
            int step = 5;
            for (int i = 0; i < 64; i++)
            {
                float t = at + i * beat;
                BattleBeat(b, t, i, 1f, rng);
                if (i % 8 == 0) HornNote(b, t, -12 + (i % 32 == 24 ? 7 : i % 32 == 16 ? 5 : 0), beat * 7f, 0.3f);
                if (i % 2 == 0) { step = Walk(step, rng); Pluck(b, t, Note(Degree(step)), 0.5f, 0.35f); }
            }
        }

        static void BattleBeat(float[] b, float t, int i, float gain, Random rng)
        {
            Drum(b, t, i % 4 == 0 ? 62 : 88, 0.35f, gain * (i % 4 == 0 ? 1f : 0.55f), rng, true);
            if (i % 4 != 3) return;
            Drum(b, t + 0.25f, 120, 0.15f, gain * 0.45f, rng, true);
            Drum(b, t + 0.375f, 120, 0.15f, gain * 0.5f, rng, true);
        }

        /// <summary>전투 북 한 도막. busy 면 사이를 잔북으로 메운다.</summary>
        static void WarDrum(float[] b, float at, float gain, bool busy, Random rng)
        {
            for (int i = 0; i < 64; i++)
            {
                BattleBeat(b, at + i * 0.5f, i, gain, rng);
                if (busy && i % 4 != 3) Drum(b, at + i * 0.5f + 0.25f, 120, 0.12f, gain * 0.28f, rng, true);
            }
        }

        static void SlowDrum(float[] b, float at, int every, float gain, Random rng)
        {
            for (int i = 0; i < 32; i += every) Drum(b, at + i, 60, 0.7f, i % 8 == 0 ? gain : gain * 0.6f, rng, true);
        }

        /// <summary>마디마다 낮은 현 하나와 다섯째 음.</summary>
        static void Bass(float[] b, float at, float gain)
        {
            for (int bar = 0; bar < 8; bar++)
            {
                Pluck(b, at + bar * 4, Note(Degree(Ground[bar]) - 12), 2f, gain);
                Pluck(b, at + bar * 4 + 2, Note(Degree(Ground[bar] + 3) - 12), 1.6f, gain * 0.6f);
            }
        }

        /// <summary>낮은 음에서 올라갔다 내려오는 현. 사람이 뜯는 것처럼 세기가 조금씩 다르다.</summary>
        static void Ripple(float[] b, float at, float gain, Random rng)
        {
            int[] shape = { 0, 2, 3, 5, 3, 2 };
            for (int bar = 0; bar < 8; bar++)
                for (int i = 0; i < shape.Length; i++)
                    Pluck(b, at + bar * 4 + i * 0.5f, Note(Degree(Ground[bar] + shape[i]) - 12), 1.2f, gain * (i == 0 ? 1.5f : 0.75f + 0.35f * (float)rng.NextDouble()));
        }

        /// <summary>전투의 몰아치는 낮은 현 (반 박마다).</summary>
        static void Drive(float[] b, float at, float gain)
        {
            int[] shape = { 0, 0, 3, 0, 2, 0, 3, 5 };
            for (int i = 0; i < 128; i++)
                Pluck(b, at + i * 0.25f, Note(Degree(Ground[i / 16] + shape[i % 8]) - 12), 0.28f, gain * (i % 4 == 0 ? 1f : 0.65f));
        }

        /// <summary>곡 밑에 깔리는 낮은 울림 (라와 미). 8초마다 숨을 쉰다.</summary>
        static void Drone(float[] b, float at, float gain)
        {
            for (int i = 0; i < 4; i++)
                foreach (int note in new[] { -24, -17 })
                {
                    Partials low = new(Note(note), 0), high = new(Note(note) * 2.003, 0);
                    Add(b, at + i * 8f, 8f, true, t => gain * Math.Pow(Math.Sin(Math.PI * t / 8.0), 0.7) * (low.Next(1) + 0.4 * high.Next(1)));
                }
        }

        static void Line(float at, (int Step, float Beats)[] line, float beat, Action<float, int, float> play)
        {
            float t = at;
            foreach (var (step, beats) in line)
            {
                if (step >= 0) play(t, step, beats * beat);
                t += beats * beat;
            }
        }

        static void Blow(float[] b, float at, (int Step, float Beats)[] line, float beat, int shift, float gain, Random rng)
            => Line(at, line, beat, (t, step, seconds) => Flute(b, t, Note(Degree(step + shift)), seconds + 0.15f, gain, rng));

        static void PluckLine(float[] b, float at, (int Step, float Beats)[] line, float beat, int shift, float gain)
            => Line(at, line, beat, (t, step, seconds) =>
            {
                double hz = Note(Degree(step + shift));
                Pluck(b, t, hz, 1.5f, gain);
                if (seconds >= 2.9f) Pluck(b, t + 0.08f, hz * 0.5, 1.8f, gain * 0.5f);   // 긴 음은 낮은 옥타브를 겹쳐 울린다
            });

        static void HornLine(float[] b, float at, (int Step, float Beats)[] line, float beat, int shift, float gain)
            => Line(at, line, beat, (t, step, seconds) => HornNote(b, t, Degree(step + shift + 5) - 24, seconds * 0.95f, gain));

        static void HornNote(float[] b, float at, int semitones, float seconds, float gain) => Horn(b, at, Note(semitones), seconds, gain, true);
    }
}
