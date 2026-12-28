using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using UnityEngine.TestTools;

namespace PJ1.Tests
{
    /// <summary>
    /// 4팀 판 AI 측정 (2026-12-28 기획 TODO "4팀 판 AI 측정 도구", 평소에는 건너뜀). 2팀 측정 <see cref="BalanceMeasureAi"/> 는 건드리지 않는다.
    /// 실제 게임 모드 AI 4팀이 한 판을 끝까지(최대 <see cref="Minutes"/> 분) 싸우고, 팀마다 탈락한 차례·시각과 병력·보급 밖·주둔을 적는다.
    /// 켜기: PJ1_SIMAI4=1. 시드 수 PJ1_SIMAI4_SEEDS (기본 3, 시드 4000 부터), 고른 시드만 돌리려면 PJ1_SIMAI4_SEED_LIST (예 "4003,4005,4006", 있으면 시드 수는 보지 않음), 최대 분 PJ1_SIMAI4_MINUTES (기본 60),
    /// 팀별 난이도 PJ1_SIMAI4_LEVELS (쉼표로 넷, 예 "보통,보통,어려움,쉬움" 또는 "Normal,Normal,Hard,Easy", 기본 모두 보통).
    /// 난이도가 섞이면 판마다 자리를 한 칸씩 돌린다 (시드 g 는 g 칸 돌림). 결과: unity/Logs/balance-ai4.md (한 판 끝날 때마다 다시 씀)
    /// </summary>
    public class BalanceMeasureAi4
    {
        public const int Teams = 4;
        static int Minutes => int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMAI4_MINUTES"), out int m) && m > 0 ? m : 60;
        const int TicksPerFrame = 600;

        public static string Name(AiDifficulty d) => d switch { AiDifficulty.Easy => "쉬움", AiDifficulty.Hard => "어려움", AiDifficulty.VeryHard => "매우 어려움", _ => "보통" };

        /// <summary>"보통,어려움,..." 이나 영어 이름을 팀 수만큼 읽는다. 비었으면 모두 보통.</summary>
        public static AiDifficulty[] ParseLevels(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Enumerable.Repeat(AiDifficulty.Normal, Teams).ToArray();
            var parts = text.Split(',').Select(s => s.Trim()).ToArray();
            if (parts.Length != Teams) throw new ArgumentException($"난이도는 {Teams}개를 쉼표로: {text}");
            return parts.Select(p =>
            {
                foreach (AiDifficulty d in Enum.GetValues(typeof(AiDifficulty)))
                    if (p == Name(d) || string.Equals(p, d.ToString(), StringComparison.OrdinalIgnoreCase)) return d;
                throw new ArgumentException($"모르는 난이도: {p}");
            }).ToArray();
        }

        /// <summary>돌릴 시드들: 목록 글이 있으면 그 시드만 적은 차례로, 없으면 4000 부터 count 개. 숫자가 아니거나 겹치면 예외 (엉뚱한 판을 오래 돌리지 않게).</summary>
        public static int[] ParseSeeds(string list, int count)
        {
            if (string.IsNullOrWhiteSpace(list)) return Enumerable.Range(4000, count).ToArray();
            var seeds = list.Split(',').Select(s => int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : throw new ArgumentException($"시드는 숫자를 쉼표로: {list}")).ToArray();
            if (seeds.Distinct().Count() != seeds.Length) throw new ArgumentException($"같은 시드가 두 번: {list}");
            return seeds;
        }

        /// <summary>자리를 shift 칸 돌린 난이도 (팀 t 는 levels[(t + shift) % 4]).</summary>
        public static AiDifficulty[] Seats(AiDifficulty[] levels, int shift) => Enumerable.Range(0, levels.Length).Select(t => levels[(t + shift) % levels.Length]).ToArray();

        /// <summary>한 판: 매 틱 <see cref="Step"/>, 끝나면 <see cref="Rows"/>.</summary>
        public sealed class Game : IDisposable
        {
            public readonly PlaySession Session;
            public readonly AiDifficulty[] Kinds;
            readonly int _ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            readonly double[] _outShare = new double[Teams], _armySum = new double[Teams];
            readonly int[] _samples = new int[Teams], _armyMax = new int[Teams], _postedMax = new int[Teams];
            /// <summary>팀이 탈락한 틱 (-1 = 아직), 탈락 차례 (1 = 처음).</summary>
            public readonly int[] OutAt = Enumerable.Repeat(-1, Teams).ToArray(), OutOrder = new int[Teams];
            int _outCount;
            public int Tick { get; private set; }
            public Battlefield Field => Session.Battlefield;

            public Game(int seed, AiDifficulty[] kinds)
            {
                Kinds = kinds;
                Session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = Teams, PlayerAi = true, Difficulties = kinds });
            }

            public void Step()
            {
                if (Tick % _ticksPerMinute == 0) Sample();
                Session.Tick();
                Tick++;
                for (byte t = 0; t < Teams; t++)
                    if (OutAt[t] < 0 && Field.IsDefeated(t)) { OutAt[t] = Tick; OutOrder[t] = ++_outCount; }
            }

