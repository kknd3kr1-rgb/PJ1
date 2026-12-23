using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 한 판을 시작할 때 팀의 경제를 준비한다 (실제 게임용, 2026-12-16): 식량을 주고, 사령부를 완성된 채로 놓고, 일꾼 몇 기를 세운다.
    /// 수치는 임시값.
    /// </summary>
    public static class EconomySetup
    {
        public const int StartWorkers = 4;

        /// <summary>
        /// 팀 경제 시작: <paramref name="home"/> 에 사령부, 그 앞(<paramref name="forward"/> 쪽)에 일꾼을 한 줄로.
        /// 사령부 자리는 지을 수 있는 지형이어야 한다 (시작 평지 안). 만든 사령부를 돌려준다.
        /// </summary>
        public static Entity StartTeam(Battlefield field, byte team, float2 home, float2 forward,
                                       float food = EconomyRules.StartFood, int workers = StartWorkers,
                                       float wood = EconomyRules.StartWood, float stone = EconomyRules.StartStone)
        {
            field.StartEconomy(team, food, wood, stone);
            var center = field.SpawnBuilding(BuildingKind.CommandCenter, team, home);
            var f = math.normalizesafe(forward, new float2(0f, 1f));
            var side = new float2(-f.y, f.x);
            float front = BuildingCatalog.CommandCenter.Radius + 2f;
            for (int i = 0; i < workers; i++)
                field.Spawn(UnitCatalog.Worker, team, home + f * front + side * ((i - (workers - 1) / 2f) * 1.5f), f);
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
