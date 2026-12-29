using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 어려움·매우 어려움 AI 높은 대기 자리 (기획 2026-12-29, unity/Logs/terrain-audit-ai.md 안 ①): 첫 공격을 기다리는 자리와 단계 전진 자리를
    /// 둘레 <see cref="HighHoldRadius"/> m 안의 가장 높은 산 칸으로 옮긴다. 근접 병력은 언덕 지킴(×1.4)을, 모두 높이 보정·시야를, 궁병은 사거리를 얻는다.
    /// 기병도 오를 수 있는 칸(산 3단계 이하)만, 물줄기·통행 불가 칸은 빼고, 원래 자리에서 곧게 갈 수 있는 칸만 고른다 (절벽 대지 뒷길로 크게 돌지 않게).
    /// 판단 때 부대마다 한 번, 칸 몇백 개만 본다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>높은 자리를 찾는 반경 (m).</summary>
        public const float HighHoldRadius = 30f;

        /// <summary>찾을 때 건너뛰는 간격 (m).</summary>
        const float HighHoldStep = 4f;

        /// <summary>높은 순으로 곧은 길을 확인할 후보 수.</summary>
        const int HighHoldChecks = 8;

        /// <summary>높은 대기 자리로 부대를 보낸 횟수 (측정용, 저장하지 않음).</summary>
        public int HighHolds { get; private set; }

        /// <summary>어려움 계열이면 높은 대기 자리로, 아니면 그대로. 같은 spot 이면 늘 같은 자리다.</summary>
        float2 HoldSpot(float2 spot, out bool high)
        {
            high = false;
            if (!HardLike || !(HighHoldSpot(_world.Terrain, spot) is float2 h)) return spot;
            high = true;
            return h;
        }

        /// <summary>
        /// spot 둘레에서 가장 높은 산 칸 (같으면 가까운 쪽, 그다음 칸 순서). spot 보다 높은 칸이 없거나 곧은 길이 없으면 null.
        /// </summary>
        public static float2? HighHoldSpot(TerrainMap map, float2 spot)
        {
            var c = map.CellOf(spot);
            int here = map.InBounds(c.x, c.y) ? map.InfoAt(c.x, c.y).Elevation : 0;
            int reach = (int)math.ceil(HighHoldRadius / map.CellSize);
            int step = math.max(1, (int)math.round(HighHoldStep / map.CellSize));
            var found = new List<(int Level, float Dist, int Order, float2 At)>();
            for (int dy = -reach; dy <= reach; dy += step)
                for (int dx = -reach; dx <= reach; dx += step)
                {
                    int x = c.x + dx, y = c.y + dy;
                    if (!map.InBounds(x, y)) continue;
                    var info = map.InfoAt(x, y);
                    if (info.Type != TerrainType.Mountain || info.Elevation <= here || !info.PassableFor(mounted: true) || info.DamageTaken > 1f) continue;
                    var at = map.CenterOf(x, y);
                    float d = math.distance(at, spot);
                    if (d > HighHoldRadius) continue;
                    found.Add((info.Elevation, d, y * map.Width + x, at));
                }
            if (found.Count == 0) return null;
            found.Sort((a, b) => a.Level != b.Level ? b.Level.CompareTo(a.Level) : a.Dist != b.Dist ? a.Dist.CompareTo(b.Dist) : a.Order.CompareTo(b.Order));
            for (int i = 0; i < found.Count && i < HighHoldChecks; i++)
                if (ClearLine(map, spot, found[i].At)) return found[i].At;
            return null;
        }
    }
}
