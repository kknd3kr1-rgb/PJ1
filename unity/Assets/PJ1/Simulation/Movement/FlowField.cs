using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>흐름장 하나의 요약 (목표·병종·완성 여부). 비용 배열은 <see cref="FlowFieldSet"/> 이 따로 담는다.</summary>
    public struct FlowFieldHeader
    {
        public int2 GoalCell;
        public float2 Goal;
        public bool Mounted;

        /// <summary>탐색 한도 없이 끝까지 계산했는지. false 면 한도 밖 칸은 "갈 수 없음" 이 아니라 "계산 안 함" 이다.</summary>
        public bool Complete;

        /// <summary>계산이 끝나 유닛이 따를 수 있는지 (다른 스레드에서 만드는 동안 false).</summary>
        public bool Ready;

        /// <summary>계산할 때 쓴 비용 한도 (저장·불러오기 때 같은 한도로 다시 계산한다).</summary>
        public float MaxCost;
    }

    /// <summary>
    /// 흐름장: 목표 지점에서 거꾸로 모든 칸까지의 이동 비용을 한 번 계산해 두고,
    /// 각 유닛은 "지금 칸에서 비용이 가장 낮은 이웃 칸" 으로만 가면 목표에 닿는다.
    /// 수천 유닛이 같은 명령을 받아도 길찾기는 한 번(보병용·기병용 각각)만 한다. (core FlowField 와 같은 규칙)
    /// </summary>
    public static class FlowFieldBuilder
    {
        /// <summary>이웃 8칸 방향. 앞 4개는 직선, 뒤 4개는 대각선 (core 와 같은 순서).</summary>
        public static int2 Direction(int k)
        {
            switch (k)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(-1, 0);
                case 2: return new int2(0, 1);
                case 3: return new int2(0, -1);
                case 4: return new int2(1, 1);
                case 5: return new int2(1, -1);
                case 6: return new int2(-1, 1);
                default: return new int2(-1, -1);
            }
        }

        static float StepCost(int k) => k < 4 ? 1f : 1.41421f;

        struct HeapNode
        {
            public int Index;
            public float Priority;
        }

        /// <summary>
        /// goal 까지의 비용을 cost(칸 수 길이)에 채운다. maxCost(1m 기준 거리 × 지형 비용)를 넘는 칸은 계산하지 않는다.
        /// 비용 값은 꺼내는 순서와 상관없이 같으므로 core 와 같은 결과가 나온다.
        /// </summary>
        public static FlowFieldHeader Build(in TerrainGrid map, float2 goal, bool mounted, float maxCost, NativeArray<float> cost)
        {
            bool complete = true;
            goal = map.NearestPassable(goal, mounted);
            int2 g = map.CellOf(goal);
            int w = map.Width, h = map.Height;
            float cs = map.CellSize;

            // 끝까지 계산할 때(이동 흐름장)만 칸 비용을 미리 다 구해 둔다.
            // 한도가 있는 추격 흐름장은 닿는 칸만 그때그때 구해 온 맵 복사를 피한다 (값은 같다).
            bool precompute = float.IsPositiveInfinity(maxCost);
            var cellCost = precompute ? new NativeArray<float>(w * h, Allocator.Temp, NativeArrayOptions.UninitializedMemory) : default;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (precompute) cellCost[y * w + x] = map.CellCost(new int2(x, y), mounted);
                    cost[y * w + x] = float.PositiveInfinity;
                }

            var off = new NativeArray<int>(8, Allocator.Temp);
            var step = new NativeArray<float>(8, Allocator.Temp);
            for (int k = 0; k < 8; k++)
            {
                var d = Direction(k);
                off[k] = d.y * w + d.x;
                step[k] = StepCost(k) * cs;
            }

            var heap = new NativeList<HeapNode>(w * 4, Allocator.Temp);
            if (map.InBounds(g))
            {
                int gi = g.y * w + g.x;
                cost[gi] = 0f;
                Push(ref heap, gi, 0f);
            }

            while (heap.Length > 0)
            {
                var top = Pop(ref heap);
                int index = top.Index;
                float c = top.Priority;
                if (c > cost[index]) continue;
                int y = index / w, x = index - y * w;
                // 이웃에서 이 칸으로 들어오는 비용 = 이 칸의 지형 비용
                float enterCost = EnterCost(map, cellCost, precompute, index, w, mounted);
                bool interior = x > 0 && y > 0 && x < w - 1 && y < h - 1;

                for (int k = 0; k < 8; k++)
                {
                    var d = Direction(k);
                    if (!interior && ((uint)(x + d.x) >= (uint)w || (uint)(y + d.y) >= (uint)h)) continue;
                    int ni = index + off[k];
                    if (float.IsPositiveInfinity(EnterCost(map, cellCost, precompute, ni, w, mounted))) continue;
                    // 대각선은 양옆 두 칸이 모두 통행 가능할 때만 (모서리 끼임 방지)
                    if (k >= 4 && (float.IsPositiveInfinity(EnterCost(map, cellCost, precompute, index + d.x, w, mounted))
                                   || float.IsPositiveInfinity(EnterCost(map, cellCost, precompute, index + d.y * w, w, mounted)))) continue;

                    float next = c + step[k] * enterCost;
                    if (next >= cost[ni]) continue;
                    if (next > maxCost)
                    {
                        complete = false;
                        continue;
                    }
                    cost[ni] = next;
                    Push(ref heap, ni, next);
                }
            }

            heap.Dispose();
            off.Dispose();
            step.Dispose();
            if (precompute) cellCost.Dispose();
            return new FlowFieldHeader { GoalCell = g, Goal = goal, Mounted = mounted, Complete = complete, Ready = true, MaxCost = maxCost };
        }

        /// <summary>칸 번호의 지형 비용: 미리 구해 두었으면 그 값, 아니면 지형에서 바로 구한다.</summary>
        static float EnterCost(in TerrainGrid map, NativeArray<float> cellCost, bool precompute, int index, int w, bool mounted)
        {
            if (precompute) return cellCost[index];
            int y = index / w;
            return map.CellCost(new int2(index - y * w, y), mounted);
        }

        static void Push(ref NativeList<HeapNode> heap, int index, float priority)
        {
            heap.Add(new HeapNode { Index = index, Priority = priority });
            int i = heap.Length - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (heap[parent].Priority <= priority) break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = new HeapNode { Index = index, Priority = priority };
        }

        static HeapNode Pop(ref NativeList<HeapNode> heap)
        {
            var top = heap[0];
            var last = heap[heap.Length - 1];
            heap.RemoveAt(heap.Length - 1);
            int n = heap.Length;
            if (n == 0) return top;
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= n) break;
                if (child + 1 < n && heap[child + 1].Priority < heap[child].Priority) child++;
                if (heap[child].Priority >= last.Priority) break;
                heap[i] = heap[child];
                i = child;
            }
            heap[i] = last;
            return top;
        }
    }

    /// <summary>흐름장을 다른 스레드에서 만든다 (이동 명령 뒤 정해진 틱에 붙인다).</summary>
    [BurstCompile]
    public struct FlowFieldJob : IJob
    {
        [ReadOnly] public TerrainGrid Terrain;
        public float2 Goal;
        public bool Mounted;
        public float MaxCost;
        public NativeArray<float> Cost;
        public NativeArray<FlowFieldHeader> Header;   // 길이 1

        public void Execute()
        {
            Header[0] = FlowFieldBuilder.Build(Terrain, Goal, Mounted, MaxCost, Cost);
        }
    }

    /// <summary>
    /// 여러 흐름장을 칸 수 단위 묶음으로 담은 읽기 전용 모음. 유닛은 칸 번호(slot)로 자기 흐름장을 가리킨다.
    /// </summary>
    public struct FlowFieldSet
    {
        [ReadOnly] public NativeArray<FlowFieldHeader> Headers;
        [ReadOnly] public NativeArray<float> Costs;
        public int CellCount;

        public bool IsReady(int slot) => slot >= 0 && slot < Headers.Length && Headers[slot].Ready;

        public float2 Goal(int slot) => Headers[slot].Goal;

        public bool IsComplete(int slot) => Headers[slot].Complete;

        /// <summary>이 위치에서 목표까지 남은 비용 (갈 수 없거나 계산 범위 밖이면 +∞).</summary>
        public float CostAt(int slot, in TerrainGrid map, float2 pos)
        {
            var c = map.CellOf(pos);
            return map.InBounds(c) ? Costs[slot * CellCount + c.y * map.Width + c.x] : float.PositiveInfinity;
        }

        /// <summary>이 칸에서 목표까지 갈 수 있는지.</summary>
        public bool Reachable(int slot, in TerrainGrid map, float2 pos) => !float.IsPositiveInfinity(CostAt(slot, map, pos));

        /// <summary>
        /// pos 에서 다음으로 향할 지점. 목표 칸이면 목표 지점, 갈 수 없는 칸이면 목표 지점을 돌려준다.
        /// 비용이 같으면 칸 중심이 목표에 더 가까운 쪽 — 이웃 순서로 고르면 방향에 따라 길이 달라져 좌우 대칭이 깨진다.
        /// </summary>
        public float2 NextWaypoint(int slot, in TerrainGrid map, float2 pos)
        {
            var header = Headers[slot];
            var c = map.CellOf(pos);
            if (math.all(c == header.GoalCell) || !map.InBounds(c)) return header.Goal;

            int w = map.Width;
            int baseIndex = slot * CellCount;
            float here = Costs[baseIndex + c.y * w + c.x];
            if (float.IsPositiveInfinity(here)) return header.Goal;

            int2 best = c;
            float bestCost = here, bestGoalDist = float.PositiveInfinity;
            for (int k = 0; k < 8; k++)
            {
                var d = FlowFieldBuilder.Direction(k);
                var n = c + d;
                if (!map.InBounds(n)) continue;
                if (d.x != 0 && d.y != 0 && (!map.IsPassable(new int2(c.x + d.x, c.y), header.Mounted) || !map.IsPassable(new int2(c.x, c.y + d.y), header.Mounted))) continue;
                float cc = Costs[baseIndex + n.y * w + n.x];
                if (cc > bestCost) continue;
                float goalDist = math.distancesq(map.CenterOf(n), header.Goal);
                if (cc < bestCost || goalDist < bestGoalDist)
                {
                    bestCost = cc;
                    bestGoalDist = goalDist;
                    best = n;
                }
            }

            if (math.all(best == header.GoalCell)) return header.Goal;
            return map.CenterOf(best);
        }
    }
}
