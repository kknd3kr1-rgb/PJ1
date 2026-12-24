using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 보급 수레 (사용자 요청 2026-12-24, docs/game-design.md 13-2 2단계, 수치는 임시값).
    /// 보급망 밖에 나가 있는 부대 수만큼 (최대 <see cref="MaxAiCarts"/>대) 수레를 만들고, 할 일이 없는 수레를 수레 없는 그런 부대에 맡긴다.
    /// 싣기·따라가기·돌아가기는 수레가 스스로 한다 (<see cref="SupplyCartRules"/>). 쉬움 난이도는 쓰지 않는다.
    /// 부대 가운데 위치와 보급원만 본다. 저장할 상태는 없다.
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int MaxAiCarts = 3;

        /// <summary>이보다 작은 부대에는 수레를 붙이지 않는다.</summary>
        public const int CartMinSquad = 8;

        /// <summary>수레 값을 내고도 이만큼 식량이 남아야 만든다 (실을 식량).</summary>
        public const float CartFoodReserve = 100f;

        bool UsesCarts => _difficulty != AiDifficulty.Easy;

        /// <summary>수레 판단이 멈춘 자리 (측정용, 게임 판단에는 쓰지 않음·저장 안 함).
        /// Food·Wood·Stone 은 모자란 것을 각각 센다 (한 판단에 여럿일 수 있음).</summary>
        public enum CartStop { NoNeed, Enough, Making, Food, Wood, Stone, NoBuilding, Ordered, NoSource, Refused }

        readonly int[] _cartStops = new int[10];

        /// <summary><see cref="CartStop"/> 별 누적 횟수 (인덱스 = (int)CartStop).</summary>
        public IReadOnlyList<int> CartStops => _cartStops;

        /// <summary>마지막 수레 판단 때 다음 건물용으로 모으던 나무·돌.</summary>
        public float LastCartWoodKept { get; private set; }
        public float LastCartStoneKept { get; private set; }

        void CountCart(CartStop stop) => _cartStops[(int)stop]++;

        /// <summary>수레를 맡기고 모자라면 하나 만든다. woodKept·stoneKept 는 다음 건물에 쓰려고 모으는 양.
        /// 돌려주는 값: 수레가 필요한데 값이 모자라 못 만들었을 때 수레 몫으로 더 남겨 둘 나무·돌
        /// (연구·공성·훈련이 쓰지 않게, supply-ai4 측정에서 수레 판단의 약 98% 가 나무 모자람 — 2026-12-24).</summary>
        (float Wood, float Stone) ManageCarts(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float woodKept, float stoneKept)
        {
            if (!UsesCarts) return (0f, 0f);
            LastCartWoodKept = woodKept;
            LastCartStoneKept = stoneKept;
            var needy = SquadsBeyondSupply();
            if (needy.Count == 0) { CountCart(_world.SupplySourcesOf(Team).Count == 0 ? CartStop.NoSource : CartStop.NoNeed); return (0f, 0f); }

            var carts = _world.SupplyCartsOf(Team);
            var free = new Queue<Entity>();
            var covered = new HashSet<int>();
            foreach (var c in carts)
                if (!(_world.CartSquad(c) is int s && needy.Any(n => n.Index == s) && covered.Add(s))) free.Enqueue(c);
            foreach (var n in needy)
                if (free.Count > 0 && !covered.Contains(n.Index)) _world.AssignCart(free.Dequeue(), n.Index);

            // 만드는 중인 것까지 세어 하나씩
            int making = buildings.Sum(b => _world.QueuedCarts(b.Entity));
            if (making > 0) { CountCart(CartStop.Making); return (0f, 0f); }
            if (carts.Count >= math.min(needy.Count, MaxAiCarts)) { CountCart(CartStop.Enough); return (0f, 0f); }
            var price = SupplyCartRules.Price;
            bool lackFood = economy.Food < price.Food + CartFoodReserve;
            bool lackWood = economy.Wood < price.Wood + woodKept;
            bool lackStone = economy.Stone < price.Stone + stoneKept;
            if (lackFood) CountCart(CartStop.Food);
            if (lackWood) CountCart(CartStop.Wood);
            if (lackStone) CountCart(CartStop.Stone);
            if (lackFood || lackWood || lackStone)
            {
                // 수레를 만들 수 있는 다 지은 건물이 있을 때만 모은다 (없으면 영영 못 쓰는 나무가 된다)
                bool canTrain = buildings.Any(b => b.Info.Complete && Battlefield.TrainsCarts(b.Info.Kind));
                return canTrain ? (price.Wood, price.Stone) : (0f, 0f);
            }
            // 가장 멀리 나간 것이 아니라 병력이 가장 많은 부대에 가까운, 비어 있는 사령부·저장소에서
            var target = needy[0].Center;
            var from = buildings.Where(b => b.Info.Complete && Battlefield.TrainsCarts(b.Info.Kind) && _world.QueueLength(b.Entity) == 0 && b.Info.Training < 0)
                .OrderBy(b => math.distancesq(_world.PositionOf(b.Entity), target)).ThenBy(b => b.Info.Id).Select(b => b.Entity).FirstOrDefault();
            if (from == Entity.Null) CountCart(CartStop.NoBuilding);
            else CountCart(_world.TrainSupplyCart(from) == TrainResult.Ok ? CartStop.Ordered : CartStop.Refused);
            return (0f, 0f);
        }

        /// <summary>보급망 밖에 있는 부대 (병력 많은 순, 요충지에 주둔한 부대는 보급 안).</summary>
        List<(int Index, float2 Center, int Count)> SquadsBeyondSupply()
        {
            var result = new List<(int Index, float2 Center, int Count)>();
            var sources = _world.SupplySourcesOf(Team);
            if (sources.Count == 0) return result;   // 실을 곳이 없다
            foreach (var squad in _world.SquadsOf(Team).Squads)
            {
                if (squad.Count < CartMinSquad || !(_world.SquadCenter(squad) is float2 center)) continue;
                if (sources.Any(s => math.distancesq(s.Position, center) <= s.Radius * s.Radius)) continue;
                if (squad.Units.Any(u => _world.IsAlive(u) && _world.StrategyOf(u).HeldPoint >= 0)) continue;
                result.Add((squad.Index, center, squad.Count));
            }
            result.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Index.CompareTo(b.Index));
            return result;
        }
    }
}
