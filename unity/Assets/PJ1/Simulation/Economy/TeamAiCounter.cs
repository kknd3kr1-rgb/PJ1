using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Entities;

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
    /// 아는 적 = 지금 보이는 적 + <see cref="EnemyMemorySeconds"/> 초 안에 본 적 (2026-12-28 기획 결정: 보이는 적만 세면 본대가 싸우지 않는 동안
    /// 상성이 꺼져 훈련의 15% 에만 쓰였다, 테스트2 10판). 본 적의 병종 기억(<see cref="_enemyMemory"/>)은 저장한다 (저장 형식 14).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>상성으로 고른 병종을 훈련 맡긴 수 (측정 칸용).</summary>
        public int CounterTrains { get; private set; }

        /// <summary>상성 칸에 놓인 전투 병력 훈련 수 (<see cref="CounterTrains"/> 의 분모, 측정 칸용). 정찰병·차례 칸 훈련은 빼고 센다.</summary>
        public int CounterSlots { get; private set; }

        /// <summary>그 가운데 돌·나무가 모자라 상성 병종을 못 뽑고 넘어간 칸 수 (측정 칸용, <see cref="CounterSlots"/> 에 들어 있다).</summary>
        public int CounterSkips { get; private set; }

        /// <summary>본 적을 병종 상성에 넣어 두는 시간 (초). 목격 기록(<see cref="EnemySightings.MaxAge"/>)과 같다.</summary>
        public const float EnemyMemorySeconds = EnemySightings.MaxAge;

        readonly Dictionary<int, (UnitStats Stats, int Count)> _knownEnemyMix = new Dictionary<int, (UnitStats, int)>();

        /// <summary>
        /// 본 적 전투 유닛 → (병종 번호, 마지막으로 본 때, 그 자리). 어려움 이상만 채운다. 목격 기록과 같은 규칙으로 잊는다:
        /// 180초 넘게 못 봤거나, 마지막 자리가 지금 보이는데 그 적이 안 보일 때 (죽었는지는 그 자리를 다시 봐야 안다, 기획 2026-12-28 "AI 는 시야를 속이지 않는다").
        /// </summary>
        readonly Dictionary<Entity, (int TypeId, float SeenAt, float2 At)> _enemyMemory = new Dictionary<Entity, (int, float, float2)>();

        /// <summary>지난 경제 판단에서 센 아는 적 전투 병력 수 (보이는 적 + 기억, 확인용).</summary>
        public int KnownEnemyCount { get { int n = 0; foreach (var v in _knownEnemyMix.Values) n += v.Count; return n; } }

        /// <summary>AI 가 채우는 생산 대기열 칸 수: 모든 난이도가 플레이어와 같은 <see cref="EconomyRules.MaxQueue"/> (사용자 결정 2027-01-01 "AI랑 사용자도 대기열 7로").</summary>
        static int QueueDepth => EconomyRules.MaxQueue;

        /// <summary>AI 가 정찰병·연구·공성 병기를 넣는 건물 대기열 상한: 이보다 적게 차 있으면 시작 (기획 결정 2027-01-01).</summary>
        public const int SideQueueBelow = 2;

        /// <summary>지금 보이는 적 하나를 기억한다 (경제 판단의 적 훑기에서).</summary>
        void NoteKnownEnemy(in UnitView u)
        {
            if (!HardLike || u.Core.TypeId < 0 || u.Core.TypeId >= UnitCatalog.All.Count) return;   // 공성 병기는 병종 상성에 없다
            _enemyMemory[u.Entity] = (u.Core.TypeId, Now, u.Position);
        }

        /// <summary>기억에서 아는 적 구성을 센다 (경제 판단의 적 훑기 바로 뒤). <see cref="EnemyMemorySeconds"/> 초 넘게 못 봤거나, 마지막 자리가 보이는데 이번에 못 본 적은 지운다.</summary>
        void CountKnownEnemies()
        {
            _knownEnemyMix.Clear();
            if (_enemyMemory.Count == 0) return;
            float now = Now;
            List<Entity> gone = null;
            foreach (var kv in _enemyMemory)
            {
                bool seenNow = kv.Value.SeenAt == now;
                if (now - kv.Value.SeenAt > EnemyMemorySeconds || (!seenNow && !_world.IsAlive(kv.Key) && (Vision == null || Vision.IsVisible(kv.Value.At)))) { (gone ??= new List<Entity>()).Add(kv.Key); continue; }
                int id = kv.Value.TypeId;
                _knownEnemyMix.TryGetValue(id, out var e);
                _knownEnemyMix[id] = (UnitCatalog.All[id].Stats, e.Count + 1);
            }
            if (gone != null) foreach (var key in gone) _enemyMemory.Remove(key);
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
