using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 의 공성 병기 (docs/game-design.md 13-11, 수치는 임시값): 적 건물을 알고 본대가 공격할 만큼 모였을 때 병영에서
    /// <see cref="MaxAiSiege"/> 대까지 만들고 (충차 먼저, 번갈아), 본대가 공격할 때 나가 있는 부대를 호위로 따라 적 건물로 보낸다 (<see cref="SendSiege"/>). 쉬움은 쓰지 않는다.
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int MaxAiSiege = 3;

        bool UsesSiege => _difficulty != AiDifficulty.Easy;

        /// <summary>노는 병영 하나에서 공성 병기를 만든다. 건물·병력 몫(woodKept·stoneKept·식량 여유)은 남긴다.</summary>
        void TrySiege(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float woodKept, float stoneKept)
        {
            if (!UsesSiege || _knownBuildings.Count == 0) return;
            var units = _world.UnitsThisTick();   // 우리 병력 수만 센다
            if (units.Count(u => u.Team == Team && !u.Stats.IsScout && !IsWorker(u)) < ArmyToAttack || _world.SiegeCount(Team) >= MaxAiSiege) return;
            int rams = _world.SiegeUnitsOf(Team).Count(u => _world.SiegeOf(u) == SiegeKind.Ram);
            var kind = rams * 2 > _world.SiegeCount(Team) ? SiegeKind.Catapult : SiegeKind.Ram;
            var price = SiegeRules.PriceOf(kind);
            if (!economy.CanAfford(price) || economy.Food - price.Food < ArmyFoodReserve
                || economy.Wood - price.Wood < woodKept || economy.Stone - price.Stone < stoneKept) return;
            foreach (var b in buildings)
                if (b.Info.Kind == BuildingKind.Barracks && b.Info.Complete && _world.QueueLength(b.Entity) < SideQueueBelow)
                {
                    _world.TrainSiege(b.Entity, kind);
                    return;
                }
        }

        /// <summary>공성 병기가 따라붙을 호위 부대의 최소 인원.</summary>
        public const int SiegeEscortMin = 5;

        /// <summary>호위 부대 중심에서 이 거리(m) 안이면 함께 가는 것으로 보고 적 건물로 보낸다. 밖이면 먼저 호위에게 간다.</summary>
        public const float SiegeEscortRadius = 25f;

        /// <summary>공성 병기가 호위보다 적 건물에 이만큼(m) 넘게 가까우면 앞선 것으로 보고 호위 뒤로 물린다.</summary>
        public const float SiegeLeadAllowance = 4f;

        /// <summary>물릴 때 호위 중심에서 적 건물 반대쪽으로 떨어질 거리(m).</summary>
        public const float SiegeBehindDistance = 6f;

        /// <summary>같은 자리로 다시 명령하지 않는 거리(m): 이미 그 근처로 가는 중이면 그대로 둔다.</summary>
        const float SiegeReorderDistance = 4f;

        public int SiegeEscorted, SiegeHeldBack, SiegeWaited;

        public enum SiegeStep { Back, Follow, Attack }

        /// <summary>
        /// 호위가 있을 때 공성 병기 한 대가 할 일 (<see cref="SendSiege"/>): 호위보다 목표에 <see cref="SiegeLeadAllowance"/> 넘게 가까우면 호위 뒤
        /// <see cref="SiegeBehindDistance"/> 로 물리고(Back), 호위에서 <see cref="SiegeEscortRadius"/> 넘게 떨어졌으면 호위에게 가고(Follow),
        /// 아니면 목표로 공격 이동한다(Attack). point 는 그 행선지.
        /// </summary>
        public static SiegeStep SiegeStepOf(float2 at, float2 escort, float2 target, out float2 point)
        {
            if (math.distance(escort, target) - math.distance(at, target) > SiegeLeadAllowance)
            {
                var away = escort - target;
                point = escort + (math.lengthsq(away) > 1e-4f ? math.normalize(away) : float2.zero) * SiegeBehindDistance;
                return SiegeStep.Back;
            }
            if (math.distancesq(at, escort) > SiegeEscortRadius * SiegeEscortRadius)
            {
                point = escort;
                return SiegeStep.Follow;
            }
            point = target;
            return SiegeStep.Attack;
        }

        /// <summary>
        /// 공성 병기를 본대와 함께 움직인다 (2026-12-29, 전에는 한 대씩 따로 적 건물로 갔다): 나가 있는 부대(이동·공격 명령, 싸우는 중, 자리 지키기)
        /// 가운데 <see cref="SiegeEscortMin"/> 기 넘는 가장 가까운 부대를 호위로 잡고 — 호위가 없으면 멈춰 기다리고, 호위보다 앞서면 호위 뒤로 물리고,
        /// 호위에서 멀면 호위에게 가고, 호위 곁이면 호위가 가까운 적 건물로 공격 이동한다. 판단 때만 계산한다 (공성 병기 수 × 부대 수).
        /// </summary>
        void SendSiege(IReadOnlyList<UnitView> units, SquadRoster roster, HashSet<int> sentSquads)
        {
            if (_knownBuildings.Count == 0) return;
            var siege = _world.SiegeUnitsOf(Team);
            if (siege.Count == 0) return;

            var sums = new Dictionary<int, (float2 Sum, int Count)>();
            foreach (var u in units)
            {
                if (u.Team != Team || u.Stats.IsScout || u.Stats.Siege != SiegeKind.None || IsWorker(u)) continue;
                if (!(roster.SquadOf(u.Entity) is int squad)) continue;
                // 집에서 쉬는 부대는 호위가 아니다 (units 는 판단 처음의 사본이라 이번에 나간 부대는 sentSquads 로 센다)
                if (!u.HasMoveOrder && u.Combat.Target == Entity.Null && !u.Order.Hold && !sentSquads.Contains(squad)) continue;
                sums.TryGetValue(squad, out var s);
                sums[squad] = (s.Sum + u.Position, s.Count + 1);
            }
            var escorts = sums.Where(kv => kv.Value.Count >= SiegeEscortMin).OrderBy(kv => kv.Key)
                .Select(kv => kv.Value.Sum / kv.Value.Count).ToList();

            foreach (var u in siege)
            {
                if (_world.TargetOf(u) != Entity.Null) continue;   // 이미 치고 있다
                var at = _world.PositionOf(u);
                var order = _world.OrderOf(u);
                if (escorts.Count == 0)
                {
                    if (order.Kind != OrderKind.None)   // 호위 없이 가던 병기는 그 자리에서 기다린다
                    {
                        _world.Stop(new[] { u });
                        SiegeWaited++;
                        OrdersIssued++;
                        UnitsOrdered++;
                    }
                    continue;
                }
                var escort = escorts.OrderBy(c => math.distancesq(c, at)).ThenBy(c => c.x).ThenBy(c => c.y).First();
                var target = _knownBuildings.Values.OrderBy(p => math.distancesq(p, escort)).ThenBy(p => p.x).ThenBy(p => p.y).First();
                var step = SiegeStepOf(at, escort, target, out var point);
                if (step == SiegeStep.Attack)
                {
                    if (order.Kind == OrderKind.AttackMove && math.distancesq(order.Slot, point) < SiegeReorderDistance * SiegeReorderDistance) continue;
                    _world.IssueAttackMove(new[] { u }, point);
                    SiegeEscorted++;
                }
                else
                {
                    float keep = step == SiegeStep.Follow ? SiegeEscortRadius * 0.5f : SiegeReorderDistance;
                    if (order.Kind == OrderKind.Move && math.distancesq(order.Slot, point) < keep * keep) continue;
                    _world.IssueMove(new[] { u }, point);
                    if (step == SiegeStep.Back) SiegeHeldBack++;
                }
                OrdersIssued++;
                UnitsOrdered++;
            }
        }
    }
}
