using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>AI 후퇴 (13-16): 싸우다 인원이 30% 아래로 준 부대를 보급원으로 물리고, 잠시 쉬게 한다.</summary>
    public sealed partial class TeamAi
    {
        /// <summary>후퇴를 쓸지 (쉬움 난이도는 끔, 13-5·13-16).</summary>
        public bool AllowRetreat { get; set; } = true;

        public int RetreatsIssued { get; private set; }

        void RetreatBrokenSquads()
        {
            if (!AllowRetreat) { _regrouping.Clear(); return; }
            foreach (var squad in _world.SquadsOf(Team).Squads)
            {
                if (RegroupRetreat)   // 물러나 회복하기 (TeamAiRegroup.cs, 기본 끔)
                {
                    if (squad.Count <= 0 || IsRegrouping(squad) || !IsFighting(squad)) continue;
                    if (!(_world.SquadCenter(squad) is float2 c) || InSupply(c) || !RegroupShouldRetreat(squad, c)) continue;
                    if (_world.Retreat(Team, squad.Index) == RetreatResult.Ok) { RetreatsIssued++; StartRegroup(squad.Index); }
                    continue;
                }
                if (!SquadRules.AiShouldRetreat(squad.Count, squad.PeakCount) || !IsFighting(squad)) continue;
                if (!(_world.SquadCenter(squad) is float2 center) || InSupply(center)) continue;   // 보급원 앞에서는 끝까지 지킨다
                if (_world.Retreat(Team, squad.Index) == RetreatResult.Ok) RetreatsIssued++;
            }
            UpdateRegroup();
        }

        bool IsFighting(Squad squad)
        {
            foreach (var u in squad.Units)
                if (_world.IsAlive(u) && _world.TargetOf(u) != Entity.Null) return true;
            return false;
        }

        bool InSupply(float2 position)
        {
            foreach (var (source, radius) in _world.SupplySourcesOf(Team))
                if (math.distancesq(source, position) <= radius * radius) return true;
            return false;
        }

        /// <summary>후퇴한 지 얼마 안 되어 쉬는 부대이거나, 물러나 다음 부대를 기다리는 부대인지 (공격·주둔 명령에서 뺀다).</summary>
        bool IsResting(Squad squad) => IsRestingAfterRetreat(squad) || IsRegrouping(squad);

        bool IsRestingAfterRetreat(Squad squad)
            => AllowRetreat && squad.RetreatReadyTick > 0
               && _world.TickNumber < squad.RetreatReadyTick + SquadRules.Ticks(SquadRules.AiRetreatRestSeconds - SquadRules.RetreatCooldownSeconds);
    }
}
