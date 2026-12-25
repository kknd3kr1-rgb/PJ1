using System;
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

        /// <summary>새로 나온 병력을 부대에 넣고 그 부대로 뛰어가게 한다 (일꾼은 넣지 않는다). 넣은 부대, 없으면 null.
        /// atHome 을 주면 유닛이 집 근처인지는 부른 쪽이 이미 본 것이고, 부대가 집 근처인지도 그 답을 쓴다.</summary>
        Squad EnlistNewUnit(Entity unit, Entity fromBuilding, Func<Squad, bool> atHome = null)
        {
            if (TypeOf(unit)?.Id == UnitCatalog.Worker.Id || IsSupplyCart(unit) || IsSiege(unit)) return null;
            byte team = EntityManager.GetComponentData<Team>(unit).Value;
            if (IsScoutUnit(unit))
            {
                ScoutsOf(team).Enlist(unit);   // 정찰 병종은 부대가 아니라 정찰대로 (정찰대 편성)
                return null;
            }
            var roster = SquadsOf(team);
            if (atHome == null && !NearHome(team, PositionOf(unit))) return null;
            var squad = roster.EnlistNew(unit, atHome ?? (s => SquadAtHome(team, s)), fromBuilding != Entity.Null ? RallySquadOf(fromBuilding) : null);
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

        /// <summary>
        /// 부대 숙련 (사용자 결정 2026-12-22, docs/game-design.md 13-6 A): 이번 틱에 죽은 유닛마다 죽인 유닛(마지막 타격, 화살은 쏜 유닛)의 부대 처치 수를 1 늘리고,
        /// 단계가 오르면 부대원 모두에게 적는다. 죽인 유닛이 이미 죽었거나 부대 밖이면 세지 않는다. 죽은 수만큼만 돈다.
        /// </summary>
        void UpdateVeterancy()
        {
            if (_deadThisTick.Length == 0 || _rosters.Count == 0) return;
            var em = EntityManager;
            foreach (var d in _deadThisTick)
            {
                var killer = d.Killer;
                if (killer == Entity.Null || !IsAlive(killer)) continue;
                byte team = em.GetComponentData<Team>(killer).Value;
                if (team == d.Team || !_rosters.TryGetValue(team, out var roster) || !(roster.SquadOf(killer) is int k)) continue;
                var squad = roster.Squads[k];
                squad.Kills++;
                int level = SquadRules.VeterancyLevel(squad.Kills, squad.Count, squad.Veterancy);
                if (level == squad.Veterancy) continue;
                squad.Veterancy = level;
                foreach (var u in squad.Units)
                {
                    if (!IsAlive(u)) continue;
                    var s = em.GetComponentData<UnitStrategy>(u);
                    s.Veterancy = (byte)level;
                    em.SetComponentData(u, s);
                }
            }
        }

        /// <summary>부대 앞 돌리기 주기 (틱, 0.5초).</summary>
        public const int FrontTurnIntervalTicks = 30;

        /// <summary>
        /// 교전 중 부대 앞 돌리기 (사용자 지시 2026-12-22, 진형별 전투 효과의 앞·옆·뒤 판정을 실제 싸우는 방향에 맞춘다):
        /// 부대원 중 공격 대상이 있는 유닛들의 (대상 위치 평균 − 자기 위치 평균) 쪽으로 부대 앞을 <see cref="SquadRules.FrontTurnDegreesPerSecond"/> 씩 돌린다.
        /// 부대원 절반 넘게 이동 명령(행군) 중이면 돌리지 않는다 (앞 = 가는 방향). 부대원 수만큼만 훑는다.
        /// </summary>
        void UpdateSquadFronts()
        {
            var em = EntityManager;
            float maxTurn = math.radians(SquadRules.FrontTurnDegreesPerSecond) * SimTime.TickSeconds * FrontTurnIntervalTicks;
            foreach (var roster in _rosters.Values)
                foreach (var squad in roster.Squads)
                {
                    int alive = 0, marching = 0, fighting = 0;
                    float2 selfSum = float2.zero, targetSum = float2.zero;
                    foreach (var u in squad.Units)
                    {
                        if (!IsAlive(u)) continue;
                        alive++;
                        if (em.GetComponentData<UnitOrder>(u).Kind == OrderKind.Move) { marching++; continue; }
                        var target = em.GetComponentData<UnitCombat>(u).Target;
                        if (target == Entity.Null || !em.Exists(target) || !em.HasComponent<Position>(target)) continue;
                        fighting++;
                        selfSum += PositionOf(u);
                        targetSum += em.GetComponentData<Position>(target).Value;
                    }
                    MarkSquadFighting(squad, fighting > 0);
                    if (!(squad.Front is float2 front) || fighting == 0 || marching * 2 > alive) continue;
                    var turned = SquadRules.TurnFront(front, (targetSum - selfSum) / fighting, maxTurn);
                    if (!math.all(turned == front)) SetSquadFront(squad.Units, turned);
                }
        }

        /// <summary>부대가 싸우는 중인지 부대원에게 알린다 (<see cref="SquadRules.AlertSightScale"/>). 바뀐 유닛만 쓴다.</summary>
        void MarkSquadFighting(Squad squad, bool fighting)
        {
            var em = EntityManager;
            foreach (var u in squad.Units)
            {
                if (!IsAlive(u)) continue;
                var s = em.GetComponentData<UnitStrategy>(u);
                if (s.SquadFighting == fighting) continue;
                s.SquadFighting = fighting;
                em.SetComponentData(u, s);
            }
        }

        /// <summary>죽은 부대원을 빼고, 사령부 근처 미지정 병력을 사령부 근처 부대에 넣는다 (보급 판정과 같은 주기).</summary>
        void UpdateSquads()
        {
            foreach (var kv in _rosters)
            {
                var roster = kv.Value;
                foreach (var squad in roster.Squads)
                {
                    roster.RemoveDead(squad);
                    squad.PeakCount = squad.Count == 0 ? 0 : math.max(squad.PeakCount, squad.Count);
                }
                if (roster.Squads.All(s => s.Count >= SquadRoster.MaxSquadSize)) continue;   // 받을 자리가 없으면 미지정 병력을 훑지 않는다
                // 사령부 자리와 "부대가 집 근처인지" 는 한 번만 계산한다. 유닛마다 다시 계산하면 (미지정 × 부대 9개 × 부대원 200명)
                // 4팀×2,000기 전투에서 한 틱이 수백 ms 까지 튄다 (느린 틱 측정 2026-12-24)
                var homes = AllBuildings().Where(b => b.Team == kv.Key && b.Building.Kind == BuildingKind.CommandCenter && b.Building.Complete)
                    .Select(b => b.Position).ToList();
                if (homes.Count == 0) continue;
                bool InHome(float2 at)
                {
                    foreach (var h in homes)
                        if (math.distancesq(h, at) <= SquadRules.HomeRadius * SquadRules.HomeRadius) return true;
                    return false;
                }
                var known = new Dictionary<Squad, bool>();
                bool AtHome(Squad s)
                {
                    if (!known.TryGetValue(s, out bool at))
                        known[s] = at = s.Count == 0 || (SquadCenter(s) is float2 c && InHome(c));
                    return at;
                }
                foreach (var unit in roster.Unassigned.ToList())
                {
                    if (TypeOf(unit)?.Id == UnitCatalog.Worker.Id || !InHome(PositionOf(unit))) continue;
                    var joined = EnlistNewUnit(unit, Entity.Null, AtHome);
                    if (joined != null) known.Remove(joined);   // 부대원이 늘어 중심이 바뀌었으니 다음에 다시 계산
                }
            }
        }
    }
}
