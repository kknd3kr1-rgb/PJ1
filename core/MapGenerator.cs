using System.Numerics;

namespace PJ1.Core;

/// <summary>랜덤 맵 생성 옵션.</summary>
public sealed record MapGenOptions
{
    public int Width { get; init; } = 60;
    public int Height { get; init; } = 60;
    public float CellSize { get; init; } = 2f;
    public int Seed { get; init; }

    /// <summary>
    /// 반드시 평지로 만들 영역 (중심, 반경 m). 스타팅 지점 주변 등.
    /// 조건을 더 걸 때는 이 레코드에 항목을 추가하고 <see cref="MapGenerator"/> 의 단계에 반영한다.
    /// </summary>
    public IReadOnlyList<(Vector2 Center, float Radius)> FlatZones { get; init; } = Array.Empty<(Vector2, float)>();

    /// <summary>높이 노이즈에서 이 값 이상이면 산 (0~1).</summary>
    public float MountainLevel { get; init; } = 0.75f;

    /// <summary>높이 노이즈에서 이 값 이하이면 계곡 (0~1).</summary>
    public float ValleyLevel { get; init; } = 0.22f;

    /// <summary>습도 노이즈에서 이 값 이상인 들판은 숲 (0~1).</summary>
    public float ForestLevel { get; init; } = 0.62f;

    /// <summary>절벽 능선 개수 범위.</summary>
    public int MinRidges { get; init; } = 1;
    public int MaxRidges { get; init; } = 3;
}

/// <summary>
/// 시드 기반 랜덤 맵 생성. 같은 시드면 항상 같은 맵이 나온다.
/// 단계: ① 높이·습도 노이즈로 산·계곡·숲 ② 절벽 능선과 그 사이 협곡 ③ 도로
///       ④ 평지 강제 영역 ⑤ 고립된 지역을 협곡으로 이어 모든 통행 가능 칸이 연결되게 보장.
/// </summary>
public static class MapGenerator
{
    private static readonly (int Dx, int Dy)[] Dirs4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public static TerrainMap Generate(MapGenOptions o)
    {
        var rng = new Random(o.Seed);
        var map = new TerrainMap(o.Width, o.Height, o.CellSize, TerrainType.Field);

        // 노이즈 크기는 맵 크기에 비례 (60칸 맵에서 14칸·9칸 간격)
        var elevation = FractalNoise(rng, o.Width, o.Height, cellsPerLattice: MathF.Max(8f, o.Width / 4.3f), octaves: 3);
        var moisture = FractalNoise(rng, o.Width, o.Height, cellsPerLattice: MathF.Max(6f, o.Width / 6.7f), octaves: 2);

        // ① 산·계곡·숲
        for (int y = 0; y < o.Height; y++)
        {
            for (int x = 0; x < o.Width; x++)
            {
                float e = elevation[x, y];
                if (e >= o.MountainLevel) map[x, y] = TerrainType.Mountain;
                else if (e <= o.ValleyLevel) map[x, y] = TerrainType.Valley;
                else if (moisture[x, y] >= o.ForestLevel) map[x, y] = TerrainType.Forest;
            }
        }

        // 산 높이 단계: 산 경계(1단계)에서 이 맵의 가장 높은 봉우리(5단계)까지 고르게 나눈다
        float peak = o.MountainLevel;
        for (int y = 0; y < o.Height; y++)
            for (int x = 0; x < o.Width; x++)
                if (map[x, y] == TerrainType.Mountain) peak = MathF.Max(peak, elevation[x, y]);
        float span = MathF.Max(1e-4f, peak - o.MountainLevel);
        for (int y = 0; y < o.Height; y++)
            for (int x = 0; x < o.Width; x++)
                if (map[x, y] == TerrainType.Mountain)
                    map.SetMountainLevel(x, y, 1 + (int)((elevation[x, y] - o.MountainLevel) / span * TerrainMap.MaxMountainLevel));

        // ② 절벽 능선 + 협곡 틈
        int ridges = rng.Next(o.MinRidges, o.MaxRidges + 1);
        for (int i = 0; i < ridges; i++) AddRidgeWithCanyon(map, rng);

        // ③ 도로: 동서를 잇는 포장도로 하나, 남북 가장자리에서 들어오는 흙도로 둘
        var pavedFrom = map.CenterOf(0, rng.Next(o.Height / 4, o.Height * 3 / 4));
        var pavedTo = map.CenterOf(o.Width - 1, rng.Next(o.Height / 4, o.Height * 3 / 4));
        var pavedCells = PaintRoad(map, pavedFrom, pavedTo, TerrainType.PavedRoad, width: 2);

        for (int i = 0; i < 2; i++)
        {
            int edgeY = i == 0 ? 0 : o.Height - 1;
            var from = map.CenterOf(rng.Next(o.Width / 5, o.Width * 4 / 5), edgeY);
            var join = pavedCells.Count > 0 ? pavedCells[rng.Next(pavedCells.Count)] : map.CenterOf(o.Width / 2, o.Height / 2);
            PaintRoad(map, from, join, TerrainType.DirtRoad, width: 1);
        }

        // ④ 평지 강제 영역 (도로는 남긴다)
        foreach (var (center, radius) in o.FlatZones)
        {
            for (int y = 0; y < o.Height; y++)
            {
                for (int x = 0; x < o.Width; x++)
                {
                    if (Vector2.Distance(map.CenterOf(x, y), center) > radius) continue;
                    if (map[x, y] is TerrainType.PavedRoad or TerrainType.DirtRoad) continue;
                    map[x, y] = TerrainType.Field;
                }
            }
        }

        // ⑤ 연결 보장
        ConnectRegions(map);
        return map;
    }

