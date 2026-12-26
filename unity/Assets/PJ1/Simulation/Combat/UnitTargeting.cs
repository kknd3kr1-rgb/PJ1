using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>근처 적 찾기 방식.</summary>
    public enum TargetFilter : byte
    {
        /// <summary>다른 팀이면 모두.</summary>
        Enemy,

        /// <summary>다른 팀 정찰대만 (정찰대는 적 정찰대를 먼저 노린다).</summary>
        EnemyScout,

        /// <summary>사거리 안에 있고, 날아가는 화살로 아직 죽지 않을 적 (낭비되는 화살 줄이기).</summary>
        Unreserved,

        /// <summary>다른 팀 건물만 (근처에 적 유닛이 없을 때). 다른 방식은 건물을 빼고 찾는다.</summary>
        EnemyBuilding,

        /// <summary>정찰대가 아닌 다른 팀 유닛만 (부대가 멀리서 알아채기: 정찰대 하나에 부대가 끌려 나가지 않게).</summary>
        EnemyTroop,
    }

    /// <summary>
    /// 대상 찾기·사거리 판정 (core GameWorld 의 FindNearest·InRange). 공간 격자로 주변 칸만 보고 모든 쌍을 비교하지 않는다.
    /// 다른 유닛의 위치는 틱 시작 시점 값만 쓴다.
    /// </summary>
    public static class UnitTargeting
    {
        /// <summary>추격 흐름장 구역 크기 (칸). 같은 구역의 대상을 쫓는 유닛은 흐름장 하나를 같이 쓴다.</summary>
        public const int ChaseBucketCells = 8;

        /// <summary>건물 반경의 최댓값 (고리 탐색을 끝낼 거리 계산용).</summary>
        public const float MaxBuildingRadius = 18f;   // 산성 3단계 목책

        /// <summary>틱 시작 위치 기준으로 사거리 안인지: 중심 거리 − 두 반경 ≤ 지형 반영 사거리.</summary>
        public static bool InRange(in TerrainGrid terrain, float2 a, in UnitStats attacker, float2 b, float targetRadius)
        {
            float gap = math.distance(a, b) - attacker.Radius - targetRadius;
            return gap <= CombatRules.EffectiveRange(attacker, terrain.InfoAt(a), terrain.InfoAt(b));
        }

        /// <summary>추격 흐름장 캐시 키: 대상이 있는 구역 + 기병 여부.</summary>
        public static long ChaseKey(in TerrainGrid terrain, float2 targetPosition, bool mounted)
        {
            var c = terrain.CellOf(targetPosition);
            long bx = c.x / ChaseBucketCells, by = c.y / ChaseBucketCells;
            return ((by * 100000L + bx) << 1) | (mounted ? 1L : 0L);
        }

        /// <summary>
        /// 조건을 만족하는 가장 가까운 유닛 (없으면 Entity.Null). 거리 = 중심 거리 − 상대 반경, maxRange 미만만.
        /// 동점이면 (팀 안 순번, 팀) 이 작은 쪽 — 탐색 순서와 무관한 결과.
        /// minRange 를 주면 그보다 가까운 것은 뺀다. 가까운 칸부터 고리 모양으로 넓혀 가며 찾고, 더 볼 필요가 없으면 멈춘다.
        /// </summary>
        public static Entity FindNearest(in NativeParallelMultiHashMap<int, TargetGridEntry> grid, in UnitGridInfo info,
            in TerrainGrid terrain, float2 center, float maxRange, TargetFilter filter, byte myTeam, in IgnoredTargets ignored,
            in UnitStats myStats, float minRange = 0f)
        {
            var c = info.CellOf(center);
            Entity best = Entity.Null;
            int bestTeamIndex = 0;
            byte bestTeam = 0;
            float bestDist = maxRange;
            int maxRing = math.max(info.Cols, info.Rows);
            float maxUnitRadius = filter == TargetFilter.EnemyBuilding ? MaxBuildingRadius : 1f;
            var myTerrain = terrain.InfoAt(center);

            for (int ring = 0; ring <= maxRing; ring++)
            {
                // 이 고리의 칸까지 최소 거리가 현재 최선보다 멀면 끝
                float ringMinDist = (ring - 1) * info.CellSize - maxUnitRadius;
                if (ringMinDist > bestDist) break;

                for (int y = c.y - ring; y <= c.y + ring; y++)
                {
                    if (y < 0 || y >= info.Rows) continue;
                    bool edgeRow = y == c.y - ring || y == c.y + ring;
                    int step = edgeRow ? 1 : math.max(1, ring * 2);
                    for (int x = c.x - ring; x <= c.x + ring; x += step)
                    {
                        if (x < 0 || x >= info.Cols) continue;
                        if (!grid.TryGetFirstValue(info.Key(new int2(x, y)), out var e, out var it)) continue;
                        do
                        {
                            if (e.Team == myTeam || ignored.Contains(e.Entity)) continue;
                            if ((e.HiddenFrom & (1 << (myTeam & 31))) != 0) continue;   // 숲에 숨은 적은 못 본다
                            if (e.IsBuilding != (filter == TargetFilter.EnemyBuilding)) continue;
                            if (filter == TargetFilter.EnemyScout && !e.IsScout) continue;
                            if (filter == TargetFilter.EnemyTroop && e.IsScout) continue;
                            if (filter == TargetFilter.Unreserved)
                            {
                                if (e.Incoming >= e.Hp) continue;
                                float gap = math.distance(center, e.Position) - myStats.Radius - e.Radius;
                                if (gap > CombatRules.EffectiveRange(myStats, myTerrain, terrain.InfoAt(e.Position))) continue;
                            }
                            float d = math.distance(center, e.Position) - e.Radius;
                            if (d < minRange) continue;   // 투석기 최소 사거리
                            if (d < bestDist || (best != Entity.Null && d == bestDist && Prefer(e.TeamIndex, e.Team, bestTeamIndex, bestTeam)))
                            {
                                bestDist = d;
                                best = e.Entity;
                                bestTeamIndex = e.TeamIndex;
                                bestTeam = e.Team;
                            }
                        } while (grid.TryGetNextValue(out e, ref it));
                    }
                }
            }
            return best;
        }

        static bool Prefer(int teamIndex, byte team, int currentTeamIndex, byte currentTeam)
            => teamIndex != currentTeamIndex ? teamIndex < currentTeamIndex : team < currentTeam;
    }
}
