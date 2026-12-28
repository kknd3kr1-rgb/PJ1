using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 의 공성 병기 (docs/game-design.md 13-11, 수치는 임시값): 적 건물을 알고 본대가 공격할 만큼 모였을 때 병영에서
    /// <see cref="MaxAiSiege"/> 대까지 만들고 (충차 먼저, 번갈아), 본대가 공격할 때 가장 가까운 아는 적 건물로 보낸다. 쉬움은 쓰지 않는다.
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
                if (b.Info.Kind == BuildingKind.Barracks && b.Info.Complete && _world.QueueLength(b.Entity) == 0)
                {
                    _world.TrainSiege(b.Entity, kind);
                    return;
                }
        }

        /// <summary>쉬고 있는 공성 병기를 가장 가까운 아는 적 건물로 공격 이동시킨다 (본대가 공격할 때만 부른다).</summary>
        void SendSiege()
        {
            if (_knownBuildings.Count == 0) return;
            foreach (var u in _world.SiegeUnitsOf(Team))
            {
                if (_world.TargetOf(u) != Entity.Null || _world.OrderOf(u).Kind != OrderKind.None) continue;
                var at = _world.PositionOf(u);
                var target = _knownBuildings.Values.OrderBy(p => math.distancesq(p, at)).ThenBy(p => p.x).ThenBy(p => p.y).First();
                _world.IssueAttackMove(new[] { u }, target);
                OrdersIssued++;
                UnitsOrdered++;
            }
        }
    }
}
