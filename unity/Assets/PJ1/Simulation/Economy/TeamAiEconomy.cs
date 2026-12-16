using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 의 건설·훈련·건물 공격 (경제를 시작한 팀만, 2026-12-16 1차, 수치는 임시값).
    /// · 판단마다 한 가지씩: 일꾼을 <see cref="TargetWorkers"/> 기까지 만들고, 밭 → 병영 → (식량이 차면) 저장소 → 밭 더 → 병영 둘째 순으로
    ///   한 번에 하나씩 사령부 둘레 빈자리에 짓는다. 놀고 있는 일꾼은 짓는 중인 건물로 보낸다.
    /// · 병영마다 대기열이 비면 병종을 돌아가며 훈련한다 (식량 <see cref="ArmyFoodReserve"/> 은 남김).
    /// · 본대가 <see cref="AttackArmySize"/> 기가 될 때까지는 집에서 모은다.
    /// · 공격할 적 유닛을 모르면 본 적 있는 적 건물로 공격 이동한다 (안개 모드면 자기 시야에 들어온 건물만 기억).
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int TargetWorkers = 6;
        public const int AttackArmySize = 12;
        public const float ArmyFoodReserve = 40f;
        public const int MaxFarms = 8;
        public const int MaxBarracks = 2;
        public const int MaxStorehouses = 2;

        static readonly UnitType[] TrainOrder =
        {
            UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Hammerman, UnitCatalog.Spearman, UnitCatalog.Archer,
        };

        int _trainIndex;
        readonly Dictionary<Entity, float2> _knownBuildings = new Dictionary<Entity, float2>();

        public int BuildingsPlaced { get; private set; }
        public int UnitsTrained { get; private set; }

        /// <summary>기억하는 적 건물 수 (확인용).</summary>
        public int KnownEnemyBuildings => _knownBuildings.Count;

        TeamEconomy Economy => _world.EconomyOf(Team);

        /// <summary>경제가 있으면 본대가 모일 때까지 공격하지 않는다.</summary>
        bool HoldsArmy(int army) => Economy != null && army < AttackArmySize;

        /// <summary>건설·일꾼 배치·훈련 (경제가 있는 팀만).</summary>
        void ManageEconomy()
        {
            var economy = Economy;
            if (economy == null) return;
            var buildings = _world.BuildingsOf(Team).Select(b => (Entity: b, Info: _world.BuildingOf(b))).ToList();
            var center = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter && b.Info.Complete).Select(b => b.Entity).FirstOrDefault();
            if (center == Entity.Null) return;   // 본진이 없으면 아무것도 못 한다
            var home = _world.PositionOf(center);

            var workers = _world.UnitsOf(Team).Where(u => _world.TypeOf(u)?.Id == UnitCatalog.Worker.Id).ToList();

            // ① 일꾼
            if (workers.Count + _world.QueueLength(center) < TargetWorkers && _world.QueueLength(center) == 0)
                _world.Train(center, UnitCatalog.Worker);

            // ② 건물: 짓는 중인 것이 없을 때만 하나 더
            var unfinished = buildings.Where(b => !b.Info.Complete).Select(b => b.Entity).ToList();
            if (unfinished.Count == 0 && workers.Count > 0 && NextBuilding(buildings, economy) is BuildingKind kind
                && economy.Food >= BuildingCatalog.Of(kind).FoodCost && FindSpot(kind, home) is float2 spot
                && _world.PlaceBuilding(Team, kind, spot, out var placed) == PlaceResult.Ok)
            {
                unfinished.Add(placed);
                BuildingsPlaced++;
            }

            // ③ 놀고 있는 일꾼은 가장 가까운 짓는 중인 건물로
            if (unfinished.Count > 0)
            {
                foreach (var w in workers)
                {
                    if (_world.OrderOf(w).Kind != OrderKind.None) continue;
                    var pos = _world.PositionOf(w);
                    var target = unfinished.OrderBy(b => math.distancesq(_world.PositionOf(b), pos)).First();
                    var b = _world.BuildingOf(target);
                    if (math.distance(_world.PositionOf(target), pos) <= b.Radius + EconomyRules.BuildReach - 1f) continue;
                    var toward = math.normalizesafe(pos - _world.PositionOf(target), new float2(0f, -1f));
                    _world.IssueMove(new[] { w }, _world.PositionOf(target) + toward * (b.Radius + 1.5f));
                }
            }

            // ④ 병영마다 대기열이 비면 하나씩 (식량을 조금 남긴다)
            foreach (var b in buildings)
            {
                if (b.Info.Kind != BuildingKind.Barracks || !b.Info.Complete || _world.QueueLength(b.Entity) > 0) continue;
                var type = TrainOrder[_trainIndex % TrainOrder.Length];
                if (economy.Food < EconomyRules.UnitCost(type).Food + ArmyFoodReserve) break;
                if (_world.Train(b.Entity, type) == TrainResult.Ok)
                {
                    _trainIndex++;
                    UnitsTrained++;
                }
            }
        }

        /// <summary>다음에 지을 건물 (없으면 null).</summary>
        static BuildingKind? NextBuilding(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy)
        {
            int Count(BuildingKind k) => buildings.Count(b => b.Info.Kind == k);
            int farms = Count(BuildingKind.Farm), barracks = Count(BuildingKind.Barracks), stores = Count(BuildingKind.Storehouse);
            if (farms < 2) return BuildingKind.Farm;
            if (barracks == 0) return BuildingKind.Barracks;
            if (economy.Food >= economy.Capacity * 0.9f && stores < MaxStorehouses) return BuildingKind.Storehouse;
            if (farms < 2 + 3 * barracks && farms < MaxFarms) return BuildingKind.Farm;
            if (barracks < MaxBarracks) return BuildingKind.Barracks;
            if (farms < MaxFarms) return BuildingKind.Farm;
            return null;
        }

        /// <summary>사령부 둘레를 안쪽 고리부터 돌며 처음 지을 수 있는 자리 (식량 확인 전 기준).</summary>
        float2? FindSpot(BuildingKind kind, float2 home)
        {
            for (float r = 14f; r <= 44f; r += 6f)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * math.PI * 2f / 16f + r * 0.1f;
                    var p = home + new float2(math.cos(a), math.sin(a)) * r;
                    if (_world.CanPlace(Team, kind, p) == PlaceResult.Ok) return p;
                }
            return null;
        }

        /// <summary>
        /// 적 건물 기억: 보이는 적 건물을 기록하고, 자리가 보이는데 없어졌으면 지운다 (안개 모드가 아니면 모두 안다).
        /// </summary>
        void UpdateKnownBuildings()
        {
            foreach (var kv in _knownBuildings.ToList())
                if (!_world.IsBuilding(kv.Key) && (Vision == null || Vision.IsVisible(kv.Value))) _knownBuildings.Remove(kv.Key);
            foreach (var b in _world.AllBuildingEntities())
            {
                if (_world.TeamOf(b) == Team) continue;
                var p = _world.PositionOf(b);
                if (Vision == null || Vision.IsVisible(p)) _knownBuildings[b] = p;
            }
        }

        /// <summary>노릴 적 유닛이 없으면 기억하는 적 건물을 공격 목표 칸으로 넣는다.</summary>
        void AddKnownBuildingTargets(Dictionary<int, (float2 Sum, int Count)> enemyCells, System.Func<float2, int> cellOf)
        {
            foreach (var p in _knownBuildings.Values.OrderBy(p => p.x).ThenBy(p => p.y))
            {
                int cell = cellOf(p);
                enemyCells.TryGetValue(cell, out var e);
                enemyCells[cell] = (e.Sum + p, e.Count + 1);
            }
        }
    }
}