            /// <summary>1분마다: 전투 병력 수, 보급 밖 비율, 주둔 표시 수.</summary>
            void Sample()
            {
                var army = new int[Teams];
                var outside = new int[Teams];
                var posted = new int[Teams];
                foreach (var u in Field.Units())
                {
                    if (u.Team >= Teams || u.Stats.IsScout || TeamAi.IsWorker(u)) continue;
                    army[u.Team]++;
                    if (u.Strategy.HasGarrison) posted[u.Team]++;
                    if (u.Strategy.OutOfSupply) outside[u.Team]++;
                }
                for (int t = 0; t < Teams; t++)
                {
                    if (OutAt[t] >= 0) continue;
                    _armySum[t] += army[t];
                    _armyMax[t] = Math.Max(_armyMax[t], army[t]);
                    _postedMax[t] = Math.Max(_postedMax[t], posted[t]);
                    if (army[t] > 0) _outShare[t] += 100.0 * outside[t] / army[t];
                    _samples[t]++;
                }
            }

            double Min(int tick) => tick / (double)_ticksPerMinute;

            /// <summary>마지막 남은 팀 (판이 끝났으면 승자, 아니면 아직 남은 팀이 하나뿐일 때 그 팀, 그 밖에는 -1).</summary>
            public int LastStanding
            {
                get
                {
                    if (Field.GameOver) return Field.Winner;
                    var alive = Enumerable.Range(0, Teams).Where(t => OutAt[t] < 0).ToList();
                    return alive.Count == 1 ? alive[0] : -1;
                }
            }

            public static string Header => "| 시드 | 자리 돌림 | 팀 | 난이도 | 결과 | 탈락 차례 | 탈락 (분) | 만든 병력 | 잃은 병력 | 남은 병력 | 전투 병력 평균/최대 | 보급 밖 % (평균) | 주둔 최대 | 전선 저장소 | 후퇴 | 본진 방어 | 마무리 목표 | 상성 훈련/칸/잃은 칸 |\n"
                                         + "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n";

