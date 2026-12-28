using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 미니맵 그림 만들기 (화면과 상관없는 순수 계산, 테스트 가능). 아래에서 위로:
    /// 지형 색 → 안개(미탐색 검정, 탐색됨 어둡게) → 보급 범위 선 → 유닛 점 → 건물 (→ 요충지·미션 표시 → 카메라 네모).
    /// 그림 크기는 화면에 보이는 크기와 같게 만든다 (줄여 그리면 점이 통째로 빠진다). 표시 크기는 <see cref="Unit"/> 배로 커진다.
    /// 그림은 북쪽(+y)이 위, 픽셀 (0,0) 이 맵 왼쪽 아래.
    /// </summary>
    public static class MinimapImage
    {
        public static readonly Color32 Unexplored = new Color32(0, 0, 0, 255);

        /// <summary>여울·다리: 물보다 밝은 모래빛·나무빛 (건널 곳이 미니맵에서 보이게).</summary>
        public static readonly Color32 FordColor = new Color32(0xd2, 0xc2, 0x92, 255), BridgeColor = new Color32(0xe6, 0xb4, 0x6a, 255);

        /// <summary>표시 둘레의 어두운 선, 보급 범위 선, 저장소 가운데 점.</summary>
        public static readonly Color32 Edge = new Color32(0x17, 0x13, 0x10, 255), SupplyColor = new Color32(0xff, 0xec, 0xa8, 255), StoreMark = new Color32(0xff, 0xf4, 0xc8, 255);

        /// <summary>
        /// 지형 칸의 미니맵 색: 화면의 회화풍 지형에서 잰 색을 조금 눌러 유닛 점이 떠 보이게 했다 (2026-12-27, docs/minimap.md). 산은 높을수록 밝게.
        /// </summary>
        public static Color32 TerrainColor(TerrainType type, int mountainLevel) => type switch
        {
            TerrainType.Field => new Color32(0x6f, 0x86, 0x45, 255),
            TerrainType.DirtRoad => new Color32(0xbd, 0x9c, 0x66, 255),
            TerrainType.PavedRoad => new Color32(0xc9, 0xc3, 0xb6, 255),
            TerrainType.Forest => new Color32(0x33, 0x4d, 0x2b, 255),
            TerrainType.Mountain => Color32.Lerp(new Color32(0x86, 0x78, 0x58, 255), new Color32(0xb4, 0xaa, 0x94, 255), math.saturate(mountainLevel / 5f)),
            TerrainType.Cliff => new Color32(0x46, 0x3c, 0x33, 255),
            TerrainType.Valley => new Color32(0x35, 0x6b, 0x84, 255),
            TerrainType.Canyon => new Color32(0x74, 0x5e, 0x43, 255),
            _ => new Color32(255, 0, 255, 255),
        };

        /// <summary>표시 크기의 한 단위 (1080p 미니맵 220픽셀에서 1, 4K 에서 2).</summary>
        public static int Unit(int size) => math.max(1, (int)math.round(size / 220f));

        /// <summary>그림 픽셀 (x, y) 가 보는 지형 칸.</summary>
        public static int2 CellOfPixel(TerrainMap map, int size, int x, int y)
            => new int2(math.min(map.Width - 1, (int)((x + 0.5f) * map.Width / size)), math.min(map.Height - 1, (int)((y + 0.5f) * map.Height / size)));

        /// <summary>
        /// 지형만 칠한 바탕 전체. 픽셀이 덮는 칸을 모두 보고 색을 평균하되, 길과 여울은 한 칸만 걸려도 그 색으로 칠해 끊기지 않게 한다.
        /// 북서쪽에서 빛이 드는 것처럼 산·숲의 가장자리를 밝고 어둡게 해 높낮이가 보인다.
        /// </summary>
        public static void BuildBase(TerrainMap map, int size, Color32[] pixels) => BuildBase(map, size, pixels, 0, 0, size - 1, size - 1);

        /// <summary>지난번(cells)과 견줘 바뀐 칸 둘레의 바탕만 다시 칠한다 (길을 놓을 때마다 전체를 칠하지 않게). cells 가 없거나 크기가 다르면 전체.</summary>
        public static void UpdateBase(TerrainMap map, int size, Color32[] pixels, ref byte[] cells)
        {
            int w = map.Width, h = map.Height;
            bool all = cells == null || cells.Length != w * h;
            if (all) cells = new byte[w * h];
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var type = map[x, y];
                    int key = (int)type | (type == TerrainType.Mountain ? map.MountainLevelAt(x, y) << 3 : 0) | (type == TerrainType.Valley && map.WaterAt(x, y) == WaterKind.Ford ? 64 : 0);
                    if (cells[y * w + x] == key) continue;
                    cells[y * w + x] = (byte)key;
                    x0 = math.min(x0, x); y0 = math.min(y0, y); x1 = math.max(x1, x); y1 = math.max(y1, y);
                }
            if (all) BuildBase(map, size, pixels);
            else if (x1 >= 0)   // 비탈 빛이 두 칸 옆까지 보므로 세 칸 넓게
                BuildBase(map, size, pixels, math.max(0, (x0 - 3) * size / w - 1), math.max(0, (y0 - 3) * size / h - 1), math.min(size - 1, (x1 + 3) * size / w + 1), math.min(size - 1, (y1 + 3) * size / h + 1));
        }

        private static void BuildBase(TerrainMap map, int size, Color32[] pixels, int fromX, int fromY, int toX, int toY)
        {
            int Height(int2 c)
            {
                c = math.clamp(c, 0, new int2(map.Width - 1, map.Height - 1));
                var type = map[c.x, c.y];
                return type == TerrainType.Forest ? 1 : type == TerrainType.Valley ? -1 : type == TerrainType.Mountain ? map.MountainLevelAt(c.x, c.y) : 0;
            }

            for (int y = fromY; y <= toY; y++)
                for (int x = fromX; x <= toX; x++)
                {
                    int2 lo = new int2(x * map.Width / size, y * map.Height / size);
                    int2 hi = math.max(lo + 1, new int2((x + 1) * map.Width / size, (y + 1) * map.Height / size));
                    int3 sum = 0; int n = 0; Color32? line = null;
                    for (int cy = lo.y; cy < hi.y; cy++)
                        for (int cx = lo.x; cx < hi.x; cx++)
                        {
                            var type = map[cx, cy];
                            bool ford = map.WaterAt(cx, cy) == WaterKind.Ford;
                            var c = ford ? FordColor : TerrainColor(type, type == TerrainType.Mountain ? map.MountainLevelAt(cx, cy) : 0);
                            if (ford || type == TerrainType.DirtRoad || type == TerrainType.PavedRoad) line = c;
                            sum += new int3(c.r, c.g, c.b);
                            n++;
                        }
                    if (line is { } l) { pixels[y * size + x] = l; continue; }
                    int2 mid = (lo + hi) / 2;   // 늘 같은 거리를 견준다 (픽셀마다 2칸·3칸으로 달라지면 그물 무늬가 생긴다)
                    int rise = Height(mid + new int2(-2, 2)) - Height(mid + new int2(2, -2));   // 양수 = 남동쪽을 보는 비탈 (그늘)
                    float light = 1f - 0.12f * math.clamp(rise, -2, 2);
                    var mean = (float3)sum / n * light;
                    pixels[y * size + x] = new Color32((byte)math.min(255f, math.round(mean.x)), (byte)math.min(255f, math.round(mean.y)), (byte)math.min(255f, math.round(mean.z)), 255);
                }
        }

        /// <summary>바탕에 안개를 입힌다. vision 이 null 이면 모두 보인다.</summary>
        public static void ApplyFog(TerrainMap map, int size, Color32[] basePixels, VisionMap vision, Color32[] output)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    if (vision == null)
                    {
                        output[i] = basePixels[i];
                        continue;
                    }
                    var c = CellOfPixel(map, size, x, y);
                    var v = vision.At(c.x, c.y);
                    var b = basePixels[i];
                    output[i] = v == Visibility.Visible ? b
                              : v == Visibility.Explored ? new Color32((byte)(b.r / 2), (byte)(b.g / 2), (byte)(b.b / 2), 255)
                              : Unexplored;
                }
        }

        /// <summary>지면 위치 → 그림 픽셀 (맵 밖은 가장자리로).</summary>
        public static int2 PixelOf(TerrainMap map, int size, float2 ground)
        {
            var uv = (ground + new float2(map.HalfWidth, map.HalfHeight)) / new float2(2f * map.HalfWidth, 2f * map.HalfHeight);
            return math.clamp((int2)math.floor(uv * size), 0, size - 1);
        }

        /// <summary>그림 안 비율 위치 (0~1, 왼쪽 아래 원점) → 지면 위치.</summary>
        public static float2 GroundOf(TerrainMap map, float2 uv)
            => (math.saturate(uv) - 0.5f) * new float2(2f * map.HalfWidth, 2f * map.HalfHeight);

        /// <summary>픽셀 p 둘레 (2r+1)² 네모를 칠한다.</summary>
        public static void Square(Color32[] pixels, int size, int2 p, int r, Color32 color)
        {
            for (int y = math.max(0, p.y - r); y <= math.min(size - 1, p.y + r); y++)
                for (int x = math.max(0, p.x - r); x <= math.min(size - 1, p.x + r); x++)
                    pixels[y * size + x] = color;
        }

        private static Color32 Dark(Color32 c) => new Color32((byte)(c.r * 45 / 100), (byte)(c.g * 45 / 100), (byte)(c.b * 45 / 100), 255);

        /// <summary>팀 색을 미니맵용으로: 색상은 그대로 두고 가장 밝은 성분이 거의 끝까지 가게 밝힌다 (작은 점은 어두운 색이 묻힌다).</summary>
        public static Color32 DotColor(Color team)
        {
            float k = 0.96f / math.max(0.3f, math.max(team.r, math.max(team.g, team.b)));
            return new Color(math.min(1f, team.r * k), math.min(1f, team.g * k), math.min(1f, team.b * k), 1f);
        }

        /// <summary>
        /// 유닛 점: 한 기가 2×2 픽셀(1080p)이고 둘레를 어둡게 눌러 땅과 떼어 놓는다. 여러 팀이 겹친 픽셀은 가장 많은 팀의 색
        /// (마지막에 찍은 팀이 덮지 않게). 점이 있는 픽셀만 돌므로 미니맵이 커도 유닛 수만큼만 든다.
        /// work·touched 는 부르는 쪽이 들고 있는 작업 자리 (모자라면 새로 만들고, 끝나면 다시 0 으로 비워 둔다).
        /// </summary>
        public static void Units(Color32[] pixels, int size, TerrainMap map, List<(float2 Position, byte Team)> units, Color32[] teamColors, ref ushort[] work, List<int> touched)
        {
            int teams = teamColors.Length, all = size * size;
            if (work == null || work.Length != all * teams) work = new ushort[all * teams];
            touched.Clear();
            int dot = 2 * Unit(size);
            float2 half = new float2(map.HalfWidth, map.HalfHeight), scale = size / (2f * half);
            for (int k = 0; k < units.Count; k++)
            {
                var (position, team) = units[k];
                if (team >= teams) continue;
                int px = math.clamp((int)math.round((position.x + half.x) * scale.x) - dot / 2, 0, size - dot);
                int py = math.clamp((int)math.round((position.y + half.y) * scale.y) - dot / 2, 0, size - dot);
                for (int y = py; y < py + dot; y++)
                    for (int x = px; x < px + dot; x++)
                    {
                        int i = y * size + x;
                        if (!Used(work, i)) touched.Add(i);
                        work[i * teams + team]++;
                    }
            }
            foreach (int i in touched)   // 둘레 (겹친 둘레를 두 번 누르지 않게 투명도로 표시했다가 되돌린다)
            {
                int x = i % size;
                if (x > 0) Shade(work, i - 1);
                if (x < size - 1) Shade(work, i + 1);
                if (i >= size) Shade(work, i - size);
                if (i < all - size) Shade(work, i + size);
            }
            foreach (int i in touched)
            {
                int x = i % size;
                if (x > 0) pixels[i - 1].a = 255;
                if (x < size - 1) pixels[i + 1].a = 255;
                if (i >= size) pixels[i - size].a = 255;
                if (i < all - size) pixels[i + size].a = 255;
            }
            foreach (int i in touched)
            {
                int best = 0, most = 0;
                for (int t = 0; t < teams; t++)
                {
                    int n = work[i * teams + t];
                    if (n > most) { most = n; best = t; }
                    work[i * teams + t] = 0;
                }
                pixels[i] = teamColors[best];
            }

            bool Used(ushort[] w, int i)
            {
                for (int t = 0; t < teams; t++) if (w[i * teams + t] > 0) return true;
                return false;
            }

            void Shade(ushort[] w, int i)
            {
                if (pixels[i].a != 255 || Used(w, i)) return;
                pixels[i] = Dark(pixels[i]);
                pixels[i].a = 254;
            }
        }

        /// <summary>
        /// 건물 하나. 큰 것일수록 크게: 일반 3칸, 저장소 5칸(가운데 밝은 점), 사령부 7칸, 산성·성채는 속이 빈 네모(안의 병력이 보이게). 모두 어두운 테두리.
        /// 다리는 팀 건물이 아니라 건널 곳이므로 나무색으로 칠한다. 짓는 중이면 어둡게.
        /// </summary>
        public static void Building(Color32[] pixels, int size, TerrainMap map, BuildingKind kind, float radius, bool complete, float2 position, Color32 color)
        {
            int u = Unit(size);
            var p = PixelOf(map, size, position);
            if (kind == BuildingKind.Bridge) { Square(pixels, size, p, u, BridgeColor); return; }
            if (!complete) color = Color32.Lerp(color, Edge, 0.45f);
            bool fort = EconomyRules.IsFort(kind);
            int r = fort ? math.max(4 * u, (int)math.round(radius / (2f * map.HalfWidth) * size)) : u * (kind == BuildingKind.CommandCenter ? 3 : kind == BuildingKind.Storehouse ? 2 : 1);
            if (fort)
            {
                Frame(pixels, size, p, r + 1, 1, Edge);
                Frame(pixels, size, p, r, 2 * u, color);
                return;
            }
            Square(pixels, size, p, r + 1, Edge);
            Square(pixels, size, p, r, color);
            if (kind == BuildingKind.Storehouse) Square(pixels, size, p, u - 1, StoreMark);
        }

        /// <summary>그리는 차례: 다리 → 작은 건물 → 저장소 → 성 → 사령부 (중요한 것이 위).</summary>
        public static int BuildingOrder(BuildingKind kind)
            => kind == BuildingKind.Bridge ? 0 : kind == BuildingKind.CommandCenter ? 4 : EconomyRules.IsFort(kind) ? 3 : kind == BuildingKind.Storehouse ? 2 : 1;

        /// <summary>속이 빈 네모 (바깥 반지름 r, 두께 t).</summary>
        public static void Frame(Color32[] pixels, int size, int2 p, int r, int t, Color32 color)
        {
            for (int y = math.max(0, p.y - r); y <= math.min(size - 1, p.y + r); y++)
                for (int x = math.max(0, p.x - r); x <= math.min(size - 1, p.x + r); x++)
                    if (math.max(math.abs(x - p.x), math.abs(y - p.y)) > r - t) pixels[y * size + x] = color;
        }

        /// <summary>보급 범위의 바깥 선이 지나는 픽셀 번호 (겹친 원은 하나로 합친다). 보급원이 바뀔 때만 다시 만든다.</summary>
        public static void SupplyOutline(TerrainMap map, int size, IReadOnlyList<(float2 Position, float Radius)> sources, List<int> outline)
        {
            outline.Clear();
            if (sources.Count == 0) return;
            float2 half = new float2(map.HalfWidth, map.HalfHeight), step = 2f * half / size;
            bool Inside(int x, int y)
            {
                var g = (new float2(x, y) + 0.5f) * step - half;
                foreach (var s in sources) if (math.distancesq(g, s.Position) <= s.Radius * s.Radius) return true;
                return false;
            }
            var seen = new HashSet<int>();
            foreach (var s in sources)   // 원마다 둘레의 네모 안만 본다
            {
                int2 lo = math.max(0, (int2)math.floor((s.Position - s.Radius + half) / step) - 1), hi = math.min(size - 1, (int2)math.ceil((s.Position + s.Radius + half) / step) + 1);
                for (int y = lo.y; y <= hi.y; y++)
                    for (int x = lo.x; x <= hi.x; x++)
                    {
                        float d = math.distance((new float2(x, y) + 0.5f) * step - half, s.Position);
                        if (d > s.Radius || d < s.Radius - 2f * math.cmax(step)) continue;   // 이 원의 가장자리만
                        if (Inside(x - 1, y) && Inside(x + 1, y) && Inside(x, y - 1) && Inside(x, y + 1)) continue;
                        if (seen.Add(y * size + x)) outline.Add(y * size + x);
                    }
            }
        }

        public static void Supply(Color32[] pixels, List<int> outline)
        {
            foreach (int i in outline) pixels[i] = Color32.Lerp(pixels[i], SupplyColor, 0.6f);
        }

        /// <summary>선분을 네모 (0,0)~(1,1) 안으로 자른다. 모두 밖이면 false (카메라 네모가 미니맵 밖으로 나가지 않게).</summary>
        public static bool Clip(ref float2 a, ref float2 b)
        {
            float from = 0f, to = 1f;
            float2 d = b - a;
            for (int axis = 0; axis < 2; axis++)
            {
                if (math.abs(d[axis]) < 1e-6f) { if (a[axis] < 0f || a[axis] > 1f) return false; continue; }
                float t0 = -a[axis] / d[axis], t1 = (1f - a[axis]) / d[axis];
                from = math.max(from, math.min(t0, t1));
                to = math.min(to, math.max(t0, t1));
            }
            if (from >= to) return false;
            (a, b) = (a + d * from, a + d * to);
            return true;
        }
    }
}
