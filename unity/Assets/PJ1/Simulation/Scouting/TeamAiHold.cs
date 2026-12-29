using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 어려움·매우 어려움 AI 자리 지키기 (hold-ambush-plan 1-6): 원거리 위주 부대가 높은 대기 자리(산 <see cref="HoldMinElevation"/> 단계 이상)에 닿으면 지킨다.
    /// 지키는 부대에는 같은 자리로 명령을 되풀이하지 않는다 (명령을 받으면 풀리므로). 공격·본진 방어에 나설 때는 새 명령이 풀어 준다.
    /// <see cref="HoldReleaseSeconds"/> 초 넘게 치지 못하는데 맞고 있으면 푼다 (투석기·장궁병에게 맞기만 하다 전멸하지 않게).
    /// 절벽 대지 뒷길 길목의 창병 지키기는 그 지도가 들어온 뒤에 한다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>지키기를 켜는 높이 (산 단계).</summary>
        public const int HoldMinElevation = 2;

        /// <summary>지키는 부대가 이만큼(초) 치지 못하고 그동안 맞고 있으면 지키기를 푼다.</summary>
        public const float HoldReleaseSeconds = 10f;

        /// <summary>지키기를 켠 부대 수, 맞기만 해서 푼 부대 수 (측정용, 저장하지 않음).</summary>
        public int HoldsSet { get; private set; }
        public int HoldsReleased { get; private set; }

        /// <summary>
        /// 높은 대기 자리에 닿은 부대: 원거리 위주이고 산 2단계 이상이면 지키기를 켠다. 이미 지키는 중이면 그대로 둔다.
        /// 지키는 중이거나 지금 켰으면 true (부른 쪽은 이 부대에 새 명령을 내리지 않는다).
        /// </summary>
        bool HoldHere(List<UnitView> group, float2 center)
        {
            if (!HardLike || group.Count == 0) return false;
            bool all = true;
            int ranged = 0;
            foreach (var u in group)
            {
                all &= u.Order.Hold;
                if (Formation.RoleOf(u.Stats, u.Core.TypeId) == FormationRole.Ranged) ranged++;
            }
            if (all) return true;
            if (ranged * 2 < group.Count || _world.Terrain.InfoAt(center).Elevation < HoldMinElevation) return false;
            var ids = new List<Entity>(group.Count);
            foreach (var u in group) ids.Add(u.Entity);
            _world.HoldPosition(ids);
            HoldsSet++;
            return true;
        }

        /// <summary>부대마다: 지키는 병력이 모두 <see cref="HoldReleaseSeconds"/> 초 넘게 치지 못했는데 지금 맞고 있으면 정지로 지키기를 푼다.</summary>
        void ReleaseBeatenHolds(IReadOnlyList<UnitView> units)
        {
            if (!HardLike) return;
            var bySquad = new Dictionary<int, (bool Attacked, bool Hit, List<Entity> Ids)>();
            var roster = _world.SquadsOf(Team);
            foreach (var u in units)
            {
                if (u.Team != Team || !u.Order.Hold || !(roster.SquadOf(u.Entity) is int s)) continue;
                if (!bySquad.TryGetValue(s, out var e)) e = (false, false, new List<Entity>());
                e.Attacked |= u.Combat.TimeSinceAttack < HoldReleaseSeconds;
                e.Hit |= u.Combat.TimeSinceHit < 1f;
                e.Ids.Add(u.Entity);
                bySquad[s] = e;
            }
            foreach (var kv in bySquad)
            {
                if (kv.Value.Attacked || !kv.Value.Hit) continue;
                _world.Stop(kv.Value.Ids);
                HoldsReleased++;
            }
        }
    }
}
