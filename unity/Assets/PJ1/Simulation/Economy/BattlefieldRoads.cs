using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 길 건설 (사용자 결정 2026-12-16, docs/game-design.md 10장): 맵에는 흙길이 1~2개만 있고, 나머지 흙길·돌길은 플레이어가 짓는다.
    /// · 시작점~끝점 직선이 지나는 칸을 고르면 비용(칸당 식량)을 선불로 내고 자리를 정한다. 탐색한 곳만, 산·절벽·협곡은 안 된다.
    /// · 일꾼은 반경 안에서 가장 가까운 미완성 칸 하나를 짓는다 (여럿이면 그 칸이 빨라짐). 다 지은 칸은 바로 지형이 길로 바뀐다.
    /// · 지형이 바뀌면 길찾기·시야용 지형 사본을 다시 만든다. 이미 만든 흐름장은 다음 명령부터 새 길을 따른다.
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly List<RoadSite> _roadSites = new List<RoadSite>();

        /// <summary>짓는 중인 길 (자리를 정한 순서).</summary>
        public IReadOnlyList<RoadSite> RoadSites => _roadSites;

        /// <summary>시작점~끝점 직선이 지나는 칸 중 지을 칸과 그 결과 (비용은 내지 않음).</summary>
        public PlaceResult CanPlaceRoad(byte team, TerrainType road, float2 from, float2 to, out List<int2> cells)
        {
            cells = new List<int2>();
            if (road != TerrainType.DirtRoad && road != TerrainType.PavedRoad) return PlaceResult.NotARoad;
            var economy = EconomyOf(team);
            if (economy == null) return PlaceResult.NoEconomy;

            // 직선을 반 칸 간격으로 따라가며 지나는 칸을 순서대로 모은다
            int samples = math.max(1, (int)math.ceil(math.distance(from, to) / (Terrain.CellSize * 0.5f)));
            var seen = new HashSet<int2>();
            var path = new List<int2>();
            for (int s = 0; s <= samples; s++)
            {
                var c = Terrain.CellOf(math.lerp(from, to, s / (float)samples));
                if (seen.Add(c)) path.Add(c);
            }

            var vision = VisionOf(team);
            bool unexplored = false;
            foreach (var c in path)
            {
                if (!Terrain.InBounds(c.x, c.y) || !EconomyRules.RoadBuildable(Terrain[c.x, c.y], road)) return PlaceResult.BadTerrain;
                if (vision.At(c.x, c.y) == Visibility.Unexplored) unexplored = true;
                if (EconomyRules.RoadNeeded(Terrain[c.x, c.y], road) && !UnderConstruction(team, c, road)) cells.Add(c);
            }
            if (unexplored) return PlaceResult.Unexplored;
            if (cells.Count == 0) return PlaceResult.NothingToBuild;
            if (cells.Count > EconomyRules.MaxRoadCells) return PlaceResult.TooLong;
            if (economy.Food < cells.Count * EconomyRules.RoadCellCost(road).Food) return PlaceResult.NotEnoughFood;
            return PlaceResult.Ok;
        }

        /// <summary>길 자리를 정한다: 칸당 비용을 내고, 일꾼이 반경 안에 있는 칸부터 지어진다.</summary>
        public PlaceResult PlaceRoad(byte team, TerrainType road, float2 from, float2 to, out RoadSite site)
        {
            site = null;
            var result = CanPlaceRoad(team, road, from, to, out var cells);
            if (result != PlaceResult.Ok) return result;
            EconomyOf(team).Food -= cells.Count * EconomyRules.RoadCellCost(road).Food;
            site = new RoadSite(team, road, cells);
            _roadSites.Add(site);
            return PlaceResult.Ok;
        }

        /// <summary>같은 팀이 이 칸에 같은 길(또는 돌길)을 이미 짓는 중인지.</summary>
        bool UnderConstruction(byte team, int2 cell, TerrainType road)
        {
            foreach (var site in _roadSites)
            {
                if (site.Team != team || (site.Road != road && site.Road != TerrainType.PavedRoad)) continue;
                for (int i = 0; i < site.Cells.Count; i++)
                    if (site.Progress[i] < 1f && site.Cells[i].Equals(cell)) return true;
            }
            return false;
        }

        void UpdateRoads(float elapsed)
        {
            if (_roadSites.Count == 0) return;
            var workers = Workers();

            // 일꾼마다 반경 안에서 가장 가까운 미완성 칸 하나를 고른다 (같은 칸을 고른 일꾼 수만큼 빨라짐)
            var counts = new Dictionary<(int Site, int Cell), int>();
            float reach = EconomyRules.BuildReach + Terrain.CellSize * 0.5f;
            foreach (var w in workers)
            {
                (int Site, int Cell) best = (-1, -1);
                float bestDistance = reach;
                for (int s = 0; s < _roadSites.Count; s++)
                {
                    var site = _roadSites[s];
                    if (site.Team != w.Team || site.Complete) continue;
                    for (int i = 0; i < site.Cells.Count; i++)
                    {
                        if (site.Progress[i] >= 1f) continue;
                        float d = math.distance(Terrain.CenterOf(site.Cells[i].x, site.Cells[i].y), w.Position);
                        if (d <= bestDistance)
                        {
                            bestDistance = d;
                            best = (s, i);
                        }
                    }
                }
                if (best.Site < 0) continue;
                counts.TryGetValue(best, out int n);
                counts[best] = n + 1;
            }
            if (counts.Count == 0) return;

            bool terrainChanged = false;
            foreach (var kv in counts)
            {
                var site = _roadSites[kv.Key.Site];
                int i = kv.Key.Cell;
                float speed = 1f + EconomyRules.ExtraWorkerSpeed * (math.min(kv.Value, EconomyRules.MaxCountedWorkers) - 1);
                site.Progress[i] = math.min(1f, site.Progress[i] + elapsed / EconomyRules.RoadCellCost(site.Road).Seconds * speed);
                if (site.Progress[i] < 1f) continue;
                site.BuiltCells++;
                var c = site.Cells[i];
                if (EconomyRules.RoadNeeded(Terrain[c.x, c.y], site.Road))
                {
                    Terrain[c.x, c.y] = site.Road;
                    terrainChanged = true;
                }
            }
            _roadSites.RemoveAll(s => s.Complete);
            if (terrainChanged) RefreshTerrain();
        }
    }
}
