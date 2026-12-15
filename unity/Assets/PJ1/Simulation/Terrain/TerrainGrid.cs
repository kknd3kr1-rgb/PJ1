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

        public static TerrainGrid From(TerrainMap map, Allocator allocator)
        {
            var grid = new TerrainGrid
            {
                Width = map.Width,
                Height = map.Height,
                CellSize = map.CellSize,
                Types = new NativeArray<byte>(map.Width * map.Height, allocator),
                Levels = new NativeArray<byte>(map.Width * map.Height, allocator),
            };
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int i = y * map.Width + x;
                    grid.Types[i] = (byte)map[x, y];
                    grid.Levels[i] = (byte)map.MountainLevelAt(x, y);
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
            return TerrainTable.Cell((TerrainType)Types[i], Levels[i]);
        }

        public TerrainInfo InfoAt(float2 p) => InfoAt(CellOf(p));

        public void Dispose()
        {
            if (Types.IsCreated) Types.Dispose();
            if (Levels.IsCreated) Levels.Dispose();
        }
    }
}
