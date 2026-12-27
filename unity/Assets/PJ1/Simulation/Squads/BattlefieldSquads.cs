using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 부대 단위 운용 (사용자 결정 2026-12-16, docs/game-design.md 9장): 팀마다 부대 목록을 전장이 가진다.
    /// 병영·사령부에서 나온 병력(일꾼 제외)은 부대가 어디에 있든 (병영이 지정한 부대 → 프리셋 빈자리 → 프리셋 없는 부대) 자동 편입되어
    /// 그 부대까지 뛰어간다 (사용자 결정 2026-12-26, BattlefieldJoining.cs). 모든 부대가 가득 찼을 때만 미지정으로 기다렸다가, 자리가 나면 편입된다.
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

        /// <summary>부대원 위치의 평균 (부대원이 없으면 null). 합류 중인 병력은 빼고 센다 (모두 합류 중이면 모두).</summary>
        public float2? SquadCenter(Squad squad)
        {
            float2 sum = float2.zero, joiningSum = float2.zero;
            int n = 0, joining = 0;
            foreach (var u in squad.Units)
            {
                if (!IsAlive(u)) continue;
                if (IsJoining(u)) { joiningSum += PositionOf(u); joining++; continue; }
                sum += PositionOf(u);
                n++;
            }
            return n > 0 ? sum / n : joining > 0 ? joiningSum / joining : (float2?)null;
        }

        /// <summary>이 자리가 팀의 완성된 사령부 <see cref="SquadRules.HomeRadius"/> 안인지.</summary>
        public bool NearHome(byte team, float2 position)
        {
            foreach (var b in AllBuildings())
                if (b.Team == team && b.Building.Kind == BuildingKind.CommandCenter && b.Building.Complete
                    && math.distancesq(b.Position, position) <= SquadRules.HomeRadius * SquadRules.HomeRadius) return true;
            return false;
        }

        /// <summary>
        /// 새로 나온 병력을 부대에 넣는다 (일꾼·수레·공성은 넣지 않고, 정찰 병종은 정찰대로). 부대가 어디에 있든 받는다.
        /// 먼저 있던 부대원이 있으면 합류 중으로 표시하고, 다음 <see cref="UpdateJoining"/> 부터 그 부대로 뛰어간다.
        /// </summary>
        void EnlistNewUnit(Entity unit, Entity fromBuilding)
        {
            if (TypeOf(unit)?.Id == UnitCatalog.Worker.Id || IsSupplyCart(unit) || IsSiege(unit)) return;
            byte team = EntityManager.GetComponentData<Team>(unit).Value;
            if (IsScoutUnit(unit))
            {
                ScoutsOf(team).Enlist(unit);   // 정찰 병종은 부대가 아니라 정찰대로 (정찰대 편성)
                return;
            }
            var squad = SquadsOf(team).EnlistNew(unit, _ => true, fromBuilding != Entity.Null ? RallySquadOf(fromBuilding) : null);
            if (fromBuilding != Entity.Null && RallyPointOf(fromBuilding) is float2 point) SendToRally(unit, point);   // 집결 지점을 거쳐 부대로
            if (squad != null) StartJoining(unit, squad);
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
                        var order = em.GetComponentData<UnitOrder>(u);
                        if (order.Joining) continue;   // 멀리서 따로 싸우는 병력이 부대 앞을 돌리지 않게
                        alive++;
                        if (order.Kind == OrderKind.Move) { marching++; continue; }
                        var target = em.GetComponentData<UnitCombat>(u).Target;
                        if (target == Entity.Null || !em.Exists(target) || !em.HasComponent<Position>(target)) continue;
                        fighting++;
                        selfSum += PositionOf(u);
                        targetSum += em.GetComponentData<Position>(target).Value;
                    }
                    MarkSquadFighting(squad, fighting > 0, fighting > 0 ? targetSum / fighting : float2.zero);
                    if (!(squad.Front is float2 front) || fighting == 0 || marching * 2 > alive) continue;
                    var turned = SquadRules.TurnFront(front, (targetSum - selfSum) / fighting, maxTurn);
                    if (!math.all(turned == front)) SetSquadFront(squad.Units, turned);
                }
        }

        /// <summary>부대가 싸우는 중인지 부대원에게 알린다 (<see cref="SquadRules.AlertSightScale"/>). 바뀐 유닛만 쓴다.</summary>
        void MarkSquadFighting(Squad squad, bool fighting, float2 at)
        {
            var em = EntityManager;
            const float Move2 = 8f * 8f;   // 표적 격자 한 칸 넘게 옮겨졌을 때만 다시 쓴다
            foreach (var u in squad.Units)
            {
                if (!IsAlive(u)) continue;
                var s = em.GetComponentData<UnitStrategy>(u);
                if (s.SquadFighting == fighting && (!fighting || math.distancesq(s.SquadFightAt, at) <= Move2)) continue;
                s.SquadFighting = fighting;
                s.SquadFightAt = at;
                em.SetComponentData(u, s);
            }
        }

        /// <summary>죽은 부대원을 빼고, 기다리던 미지정 병력을 자리가 있는 부대에 넣고, 합류 중인 병력을 이끈다 (보급 판정과 같은 주기).</summary>
        void UpdateSquads()
        {
            foreach (var roster in _rosters.Values)
            {
                foreach (var squad in roster.Squads)
                {
                    roster.RemoveDead(squad);
                    squad.PeakCount = squad.Count == 0 ? 0 : math.max(squad.PeakCount, squad.Count);
                }
                if (roster.Squads.All(s => s.Count >= SquadRoster.MaxSquadSize)) continue;   // 받을 자리가 없으면 미지정 병력을 훑지 않는다
                foreach (var unit in roster.Unassigned.ToList())
                    if (OrderOf(unit).Kind == OrderKind.None && TargetOf(unit) == Entity.Null)   // 명령을 받았거나 싸우는 중이면 끝난 뒤에
                        EnlistNewUnit(unit, Entity.Null);
            }
            UpdateJoining();
        }
    }
}
