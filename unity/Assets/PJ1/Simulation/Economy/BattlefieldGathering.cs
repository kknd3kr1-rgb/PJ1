using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>나무·돌 (벌목장·채석장이 쌓는 자원).</summary>
    public enum ResourceKind : byte { Wood, Stone }

    /// <summary>지형의 자원 (13-18): 숲 가까이에 벌목장, 산 가까이에 채석장을 짓는다. 숲과 산은 줄지 않는다.</summary>
    public static class ResourceRules
    {
        /// <summary>지형의 자원: 숲 → 나무, 산 → 돌. 없으면 null.</summary>
        public static ResourceKind? KindOf(TerrainType type)
            => type == TerrainType.Forest ? ResourceKind.Wood : type == TerrainType.Mountain ? ResourceKind.Stone : (ResourceKind?)null;

        public static string NameOf(ResourceKind kind) => kind == ResourceKind.Wood ? Lang.T("숲") : Lang.T("산");
    }

    public sealed partial class Battlefield
    {
        /// <summary>그 자리의 자원 (숲 → 나무, 산 → 돌).</summary>
        public ResourceKind? ResourceAt(float2 point)
        {
            var c = Terrain.CellOf(point);
            return Terrain.InBounds(c.x, c.y) ? ResourceRules.KindOf(Terrain[c.x, c.y]) : null;
        }

        /// <summary>이 자리에서 radius 안에 그 자원 칸이 있는지.</summary>
        public bool ResourceNear(ResourceKind kind, float2 point, float radius)
        {
            var c = Terrain.CellOf(point);
            int r = (int)math.ceil(radius / Terrain.CellSize);
            for (int y = c.y - r; y <= c.y + r; y++)
                for (int x = c.x - r; x <= c.x + r; x++)
                    if (Terrain.InBounds(x, y) && ResourceRules.KindOf(Terrain[x, y]) == kind
                        && math.distancesq(Terrain.CenterOf(x, y), point) <= radius * radius) return true;   // 하나만 있으면 된다
            return false;
        }

        /// <summary>from 에서 radius 안의 가장 가까운 그 자원 칸의 중심. 없으면 null.</summary>
        public float2? FindResource(ResourceKind kind, float2 from, float radius)
        {
            var c = Terrain.CellOf(from);
            int r = (int)math.ceil(radius / Terrain.CellSize);
            float2? best = null;
            float bestD = radius * radius;
            for (int y = c.y - r; y <= c.y + r; y++)
                for (int x = c.x - r; x <= c.x + r; x++)
                {
                    if (!Terrain.InBounds(x, y) || ResourceRules.KindOf(Terrain[x, y]) != kind) continue;
                    var p = Terrain.CenterOf(x, y);
                    float d = math.distancesq(p, from);
                    if (d > bestD || (best != null && d == bestD)) continue;
                    bestD = d;
                    best = p;
                }
            return best;
        }
    }
}
