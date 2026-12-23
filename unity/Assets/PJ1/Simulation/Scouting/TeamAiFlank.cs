using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 어려움 AI 우회 공격 (설계 13-5): 같은 적 무리를 치는 부대가 둘 이상이면 첫 부대는 정면으로, 둘째·셋째는 적의 왼쪽·오른쪽 옆으로 돌아간다 (넷째부터 되풀이).
    /// 옆 지점에 닿은 부대는 적과 <see cref="FlankMinDistance"/> 안이라 다음 판단 때 바로 친다 → 따로 기억하거나 저장할 것이 없다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>적 무리 중심에서 옆 지점까지 거리 (m).</summary>
        public const float FlankOffset = 70f;

        /// <summary>적이 이보다 멀 때만 돌아간다 (m). 옆 지점에 선 부대가 다시 돌지 않게 <see cref="FlankOffset"/> 보다 넉넉히 커야 한다.</summary>
        public const float FlankMinDistance = 120f;

        public int FlanksIssued { get; private set; }

        /// <summary>같은 적을 치는 order 번째(0부터) 부대가 도는 쪽: 0 정면, 1 왼쪽, -1 오른쪽.</summary>
        public static int FlankSide(int order) => (order % 3) switch { 1 => 1, 2 => -1, _ => 0 };

        /// <summary>
        /// 돌아갈 옆 지점. 고른 쪽 길이 막혔으면 반대쪽을 보고, 둘 다 막혔거나 정면 몫이거나 가까우면 null (바로 친다).
        /// 부대에서 옆 지점, 옆 지점에서 적까지 곧은 길이 기병까지 모두 지나갈 수 있어야 한다 (흐름장이 정면으로 되돌아가는 우회를 막는다).
        /// </summary>
        public static float2? FlankPoint(TerrainMap map, float2 from, float2 enemy, int side)
        {
            float distance = math.distance(from, enemy);
            if (side == 0 || distance <= FlankMinDistance) return null;
            var dir = (enemy - from) / distance;
            var left = new float2(-dir.y, dir.x) * FlankOffset;
            foreach (int s in new[] { side, -side })
            {
                var point = enemy + left * s;
                if (ClearLine(map, from, point) && ClearLine(map, point, enemy)) return point;
            }
            return null;
        }

        static bool ClearLine(TerrainMap map, float2 a, float2 b)
        {
            int steps = (int)math.ceil(math.distance(a, b) / (map.CellSize * 0.5f));
            for (int i = 0; i <= steps; i++)
                if (!map.IsPassable(math.lerp(a, b, i / (float)math.max(steps, 1)), mounted: true)) return false;
            return true;
        }
    }
}