    /// <summary>
    /// 무작위로 꺾이는 두 칸 두께의 절벽 능선을 긋고, 능선을 가로지르는 좁은 협곡 틈을 1~2개 낸다.
    /// </summary>
    private static void AddRidgeWithCanyon(TerrainMap map, Random rng)
    {
        int length = rng.Next(map.Width / 5, map.Width * 2 / 5);   // 짧게: 긴 능선은 우회가 너무 길어진다
        float x = rng.Next(map.Width / 6, map.Width * 5 / 6);
        float y = rng.Next(map.Height / 6, map.Height * 5 / 6);
        float angle = (float)(rng.NextDouble() * Math.PI * 2);

        var cells = new List<(int X, int Y)>();
        for (int i = 0; i < length; i++)
        {
            int cx = (int)MathF.Round(x), cy = (int)MathF.Round(y);
            // 진행 방향에 수직으로 두 칸 두께
            int px = (int)MathF.Round(-MathF.Sin(angle)), py = (int)MathF.Round(MathF.Cos(angle));
            foreach (var c in new[] { (cx, cy), (cx + px, cy + py) })
            {
                if (!map.InBounds(c.Item1, c.Item2)) continue;
                map[c.Item1, c.Item2] = TerrainType.Cliff;
                cells.Add(c);
            }
            angle += (float)(rng.NextDouble() - 0.5) * 0.5f;
            x += MathF.Cos(angle);
            y += MathF.Sin(angle);
        }
        if (cells.Count == 0) return;

        // 협곡 틈: 능선 위 임의 지점에서 반경 1.5칸 안의 절벽을 협곡으로
        int gaps = rng.Next(1, 3);
        for (int g = 0; g < gaps; g++)
        {
            var (gx, gy) = cells[rng.Next(cells.Count)];
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (dx * dx + dy * dy <= 2 && map[gx + dx, gy + dy] == TerrainType.Cliff)
                        map[gx + dx, gy + dy] = TerrainType.Canyon;
        }
    }

