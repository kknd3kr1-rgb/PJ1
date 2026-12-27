using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>후퇴 명령의 결과.</summary>
    public enum RetreatResult : byte
    {
        Ok,

        /// <summary>살아 있는 부대원이 없다.</summary>
        Empty,

        /// <summary>쿨타임 중 (<see cref="SquadRules.RetreatCooldownSeconds"/>).</summary>
        Cooldown,

        /// <summary>돌아갈 보급원(사령부까지 이어진 보급망)이 없다.</summary>
        NoSupply,
    }

    /// <summary>
    /// 후퇴 (사용자 결정 2026-12-23, docs/game-design.md 13-16 A): 부대가 반격하지 않고(이동 명령) 가장 가까운 보급원으로 진형째 뛰어간다.
    /// 이동 속도 ×<see cref="SquadRules.RetreatSpeed"/>, 받는 피해는 그대로 (부대 앞이 후퇴 방향이 되므로 쫓아오는 적에게는 뒤를 맞는다).
    /// 시작한 뒤 <see cref="SquadRules.RetreatLockSeconds"/> 초 동안 새 명령을 받지 않고, 부대마다 쿨타임 <see cref="SquadRules.RetreatCooldownSeconds"/> 초.
    /// 도착하면 그 자리에서 쉬며 회복(13-4)한다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>후퇴 직후 명령 잠금이 풀렸는지.</summary>
        public bool IsCommandable(Entity unit) => EntityManager.GetComponentData<UnitOrder>(unit).CommandLockTick <= TickNumber;

        /// <summary>명령을 받을 수 있는 (살아 있고 후퇴 잠금이 아닌) 유닛만. 부대로 가는 중인 병력은 뺀다 (<see cref="WithoutJoiners"/>).</summary>
        /// 직접 명령을 받는 유닛은 명령 예약 차례·집결 길에서 빠진다 (<see cref="RemoveFromQueues"/>, 차례가 스스로 다음 단계를 줄 때는 빼지 않음).
        List<Entity> Commandable(IEnumerable<Entity> units)
        {
            var list = WithoutJoiners(units.Where(u => IsAlive(u) && IsCommandable(u)).ToList());
            RemoveFromQueues(list);
            return list;
        }

        /// <summary>부대가 다시 후퇴할 수 있을 때까지 남은 시간 (초, 0 이면 지금 가능).</summary>
        public float RetreatCooldownLeft(Squad squad) => math.max(0, squad.RetreatReadyTick - TickNumber) * SimTime.TickSeconds;

        /// <summary>후퇴할 곳: 가장 가까운 보급원 중심에서 부대 쪽으로 <see cref="SquadRules.RetreatStandOff"/> m (이미 그보다 가까우면 지금 자리). 보급원이 없으면 null.</summary>
        public float2? RetreatPoint(byte team, float2 from)
        {
            var sources = SupplySourcesOf(team);
            if (sources.Count == 0) return null;
            int best = 0;
            for (int k = 1; k < sources.Count; k++)
                if (math.distancesq(from, sources[k].Position) < math.distancesq(from, sources[best].Position)) best = k;
            var src = sources[best].Position;
            float d = math.distance(from, src);
            return d <= SquadRules.RetreatStandOff ? from : src + (from - src) / d * SquadRules.RetreatStandOff;
        }

        /// <summary>부대 하나를 후퇴시킨다 (squadIndex = 0 부터, 화면의 F1 이 0).</summary>
        public RetreatResult Retreat(byte team, int squadIndex)
        {
            var roster = SquadsOf(team);
            if (roster == null || squadIndex < 0 || squadIndex >= roster.Squads.Count) return RetreatResult.Empty;
            var squad = roster.Squads[squadIndex];
            var members = WithoutJoiners(squad.Units.Where(IsAlive).ToList());
            if (members.Count == 0) return RetreatResult.Empty;
            if (TickNumber < squad.RetreatReadyTick) return RetreatResult.Cooldown;
            var center = Center(members);
            if (RetreatPoint(team, center) is not float2 point) return RetreatResult.NoSupply;

            IssueFormationMove(new[] { (IReadOnlyList<Entity>)members }, new[] { squad.Formation }, squad.Formation, point);
            var em = EntityManager;
            int lockTick = TickNumber + SquadRules.Ticks(SquadRules.RetreatLockSeconds);
            foreach (var u in members)
            {
                var order = em.GetComponentData<UnitOrder>(u);
                order.Retreating = order.Kind == OrderKind.Move;
                order.GroupSpeed = 0f;   // 각자 자기 속도로 뛴다
                order.CommandLockTick = lockTick;
                em.SetComponentData(u, order);
            }
            squad.RetreatReadyTick = TickNumber + SquadRules.Ticks(SquadRules.RetreatCooldownSeconds);
            squad.PeakCount = members.Count;   // 살아남은 인원을 새 기준으로 (AI 가 도착하자마자 또 후퇴하지 않게)
            Changed();
            return RetreatResult.Ok;
        }

        /// <summary>고른 유닛 중 통째로 골라진 부대를 모두 후퇴시킨다. 후퇴를 시작한 부대 수를 돌려준다.</summary>
        public int RetreatSelected(byte team, IEnumerable<Entity> units)
        {
            var (squads, _) = SplitBySquad(team, units);
            int n = 0;
            foreach (var s in squads)
                if (Retreat(team, s.Index) == RetreatResult.Ok) n++;
            return n;
        }
    }
}
