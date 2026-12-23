using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>고도를 높이 단계로 나누는 방식.</summary>
    public enum RealTerrainLevelMode
    {
        /// <summary>높이 순위로 나눈다: 어느 지역이든 계곡·평지·산이 정해진 비율로 고르게 생긴다.</summary>
        Rank,

        /// <summary>실제 높이(m)로 나눈다: 평평한 곳은 평지로, 험한 곳만 산·계곡이 된다.</summary>
        Absolute,
    }

    /// <summary>실제 고도 자료를 단계 지형으로 바꿀 때의 설정.</summary>
    public sealed class RealTerrainOptions
    {
        /// <summary>단계 나누는 방식. 기본은 높이 순위.</summary>
        public RealTerrainLevelMode Mode = RealTerrainLevelMode.Rank;

        /// <summary>[실제 높이 방식] 산 한 단계의 높이 (m). 중간 높이보다 이만큼 높을 때마다 한 단계씩 오른다.</summary>
        public float MetersPerLevel = 150f;

        /// <summary>[실제 높이 방식] 중간 높이보다 이만큼(m) 이상 낮은 곳은 계곡.</summary>
        public float ValleyDepthMeters = 30f;

        /// <summary>만들 맵의 칸 수 (가로·세로).</summary>
        public int Width = 512;
        public int Height = 512;
        public float CellSize = 2f;

        /// <summary>원본 고도 격자에서 잘라 쓸 영역 (원본 칸 단위). 크기 0 이면 원본 전체.</summary>
        public int SourceX;
        public int SourceY;
        public int SourceWidth;
        public int SourceHeight;

        /// <summary>[높이 순위 방식] 가장 낮은 칸 중 이 비율을 계곡(-1)으로 만든다.</summary>
        public float ValleyFraction = 0.06f;

        /// <summary>[높이 순위 방식] 낮은 쪽부터 이 비율까지는 평지(0), 그보다 높으면 산(1~5).</summary>
        public float FieldFraction = 0.6f;

        /// <summary>
        /// 원본에서 이웃 칸과의 기울기(높이 차 ÷ 거리)가 이보다 가파른 산 칸은 절벽으로 만든다. 0 이면 절벽 없음.
        /// 절벽에 갇힌 작은 땅(맵의 1% 이하)은 절벽으로 메우고, 그보다 큰 땅이 갈라지면 절벽을 모두 되돌린다.
        /// </summary>
        public float CliffSlope = 1.2f;

        /// <summary>원본 고도 격자 한 칸의 실제 간격 (m). SRTM3 ≈ 90, SRTM1 ≈ 30.</summary>
        public float SourceCellMeters = 90f;

        /// <summary>반드시 평지로 만들 영역 (중심, 반경 m). 스타팅 지점 주변 등. 둘레의 산은 한 단계씩 낮아지며 이어진다.</summary>
        public (float2 Center, float Radius)[] FlatZones = Array.Empty<(float2, float)>();

        /// <summary>설정 사본 (일부만 바꿔 다시 쓸 때).</summary>
        public RealTerrainOptions Clone() => (RealTerrainOptions)MemberwiseClone();
    }

    /// <summary>
    /// 공개 고도 자료(SRTM .hgt 등)를 게임의 단계 지형(<see cref="TerrainMap"/>)으로 바꾼다 (core/RealTerrainImport.cs 명세).
    /// 높이 순위 또는 실제 높이(<see cref="RealTerrainLevelMode"/>)로 계곡·평지·산 1~5 단계를 나누고,
    /// 이웃 칸끼리 두 단계 이상 차이 나지 않게 다듬는다. 숲·도로·강은 고도 자료에 없으므로 만들지 않는다.
    /// </summary>
    public static class RealTerrainImport
    {
        /// <summary>SRTM .hgt 의 빈 값 (자료 없음).</summary>
        public const short HgtVoid = -32768;

        /// <summary>
        /// SRTM .hgt 바이트를 읽는다. 형식: 정사각형 N×N, 빅엔디안 16비트 정수(m), 첫 줄이 북쪽.
        /// (SRTM3 = 1201, SRTM1 = 3601). 빈 값은 주변 값으로 채운다.
        /// </summary>
        public static float[] ReadHgt(byte[] bytes, out int size)
        {
            if (bytes.Length % 2 != 0) throw new FormatException("hgt 크기가 홀수 바이트입니다.");
            int count = bytes.Length / 2;
            size = (int)Math.Round(Math.Sqrt(count));
            if (size < 2 || size * size != count) throw new FormatException($"hgt 가 정사각형이 아닙니다 (값 {count}개).");

            var heights = new float[count];
            var known = new bool[count];
            for (int i = 0; i < count; i++)
            {
                short v = (short)((bytes[2 * i] << 8) | bytes[2 * i + 1]);
                known[i] = v != HgtVoid;
                heights[i] = known[i] ? v : 0f;
            }
            FillVoids(heights, known, size, size);
            return heights;
        }

        /// <summary>
        /// 파일에서 .hgt 를 읽어 바로 지형으로 바꾼다. hgt 는 첫 줄이 북쪽이므로 행을 뒤집어 맵 위쪽(y 큰 쪽)이 북쪽이 되게 한다
        /// (뒤집지 않으면 남북이 바뀐 거울상).
        /// </summary>
        public static TerrainMap FromHgtFile(string path, RealTerrainOptions options)
        {
            var heights = FlipRows(ReadHgt(File.ReadAllBytes(path), out int size), size, size);
            return FromHeights(heights, size, size, options);
        }

        /// <summary>행 우선 격자의 위아래를 뒤집은 새 배열.</summary>
        public static float[] FlipRows(float[] grid, int width, int height)
        {
            var flipped = new float[grid.Length];
            for (int y = 0; y < height; y++)
                Array.Copy(grid, (height - 1 - y) * width, flipped, y * width, width);
            return flipped;
        }

        /// <summary>고도 격자(m, 행 우선, 첫 줄이 맵 y=0)를 단계 지형으로 바꾼다.</summary>
        public static TerrainMap FromHeights(float[] heights, int srcWidth, int srcHeight, RealTerrainOptions o)
        {
            if (heights.Length != srcWidth * srcHeight) throw new ArgumentException("고도 배열 크기가 맞지 않습니다.", nameof(heights));
            int cropW = o.SourceWidth > 0 ? o.SourceWidth : srcWidth - o.SourceX;
            int cropH = o.SourceHeight > 0 ? o.SourceHeight : srcHeight - o.SourceY;
            if (o.SourceX < 0 || o.SourceY < 0 || cropW < 2 || cropH < 2 || o.SourceX + cropW > srcWidth || o.SourceY + cropH > srcHeight)
                throw new ArgumentOutOfRangeException(nameof(o), "잘라 쓸 영역이 원본 밖입니다.");

            int w = o.Width, h = o.Height;
            var resampled = Resample(heights, srcWidth, o.SourceX, o.SourceY, cropW, cropH, w, h);

            var sorted = (float[])resampled.Clone();
            Array.Sort(sorted);

            // 단계: -1 계곡, 0 평지, 1~5 산
            var level = o.Mode == RealTerrainLevelMode.Absolute ? AbsoluteLevels(resampled, sorted, o) : RankLevels(resampled, sorted, o);
            var flat = FlattenZones(level, w, h, o);
            LimitMountainSteps(level, w, h);

            var map = new TerrainMap(w, h, o.CellSize);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int l = level[y * w + x];
                    if (l < 0) map[x, y] = TerrainType.Valley;
                    else if (l > 0)
                    {
                        map[x, y] = TerrainType.Mountain;
                        map.SetMountainLevel(x, y, l);
                    }
                }

            // 기울기는 실제 거리로 본다: 보간 뒤 한 칸 = 원본 칸 간격 × (잘라 낸 폭 ÷ 맵 폭)
            if (o.CliffSlope > 0f) AddCliffs(map, resampled, level, flat, o.SourceCellMeters * (cropW - 1) / Math.Max(w - 1, 1), o.CliffSlope);
            Waterways.Mark(map);   // 물줄기·여울 (설계 13-12)
            return map;
        }

        /// <summary>평지 강제 영역 안의 칸을 평지(0)로 만든다. 돌려주는 배열은 칸별 강제 평지 여부.</summary>
        private static bool[] FlattenZones(int[] level, int w, int h, RealTerrainOptions o)
        {
            var flat = new bool[w * h];
            float halfW = w * o.CellSize / 2f, halfH = h * o.CellSize / 2f;
            foreach (var (center, radius) in o.FlatZones)
            {
                int x0 = Math.Max(0, (int)MathF.Floor((center.x - radius + halfW) / o.CellSize));
                int x1 = Math.Min(w - 1, (int)MathF.Floor((center.x + radius + halfW) / o.CellSize));
                int y0 = Math.Max(0, (int)MathF.Floor((center.y - radius + halfH) / o.CellSize));
                int y1 = Math.Min(h - 1, (int)MathF.Floor((center.y + radius + halfH) / o.CellSize));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var c = new float2((x + 0.5f) * o.CellSize - halfW, (y + 0.5f) * o.CellSize - halfH);
                        if (math.distancesq(c, center) > radius * radius) continue;
                        level[y * w + x] = 0;
                        flat[y * w + x] = true;
                    }
            }
            return flat;
        }

        /// <summary>높이 순위로 나눈다 (자료마다 해발 고도·기복이 달라도 같은 비율로 나뉨).</summary>
        private static int[] RankLevels(float[] heights, float[] sorted, RealTerrainOptions o)
        {
            float valleyTop = Quantile(sorted, o.ValleyFraction);
            float fieldTop = Quantile(sorted, o.FieldFraction);
            float step = Math.Max((sorted[sorted.Length - 1] - fieldTop) / TerrainMap.MaxMountainLevel, 1e-3f);

            var level = new int[heights.Length];
            for (int i = 0; i < level.Length; i++)
            {
                float v = heights[i];
                level[i] = v > fieldTop
                    ? Math.Clamp(1 + (int)((v - fieldTop) / step), 1, TerrainMap.MaxMountainLevel)
                    : (o.ValleyFraction > 0f && v <= valleyTop ? -1 : 0);
            }
            return level;
        }

        /// <summary>중간 높이를 기준으로 실제 높이 차(m)로 나눈다. 기복이 작으면 전부 평지가 된다.</summary>
        private static int[] AbsoluteLevels(float[] heights, float[] sorted, RealTerrainOptions o)
        {
            if (o.MetersPerLevel <= 0f) throw new ArgumentOutOfRangeException(nameof(o), "MetersPerLevel 은 0 보다 커야 합니다.");
            float median = Quantile(sorted, 0.5f);

            var level = new int[heights.Length];
            for (int i = 0; i < level.Length; i++)
            {
                float rise = heights[i] - median;
                level[i] = rise >= o.MetersPerLevel
                    ? Math.Min((int)(rise / o.MetersPerLevel), TerrainMap.MaxMountainLevel)
                    : (o.ValleyDepthMeters > 0f && rise <= -o.ValleyDepthMeters ? -1 : 0);
            }
            return level;
        }

        /// <summary>
        /// 산 단계가 이웃(8방향) 칸보다 두 단계 이상 높지 않게 깎는다.
        /// 앞·뒤 두 번 훑으면 "가장 가까운 낮은 칸까지 거리 + 1" 상한이 정확히 맞는다.
        /// </summary>
        private static void LimitMountainSteps(int[] level, int w, int h)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                bool forward = pass == 0;
                for (int yy = 0; yy < h; yy++)
                {
                    int y = forward ? yy : h - 1 - yy;
                    for (int xx = 0; xx < w; xx++)
                    {
                        int x = forward ? xx : w - 1 - xx;
                        int i = y * w + x;
                        if (level[i] <= 1) continue;
                        int cap = level[i];
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx, ny = y + dy;
                                if ((dx | dy) == 0 || nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                cap = Math.Min(cap, Math.Max(level[ny * w + nx], 0) + 1);
                            }
                        level[i] = cap;
                    }
                }
            }
        }

        /// <summary>원본이 아주 가파른 산 칸을 절벽으로 만든다 (갇힌 땅 처리는 <see cref="RealTerrainOptions.CliffSlope"/> 참고).</summary>
        private static void AddCliffs(TerrainMap map, float[] heights, int[] level, bool[] flat, float cellMeters, float cliffSlope)
        {
            int w = map.Width, h = map.Height;
            float maxDrop = cliffSlope * Math.Max(cellMeters, 1e-3f);
            var cliffs = new List<int>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    if (level[i] < 2) continue;
                    float v = heights[i];
                    float drop = Math.Max(Math.Max(v - heights[i - 1], v - heights[i + 1]), Math.Max(v - heights[i - w], v - heights[i + w]));
                    if (drop > maxDrop) cliffs.Add(i);
                }
            if (cliffs.Count == 0) return;

            foreach (int i in cliffs) map[i % w, i / w] = TerrainType.Cliff;
            var labels = MapGenerator.LabelRegions(map, out int regions, out int largest);
            if (regions <= 1) return;

            // 절벽에 둘러싸인 작은 땅(바위 기둥 꼭대기 등)은 절벽으로 메운다. 큰 땅이 갈라지면 절벽을 모두 되돌린다.
            // 갇힌 땅에 평지 강제 영역(시작 지점)이 있으면 메우지 않고 되돌린다.
            var cut = new List<(int X, int Y)>();
            bool cutHasFlat = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (labels[x, y] >= 0 && labels[x, y] != largest)
                    {
                        cut.Add((x, y));
                        cutHasFlat |= flat[y * w + x];
                    }
            if (cut.Count <= w * h / 100 && !cutHasFlat)
            {
                foreach (var (x, y) in cut) map[x, y] = TerrainType.Cliff;
                return;
            }

            foreach (int i in cliffs)
            {
                map[i % w, i / w] = TerrainType.Mountain;
                map.SetMountainLevel(i % w, i / w, level[i]);
            }
        }

        /// <summary>잘라 낸 영역을 목표 크기로 쌍선형 보간한다.</summary>
        private static float[] Resample(float[] src, int srcWidth, int x0, int y0, int cropW, int cropH, int w, int h)
        {
            var dst = new float[w * h];
            float sx = (cropW - 1) / (float)Math.Max(w - 1, 1);
            float sy = (cropH - 1) / (float)Math.Max(h - 1, 1);
            for (int y = 0; y < h; y++)
            {
                float fy = y * sy;
                int iy = Math.Min((int)fy, cropH - 2);
                float ty = fy - iy;
                for (int x = 0; x < w; x++)
                {
                    float fx = x * sx;
                    int ix = Math.Min((int)fx, cropW - 2);
                    float tx = fx - ix;
                    int a = (y0 + iy) * srcWidth + x0 + ix;
                    float top = src[a] + (src[a + 1] - src[a]) * tx;
                    float bottom = src[a + srcWidth] + (src[a + srcWidth + 1] - src[a + srcWidth]) * tx;
                    dst[y * w + x] = top + (bottom - top) * ty;
                }
            }
            return dst;
        }

        private static float Quantile(float[] sorted, float fraction)
            => sorted[Math.Clamp((int)(fraction * (sorted.Length - 1)), 0, sorted.Length - 1)];

        /// <summary>빈 값을 이미 아는 이웃 값의 평균으로 바깥부터 채운다.</summary>
        private static void FillVoids(float[] heights, bool[] known, int w, int h)
        {
            var frontier = new List<int>();
            for (int i = 0; i < known.Length; i++) if (!known[i]) frontier.Add(i);
            if (frontier.Count == 0) return;
            if (frontier.Count == known.Length) return;   // 전부 비면 0 으로 둔다

            var next = new List<int>();
            var filled = new List<(int Index, float Value)>();
            while (frontier.Count > 0)
            {
                filled.Clear();
                next.Clear();
                foreach (int i in frontier)
                {
                    int x = i % w, y = i / w;
                    float sum = 0f;
                    int n = 0;
                    if (x > 0 && known[i - 1]) { sum += heights[i - 1]; n++; }
                    if (x < w - 1 && known[i + 1]) { sum += heights[i + 1]; n++; }
                    if (y > 0 && known[i - w]) { sum += heights[i - w]; n++; }
                    if (y < h - 1 && known[i + w]) { sum += heights[i + w]; n++; }
                    if (n > 0) filled.Add((i, sum / n));
                    else next.Add(i);
                }
                foreach (var (i, v) in filled)
                {
                    heights[i] = v;
                    known[i] = true;
                }
                (frontier, next) = (next, frontier);
            }
        }
    }
}