            public string Rows(int seed, int shift)
            {
                var sb = new StringBuilder();
                for (byte t = 0; t < Teams; t++)
                {
                    var e = Field.EconomyOf(t);
                    var ai = Session.Ais.First(x => x.Team == t);
                    string result = OutAt[t] >= 0 ? "탈락" : Field.GameOver ? (Field.Winner == t ? "승" : "무") : "안 끝남";
                    int n = Math.Max(1, _samples[t]);
                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        "| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10:0}/{11} | {12:0} | {13} | {14} | {15} | {16} | {17} | {18}/{19}/{20} |\n",
                        seed, shift, t, Name(Kinds[t]), result, OutAt[t] >= 0 ? OutOrder[t].ToString() : "-", OutAt[t] >= 0 ? Min(OutAt[t]).ToString("0.0", CultureInfo.InvariantCulture) : "-",
                        e.UnitsTrained, e.UnitsLost, Field.CountAlive(t), _armySum[t] / n, _armyMax[t], _outShare[t] / n, _postedMax[t],
                        ai.FrontStorehousesPlaced, ai.RetreatsIssued, ai.HomeDefendersSent, ai.FinishTargets, ai.CounterTrains, ai.CounterSlots, ai.CounterSkips));
                }
                return sb.ToString();
            }

            /// <summary>판 한 줄: 시드 · 끝난 때 · 마지막 남은 팀 · 탈락 차례.</summary>
            public string Line(int seed, int shift)
            {
                int last = LastStanding;
                string order = string.Join(" → ", Enumerable.Range(0, Teams).Where(t => OutAt[t] >= 0).OrderBy(t => OutOrder[t])
                    .Select(t => $"팀 {t}({Name(Kinds[t])}) {Min(OutAt[t]).ToString("0.0", CultureInfo.InvariantCulture)}분"));
                return string.Format(CultureInfo.InvariantCulture, "| {0} | {1} | {2} | {3:0.0} | {4} | {5} |\n", seed, shift,
                    Field.GameOver ? "끝남" : "안 끝남", Min(Tick), last >= 0 ? $"팀 {last}({Name(Kinds[last])})" : "-", order.Length > 0 ? order : "-");
            }

            public void Dispose() => Session.Dispose();
        }

        [UnityTest, Timeout(8 * 60 * 60 * 1000)]
        public IEnumerator 네_팀_판()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMAI4") != "1") yield break;
            int count = int.TryParse(Environment.GetEnvironmentVariable("PJ1_SIMAI4_SEEDS"), out int v) && v > 0 ? v : 3;
            var seedList = ParseSeeds(Environment.GetEnvironmentVariable("PJ1_SIMAI4_SEED_LIST"), count);
            int seeds = seedList.Length;
            var levels = ParseLevels(Environment.GetEnvironmentVariable("PJ1_SIMAI4_LEVELS"));
            bool mixed = levels.Distinct().Count() > 1;
            int ticksPerMinute = (int)Math.Round(60f / SimTime.TickSeconds);
            var games = new StringBuilder("| 시드 | 자리 돌림 | 끝 | 끝난 때 (분) | 마지막 남은 팀 | 탈락 차례 |\n|---|---|---|---|---|---|\n");
            var teams = new StringBuilder(Game.Header);
            for (int g = 0; g < seeds; g++)
            {
                int seed = seedList[g], shift = mixed ? g % Teams : 0;
                using var game = new Game(seed, Seats(levels, shift));
                while (game.Tick < Minutes * ticksPerMinute && !game.Field.GameOver)
                {
                    game.Step();
                    if (game.Tick % TicksPerFrame == 0) yield return null;
                }
                games.Append(game.Line(seed, shift));
                teams.Append(game.Rows(seed, shift));
                UnityEngine.Debug.Log($"[simai4] 시드 {seed} 돌림 {shift} 끝 {game.Tick / (double)ticksPerMinute:0.0}분 마지막 {game.LastStanding}");
                Write(seeds, levels, games, teams);
            }
        }

        static void Write(int seeds, AiDifficulty[] levels, StringBuilder games, StringBuilder teams)
        {
            string path = Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "balance-ai4.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, $"# 4팀 판 AI 측정 (최대 {Minutes}분, 시드 {seeds}개, 난이도 {string.Join("·", levels.Select(Name))})\n\n"
                + "탈락 = 사령부를 모두 잃음 (Battlefield.IsDefeated). 안 끝남 = 최대 시간 안에 한 팀만 남지 않음. 보급 밖 %·전투 병력은 1분마다 (탈락 뒤는 빼고).\n"
                + "탈락한 팀의 남은 유닛은 '잃은 병력'에 들어가고, 마지막에 진 팀은 판이 바로 끝나 '남은 병력'으로 남을 수 있다. 상성 = 상성으로 고른 훈련 / 상성 칸 (돌·나무가 모자라 잃은 칸 포함) / 잃은 칸.\n"
                + (levels.Distinct().Count() > 1 && seeds % Teams != 0 ? $"**주의: 난이도가 섞였는데 시드 {seeds}개라 네 자리를 다 돌지 못함 (시드 수를 4의 배수로)**\n" : "") + "\n"
                + $"## 판\n\n{games}\n## 팀별\n\n{teams}");
        }

        // ── 평소에 도는 짧은 시험 ──────────────────────────────

        [Test]
        public void 난이도_글을_읽고_자리를_돌린다()
        {
            Assert.That(ParseLevels(null), Is.EqualTo(Enumerable.Repeat(AiDifficulty.Normal, Teams)));
            Assert.That(ParseLevels("보통, 어려움,hard,VeryHard"), Is.EqualTo(new[] { AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.Hard, AiDifficulty.VeryHard }));
            Assert.That(ParseLevels("쉬움,매우 어려움,easy,normal"), Is.EqualTo(new[] { AiDifficulty.Easy, AiDifficulty.VeryHard, AiDifficulty.Easy, AiDifficulty.Normal }));
            Assert.Throws<ArgumentException>(() => ParseLevels("보통,보통"));
            Assert.Throws<ArgumentException>(() => ParseLevels("보통,보통,보통,아주 쉬움"));
            var l = new[] { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard };
            Assert.That(Seats(l, 1), Is.EqualTo(new[] { AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard, AiDifficulty.Easy }));
        }

        [Test]
        public void 시드_목록이_있으면_그_시드만_적은_차례로_돌린다()
        {
            Assert.That(ParseSeeds(null, 3), Is.EqualTo(new[] { 4000, 4001, 4002 }));
            Assert.That(ParseSeeds("4003, 4005,4036", 3), Is.EqualTo(new[] { 4003, 4005, 4036 }));
            Assert.Throws<ArgumentException>(() => ParseSeeds("4003,,4005", 3));
            Assert.Throws<ArgumentException>(() => ParseSeeds("4003,4003", 3));
        }

        [Test]
        public void 네_팀_판을_조금_돌려_팀마다_한_줄씩_적는다()
        {
            using var game = new Game(4000, new[] { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard });
            Assert.That(game.Session.Ais.Count, Is.EqualTo(Teams), "AI 넷");
            for (int i = 0; i < (int)(65f / SimTime.TickSeconds); i++) game.Step();
            Assert.That(game.OutAt.All(t => t < 0), "1분 남짓에는 아무도 탈락하지 않음");
            string rows = game.Rows(4000, 0);
            Assert.That(rows.Split('\n').Count(s => s.StartsWith("| 4000 |")), Is.EqualTo(Teams));
            StringAssert.Contains("| 3 | 매우 어려움 | 안 끝남 |", rows);
            StringAssert.Contains("| 4000 | 0 | 안 끝남 |", game.Line(4000, 0));
            Assert.That(Game.Header.Split('\n')[0].Split('|').Length, Is.EqualTo(rows.Split('\n')[0].Split('|').Length), "머리 칸 수와 줄 칸 수가 같다");
        }
    }
}
