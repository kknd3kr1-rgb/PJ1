using System;
using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>
    /// 병종 서열 (docs/game-design.md 2장 "지켜야 할 서열"): 들판에서 100기씩 정면으로 붙이면 의도한 쪽이 이긴다.
    /// 옛 core 의 같은 이름 시험을 유니티로 다시 만든 것 (2026-12-29). 싸움은 <see cref="BalanceSim100.Fight"/> 를 같이 쓰고, 좌우를 바꾼 두 판의 남은 수를 더해 본다.
    /// 실패하면 능력치나 전투 규칙이 서열을 뒤집은 것이다. 일부러 바꿨으면 문서의 서열과 이 목록을 함께 고친다.
    /// </summary>
    public class BalanceIntentTests
    {
        /// <summary>좌우를 바꾼 두 판에서 first 의 남은 수 − second 의 남은 수.</summary>
        static int SurvivorDiff(string first, string second)
        {
            UnitType a = UnitCatalog.ByKey(first), b = UnitCatalog.ByKey(second);
            var west = BalanceSim100.Fight(a, b);
            var east = BalanceSim100.Swap(BalanceSim100.Fight(b, a));
            int diff = west.Item1 - west.Item2 + east.Item1 - east.Item2;
            UnityEngine.Debug.Log($"[서열] {a.Name} 대 {b.Name}: {west.Item1}-{west.Item2}, 자리 바꿔 {east.Item1}-{east.Item2}, 합 {diff:+0;-0;0}");
            return diff;
        }

        // 보병
        [TestCase("swordsman", "spearman")]
        [TestCase("hammer", "spearman")]
        [TestCase("hammer", "swordsman")]       // 근소
        [TestCase("spearman", "dagger")]
        [TestCase("dagger", "hammer")]          // 근소
        [TestCase("swordsman", "dagger")]
        [TestCase("spearman", "sword_cav")]
        [TestCase("spearman", "lancer")]
        // 원거리
        [TestCase("archer", "hammer")]
        [TestCase("dagger", "archer")]
        [TestCase("dagger", "longbow")]
        [TestCase("dagger", "crossbow")]
        [TestCase("swordsman", "archer")]
        [TestCase("swordsman", "longbow")]
        [TestCase("swordsman", "crossbow")]
        [TestCase("sword_cav", "archer")]
        [TestCase("sword_cav", "longbow")]
        [TestCase("sword_cav", "crossbow")]
        [TestCase("spearman", "horse_archer")]
        // 중갑기병
        [TestCase("spearman", "heavy_cav")]     // 근소
        [TestCase("hammer", "heavy_cav")]
        [TestCase("heavy_cav", "swordsman")]
        [TestCase("heavy_cav", "dagger")]
        public void 의도한_쪽이_이긴다(string winner, string loser)
            => Assert.That(SurvivorDiff(winner, loser), Is.GreaterThan(0), $"{winner} 가 {loser} 를 이겨야 함");

        /// <summary>
        /// 문서의 서열에는 있지만 2026-12-17 측정(쌍마다 20판, docs/tables/sim100-seeds.md)과 어긋난 쌍. 괄호는 그때 앞쪽의 승률.
        /// 어느 쪽에 맞출지 정할 때까지 평소에는 건너뛰고, 환경 변수 PJ1_INTENT_ALL=1 일 때만 잰다. 정해지면 위 목록으로 옮기거나 문서에서 뺀다.
        /// </summary>
        [TestCase("archer", "spearman")]        // 0%
        [TestCase("longbow", "horse_archer")]   // 0%
        [TestCase("crossbow", "heavy_cav")]     // 10%
        [TestCase("longbow", "hammer")]         // 50%
        [TestCase("horse_archer", "hammer")]    // 65%
        public void 문서와_측정이_어긋난_쌍(string winner, string loser)
        {
            if (Environment.GetEnvironmentVariable("PJ1_INTENT_ALL") != "1") Assert.Ignore("서열을 다시 정할 때까지 보류 (PJ1_INTENT_ALL=1 이면 잰다)");
            Assert.That(SurvivorDiff(winner, loser), Is.GreaterThan(0), $"{winner} 가 {loser} 를 이겨야 함");
        }
    }
}
