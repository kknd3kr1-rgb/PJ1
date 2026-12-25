using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 건물 자리 칸별 판정 (화면의 짓기 미리보기용, 사용자 요청 2026-12-18 "못 짓는 부분은 빨간색"):
    /// <see cref="CanPlace"/> 와 같은 규칙(지형·탐색·다른 건물)을 칸마다 따로 알려 준다. 읽기만 하고 아무것도 바꾸지 않는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>
        /// 이 자리에 이 건물을 놓을 때 자리가 덮는 칸과 그 칸에 지을 수 있는지를 result 에 채운다
        /// (평야 성채는 목책 둘레 칸과 한가운데 칸만 — 안쪽 땅은 보지 않는 규칙과 같게). 비용은 보지 않는다.
        /// </summary>
        public void SiteCells(byte team, BuildingKind kind, float2 position, List<(int2 Cell, bool Ok)> result)
        {
            result.Clear();
            var type = BuildingCatalog.Of(kind);
            float radius = type.Radius;
            var vision = VisionOf(team);
            var cells = new List<int2>();
            bool outOfMap = false;   // 평야 성채 목책이 맵 밖으로 나가면 모든 칸을 빨갛게 (CheckFortSite 와 같게)
            if (type.AllowsInside)
            {
                float reach = radius + Terrain.CellSize * EconomyRules.PalisadeHalfThickness;
                var lo = Terrain.CellOf(position - reach);
                var hi = Terrain.CellOf(position + reach);
                outOfMap = !Terrain.InBounds(lo.x, lo.y) || !Terrain.InBounds(hi.x, hi.y);
                cells.AddRange(EconomyRules.RingBandCells(Terrain, position, radius));
                cells.Add(Terrain.CellOf(position));
            }
            else
            {
                var c0 = Terrain.CellOf(position - radius);
                var c1 = Terrain.CellOf(position + radius);
                for (int y = c0.y; y <= c1.y; y++)
                    for (int x = c0.x; x <= c1.x; x++)
                    {
                        var center = Terrain.CenterOf(x, y);
                        var nearest = math.clamp(position, center - Terrain.CellSize / 2f, center + Terrain.CellSize / 2f);
                        if (math.distance(nearest, position) <= radius) cells.Add(new int2(x, y));   // 원에 닿는 칸 (CheckSite 와 같게)
                    }
            }
            outOfMap |= type.Needs is ResourceKind need && !ResourceNear(need, position, radius + EconomyRules.ResourceReach);   // 숲·산이 멀면 전부 빨갛게
            var centerCell = Terrain.CellOf(position);
            // 겹치는 건물: 짓기 검사(CheckOverlap)와 같은 판정으로 고른 뒤, 그 건물 쪽 칸만 빨갛게
            bool newIsFort = EconomyRules.IsFort(kind);
            var blockers = new List<(float2 Position, float Radius, bool Fort)>();
            foreach (var b in AllBuildings())
            {
                var other = BuildingCatalog.Of(b.Building.Kind);
                bool otherIsFort = EconomyRules.IsFort(other.Kind);
                float otherRadius = math.max(b.Building.Radius, UpgradingRadius(b.Building));
                bool overlap;
                if (other.AllowsInside && !newIsFort)
                    overlap = EconomyRules.OverlapsFort(b.Position, otherRadius, position, radius, Terrain.CellSize);
                else if (type.AllowsInside && !otherIsFort)
                    overlap = EconomyRules.OverlapsFort(position, radius, b.Position, b.Building.Radius, Terrain.CellSize);
                else
                    overlap = math.distance(b.Position, position) < b.Building.Radius + radius + 1f;
                if (overlap) blockers.Add((b.Position, other.AllowsInside && !newIsFort ? otherRadius : b.Building.Radius, other.AllowsInside && !newIsFort));
            }
            float half = Terrain.CellSize * 0.5f;
            var marked = new bool[blockers.Count];
            foreach (var c in cells)
            {
                bool ok = !outOfMap && Terrain.InBounds(c.x, c.y);
                if (ok)
                {
                    if (type.MinMountainLevel > 0)
                        ok = EconomyRules.MountainBuildable(Terrain.MountainLevelAt(c.x, c.y), type.MinMountainLevel, c.x == centerCell.x && c.y == centerCell.y);
                    else ok = EconomyRules.Buildable(Terrain[c.x, c.y]);
                    ok &= vision.At(c.x, c.y) != Visibility.Unexplored;
                }
                var p = Terrain.CenterOf(c.x, c.y);
                for (int i = 0; i < blockers.Count; i++)
                {
                    var o = blockers[i];
                    bool hit = o.Fort
                        ? EconomyRules.OverlapsFort(o.Position, o.Radius, p, half, Terrain.CellSize)
                        : math.distance(o.Position, p) < o.Radius + 1f + half;
                    if (hit) { ok = false; marked[i] = true; }
                }
                result.Add((c, ok));
            }
            // 겹치는데 칸에 걸리지 않은 건물(칸 사이로 스친 경우)은 그 건물에 가장 가까운 칸을 빨갛게 — 못 지으면 빨간 칸이 꼭 있게
            for (int i = 0; i < blockers.Count; i++)
            {
                if (marked[i] || result.Count == 0) continue;
                int best = 0;
                for (int k = 1; k < result.Count; k++)
                    if (math.distancesq(Terrain.CenterOf(result[k].Cell.x, result[k].Cell.y), blockers[i].Position)
                        < math.distancesq(Terrain.CenterOf(result[best].Cell.x, result[best].Cell.y), blockers[i].Position)) best = k;
                result[best] = (result[best].Cell, false);
            }
        }
    }
}
