using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 부대 물러나 회복하기 (2026-12-27 기획 결정, TODO "AI 부대 물러나 회복하기", 기본 끔: 테스트2 측정 뒤 켤지 정함).
    /// 켜면 보통·어려움·매우 어려움 AI 의 후퇴(13-16) 조건이 바뀐다:
    /// · 싸우는 부대가 가장 많던 때의 <see cref="RegroupFraction"/>(40%) 아래로 줄고, 부대 둘레 <see cref="RegroupEnemyRadius"/> m 안의 아는 적이 남은 부대원보다 많으면
    ///   플레이어와 같은 후퇴 명령(<see cref="Battlefield.Retreat"/>)으로 가장 가까운 보급원으로 물러난다 (보급원 앞이면 끝까지 지킨다, 전과 같음).
    /// · 물러난 부대는 쉬며 회복한다 (보급 안 회복 13-4, 플레이어와 같은 규칙. 보너스 없음).
    ///   쉬는 시간(<see cref="SquadRules.AiRetreatRestSeconds"/>)이 지난 뒤에도 다음 집결 부대가 나갈 때까지 기다렸다가 함께 나간다
    ///   (부대는 따로, 같은 판단에서 공격 명령을 받는다). <see cref="RegroupMaxWait"/> 초 넘게 기다리면 혼자 나간다.
    /// 쉬움은 후퇴를 쓰지 않아 그대로. 끄면 전과 같다 (30% 아래면 후퇴, 쉰 뒤 바로 다시 싸움).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>시험·측정용 켜기 (기본 끔). 끄면 전과 똑같다.</summary>
        public static bool RegroupRetreat = false;

        /// <summary>물러날 때: 가장 많던 때의 이 비율 아래.</summary>
        public const float RegroupFraction = 0.4f;

        /// <summary>둘레 적을 세는 반경 (m).</summary>
        public const float RegroupEnemyRadius = 30f;

        /// <summary>쉰 뒤 다음 집결 부대를 기다리는 최대 시간 (초).</summary>
        public const float RegroupMaxWait = 120f;

        /// <summary>
        /// 물러나 기다리는 부대: 부대 번호 → (후퇴한 때까지 내보낸 집결 부대 수, 쉬기가 끝난 시각, 없으면 -1).
        /// 저장하지 않는다 (SaveLoadTests AiNotSaved) — 끈 동안(기본)에는 늘 비어 있다. 켜기로 정하면 저장 형식에 넣는다.
        /// </summary>
        readonly Dictionary<int, (int RallySent, float RestedAt)> _regrouping = new Dictionary<int, (int, float)>();

        /// <summary>물러나 회복하기로 후퇴한 수, 다음 부대와 함께 다시 나간 수, 기다리다 혼자 나간 수 (측정용, 저장 안 함).</summary>
        public int RegroupRetreats { get; private set; }
        public int RegroupJoined { get; private set; }
        public int RegroupAlone { get; private set; }

        /// <summary>켰을 때의 후퇴 조건: 40% 아래 + 둘레의 아는 적이 남은 부대원보다 많음.</summary>
        bool RegroupShouldRetreat(Squad squad, float2 center)
        {
            int count = squad.Count;
            if (count <= 0 || squad.PeakCount < SquadRules.AiRetreatMinPeak || count >= squad.PeakCount * RegroupFraction - 1e-3f) return false;
            return EnemiesNear(center, RegroupEnemyRadius, count + 1) > count;
        }

        /// <summary>둘레 radius m 안의 아는 적 전투 병력 수 (limit 에 닿으면 그만 센다).</summary>
        int EnemiesNear(float2 center, float radius, int limit)
        {
            int n = 0;
            float r2 = radius * radius;
            foreach (var u in _world.UnitsThisTick())
            {
                if (u.Team == Team || u.Stats.IsScout || IsWorker(u) || !Knows(u) || math.distancesq(u.Position, center) > r2) continue;
                if (++n >= limit) break;
            }
            return n;
        }

        void StartRegroup(int squad)
        {
            _regrouping[squad] = (RallySquadsSent, -1f);
            RegroupRetreats++;
        }

        /// <summary>
        /// 기다리는 부대를 풀지 정한다 (판단마다 후퇴 판단 뒤): 부대가 비었으면 지우고, 쉬기가 끝났으면 그 시각을 적고,
        /// 그 뒤 집결 부대가 새로 나갔거나(함께) <see cref="RegroupMaxWait"/> 초가 지났으면(혼자) 푼다.
        /// </summary>
        void UpdateRegroup()
        {
            if (_regrouping.Count == 0) return;
            var roster = _world.SquadsOf(Team);
            foreach (int s in new List<int>(_regrouping.Keys))
            {
                var squad = roster.Squads[s];
                var (sent, restedAt) = _regrouping[s];
                if (squad.Count == 0) { _regrouping.Remove(s); continue; }
                if (IsRestingAfterRetreat(squad)) continue;
                if (restedAt < 0f) _regrouping[s] = (sent, restedAt = Now);
                if (RallySquadsSent > sent) { _regrouping.Remove(s); RegroupJoined++; }
                else if (Now - restedAt >= RegroupMaxWait) { _regrouping.Remove(s); RegroupAlone++; }
            }
        }

        /// <summary>물러나 기다리는 중인지 (공격·주둔 명령에서 뺀다).</summary>
        bool IsRegrouping(Squad squad) => _regrouping.ContainsKey(squad.Index);
    }
}
