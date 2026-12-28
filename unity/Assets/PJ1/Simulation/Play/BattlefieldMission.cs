using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>연습 미션이 쓰는 전장 쪽 손잡이 (docs/tutorial-missions.md "새로 필요한 코드").</summary>
    public sealed partial class Battlefield
    {
        /// <summary>
        /// 판을 밖에서 끝낸다 (미션의 승리·패배). 미션은 경제 팀이 둘 미만이라 <see cref="UpdateVictory"/> 가 끝내지 않는다.
        /// 이미 끝났으면 그대로 둔다.
        /// </summary>
        public void EndGameNow(int winner)
        {
            if (!GameOver) EndGame(winner);
        }

        /// <summary>
        /// 짓는 중인 건물을 바로 완성한다. 미션의 건너뛰기에만 쓴다: 지은 건물 통계에 세지 않고, 목책·다리는 다루지 않는다 (저장소용).
        /// </summary>
        public void CompleteNow(Entity building)
        {
            if (!IsBuilding(building)) return;
            var b = BuildingOf(building);
            if (b.Complete) return;
            b.Progress = 1f;
            b.Complete = true;
            EntityManager.SetComponentData(building, b);
            RecomputeCapacity();
        }

        /// <summary>미션: 이 비용을 낼 수 있게 모자란 자원만, budget 안에서 채운다. 남은 budget 을 돌려준다.</summary>
        public Cost TopUp(byte team, Cost cost, Cost budget)
        {
            if (!(EconomyOf(team) is TeamEconomy e)) return budget;
            float food = math.clamp(cost.Food - e.Food, 0f, budget.Food);
            float wood = math.clamp(cost.Wood - e.Wood, 0f, budget.Wood);
            float stone = math.clamp(cost.Stone - e.Stone, 0f, budget.Stone);
            e.Food += food;
            e.Wood += wood;
            e.Stone += stone;
            return new Cost(budget.Food - food, budget.Wood - wood, budget.Stone - stone);
        }

        /// <summary>건물이 훈련 중이거나 대기열에 둔 이 병종의 묶음 수.</summary>
        public int QueuedBatches(Entity building, UnitType type)
        {
            if (!IsBuilding(building)) return 0;
            int n = BuildingOf(building).Training == type.Id ? 1 : 0;
            if (_trainQueues.TryGetValue(building, out var q))
                foreach (int id in q)
                    if (id == type.Id) n++;
            return n;
        }
    }

    public sealed partial class SquadRoster
    {
        /// <summary>유닛을 다른 부대로 옮긴다 (미션 2: 편입 부대를 바꾸기 전에 뽑은 병력). 먼저 있던 부대원이 있으면 그리로 합류하러 간다.</summary>
        internal void MoveTo(Entity unit, int index)
        {
            if (SquadOf(unit) == index || !_field.IsAlive(unit) || _squads[index].Count >= MaxSquadSize) return;
            if (SquadOf(unit) is int from) Remove(_squads[from], unit);
            Add(_squads[index], unit, KeyOf(unit));
            _field.StartJoining(unit, _squads[index]);
        }
    }
}
