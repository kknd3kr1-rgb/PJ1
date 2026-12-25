using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 다리 (설계 13-12): 두 점을 찍으면 그 직선이 지나는 계곡 칸마다 다리 한 칸(건물 하나)이 놓인다. 짓기·체력·파괴는 보통 건물과 같다.
    /// 완성된 칸은 어느 팀이든 100% 속도로 건너고, 부서지면 다시 물줄기가 된다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>한 번에 정할 수 있는 다리 칸 수.</summary>
        public const int MaxBridgeCells = 40;

        /// <summary>from~to 직선에서 다리를 놓을 칸. 물줄기를 한 칸도 지나지 않으면 NothingToBuild.</summary>
        public PlaceResult CanPlaceBridge(byte team, float2 from, float2 to, out List<int2> cells)
        {
            cells = new List<int2>();
            var economy = EconomyOf(team);
            if (economy == null) return PlaceResult.NoEconomy;
            var taken = new HashSet<int2>();
            foreach (var b in AllBuildings())
                if (b.Building.Kind == BuildingKind.Bridge) taken.Add(Terrain.CellOf(b.Position));

            var vision = VisionOf(team);
            bool stream = false, unexplored = false;
            void Visit(int2 c)
            {
                if (Terrain[c.x, c.y] != TerrainType.Valley || !taken.Add(c)) return;
                stream |= Terrain.WaterAt(c.x, c.y) == WaterKind.Stream;
                unexplored |= vision.At(c.x, c.y) == Visibility.Unexplored;
            }
            int samples = math.max(1, (int)math.ceil(math.distance(from, to) / (Terrain.CellSize * 0.25f)));
            var last = Terrain.CellOf(from);
            for (int s = 0; s <= samples; s++)
            {
                var c = Terrain.CellOf(math.lerp(from, to, s / (float)samples));
                if (c.x != last.x && c.y != last.y) Add(new int2(c.x, last.y), cells);   // 비스듬히 넘어가면 모퉁이 칸을 채워 끊기지 않게
                Add(c, cells);
                last = c;
            }
            void Add(int2 c, List<int2> list)
            {
                int before = taken.Count;
                Visit(c);
                if (taken.Count > before) list.Add(c);
            }
            if (cells.Count == 0 || !stream) return PlaceResult.NothingToBuild;
            if (unexplored) return PlaceResult.Unexplored;
            if (cells.Count > MaxBridgeCells) return PlaceResult.TooLong;
            return Afford(economy, BuildingCatalog.Bridge.Cost * cells.Count);
        }

        /// <summary>다리 자리를 정하고 칸당 비용을 낸다. 다리 하나가 공사 하나라 동시 건설 자리를 하나만 쓰고, 칸은 차례로 지어진다.</summary>
        public PlaceResult PlaceBridge(byte team, float2 from, float2 to, out List<Entity> bridges)
        {
            bridges = new List<Entity>();
            var result = CanPlaceBridge(team, from, to, out var cells);
            if (result != PlaceResult.Ok) return result;
            EconomyOf(team).Pay(BuildingCatalog.Bridge.Cost * cells.Count);
            foreach (var c in cells)
            {
                var cell = SpawnBuilding(BuildingKind.Bridge, team, Terrain.CenterOf(c.x, c.y), complete: false);
                bridges.Add(cell);
                var b = BuildingOf(cell);
                b.BuildOrder = BuildingOf(bridges[0]).BuildOrder;
                EntityManager.SetComponentData(cell, b);
            }
            return PlaceResult.Ok;
        }

        void SetBridgeAt(float2 position, bool on)
        {
            var c = Terrain.CellOf(position);
            Terrain.SetBridge(c.x, c.y, on);
        }
    }
}
