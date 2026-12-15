using Unity.Mathematics;

namespace PJ1.Presentation
{
    /// <summary>지형 칸 종류 (core/TerrainMap 의 TerrainType 과 같은 순서). 지형 규칙이 Simulation 으로 옮겨지면 그쪽 것을 쓴다.</summary>
    public enum CellType : byte
    {
        Field, DirtRoad, PavedRoad, Forest, Mountain, Cliff, Valley, Canyon,
    }

    /// <summary>
    /// 화면이 그릴 지형 정보 (칸 격자). 지금은 <see cref="CreateDemo"/> 의 임시 맵으로 채운다.
    /// 지형 규칙(TerrainMap·MapGenerator)이 Simulation 으로 옮겨지면 거기서 채워 넘긴다.
    /// </summary>
    public sealed class TerrainData
    {
        public readonly int Width, Height;
        public readonly float CellSize;
        public readonly CellType[] Types;
        public readonly byte[] MountainLevels;   // 산 칸만 1~5

        public TerrainData(int width, int height, float cellSize)
        {
            Width = width; Height = height; CellSize = cellSize;
            Types = new CellType[width * height];
            MountainLevels = new byte[width * height];
        }

        public float HalfWidth => Width * CellSize * 0.5f;
        public float HalfHeight => Height * CellSize * 0.5f;
        public CellType this[int x, int y] => Types[y * Width + x];
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
        public int MountainLevelAt(int x, int y) => this[x, y] == CellType.Mountain ? math.clamp(MountainLevels[y * Width + x], 1, 5) : 0;

        /// <summary>임시 데모 맵: 잡음으로 언덕·숲·계곡을 놓고, 흙길·포장길을 하나씩 낸다 (화면 확인용).</summary>
        public static TerrainData CreateDemo(int cells = 256, float cellSize = 2f, uint seed = 12345)
        {
            var map = new TerrainData(cells, cells, cellSize);
            var rng = new Random(seed);
            float2 o1 = rng.NextFloat2() * 100f, o2 = rng.NextFloat2() * 100f, o3 = rng.NextFloat2() * 100f;
            for (int y = 0; y < cells; y++)
                for (int x = 0; x < cells; x++)
                {
                    float2 p = new float2(x, y);
                    float hill = noise.snoise((p + o1) * 0.02f) * 0.6f + noise.snoise((p + o1) * 0.05f) * 0.4f;
                    float wood = noise.snoise((p + o2) * 0.035f);
                    float river = math.abs(noise.snoise((p + o3) * 0.012f));
                    int i = y * cells + x;
                    if (hill > 0.25f)
                    {
                        int level = math.clamp((int)((hill - 0.25f) / 0.12f) + 1, 1, 5);
                        map.Types[i] = hill > 0.9f ? CellType.Cliff : CellType.Mountain;
                        map.MountainLevels[i] = (byte)level;
                    }
                    else if (river < 0.03f) map.Types[i] = CellType.Valley;
                    else if (wood > 0.35f) map.Types[i] = CellType.Forest;
                }

            // 길: 대각선 흙길 하나, 가로 포장길 하나 (산·절벽은 피하지 않고 덮는다. 데모용)
            for (int t = 0; t < cells; t++)
            {
                int dx = t, dy = (int)(cells * 0.15f + t * 0.7f + math.sin(t * 0.05f) * 10f);
                for (int w = 0; w < 2; w++) Paint(map, dx, dy + w, CellType.DirtRoad);
                int py = (int)(cells * 0.55f + math.sin(t * 0.03f) * 14f);
                for (int w = 0; w < 3; w++) Paint(map, t, py + w, CellType.PavedRoad);
            }
            return map;
        }

        private static void Paint(TerrainData map, int x, int y, CellType type)
        {
            if (!map.InBounds(x, y)) return;
            map.Types[y * map.Width + x] = type;
            map.MountainLevels[y * map.Width + x] = 0;
        }
    }
}