    /// <summary>길찾기 경로를 따라 도로를 칠한다. 절벽은 피하고, 칠한 칸 중심 목록을 돌려준다.</summary>
    private static List<Vector2> PaintRoad(TerrainMap map, Vector2 from, Vector2 to, TerrainType road, int width)
    {
        var painted = new List<Vector2>();
        var path = Pathfinder.FindPath(map, from, to, mounted: false);
        if (path.Count == 0) return painted;

        var prev = from;
        foreach (var point in path)
        {
            float length = Vector2.Distance(prev, point);
            int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.5f)));
            for (int s = 0; s <= samples; s++)
            {
                var (cx, cy) = map.CellOf(Vector2.Lerp(prev, point, s / (float)samples));
                for (int dy = 0; dy < width; dy++)
                {
                    for (int dx = 0; dx < width; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (!map.InBounds(x, y) || !map.IsPassable(x, y)) continue;
                        // 포장도로 위에 흙도로를 덮어쓰지 않는다
                        if (road == TerrainType.DirtRoad && map[x, y] == TerrainType.PavedRoad) continue;
                        map[x, y] = road;
                        painted.Add(map.CenterOf(x, y));
                    }
                }
            }
            prev = point;
        }
        return painted;
    }

    /// <summary>
    /// 통행 가능한 칸들이 하나로 이어지도록, 가장 큰 지역이 아닌 지역에서
    /// 통행 불가 칸을 지나 가장 큰 지역까지 가는 최단 경로를 협곡으로 뚫는다 (4방향 연결 기준).
    /// </summary>
    private static void ConnectRegions(TerrainMap map)
    {
        while (true)
        {
            var labels = LabelRegions(map, out int regionCount, out int largest);
            if (regionCount <= 1) return;

            // 가장 큰 지역이 아닌 첫 지역에서 BFS: 가장 큰 지역에 닿을 때까지
            int source = Enumerable.Range(0, regionCount).First(r => r != largest);
            var queue = new Queue<(int X, int Y)>();
            var cameFrom = new Dictionary<(int, int), (int, int)>();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (labels[x, y] == source)
                    {
                        queue.Enqueue((x, y));
                        cameFrom[(x, y)] = (-1, -1);
                    }

            (int X, int Y)? reached = null;
            while (queue.Count > 0 && reached is null)
            {
                var cell = queue.Dequeue();
                foreach (var (dx, dy) in Dirs4)
                {
                    var next = (X: cell.X + dx, Y: cell.Y + dy);
                    if (!map.InBounds(next.X, next.Y) || cameFrom.ContainsKey(next)) continue;
                    cameFrom[next] = cell;
                    if (labels[next.X, next.Y] == largest)
                    {
                        reached = next;
                        break;
                    }
                    queue.Enqueue(next);
                }
            }
            if (reached is null) return;   // 이론상 없음 (맵 안은 모두 이어져 있음)

            // 되짚으며 통행 불가 칸을 협곡으로
            var cur = cameFrom[reached.Value];
            while (cur != (-1, -1))
            {
                if (!map.IsPassable(cur.Item1, cur.Item2)) map[cur.Item1, cur.Item2] = TerrainType.Canyon;
                cur = cameFrom[cur];
            }
        }
    }

    /// <summary>통행 가능 칸의 연결 지역 번호 (통행 불가는 -1).</summary>
    public static int[,] LabelRegions(TerrainMap map, out int regionCount, out int largestRegion)
    {
        var labels = new int[map.Width, map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                labels[x, y] = -1;

        regionCount = 0;
        largestRegion = -1;
        int largestSize = 0;

        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                if (labels[x, y] != -1 || !map.IsPassable(x, y)) continue;

                int region = regionCount++;
                int size = 0;
                var stack = new Stack<(int X, int Y)>();
                stack.Push((x, y));
                labels[x, y] = region;
                while (stack.Count > 0)
                {
                    var (cx, cy) = stack.Pop();
                    size++;
                    foreach (var (dx, dy) in Dirs4)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (!map.InBounds(nx, ny) || labels[nx, ny] != -1 || !map.IsPassable(nx, ny)) continue;
                        labels[nx, ny] = region;
                        stack.Push((nx, ny));
                    }
                }

                if (size > largestSize)
                {
                    largestSize = size;
                    largestRegion = region;
                }
            }
        }
        return labels;
    }

    /// <summary>값 노이즈 여러 겹을 더해 0~1 로 정규화한 격자.</summary>
    private static float[,] FractalNoise(Random rng, int width, int height, float cellsPerLattice, int octaves)
    {
        var result = new float[width, height];
        float amplitude = 1f, scale = cellsPerLattice;
        for (int o = 0; o < octaves; o++)
        {
            int lw = (int)MathF.Ceiling(width / scale) + 2;
            int lh = (int)MathF.Ceiling(height / scale) + 2;
            var lattice = new float[lw, lh];
            for (int y = 0; y < lh; y++)
                for (int x = 0; x < lw; x++)
                    lattice[x, y] = (float)rng.NextDouble();

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float fx = x / scale, fy = y / scale;
                    int ix = (int)fx, iy = (int)fy;
                    float tx = Smooth(fx - ix), ty = Smooth(fy - iy);
                    float top = Lerp(lattice[ix, iy], lattice[ix + 1, iy], tx);
                    float bottom = Lerp(lattice[ix, iy + 1], lattice[ix + 1, iy + 1], tx);
                    result[x, y] += Lerp(top, bottom, ty) * amplitude;
                }
            }
            amplitude *= 0.5f;
            scale *= 0.5f;
        }

        float min = float.MaxValue, max = float.MinValue;
        foreach (float v in result)
        {
            min = MathF.Min(min, v);
            max = MathF.Max(max, v);
        }
        float range = max - min > 1e-6f ? max - min : 1f;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                result[x, y] = (result[x, y] - min) / range;
        return result;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
