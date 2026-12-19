using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 부대 단위 운용 (사용자 결정 2026-12-16, docs/game-design.md 9장): 팀마다 부대 목록을 전장이 가진다.
    /// 병영·사령부에서 나온 병력(일꾼 제외)은 사령부 근처 부대(병영이 지정한 부대 → 프리셋 빈자리 → 프리셋 없는 부대)로 자동 편입되어
    /// 그 부대까지 뛰어간다. 받을 부대가 없으면 미지정으로 사령부 근처에서 기다렸다가, 부대가 돌아오면 편입된다.
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, SquadRoster> _rosters = new Dictionary<byte, SquadRoster>();
        readonly Dictionary<Entity, int> _rallySquads = new Dictionary<Entity, int>();

        /// <summary>팀의 부대 목록 (처음 부르면 만든다).</summary>
        public SquadRoster SquadsOf(byte team)
        {
            if (!_rosters.TryGetValue(team, out var roster)) _rosters[team] = roster = new SquadRoster(this, team);
            return roster;
        }

        /// <summary>병영이 새 병력을 보낼 부대 (null 이면 지정 없음).</summary>
        public void SetRallySquad(Entity building, int? squad)
        {
            if (squad is int s) _rallySquads[building] = s;
            else _rallySquads.Remove(building);
        }

        public int? RallySquadOf(Entity building) => _rallySquads.TryGetValue(building, out var s) ? s : (int?)null;

        /// <summary>부대원 위치의 평균 (부대원이 없으면 null).</summary>
        public float2? SquadCenter(Squad squad)
        {
            var sum = float2.zero;
            int n = 0;
            foreach (var u in squad.Units)
            {
                if (!IsAlive(u)) continue;
                sum += PositionOf(u);
                n++;
            }
            return n > 0 ? sum / n : (float2?)null;
        }

        /// <summary>이 자리가 팀의 완성된 사령부 <see cref="SquadRules.HomeRadius"/> 안인지.</summary>
        public bool NearHome(byte team, float2 position)
        {
            foreach (var b in AllBuildings())
                if (b.Team == team && b.Building.Kind == BuildingKind.CommandCenter && b.Building.Complete
                    && math.distancesq(b.Position, position) <= SquadRules.HomeRadius * SquadRules.HomeRadius) return true;
            return false;
        }

        /// <summary>편입을 받을 수 있는 부대: 비어 있거나 부대원 평균 위치가 사령부 근처.</summary>
        bool SquadAtHome(byte team, Squad squad) => squad.Count == 0 || (SquadCenter(squad) is float2 c && NearHome(team, c));

        /// <summary>새로 나온 병력을 부대에 넣고 그 부대로 뛰어가게 한다 (일꾼은 넣지 않는다). 넣은 부대, 없으면 null.</summary>
        Squad EnlistNewUnit(Entity unit, Entity fromBuilding)
        {
            if (TypeOf(unit)?.Id == UnitCatalog.Worker.Id) return null;
            byte team = EntityManager.GetComponentData<Team>(unit).Value;
            if (IsScoutUnit(unit))
            {
                ScoutsOf(team).Enlist(unit);   // 정찰 병종은 부대가 아니라 정찰대로 (정찰대 편성)
                return null;
            }
            var roster = SquadsOf(team);
            if (!NearHome(team, PositionOf(unit))) return null;
            var squad = roster.EnlistNew(unit, s => SquadAtHome(team, s), fromBuilding != Entity.Null ? RallySquadOf(fromBuilding) : null);
            if (squad == null) return null;
            // 다른 부대원이 있으면 그 평균 자리로 뛰어간다
            var sum = float2.zero;
            int n = 0;
            foreach (var u in squad.Units)
                if (u != unit && IsAlive(u))
                {
                    sum += PositionOf(u);
                    n++;
                }
            if (n > 0) IssueMove(new[] { unit }, sum / n);
            return squad;
        }

        /// <summary>죽은 부대원을 빼고, 사령부 근처 미지정 병력을 사령부 근처 부대에 넣는다 (보급 판정과 같은 주기).</summary>
        void UpdateSquads()
        {
            foreach (var kv in _rosters)
            {
                var roster = kv.Value;
                foreach (var squad in roster.Squads) roster.RemoveDead(squad);
                if (roster.Squads.All(s => s.Count >= SquadRoster.MaxSquadSize)) continue;   // 받을 자리가 없으면 미지정 병력을 훑지 않는다
                foreach (var unit in roster.Unassigned.ToList())
                    if (TypeOf(unit)?.Id != UnitCatalog.Worker.Id && NearHome(kv.Key, PositionOf(unit))) EnlistNewUnit(unit, Entity.Null);
            }
        }
    }
}
