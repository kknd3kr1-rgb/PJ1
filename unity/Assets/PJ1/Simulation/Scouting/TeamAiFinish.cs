using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 마무리 공격 (2026-12-27 기획 요청 "센 AI 가 약한 적을 이기고도 마무리하지 못하는 까닭", 조사 unity/Logs/drafts-coding-ai-ffa/README.md).
    /// 전에는 아는 적 유닛(지금 보이는 것 + 3분 안에 본 기록)이 하나라도 있으면 그 무리만 노리고, 본 적 있는 적 건물은
    /// 적 유닛도 정찰대도 모를 때만 노렸다. 그래서 이긴 쪽 본대가 들판의 적 무리·요충지 수비대만 쫓다가 사령부에는 가지 않아
    /// 60분 판이 사령부 체력 그대로 끝나지 않았다.
    /// 이제 첫 공격 뒤 우리 전투 병력이 아는 적 전투 병력(모든 적 팀 합)의 <see cref="FinishRatio"/> 배 이상이면 본 적 있는 적 건물을
    /// 목표로 삼는다 (공격 이동이라 가는 길의 적과는 싸운다). 쉬움은 하지 않는다. 본진 방어·주둔은 그대로.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>시험용: false 면 전처럼 건물은 아는 적이 없을 때만 노린다. 게임에서는 늘 true.</summary>
        public static bool FinishOnBuildings = true;

        /// <summary>마무리 공격 기준: 우리 전투 병력 ≥ 아는 적 전투 병력 × 이 값.</summary>
        public const float FinishRatio = 2f;

        /// <summary>마무리 공격으로 건물을 노린 판단 수 (측정용, 저장하지 않는다).</summary>
        public int FinishTargets { get; private set; }

        /// <summary>마무리 공격 때인지: 경제 AI, 쉬움 아님, 첫 공격 뒤, 아는 적 건물이 있고 병력이 넉넉할 때.</summary>
        bool Finishing(int army, IReadOnlyList<UnitView> units)
        {
            if (!FinishOnBuildings || Economy == null || !HasAttacked || _difficulty == AiDifficulty.Easy || _knownBuildings.Count == 0) return false;
            return army >= KnownEnemyArmy(units) * FinishRatio;
        }

        /// <summary>아는 적 전투 병력 (모든 적 팀 합): 지금 보이는 것 + 지금은 안 보이는 3분 안 기록.</summary>
        int KnownEnemyArmy(IReadOnlyList<UnitView> units)
        {
            int known = 0;
            foreach (var u in units)
                if (u.Team != Team && !u.Stats.IsScout && !IsWorker(u) && Knows(u)) known++;
            if (Sightings is EnemySightings sightings)
                foreach (var s in sightings.All)
                    if (sightings.IsStale(s)) known += s.Count;
            return known;
        }

        // ── 주둔 풀기 (기획 안 (나) 2026-12-27, 기본 끔: 테스트2 측정 뒤 켤지 정함) ──

        /// <summary>
        /// 켜면: 첫 공격 뒤·쉬움 아님·우리 전투 병력 ≥ 아는 적 × <see cref="FinishRatio"/> 이면 요충지·전선 저장소 수비대를 절반으로 줄여
        /// 남는 병력을 본대에 합친다. 아는 적 × <see cref="HardAttackRatio"/>(1.3) 아래로 떨어지면 다시 다 채운다 (그 사이는 앞의 상태 그대로).
        /// 산성·파수·본진 방어는 그대로.
        /// </summary>
        public static bool ReleaseGarrisonsWhenWinning = false;

        /// <summary>
        /// 지금 수비대를 절반으로 줄인 때인지. 저장하지 않는다 (SaveLoadTests AiNotSaved) — 불러오면 다음 판단에서 다시 정한다.
        /// 끈 동안(기본)에는 늘 false. 켜기로 정하면 저장 형식에 넣는다.
        /// </summary>
        bool _garrisonsReleased;

        /// <summary>주둔 풀기로 수비대를 줄인 판단 수 (측정용, 저장하지 않는다).</summary>
        public int GarrisonReleases { get; private set; }

        void UpdateGarrisonRelease(int army, IReadOnlyList<UnitView> units)
        {
            if (!ReleaseGarrisonsWhenWinning || Economy == null || !HasAttacked || _difficulty == AiDifficulty.Easy)
            {
                _garrisonsReleased = false;
                return;
            }
            _garrisonsReleased = ReleaseState(_garrisonsReleased, army, KnownEnemyArmy(units));
            if (_garrisonsReleased) GarrisonReleases++;
        }

        /// <summary>주둔 풀기 상태: 아는 적의 2배 이상이면 풂, 1.3배 아래면 다시 채움, 그 사이는 앞 상태 그대로.</summary>
        public static bool ReleaseState(bool released, int army, int knownEnemy)
        {
            if (army >= knownEnemy * FinishRatio) return true;
            if (army < knownEnemy * HardAttackRatio) return false;
            return released;
        }

        /// <summary>요충지 한 곳에 둘 수비대 수 (주둔 풀기 때 절반).</summary>
        int GarrisonSizeNow => _garrisonsReleased ? GarrisonSize / 2 : GarrisonSize;

        /// <summary>전선 저장소 한 곳에 둘 수비대 수 (주둔 풀기 때 절반).</summary>
        int FrontGuardSizeNow => _garrisonsReleased ? FrontGuardSize / 2 : FrontGuardSize;
    }
}
