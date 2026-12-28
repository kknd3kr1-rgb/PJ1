using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 어려움 상성 생산 (사용자 결정 2026-12-27 "1안", docs/game-design.md 13-5, 반칙 없음).
    /// 판단 때 아는 적(지금 보이는 적 전투 병력)의 병종 구성을 세고, 훈련 두 번에 한 번은 그 구성에 가장 센 병종을 고른다
    /// (나머지 한 번은 지금 차례: 한 병종만 쌓여 앞줄·뒷줄이 무너지지 않게). 아는 적이 없으면 지금 차례 그대로.
    /// 고를 수 있는 병종은 그 건물의 훈련 차례에 있는 것뿐이다. 생산 대기열은 두 칸까지 채운다 (보통·쉬움은 한 칸).
    /// 점수는 상성 배율만 본다: 피해 종류×방어구, 병종 보너스(<see cref="UnitStats.ClassBonusAgainst"/>), 방어구 보너스
    /// (<see cref="UnitStats.ArmorBonusAgainst"/>), 원거리 방어. 기본 피해·체력·값은 병종 값 정하기(같은 비용 측정)에서 이미 맞췄으므로 넣지 않는다
    /// (넣으면 사거리를 못 보는 탓에 궁병이 늘 꼴찌가 된다).
    /// 따로 기억하는 것이 없다 (구성은 판단마다 새로 센다): 저장 형식 그대로.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>어려움 이상이 채우는 생산 대기열 칸 수.</summary>
        public const int HardQueueDepth = 2;

        /// <summary>상성으로 고른 병종을 훈련 맡긴 수 (측정 칸용).</summary>
        public int CounterTrains { get; private set; }

        readonly Dictionary<int, (UnitStats Stats, int Count)> _knownEnemyMix = new Dictionary<int, (UnitStats, int)>();

        int QueueDepth => HardLike ? HardQueueDepth : 1;

        void NoteKnownEnemy(in UnitView u)
        {
            _knownEnemyMix.TryGetValue(u.Core.TypeId, out var e);
            _knownEnemyMix[u.Core.TypeId] = (u.Stats, e.Count + 1);
        }

        /// <summary>order 안에서 아는 적 구성에 가장 센 병종. 아는 적이 없으면 null. 같은 점수면 차례 앞쪽.</summary>
        UnitType CounterPick(UnitType[] order)
        {
            if (_knownEnemyMix.Count == 0) return null;
            var keys = new List<int>(_knownEnemyMix.Keys);
            keys.Sort();   // 결과가 늘 같게
            var enemies = new List<(UnitStats Stats, int Count)>(keys.Count);
            foreach (int key in keys) enemies.Add(_knownEnemyMix[key]);
            UnitType best = null;
            float bestScore = float.MinValue;
            foreach (var type in order)
            {
                float score = CounterScore(type.Stats, enemies);
                if (score > bestScore + 1e-4f) { bestScore = score; best = type; }
            }
            return best;
        }

        /// <summary>병종 mine 이 적 구성 enemies 와 싸울 때의 상성 점수 (클수록 좋음): Σ 적 수 × ln(내가 주는 배율 ÷ 받는 배율).</summary>
        public static float CounterScore(in UnitStats mine, IReadOnlyList<(UnitStats Stats, int Count)> enemies)
        {
            float score = 0f;
            foreach (var (enemy, count) in enemies)
                score += count * math.log(math.max(1e-6f, MatchupMultiplier(mine, enemy)) / math.max(1e-6f, MatchupMultiplier(enemy, mine)));
            return score;
        }

        /// <summary>attacker 가 defender 에게 주는 피해 배율 (상성만: 피해 종류×방어구 · 병종 보너스 · 방어구 보너스 · 원거리 방어).</summary>
        public static float MatchupMultiplier(in UnitStats attacker, in UnitStats defender)
        {
            float m = CombatRules.ArmorMultiplier(attacker.DamageType, defender.Armor)
                      * attacker.ClassBonusAgainst(defender.Class) * attacker.ArmorBonusAgainst(defender.Armor);
            if (attacker.IsRanged) m *= defender.RangedDefense;
            return m;
        }
    }
}
