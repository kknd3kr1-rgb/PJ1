using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 언덕 지킴 보너스 (사용자 결정 2026-12-26, docs/game-design.md 6장 "언덕 지킴 보너스"): 명령 없이 언덕(산 1단계 이상)에 자리 잡은
    /// 근접 병력은 그 언덕과 둘레 <see cref="Range"/> 안에서 주는 피해 ×<see cref="Bonus"/>, 받는 피해 ÷<see cref="Bonus"/>.
    /// 높이 보정(<see cref="CombatRules.HeightMultiplier"/>)에 더 곱한다. 내려가 싸워도 둘레 안이면 남는다.
    /// </summary>
    public static class HillGuardRules
    {
        public const float Bonus = 1.4f;

        /// <summary>언덕 가장자리에서 이 거리 (m) 안까지 보너스가 남는다.</summary>
        public const float Range = 10f;

        /// <summary>싸우지 않고 멈춰 있어야 자리 잡은 것으로 보는 시간 (초). 언덕을 치러 올라온 쪽이 싸우는 중에 바로 받지 않게 한다.</summary>
        public const float SettleSeconds = 3f;

        /// <summary>다시 확인하는 간격 (틱, 0.25초)과 그 안의 차례.</summary>
        public const int IntervalTicks = 15, Phase = 6;

        /// <summary>보너스를 받을 수 있는 병종: 근접 병력만 (정찰대·공성 병기·보급 수레 제외).</summary>
        public static bool CanGuard(in UnitStats stats, int typeId)
            => !stats.IsRanged && !stats.IsScout && stats.Siege == SiegeKind.None && typeId != SupplyCartRules.TypeId;

        /// <summary>
        /// 지키는 언덕 번호를 갱신한다 (0 = 없음). 명령을 받으면 지우고, 자리 잡고 서 있으면 지금 선 언덕으로 바꾸고 (언덕 밖이면 지움),
        /// 싸우는 동안에는 그대로 둔다.
        /// </summary>
        public static int NextHill(int hill, bool commanded, bool settled, int standingOn)
            => commanded ? 0 : settled ? standingOn : hill;

        /// <summary>싸우지 않고 서 있은 지 <see cref="SettleSeconds"/> 가 지났는지.</summary>
        public static bool Settled(bool hasTarget, bool moving, float sinceAttack, float sinceHit)
            => !hasTarget && !moving && sinceAttack >= SettleSeconds && sinceHit >= SettleSeconds;

        public static float Attack(bool guarding) => guarding ? Bonus : 1f;
        public static float Taken(bool guarding) => guarding ? 1f / Bonus : 1f;

        /// <summary>
        /// 칸마다 <see cref="Range"/> 안에서 가장 가까운 언덕 번호 (1부터, 없으면 0). 이어진 산 칸(대각선 포함)이 언덕 하나.
        /// 판을 시작할 때 한 번만 계산한다 (산은 판 중에 바뀌지 않는다).
        /// </summary>
        public static void FindHills(in TerrainGrid grid, NativeArray<int> hills)
        {
            int w = grid.Width, h = grid.Height;
            var queue = new NativeQueue<int>(Allocator.Temp);
            int count = 0;
            for (int i = 0; i < hills.Length; i++) hills[i] = 0;
            for (int start = 0; start < hills.Length; start++)
            {
                if (hills[start] != 0 || !IsHill(grid, start % w, start / w)) continue;
                hills[start] = ++count;
                queue.Enqueue(start);
                while (queue.TryDequeue(out int c))
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = c % w + dx, y = c / w + dy;
                            if (!IsHill(grid, x, y) || hills[y * w + x] != 0) continue;
                            hills[y * w + x] = count;
                            queue.Enqueue(y * w + x);
                        }
            }
            queue.Dispose();

            // 언덕 가장자리 칸마다 둘레 칸에 번호를 적는다 (여러 언덕이 닿으면 가까운 쪽)
            var best = new NativeArray<float>(hills.Length, Allocator.Temp);
            for (int i = 0; i < best.Length; i++) best[i] = float.MaxValue;
            int reach = (int)math.ceil(Range / grid.CellSize);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!IsHill(grid, x, y) || (IsHill(grid, x - 1, y) && IsHill(grid, x + 1, y) && IsHill(grid, x, y - 1) && IsHill(grid, x, y + 1))) continue;
                    int hill = hills[y * w + x];
                    for (int dy = -reach; dy <= reach; dy++)
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || IsHill(grid, nx, ny)) continue;
                            // 칸 가운데에서 언덕 칸 가장자리까지의 거리
                            float d = math.length(math.max(math.abs(new float2(dx, dy)) - 0.5f, 0f)) * grid.CellSize;
                            int n = ny * w + nx;
                            if (d > Range || d >= best[n]) continue;
                            best[n] = d;
                            hills[n] = hill;
                        }
                }
            best.Dispose();
        }

        static bool IsHill(in TerrainGrid grid, int x, int y)
            => x >= 0 && y >= 0 && x < grid.Width && y < grid.Height && grid.InfoAt(new int2(x, y)).Elevation >= 1;
    }

    [BurstCompile]
    struct FindHillsJob : IJob
    {
        [ReadOnly] public TerrainGrid Terrain;
        public NativeArray<int> Hills;
        public void Execute() => HillGuardRules.FindHills(Terrain, Hills);
    }
}
