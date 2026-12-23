using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 길 건설 (사용자 결정 2026-12-16, docs/game-design.md 10장): 맵에는 흙길이 1~2개만 있고, 나머지 흙길·돌길은 플레이어가 짓는다.
    /// · 시작점~끝점 직선이 지나는 칸을 고르면 비용(칸당 식량)을 선불로 내고 자리를 정한다. 탐색한 곳만, 산·절벽·협곡·건물 바닥은 안 된다.
    /// · 굽은 길 (2026-12-17): 직선이 산·절벽·건물 등에 걸리면 탐색한 지을 수 있는 칸으로 돌아가는 가장 짧은 길을 찾는다 (이미 있는 길은 싸게 쳐서 이어 쓴다).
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

            // 직선을 반 칸 간격으로 따라가며 지나는 칸을 순서대로 모은다. 지을 수 없는 칸에 걸리면 돌아가는 길을 찾는다
            int samples = math.max(1, (int)math.ceil(math.distance(from, to) / (Terrain.CellSize * 0.5f)));
            var seen = new HashSet<int2>();
            var path = new List<int2>();
            for (int s = 0; s <= samples; s++)
            {
                var c = Terrain.CellOf(math.lerp(from, to, s / (float)samples));
                if (seen.Add(c)) path.Add(c);
            }
            var vision = VisionOf(team);
            bool straightOk = true;
            foreach (var c in path) straightOk &= RoadCellAllowed(c, road);
            if (!straightOk)
            {
                path = RouteRoad(road, Terrain.CellOf(from), Terrain.CellOf(to), c => RoadCellAllowed(c, road) && vision.At(c.x, c.y) != Visibility.Unexplored);
                if (path == null) return PlaceResult.BadTerrain;
            }

            bool unexplored = false;
            foreach (var c in path)
            {
                if (!RoadCellAllowed(c, road)) return PlaceResult.BadTerrain;
                if (vision.At(c.x, c.y) == Visibility.Unexplored) unexplored = true;
                if (EconomyRules.RoadNeeded(Terrain[c.x, c.y], road) && !UnderConstruction(team, c, road)) cells.Add(c);
            }
            if (unexplored) return PlaceResult.Unexplored;
            if (cells.Count == 0) return PlaceResult.NothingToBuild;
            if (cells.Count > EconomyRules.MaxRoadCells) return PlaceResult.TooLong;
            return Afford(economy, EconomyRules.RoadCellPrice(road) * cells.Count);
        }

        /// <summary>길 자리를 정한다: 칸당 비용을 내고, 일꾼이 반경 안에 있는 칸부터 지어진다.</summary>
        public PlaceResult PlaceRoad(byte team, TerrainType road, float2 from, float2 to, out RoadSite site)
        {
            site = null;
            var result = CanPlaceRoad(team, road, from, to, out var cells);
            if (result != PlaceResult.Ok) return result;
            EconomyOf(team).Pay(EconomyRules.RoadCellPrice(road) * cells.Count);
            site = new RoadSite(team, road, cells);
            _roadSites.Add(site);
            return PlaceResult.Ok;
        }

        /// <summary>이 칸에 길을 깔 수 있는지: 맵 안, 길을 깔 수 있는 지형, 건물 바닥·목책이 아님.</summary>
        bool RoadCellAllowed(int2 c, TerrainType road)
            => Terrain.InBounds(c.x, c.y) && EconomyRules.RoadBuildable(Terrain[c.x, c.y], road) && !Terrain.IsBlocked(c.x, c.y)
               && Terrain.WaterAt(c.x, c.y) is WaterKind.None or WaterKind.Ford;   // 물줄기는 여울이나 다리로만 건넌다

        /// <summary>돌아가는 길을 찾을 때 시작·끝 칸을 감싼 사각형 밖으로 이만큼(칸)까지만 본다.</summary>
        public const int RoadRouteMargin = 40;

        /// <summary>
        /// 굽은 길: start → goal 을 allowed 칸으로만 잇는 가장 싼 칸 목록 (A*, 8방향, 대각선은 양옆 칸도 지나갈 수 있을 때만).
        /// 칸 비용은 들판 1, 숲 1.5(나무를 베야 함), 이미 그 길인 칸 0.25 (있는 길을 이어 쓴다). 길이 없으면 null.
        /// </summary>
        List<int2> RouteRoad(TerrainType road, int2 start, int2 goal, System.Func<int2, bool> allowed)
        {
            if (!allowed(start) || !allowed(goal)) return null;
            int x0 = math.max(0, math.min(start.x, goal.x) - RoadRouteMargin), y0 = math.max(0, math.min(start.y, goal.y) - RoadRouteMargin);
            int x1 = math.min(Terrain.Width - 1, math.max(start.x, goal.x) + RoadRouteMargin), y1 = math.min(Terrain.Height - 1, math.max(start.y, goal.y) + RoadRouteMargin);
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            var cost = new float[w * h];
            var from = new int[w * h];
            var state = new byte[w * h];   // 0 모름, 1 열림, 2 닫힘, 3 갈 수 없음
            for (int i = 0; i < cost.Length; i++) cost[i] = float.MaxValue;
            int Index(int2 c) => (c.y - y0) * w + (c.x - x0);
            bool Ok(int2 c)
            {
                if (c.x < x0 || c.y < y0 || c.x > x1 || c.y > y1) return false;
                int i = Index(c);
                if (state[i] == 3) return false;
                if (state[i] == 0 && !allowed(c)) { state[i] = 3; return false; }
                return true;
            }
            float Step(int2 c) => !EconomyRules.RoadNeeded(Terrain[c.x, c.y], road) ? 0.25f : Terrain[c.x, c.y] == TerrainType.Forest ? 1.5f : 1f;
            float H(int2 c)
            {
                int dx = math.abs(c.x - goal.x), dy = math.abs(c.y - goal.y);
                return 0.25f * (math.max(dx, dy) + 0.41421f * math.min(dx, dy));   // 길 위 비용으로 잰 거리 (넘치지 않음)
            }

            var heap = new List<(float F, int I)>();
            void Push(float f, int i)
            {
                heap.Add((f, i));
                int k = heap.Count - 1;
                while (k > 0)
                {
                    int p = (k - 1) / 2;
                    if (heap[p].F <= heap[k].F) break;
                    (heap[p], heap[k]) = (heap[k], heap[p]);
                    k = p;
                }
            }
            (float F, int I) Pop()
            {
                var top = heap[0];
                heap[0] = heap[heap.Count - 1];
                heap.RemoveAt(heap.Count - 1);
                int k = 0;
                while (true)
                {
                    int l = 2 * k + 1, r = l + 1, m = k;
                    if (l < heap.Count && heap[l].F < heap[m].F) m = l;
                    if (r < heap.Count && heap[r].F < heap[m].F) m = r;
                    if (m == k) break;
                    (heap[m], heap[k]) = (heap[k], heap[m]);
                    k = m;
                }
                return top;
            }

            int si = Index(start), gi = Index(goal);
            cost[si] = 0f;
            from[si] = -1;
            state[si] = 1;
            Push(H(start), si);
            while (heap.Count > 0)
            {
                var (_, i) = Pop();
                if (state[i] == 2) continue;
                state[i] = 2;
                if (i == gi) break;
                var c = new int2(x0 + i % w, y0 + i / w);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx | dy) == 0) continue;
                        var n = new int2(c.x + dx, c.y + dy);
                        if (!Ok(n)) continue;
                        if (dx != 0 && dy != 0 && (!Ok(new int2(c.x + dx, c.y)) || !Ok(new int2(c.x, c.y + dy)))) continue;
                        int ni = Index(n);
                        if (state[ni] == 2) continue;
                        float nc = cost[i] + Step(n) * (dx != 0 && dy != 0 ? 1.41421f : 1f);
                        if (nc >= cost[ni]) continue;
                        cost[ni] = nc;
                        from[ni] = i;
                        state[ni] = 1;
                        Push(nc + H(n), ni);
                    }
            }
            if (state[gi] != 2) return null;
            var path = new List<int2>();
            for (int i = gi; i >= 0; i = from[i]) path.Add(new int2(x0 + i % w, y0 + i / w));
            path.Reverse();
            return path;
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
