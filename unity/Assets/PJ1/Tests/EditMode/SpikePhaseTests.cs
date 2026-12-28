using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>순간 멈춤 줄이기 b① (TODO 50, 2026-12-27): 팀마다 되풀이하는 AI 일의 시각 나누기 (SimPhase.cs).</summary>
    public class SpikePhaseTests
    {
        /// <summary>시각 offset 에서 시작해 주기 period 마다 일하는 틱 번호들 (AI 가 쓰는 것과 같은 float 시계).</summary>
        static IEnumerable<int> Fires(float offset, float period, int ticks)
        {
            float timer = offset;
            for (int k = 1; k <= ticks; k++)
            {
                timer -= SimTime.TickSeconds;
                if (timer > 0f) continue;
                timer += period;
                yield return k;
            }
        }

        [Test]
        public void 네_팀의_되풀이_일이_한_틱에_몰리지_않는다()
        {
            const int ticks = 120 * 60;   // 2분
            var perTick = new Dictionary<int, int>();
            void Add(IEnumerable<int> fires) { foreach (int k in fires) perTick[k] = perTick.TryGetValue(k, out int n) ? n + 1 : 1; }
            for (int team = 0; team < 4; team++)
            {
                Add(Fires(0.5f + team * 0.37f, TeamAi.IntervalFor(AiDifficulty.Hard), ticks));   // 판단 (가장 잦은 어려움)
                Add(Fires(SimPhase.HuntOffset(team), TeamAi.HuntInterval, ticks));
                Add(Fires(SimPhase.SightingsOffset(team), EnemySightings.UpdateInterval, ticks));
                Add(Fires(SimPhase.ExplorerOffset(team), ScoutExplorer.ThinkInterval, ticks));
            }
            Assert.That(perTick.Values.Max(), Is.LessThanOrEqualTo(2), "전에는 모든 팀의 사냥·목격·탐색이 0 에서 시작해 한 틱에 12개");
            Assert.That(perTick.Values.Count(n => n > 1), Is.LessThanOrEqualTo(2), "두 일이 겹치는 틱도 2분에 몇 번뿐");
        }
    }
}
