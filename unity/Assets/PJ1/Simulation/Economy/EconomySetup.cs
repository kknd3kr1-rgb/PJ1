using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 한 판을 시작할 때 팀의 경제를 준비한다 (실제 게임용, 2026-12-16): 자원을 주고, 사령부와 일꾼 숙소를 완성된 채로 놓는다 (13-18).
    /// 수치는 임시값.
    /// </summary>
    public static class EconomySetup
    {
        /// <summary>시작할 때 주는 일꾼 숙소 수 (사용자 확정 2026-12-24).</summary>
        public const int StartLodges = 1;

        /// <summary>
        /// 팀 경제 시작: <paramref name="home"/> 에 사령부, 그 옆·뒤(<paramref name="forward"/> 반대)에 일꾼 숙소.
        /// 사령부 자리는 지을 수 있는 지형이어야 한다 (시작 평지 안). 만든 사령부를 돌려준다.
        /// </summary>
        public static Entity StartTeam(Battlefield field, byte team, float2 home, float2 forward,
                                       float food = EconomyRules.StartFood, int lodges = StartLodges,
                                       float wood = EconomyRules.StartWood, float stone = EconomyRules.StartStone)
        {
            field.StartEconomy(team, food, wood, stone);
            var center = field.SpawnBuilding(BuildingKind.CommandCenter, team, home);
            var f = math.normalizesafe(forward, new float2(0f, 1f));
            var side = new float2(-f.y, f.x);
            float d = BuildingCatalog.CommandCenter.Radius + BuildingCatalog.Lodge.Radius + 2f;
            foreach (var dir in new[] { side, -side, -f, -f + side, -f - side, f + side, f - side })
            {
                if (lodges <= 0) break;
                var p = home + math.normalize(dir) * d;
                if (!Buildable(field.Terrain, p, BuildingCatalog.Lodge.Radius)) continue;
                bool overlap = false;
                foreach (var b in field.AllBuildingEntities())
                    overlap |= math.distance(field.PositionOf(b), p) < field.BuildingOf(b).Radius + BuildingCatalog.Lodge.Radius + 1f;
                if (overlap) continue;
                field.SpawnBuilding(BuildingKind.Lodge, team, p);
                lodges--;
            }
            return center;
        }

        /// <summary>
        /// 시작 지점 뒤쪽(<paramref name="forward"/> 반대)으로 <paramref name="behind"/> m 안에서 사령부를 놓을 수 있는 가장 먼 자리.
        /// 자리 전체가 맵 안·지을 수 있는 지형이어야 한다 (탐색 여부는 보지 않음). 없으면 시작 지점.
        /// </summary>
        public static float2 HomeBehind(TerrainMap map, float2 start, float2 forward, float behind)
        {
            var back = -math.normalizesafe(forward, new float2(0f, 1f));
            for (float d = behind; d > 0f; d -= 2f)
            {
                var p = start + back * d;
                if (Buildable(map, p, BuildingCatalog.CommandCenter.Radius)) return p;
            }
            return start;
        }

        static bool Buildable(TerrainMap map, float2 p, float radius)
        {
            var c0 = map.CellOf(p - radius);
            var c1 = map.CellOf(p + radius);
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                    if (!map.InBounds(x, y) || !EconomyRules.Buildable(map[x, y])) return false;
            return true;
        }
    }
}
