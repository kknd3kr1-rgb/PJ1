using System;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 잡(Burst)에서 읽는 지형 사본. <see cref="TerrainMap"/> 과 같은 좌표 규칙 (원점 중심, 맵 밖은 절벽).
    /// 지형이 바뀌면 <see cref="From"/> 으로 다시 만든다.
    /// </summary>
    public struct TerrainGrid : IDisposable
    {
        public int Width, Height;
        public float CellSize;
        [ReadOnly] public NativeArray<byte> Types;
        [ReadOnly] public NativeArray<byte> Levels;   // 산 칸만 1~5, 나머지 0
        [ReadOnly] public NativeArray<byte> Blocked;  // 1 = 건물(산성 목책)이 막은 칸
        [ReadOnly] public NativeArray<byte> Gates;    // 닫힌 산성 성문 칸 = 주인 팀 + 1 (그 팀만 지나감), 0 = 열림·성문 아님

        [ReadOnly] public NativeArray<byte> Water;    // WaterKind (물줄기·여울·다리)

        public static TerrainGrid From(TerrainMap map, Allocator allocator)
        {
            var grid = new TerrainGrid
            {
                Width = map.Width,
                Height = map.Height,
                CellSize = map.CellSize,
                Types = new NativeArray<byte>(map.Width * map.Height, allocator),
                Levels = new NativeArray<byte>(map.Width * map.Height, allocator),
                Blocked = new NativeArray<byte>(map.Width * map.Height, allocator),
                Gates = new NativeArray<byte>(map.Width * map.Height, allocator),
                Water = new NativeArray<byte>(map.Width * map.Height, allocator),
            };
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int i = y * map.Width + x;
                    grid.Types[i] = (byte)map[x, y];
                    grid.Levels[i] = (byte)map.MountainLevelAt(x, y);
                    grid.Blocked[i] = (byte)(map.IsBlocked(x, y) ? 1 : 0);
                    grid.Gates[i] = map.GateAt(x, y);
                    grid.Water[i] = (byte)map.WaterAt(x, y);
                }
            return grid;
        }

        public bool IsCreated => Types.IsCreated;

        public float2 HalfSize => new float2(Width, Height) * CellSize * 0.5f;

        public bool InBounds(int2 c) => c.x >= 0 && c.y >= 0 && c.x < Width && c.y < Height;

        public int2 CellOf(float2 p) => (int2)math.floor((p + HalfSize) / CellSize);

        public float2 CenterOf(int2 c) => (new float2(c) + 0.5f) * CellSize - HalfSize;

        public TerrainInfo InfoAt(int2 c)
        {
            if (!InBounds(c)) return TerrainTable.Of(TerrainType.Cliff);
            int i = c.y * Width + c.x;
            var info = TerrainTable.Cell((TerrainType)Types[i], Levels[i]);
            if (Water[i] != 0) info = TerrainTable.WithWater(info, (WaterKind)Water[i]);
            if (Blocked[i] != 0) info.Passable = false;
            return info;
        }

        public TerrainInfo InfoAt(float2 p) => InfoAt(CellOf(p));

        /// <summary>이 팀이 이 칸에 들어갈 수 있는지 (닫힌 산성 성문은 주인 팀만). 지형 통행은 <see cref="IsPassable(float2, bool)"/> 로 따로 본다.</summary>
        public bool GateLets(float2 p, byte team)
        {
            var c = CellOf(p);
            if (!InBounds(c)) return true;
            byte g = Gates[c.y * Width + c.x];
            return g == 0 || g == team + 1;
        }

        public bool IsPassable(int2 c, bool mounted) => InfoAt(c).PassableFor(mounted);

        public bool IsPassable(float2 p, bool mounted) => InfoAt(p).PassableFor(mounted);

        /// <summary>1m 이동 비용 = 1 / 속도 배율 (통행 불가·맵 밖 = +∞). <see cref="TerrainMap.CostGrid"/> 와 같은 값.</summary>
        public float CellCost(int2 c, bool mounted)
        {
            var info = InfoAt(c);
            if (!info.PassableFor(mounted)) return float.PositiveInfinity;
            float speed = info.SpeedFor(mounted);
            return speed > 0f ? 1f / speed : float.PositiveInfinity;
        }

        /// <summary>가장 가까운 통행 가능 지점 (<see cref="TerrainMap.NearestPassable"/> 과 같은 규칙).</summary>
        public float2 NearestPassable(float2 p, bool mounted)
        {
            if (IsPassable(p, mounted)) return p;
            var c = CellOf(p);
            int maxR = math.max(Width, Height);
            for (int r = 1; r < maxR; r++)
            {
                bool found = false;
                float2 best = default;
                float bestDist = float.MaxValue;
                for (int y = c.y - r; y <= c.y + r; y++)
                    for (int x = c.x - r; x <= c.x + r; x++)
                    {
                        if (math.max(math.abs(x - c.x), math.abs(y - c.y)) != r) continue;
                        var cell = new int2(x, y);
                        if (!InBounds(cell) || !IsPassable(cell, mounted)) continue;
                        var center = CenterOf(cell);
                        float d = math.distancesq(center, p);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = center;
                            found = true;
                        }
                    }
                if (found) return best;
            }
            return p;
        }

        /// <summary>a→b 직선이 통행 가능한 칸만 지나는지 (<see cref="Pathfinder.IsLinePassable"/> 와 같은 규칙).</summary>
        public bool IsLinePassable(float2 a, float2 b, bool mounted)
        {
            float length = math.distance(a, b);
            int samples = math.max(1, (int)math.ceil(length / (CellSize * 0.5f)));
            for (int s = 0; s <= samples; s++)
                if (!IsPassable(a + (b - a) * (s / (float)samples), mounted)) return false;
            return true;
        }

        /// <summary>
        /// a→b 를 직선으로 가도 되는지: 통행 가능하고 출발 칸보다 느린 지형을 지나지 않는다
        /// (<see cref="Pathfinder.IsDirectRouteOk"/> 와 같은 규칙).
        /// </summary>
        public bool IsDirectRouteOk(float2 a, float2 b, bool mounted)
        {
            float limit = CellCost(CellOf(a), mounted) + 1e-4f;
            float length = math.distance(a, b);
            int samples = math.max(1, (int)math.ceil(length / (CellSize * 0.25f)));
            for (int s = 0; s <= samples; s++)
            {
                var c = CellOf(a + (b - a) * (s / (float)samples));
                if (!InBounds(c) || !(CellCost(c, mounted) <= limit)) return false;
            }
            return true;
        }

        public void Dispose()
        {
            if (Types.IsCreated) Types.Dispose();
            if (Levels.IsCreated) Levels.Dispose();
            if (Blocked.IsCreated) Blocked.Dispose();
            if (Gates.IsCreated) Gates.Dispose();
            if (Water.IsCreated) Water.Dispose();
        }
    }
}
