using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>랜덤 맵 생성 옵션.</summary>
    public sealed class MapGenOptions
    {
        public int Width = 60;
        public int Height = 60;
        public float CellSize = 2f;
        public int Seed;

        /// <summary>
        /// 반드시 평지로 만들 영역 (중심, 반경 m). 스타팅 지점 주변 등.
        /// 조건을 더 걸 때는 여기에 항목을 추가하고 <see cref="MapGenerator"/> 의 단계에 반영한다.
        /// </summary>
        public (float2 Center, float Radius)[] FlatZones = Array.Empty<(float2, float)>();

        /// <summary>맵에서 산이 차지하는 비율 (0~1). 산맥 노이즈의 상위 이 비율이 산이 된다.</summary>
        public float MountainShare = 0.16f;

        /// <summary>산 높이 한 단계의 폭 (칸). 산 가장자리에서 이만큼 들어갈 때마다 한 단계 높아진다.</summary>
        public int MountainStepCells = 1;

        /// <summary>습도 노이즈에서 이 값 이상인 들판은 숲 (0~1).</summary>
        public float ForestLevel = 0.62f;

        /// <summary>시작 평지(<see cref="FlatZones"/>) 가까이 숲을 보장한다 (<see cref="MapGenerator.EnsureStartForests"/>). 끄는 것은 시험용.</summary>
        public bool EnsureStartForest = true;

        /// <summary>시작 평지 가까이 돌(높이 1 산)을 보장한다 (<see cref="MapGenerator.EnsureStartStones"/>). 끄는 것은 시험용.</summary>
        public bool EnsureStartStone = true;

        /// <summary>시작 자리끼리 저장소로 이을 수 없는 지도면 숲에 빈터를 낸다 (<see cref="StartLinks"/>). 끄는 것은 시험·연습 미션용.</summary>
        public bool EnsureStartLinks = true;

        /// <summary>협곡·강 개수 범위 (맵당 보통 1개, 많아도 3개).</summary>
        public int MinWaterways = 1;
        public int MaxWaterways = 3;

        /// <summary>절벽 줄기 하나당 맵 넓이 (칸 수). 절벽은 드물어야 하므로 크게 잡는다. 최소 1줄기.</summary>
        public int CellsPerCliffRun = 30000;
    }

    /// <summary>
    /// 시드 기반 랜덤 맵 생성 (core/MapGenerator.cs 명세, 같은 시드면 core 와 같은 맵). 게임 시작 때 한 번 돈다.
    /// 단계: ① 산맥 노이즈로 산, 습도 노이즈로 숲 ② 산 높이: 가장자리 1단계에서 안쪽으로 한 단계씩 높아짐
    ///       ③ 강(계곡 띠)·협곡(산을 꿰뚫는 좁은 통로) 1~3개 ④ 산 경사면을 따라 드문 절벽 줄기 ⑤ 흙길 1~2개
    ///       ⑥ 평지 강제 영역 ⑦ 고립된 지역을 협곡으로 이어 모든 통행 가능 칸이 연결되게 보장.
    /// </summary>
    public static class MapGenerator
    {
        private static readonly (int Dx, int Dy)[] Dirs4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        private static readonly (int Dx, int Dy)[] Dirs8 = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

        /// <summary>
        /// 이미 만든 맵(실제 지형 등)에 숲을 무작위로 깐다: <see cref="Generate"/> 와 같은 습도 노이즈(맵 폭/6.7 격자, 2옥타브)에서
        /// forestLevel 이상인 평지(Field) 칸만 숲으로. 산·계곡·절벽·길과 평지 강제 영역(시작 지점 등)은 건드리지 않는다. 바꾼 칸 수를 돌려준다.
        /// </summary>
        public static int ScatterForest(TerrainMap map, int seed, (float2 Center, float Radius)[] keepClear = null, float forestLevel = 0.62f)
        {
            var moisture = FractalNoise(new LegacyRandom(seed), map.Width, map.Height, MathF.Max(6f, map.Width / 6.7f), 2);
            int changed = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != TerrainType.Field || moisture[x, y] < forestLevel) continue;
                    var c = map.CenterOf(x, y);
                    bool clear = false;
                    if (keepClear != null)
                        foreach (var (center, radius) in keepClear)
                            if (math.distance(c, center) <= radius) { clear = true; break; }
                    if (clear) continue;
                    map[x, y] = TerrainType.Forest;
                    changed++;
                }
            if (keepClear != null) changed += EnsureStartStones(map, keepClear) + EnsureStartQuarrySites(map, keepClear) + EnsureStartForests(map, keepClear);
            return changed;
        }

        /// <summary>시작 평지 중심에서 이 거리 안에 숲이 있어야 한다 (사령부는 중심에서 최대 8m 뒤라 사령부 60m 안에 든다).</summary>
        public const float StartForestReach = 45f;
        /// <summary>그 안에 숲 칸이 이보다 적으면 숲 무리를 심는다.</summary>
        public const int StartForestMinCells = 6;
        /// <summary>심는 숲 무리 칸 수 (숲 칸 하나 나무 150 → 1,350, 병영·밭 몇 채).</summary>
        public const int StartForestPlantCells = 9;

        /// <summary>
        /// 시작 자리 숲 보장 (사용자 결정 2026-12-24): 시작 평지마다 중심 <see cref="StartForestReach"/> m 안 숲 칸이 <see cref="StartForestMinCells"/> 보다 적으면,
        /// 평지 바로 바깥 들판 가운데 들판이 가장 많이 모인 자리에 숲 <see cref="StartForestPlantCells"/> 칸 무리를 심는다.
        /// 무작위를 쓰지 않아 같은 맵이면 늘 같은 자리. 숲이 이미 가까운 자리는 바꾸지 않는다. 심은 칸 수를 돌려준다.
        /// </summary>
        public static int EnsureStartForests(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            int planted = 0;
            LastStartForestShortZones = 0;
            foreach (var (center, radius) in zones)
            {
                float reach = MathF.Max(radius + 10f, StartForestReach);
                if (ForestCellsWithin(map, center, reach) >= StartForestMinCells) continue;
                // 심을 띠: 평지 바로 바깥 → (산·길로 막혔으면) 평지 가장자리 안쪽 → 조금 더 바깥 (사령부 60m 안을 넘지 않게)
                var bands = new[] { (radius + 2f, reach), (MathF.Max(radius - 8f, radius * 0.6f), radius + 2f), (radius + 2f, reach + 7f) };
                foreach (var (inner, outer) in bands)
                {
                    planted += PlantCluster(map, center, inner, outer);
                    if (ForestCellsWithin(map, center, MathF.Max(reach, outer)) >= StartForestMinCells) break;
                }
                if (ForestCellsWithin(map, center, reach + 7f) < StartForestMinCells) LastStartForestShortZones++;
            }
            return planted;
        }

        /// <summary>시작 평지 중심에서 <see cref="StartForestReach"/> m 안에 돌(산) 칸이 이만큼 있어야 한다. 산의 돌은 줄지 않으므로 적어도 된다.</summary>
        public const int StartStoneMinCells = 4;

        /// <summary>돌이 모자란 시작 자리에 심는 높이 1 산 무리의 칸 수.</summary>
        public const int StartStonePlantCells = 6;

        /// <summary>
        /// 시작 자리 돌 보장 (사용자 결정 2026-12-24, 기획·밸런스 요청): 시작 평지마다 중심 <see cref="StartForestReach"/> m 안 산 칸이
        /// <see cref="StartStoneMinCells"/> 보다 적으면, 평지 바로 바깥(모자라면 조금 더 바깥) 들판(들판이 없으면 숲)에 높이 1 산 <see cref="StartStonePlantCells"/> 칸 무리를 심는다.
        /// 높이 1 산은 걸어 지나갈 수 있어(느림) 길을 끊지 않는다. 가운데 3×3 이 모두 막히지 않은 들판이고 둘레 한 칸 고리에 산·절벽이 없는 칸을 씨앗으로 골라
        /// (다른 산과 붙어 높이 단계가 튀지 않게) 그 3×3 안에만 심는다.
        /// 시작 평지 안에는 심지 않는다. 무작위를 쓰지 않아 같은 맵이면 늘 같은 자리. 심은 칸 수를 돌려준다.
        /// </summary>
        public static int EnsureStartStones(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            int planted = 0;
            LastStartStoneShortZones = 0;
            foreach (var (center, radius) in zones)
            {
                float reach = MathF.Max(radius + 10f, StartForestReach);
                if (CellsWithin(map, center, reach, TerrainType.Mountain) >= StartStoneMinCells) continue;
                bool done = false;
                // 들판에 먼저, 둘레가 온통 숲이면 숲 칸에도 (숲은 뒤의 숲 보장이 다시 채운다)
                foreach (var (outer, onForest) in new[] { (reach, false), (reach + 7f, false), (reach, true), (reach + 7f, true) })
                {
                    planted += PlantStoneCluster(map, center, radius + 2f, outer, onForest);
                    if (CellsWithin(map, center, outer, TerrainType.Mountain) >= StartStoneMinCells) { done = true; break; }
                }
                if (!done) LastStartStoneShortZones++;
            }
            return planted;
        }

        /// <summary>마지막 <see cref="EnsureStartStones"/> 에서 심을 곳이 없어 돌을 보장하지 못한 시작 자리 수 (0 이어야 정상, 확인용).</summary>
        public static int LastStartStoneShortZones { get; private set; }

        static int CellsWithin(TerrainMap map, float2 center, float reach, TerrainType type)
        {
            var lo = map.CellOf(center - reach - map.CellSize);
            var hi = map.CellOf(center + reach + map.CellSize);
            int n = 0;
            for (int y = Math.Max(0, lo.y); y <= Math.Min(map.Height - 1, hi.y); y++)
                for (int x = Math.Max(0, lo.x); x <= Math.Min(map.Width - 1, hi.x); x++)
                    if (map[x, y] == type && math.distance(map.CenterOf(x, y), center) <= reach) n++;
            return n;
        }

        /// <summary>
        /// center 에서 inner~outer 띠 안의 씨앗 칸(가운데 3×3 은 막히지 않은 들판(onForest 면 숲도), 둘레 고리는 산·절벽이 아님, 5×5 모두 시작 평지 밖)을 center 에 가장 가까운 것으로 골라
        /// 씨앗 가운데 3×3 에서 씨앗에 가까운 순으로 높이 1 산 <see cref="StartStonePlantCells"/> 칸을 심는다. 심은 칸 수를 돌려준다.
        /// </summary>
        static int PlantStoneCluster(TerrainMap map, float2 center, float inner, float outer, bool onForest)
        {
            var lo = map.CellOf(center - outer - map.CellSize);
            var hi = map.CellOf(center + outer + map.CellSize);
            int x0 = Math.Max(2, lo.x), y0 = Math.Max(2, lo.y), x1 = Math.Min(map.Width - 3, hi.x), y1 = Math.Min(map.Height - 3, hi.y);
            float keepOut = inner - 2f;   // 시작 평지 반경

            bool Plantable(int x, int y) => (map[x, y] == TerrainType.Field || (onForest && map[x, y] == TerrainType.Forest)) && !map.IsBlocked(x, y) && math.distance(map.CenterOf(x, y), center) > keepOut;
            bool RingOk(int x, int y) => map[x, y] != TerrainType.Mountain && map[x, y] != TerrainType.Cliff && math.distance(map.CenterOf(x, y), center) > keepOut;

            int bestX = -1, bestY = -1;
            float bestDist = float.MaxValue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float d = math.distance(map.CenterOf(x, y), center);
                    if (d < inner || d > outer || d >= bestDist) continue;
                    bool ok = true;
                    for (int dy = -2; dy <= 2 && ok; dy++)
                        for (int dx = -2; dx <= 2 && ok; dx++)
                            ok = math.abs(dx) <= 1 && math.abs(dy) <= 1 ? Plantable(x + dx, y + dy) : RingOk(x + dx, y + dy);
                    if (ok) { bestX = x; bestY = y; bestDist = d; }
                }
            if (bestX < 0) return 0;

            var cells = new List<(int X, int Y, int D2)>();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    cells.Add((bestX + dx, bestY + dy, dx * dx + dy * dy));
            int planted = 0;
            foreach (var c in cells.OrderBy(c => c.D2).ThenBy(c => c.Y).ThenBy(c => c.X).Take(StartStonePlantCells))
            {
                map[c.X, c.Y] = TerrainType.Mountain;
                map.SetMountainLevel(c.X, c.Y, 1);
                planted++;
            }
            return planted;
        }

        /// <summary>시작 평지 중심에서 이 거리 안에 채석장 자리가 있어야 한다 (사령부는 중심에서 최대 8m 뒤라 사령부 80m 안에 든다).</summary>
        public const float StartQuarryReach = 72f;

        /// <summary>그 안에 채석장을 세울 수 있는 칸(가운데)이 이보다 적으면 돌 곁 숲을 튼다.</summary>
        public const int StartQuarryMinSites = 8;

        /// <summary>돌 칸 둘레 이 거리 안의 숲을 들판으로 바꾼다.</summary>
        public const float StartQuarryClearRadius = 12f;

        /// <summary>마지막 <see cref="EnsureStartQuarrySites"/> 에서 채석장 자리를 내지 못한 시작 자리 수 (0 이어야 정상, 확인용).</summary>
        public static int LastStartQuarryShortZones { get; private set; }

        /// <summary>
        /// 시작 자리 채석장 보장 (사용자 결정 2026-12-26): 시작 평지 중심 <see cref="StartQuarryReach"/> m 안에 채석장을 세울 자리가 모자라면
        /// (돌 둘레가 온통 숲인 자리), 가까운 돌부터 보아 둘레 숲을 트면 자리가 나는 돌을 골라 <see cref="StartQuarryClearRadius"/> m 안의 숲을 들판으로 바꾼다.
        /// 숲만 바꾸므로 길·산은 그대로다. 무작위를 쓰지 않아 같은 맵이면 늘 같은 자리. 바꾼 칸 수를 돌려준다.
        /// </summary>
        public static int EnsureStartQuarrySites(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            int cleared = 0;
            LastStartQuarryShortZones = 0;
            foreach (var (center, _) in zones)
            {
                var stones = CellsOf(map, center, StartQuarryReach, TerrainType.Mountain);
                var sites = new HashSet<(int, int)>();
                bool enough = false;
                foreach (var s in stones)
                {
                    AddQuarrySites(map, s, QuarryReach, forestToo: false, center, sites);
                    if (enough = sites.Count >= StartQuarryMinSites) break;
                }
                if (enough) continue;
                bool done = false;
                foreach (var s in stones)   // 가까운 돌부터
                {
                    // 튼 땅 안에 통째로 들어오는 자리만 센다
                    sites.Clear();
                    AddQuarrySites(map, s, StartQuarryClearRadius - BuildingCatalog.Quarry.Radius, forestToo: true, center, sites);
                    if (sites.Count < StartQuarryMinSites) continue;
                    foreach (var f in CellsOf(map, map.CenterOf(s.X, s.Y), StartQuarryClearRadius, TerrainType.Forest))
                    {
                        map[f.X, f.Y] = TerrainType.Field;
                        cleared++;
                    }
                    done = true;
                    break;
                }
                if (!done) LastStartQuarryShortZones++;
            }
            return cleared;
        }

        /// <summary>채석장 가운데에서 돌까지 닿는 거리 (건물을 놓을 때의 규칙과 같다).</summary>
        static float QuarryReach => BuildingCatalog.Quarry.Radius + EconomyRules.ResourceReach;

        /// <summary>돌 칸에서 reach m 안, 시작 평지 중심에서 <see cref="StartQuarryReach"/> m 안의 칸 가운데 채석장이 설 수 있는 칸을 더한다 (forestToo 면 숲도 들판으로 친다).</summary>
        static void AddQuarrySites(TerrainMap map, (int X, int Y) stone, float reach, bool forestToo, float2 center, HashSet<(int, int)> sites)
        {
            var from = map.CenterOf(stone.X, stone.Y);
            int n = (int)math.ceil(reach / map.CellSize);
            for (int y = stone.Y - n; y <= stone.Y + n; y++)
                for (int x = stone.X - n; x <= stone.X + n; x++)
                {
                    var p = map.CenterOf(x, y);
                    if (math.distance(p, from) > reach || math.distance(p, center) > StartQuarryReach) continue;
                    if (!sites.Contains((x, y)) && QuarryFits(map, x, y, forestToo)) sites.Add((x, y));
                }
        }

        static bool QuarryFits(TerrainMap map, int cx, int cy, bool forestToo)
        {
            float radius = BuildingCatalog.Quarry.Radius;
            var p = map.CenterOf(cx, cy);
            int n = (int)math.ceil(radius / map.CellSize);
            for (int y = cy - n; y <= cy + n; y++)
                for (int x = cx - n; x <= cx + n; x++)
                {
                    var c = map.CenterOf(x, y);
                    if (math.distance(math.clamp(p, c - map.CellSize / 2f, c + map.CellSize / 2f), p) > radius) continue;   // 원에 닿지 않는 칸
                    if (!map.InBounds(x, y) || !(EconomyRules.Buildable(map[x, y]) || (forestToo && map[x, y] == TerrainType.Forest))) return false;
                }
            return true;
        }

        /// <summary>center 에서 reach m 안의 그 지형 칸, 가까운 순 (같으면 앞 줄·앞 칸부터).</summary>
        static List<(int X, int Y)> CellsOf(TerrainMap map, float2 center, float reach, TerrainType type)
        {
            var lo = map.CellOf(center - reach - map.CellSize);
            var hi = map.CellOf(center + reach + map.CellSize);
            var cells = new List<(int X, int Y, float D)>();
            for (int y = Math.Max(0, lo.y); y <= Math.Min(map.Height - 1, hi.y); y++)
                for (int x = Math.Max(0, lo.x); x <= Math.Min(map.Width - 1, hi.x); x++)
                {
                    float d = math.distance(map.CenterOf(x, y), center);
                    if (map[x, y] == type && d <= reach) cells.Add((x, y, d));
                }
            return cells.OrderBy(c => c.D).ThenBy(c => c.Y).ThenBy(c => c.X).Select(c => (c.X, c.Y)).ToList();
        }

        /// <summary>마지막 <see cref="EnsureStartForests"/> 에서 심을 곳이 없어 숲을 보장하지 못한 시작 자리 수 (0 이어야 정상, 확인용).</summary>
        public static int LastStartForestShortZones { get; private set; }

        static int ForestCellsWithin(TerrainMap map, float2 center, float reach)
        {
            var lo = map.CellOf(center - reach - map.CellSize);
            var hi = map.CellOf(center + reach + map.CellSize);
            int n = 0;
            for (int y = Math.Max(0, lo.y); y <= Math.Min(map.Height - 1, hi.y); y++)
                for (int x = Math.Max(0, lo.x); x <= Math.Min(map.Width - 1, hi.x); x++)
                    if (map[x, y] == TerrainType.Forest && math.distance(map.CenterOf(x, y), center) <= reach) n++;
            return n;
        }

        /// <summary>
        /// center 에서 inner~outer 띠의 들판 가운데 들판이 가장 많이 모인 자리에 숲 <see cref="StartForestPlantCells"/> 칸 무리를 심는다.
        /// 씨앗 칸: 둘레 5×5 안 심을 수 있는 칸이 가장 많은 곳, 같으면 center 에 가까운 곳, 그래도 같으면 앞 칸. 심은 칸 수를 돌려준다.
        /// </summary>
        static int PlantCluster(TerrainMap map, float2 center, float inner, float outer)
        {
            var lo = map.CellOf(center - outer - map.CellSize);
            var hi = map.CellOf(center + outer + map.CellSize);
            int x0 = Math.Max(0, lo.x), y0 = Math.Max(0, lo.y), x1 = Math.Min(map.Width - 1, hi.x), y1 = Math.Min(map.Height - 1, hi.y);

            bool Plantable(int x, int y)
            {
                if (x < x0 || y < y0 || x > x1 || y > y1 || map[x, y] != TerrainType.Field || map.IsBlocked(x, y)) return false;
                float d = math.distance(map.CenterOf(x, y), center);
                return d >= inner && d <= outer;
            }

            int bestX = -1, bestY = -1, bestCount = 0;
            float bestDist = float.MaxValue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!Plantable(x, y)) continue;
                    int count = 0;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (Plantable(x + dx, y + dy)) count++;
                    float d = math.distance(map.CenterOf(x, y), center);
                    if (count > bestCount || (count == bestCount && d < bestDist)) { bestX = x; bestY = y; bestCount = count; bestDist = d; }
                }
            if (bestX < 0) return 0;

            // 씨앗에서 가까운 심을 수 있는 칸부터 (거리, 줄, 칸 순)
            var cells = new List<(int X, int Y, int D2)>();
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                    if (Plantable(bestX + dx, bestY + dy)) cells.Add((bestX + dx, bestY + dy, dx * dx + dy * dy));
            int planted = 0;
            foreach (var c in cells.OrderBy(c => c.D2).ThenBy(c => c.Y).ThenBy(c => c.X).Take(StartForestPlantCells))
            {
                map[c.X, c.Y] = TerrainType.Forest;
                planted++;
            }
            return planted;
        }

        public static TerrainMap Generate(MapGenOptions o)
        {
            var rng = new LegacyRandom(o.Seed);
            var map = new TerrainMap(o.Width, o.Height, o.CellSize, TerrainType.Field);

            // 노이즈 크기는 맵 크기에 비례
            var broad = FractalNoise(rng, o.Width, o.Height, MathF.Max(10f, o.Width / 3.5f), 2);
            var ridge = FractalNoise(rng, o.Width, o.Height, MathF.Max(8f, o.Width / 5f), 3);
            var moisture = FractalNoise(rng, o.Width, o.Height, MathF.Max(6f, o.Width / 6.7f), 2);

            // ① 산맥: 능선형 노이즈(값이 중간인 등고선을 따라 높음)에 넓은 노이즈를 곱해 산이 몰리는 지역을 만든다
            var score = new float[o.Width, o.Height];
            for (int y = 0; y < o.Height; y++)
                for (int x = 0; x < o.Width; x++)
                {
                    float r = 1f - MathF.Abs(ridge[x, y] * 2f - 1f);
                    score[x, y] = r * r * (0.35f + 0.65f * broad[x, y]);
                }
            float mountainCut = Quantile(score, 1f - o.MountainShare);
            for (int y = 0; y < o.Height; y++)
                for (int x = 0; x < o.Width; x++)
                {
                    if (score[x, y] >= mountainCut) map[x, y] = TerrainType.Mountain;
                    else if (moisture[x, y] >= o.ForestLevel) map[x, y] = TerrainType.Forest;
                }

            // ② 산 높이 단계
            AssignMountainLevels(map, o.MountainStepCells);

            // ③ 강·협곡: 1개가 가장 흔하고 3개는 드물다
            double roll = rng.NextDouble();
            int waterways = Math.Clamp(roll < 0.6 ? 1 : roll < 0.9 ? 2 : 3, o.MinWaterways, o.MaxWaterways);
            bool canyonFirst = rng.Next(2) == 0;
            for (int i = 0; i < waterways; i++)
            {
                if ((i % 2 == 0) == canyonFirst) AddCanyon(map, rng);
                else AddRiver(map, rng);
            }

            AssignMountainLevels(map, o.MountainStepCells);   // 강이 가른 산의 높이를 다시 매김

            // ④ 절벽: 산 경사면을 따라 짧은 줄기로, 드물게
            int runs = Math.Max(1, (int)MathF.Round(o.Width * o.Height / (float)Math.Max(1, o.CellsPerCliffRun)));
            for (int i = 0; i < runs; i++) AddCliffRun(map, rng, rng.Next(6, 7 + Math.Min(o.Width, o.Height) / 12));

            // ⑤ 도로: 흙길만 1~2개 (사용자 결정 2026-12-16 — 그 밖의 흙길·돌길은 플레이어가 짓는다).
            //    동서를 잇는 흙길 하나(폭 2칸), 반쯤은 남북 가장자리 하나에서 그 길로 들어오는 흙길(폭 1칸)을 더한다.
            var mainFrom = map.CenterOf(0, rng.Next(o.Height / 4, o.Height * 3 / 4));
            var mainTo = map.CenterOf(o.Width - 1, rng.Next(o.Height / 4, o.Height * 3 / 4));
            var mainCells = PaintRoad(map, mainFrom, mainTo, TerrainType.DirtRoad, 2);
            if (rng.Next(2) == 1)
            {
                int edgeY = rng.Next(2) == 0 ? 0 : o.Height - 1;
                var from = map.CenterOf(rng.Next(o.Width / 5, o.Width * 4 / 5), edgeY);
                var join = mainCells.Count > 0 ? mainCells[rng.Next(mainCells.Count)] : map.CenterOf(o.Width / 2, o.Height / 2);
                PaintRoad(map, from, join, TerrainType.DirtRoad, 1);
            }

            // ⑥ 평지 강제 영역 (도로는 남긴다)
            foreach (var (center, radius) in o.FlatZones)
                for (int y = 0; y < o.Height; y++)
                    for (int x = 0; x < o.Width; x++)
                    {
                        if (math.distance(map.CenterOf(x, y), center) > radius) continue;
                        if (map[x, y] == TerrainType.PavedRoad || map[x, y] == TerrainType.DirtRoad) continue;
                        map[x, y] = TerrainType.Field;
                    }

            // 평지 영역·도로가 산을 잘라낸 뒤 단계가 끊기지 않게 높이를 다시 매긴다
            AssignMountainLevels(map, o.MountainStepCells);

            // ⑦ 연결 보장
            ConnectRegions(map);
            Waterways.Mark(map);   // 물줄기·여울 (설계 13-12)
            if (o.EnsureStartStone) EnsureStartStones(map, o.FlatZones);     // 시작 자리 돌 보장 (사용자 결정 2026-12-24) — 숲보다 먼저 (숲 보장을 꺼도 돌 자리가 같게)
            if (o.EnsureStartStone) EnsureStartQuarrySites(map, o.FlatZones);   // 돌 곁이 온통 숲이면 채석장 설 자리를 튼다 (사용자 결정 2026-12-26) — 숲 보장이 뒤에서 모자란 숲을 채운다
            if (o.EnsureStartForest) EnsureStartForests(map, o.FlatZones);   // 시작 자리 숲 보장 (사용자 결정 2026-12-24)
            // 숲에 막혀 저장소를 잇지 못하는 지도에만 빈터 (기획 2026-12-28) — 심은 숲까지 본 뒤에. 빈터가 시작 자리 숲을 깎았으면 다시 채운다
            if (o.EnsureStartLinks && StartLinks.Ensure(map, o.FlatZones) > 0 && o.EnsureStartForest) EnsureStartForests(map, o.FlatZones);
            return map;
        }

        /// <summary>
        /// 산 칸의 높이 단계 = 1 + (산 밖까지의 거리 / 단계 폭), 최대 5.
        /// 그래서 어느 산이든 가장자리 1단계에서 봉우리 쪽으로 한 단계씩 높아지고, 이웃 칸끼리 두 단계 이상 차이 나지 않는다.
        /// 협곡·절벽은 산 밖으로 치지 않는다 (협곡 양옆은 가파른 벽).
        /// </summary>
        private static void AssignMountainLevels(TerrainMap map, int stepCells)
        {
            int w = map.Width, h = map.Height;
            var dist = new int[w, h];
            var queue = new Queue<(int X, int Y)>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (map[x, y] != TerrainType.Mountain) { dist[x, y] = -1; continue; }
                    bool edge = false;
                    foreach (var (dx, dy) in Dirs8)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!map.InBounds(nx, ny)) continue;   // 맵 끝은 산이 이어진다고 본다
                        var t = map[nx, ny];
                        if (t != TerrainType.Mountain && t != TerrainType.Canyon && t != TerrainType.Cliff) { edge = true; break; }
                    }
                    dist[x, y] = edge ? 0 : int.MaxValue;
                    if (edge) queue.Enqueue((x, y));
                }

            while (queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                foreach (var (dx, dy) in Dirs8)
                {
                    int nx = x + dx, ny = y + dy;
                    if (!map.InBounds(nx, ny) || dist[nx, ny] != int.MaxValue) continue;
                    dist[nx, ny] = dist[x, y] + 1;
                    queue.Enqueue((nx, ny));
                }
            }

            int step = Math.Max(1, stepCells);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (dist[x, y] >= 0)
                        map.SetMountainLevel(x, y, dist[x, y] == int.MaxValue ? TerrainMap.MaxMountainLevel : 1 + dist[x, y] / step);
        }

        /// <summary>강: 맵 한쪽 가장자리에서 맞은편까지 굽이치는 계곡 띠 (폭은 맵 크기에 비례, 최소 3칸). 산을 만나면 산을 가르고 지나간다.</summary>
        private static void AddRiver(TerrainMap map, LegacyRandom rng)
        {
            bool horizontal = rng.Next(2) == 0;
            int across = horizontal ? map.Height : map.Width;
            int along = horizontal ? map.Width : map.Height;
            float pos = rng.Next(across / 5, across * 4 / 5);
            float heading = 0f;   // 진행 방향에 대한 기울기 (라디안)
            int width = rng.Next(Math.Max(3, across / 80), Math.Max(5, across / 45) + 1);   // 512칸 맵: 6~11칸
            for (int t = 0; t < along; t++)
            {
                heading = Math.Clamp(heading + (float)(rng.NextDouble() - 0.5) * 0.35f, -0.9f, 0.9f);
                pos = Math.Clamp(pos + MathF.Sin(heading), 2, across - 3);
                for (int k = -width / 2; k < width - width / 2; k++)
                {
                    int c = (int)MathF.Round(pos) + k;
                    int x = horizontal ? t : c, y = horizontal ? c : t;
                    if (map.InBounds(x, y)) map[x, y] = TerrainType.Valley;
                }
            }
        }

        /// <summary>협곡: 높은 산 한가운데에서 양쪽으로 산 밖까지 뚫는 폭 2칸 통로. 산이 없으면 맵 중앙 부근에 짧은 협곡을 낸다.</summary>
        private static void AddCanyon(TerrainMap map, LegacyRandom rng)
        {
            // 맵 안쪽 80% 범위의 높은 산 칸 중 하나에서 시작
            int mx = map.Width / 10, my = map.Height / 10;
            int best = 0;
            for (int y = my; y < map.Height - my; y++)
                for (int x = mx; x < map.Width - mx; x++)
                    best = Math.Max(best, map.MountainLevelAt(x, y));
            var starts = new List<(int X, int Y)>();
            for (int y = my; y < map.Height - my; y++)
                for (int x = mx; x < map.Width - mx; x++)
                    if (best > 0 && map.MountainLevelAt(x, y) >= Math.Max(1, best - 1)) starts.Add((x, y));

            var (sx, sy) = starts.Count > 0 ? starts[rng.Next(starts.Count)] : (map.Width / 2, map.Height / 2);
            float angle = (float)(rng.NextDouble() * Math.PI * 2);
            int minHalf = Math.Max(6, Math.Min(map.Width, map.Height) / 20);   // 산이 얇아도 이만큼은 판다
            const int Tail = 3;                                                // 산을 빠져나온 뒤 더 파는 칸
            foreach (float dir in new[] { 0f, MathF.PI })
            {
                float x = sx, y = sy, a = angle + dir;
                int outside = 0;
                for (int i = 0; i < map.Width + map.Height; i++)
                {
                    int cx = (int)MathF.Round(x), cy = (int)MathF.Round(y);
                    if (!map.InBounds(cx, cy)) break;
                    var t = map[cx, cy];
                    bool inMountain = t == TerrainType.Mountain || t == TerrainType.Canyon || t == TerrainType.Cliff;
                    if (!inMountain && i >= minHalf && ++outside > Tail) break;
                    int px = (int)MathF.Round(-MathF.Sin(a)), py = (int)MathF.Round(MathF.Cos(a));
                    if (map.InBounds(cx, cy)) map[cx, cy] = TerrainType.Canyon;
                    if (map.InBounds(cx + px, cy + py)) map[cx + px, cy + py] = TerrainType.Canyon;
                    a += (float)(rng.NextDouble() - 0.5) * 0.4f;
                    x += MathF.Cos(a);
                    y += MathF.Sin(a);
                }
            }
        }

        /// <summary>절벽 줄기: 산 가장자리(1단계 칸)를 따라 length 칸 이어지는 두 칸 두께의 벽. 들판에 홀로 선 절벽은 만들지 않는다.</summary>
        private static void AddCliffRun(TerrainMap map, LegacyRandom rng, int length)
        {
            var edges = new List<(int X, int Y)>();
            for (int y = 1; y < map.Height - 1; y++)
                for (int x = 1; x < map.Width - 1; x++)
                    if (map[x, y] == TerrainType.Mountain && map.MountainLevelAt(x, y) == 1) edges.Add((x, y));
            if (edges.Count == 0) return;

            var cur = edges[rng.Next(edges.Count)];
            var used = new HashSet<(int, int)>();
            for (int i = 0; i < length; i++)
            {
                used.Add(cur);
                map[cur.X, cur.Y] = TerrainType.Cliff;
                // 안쪽(2단계) 이웃 하나도 절벽으로 해 두 칸 두께를 만든다
                foreach (var (dx, dy) in Dirs4)
                {
                    int nx = cur.X + dx, ny = cur.Y + dy;
                    if (map.MountainLevelAt(nx, ny) == 2) { map[nx, ny] = TerrainType.Cliff; break; }
                }

                // 다음 칸: 아직 안 쓴 1단계 산 칸 중 무작위
                var next = new List<(int X, int Y)>();
                foreach (var (dx, dy) in Dirs8)
                {
                    var n = (X: cur.X + dx, Y: cur.Y + dy);
                    if (!used.Contains(n) && map.MountainLevelAt(n.X, n.Y) == 1) next.Add(n);
                }
                if (next.Count == 0) break;
                cur = next[rng.Next(next.Count)];
            }
        }

        /// <summary>격자 값 중 q 분위수 (0~1).</summary>
        private static float Quantile(float[,] values, float q)
        {
            var flat = new float[values.Length];
            int i = 0;
            foreach (float v in values) flat[i++] = v;
            Array.Sort(flat);
            return flat[Math.Clamp((int)(q * (flat.Length - 1)), 0, flat.Length - 1)];
        }

        /// <summary>길찾기 경로를 따라 도로를 칠한다. 절벽은 피하고, 칠한 칸 중심 목록을 돌려준다.</summary>
        private static List<float2> PaintRoad(TerrainMap map, float2 from, float2 to, TerrainType road, int width)
        {
            var painted = new List<float2>();
            var path = Pathfinder.FindPath(map, from, to, false);
            if (path.Count == 0) return painted;

            var prev = from;
            foreach (var point in path)
            {
                float length = math.distance(prev, point);
                int samples = Math.Max(1, (int)MathF.Ceiling(length / (map.CellSize * 0.5f)));
                for (int s = 0; s <= samples; s++)
                {
                    var c = map.CellOf(Pathfinder.Lerp(prev, point, s / (float)samples));
                    for (int dy = 0; dy < width; dy++)
                        for (int dx = 0; dx < width; dx++)
                        {
                            int x = c.x + dx, y = c.y + dy;
                            if (!map.InBounds(x, y) || !map.IsPassable(x, y)) continue;
                            // 포장도로 위에 흙도로를 덮어쓰지 않는다
                            if (road == TerrainType.DirtRoad && map[x, y] == TerrainType.PavedRoad) continue;
                            map[x, y] = road;
                            painted.Add(map.CenterOf(x, y));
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
                int source = largest == 0 ? 1 : 0;
                int w = map.Width, h = map.Height;
                const int Unvisited = -2, Origin = -1;
                var cameFrom = new int[w * h];
                Array.Fill(cameFrom, Unvisited);
                var queue = new int[w * h];
                int head = 0, tail = 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (labels[x, y] == source)
                        {
                            queue[tail++] = y * w + x;
                            cameFrom[y * w + x] = Origin;
                        }

                int reached = -1;
                while (head < tail && reached < 0)
                {
                    int cell = queue[head++];
                    int cx = cell % w, cy = cell / w;
                    foreach (var (dx, dy) in Dirs4)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (!map.InBounds(nx, ny)) continue;
                        int next = ny * w + nx;
                        if (cameFrom[next] != Unvisited) continue;
                        cameFrom[next] = cell;
                        if (labels[nx, ny] == largest)
                        {
                            reached = next;
                            break;
                        }
                        queue[tail++] = next;
                    }
                }
                if (reached < 0) return;   // 이론상 없음 (맵 안은 모두 이어져 있음)

                // 되짚으며 통행 불가 칸을 협곡으로
                int cur = cameFrom[reached];
                while (cur != Origin)
                {
                    int x = cur % w, y = cur / w;
                    if (!map.IsPassable(x, y)) map[x, y] = TerrainType.Canyon;
                    cur = cameFrom[cur];
                }
            }
        }

        /// <summary>통행 가능 칸의 연결 지역 번호 (통행 불가는 -1). 지역 번호는 칸 순서대로 매긴다.</summary>
        public static int[,] LabelRegions(TerrainMap map, out int regionCount, out int largestRegion)
        {
            int w = map.Width, h = map.Height;
            var passable = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    passable[y * w + x] = map.IsPassable(x, y);

            var flat = new int[w * h];
            Array.Fill(flat, -1);
            var stack = new int[w * h];
            regionCount = 0;
            largestRegion = -1;
            int largestSize = 0;

            for (int start = 0; start < flat.Length; start++)
            {
                if (flat[start] != -1 || !passable[start]) continue;

                int region = regionCount++;
                int size = 0, top = 0;
                stack[top++] = start;
                flat[start] = region;
                while (top > 0)
                {
                    int c = stack[--top];
                    size++;
                    int cx = c % w, cy = c / w;
                    if (cx + 1 < w && flat[c + 1] == -1 && passable[c + 1]) { flat[c + 1] = region; stack[top++] = c + 1; }
                    if (cx > 0 && flat[c - 1] == -1 && passable[c - 1]) { flat[c - 1] = region; stack[top++] = c - 1; }
                    if (cy + 1 < h && flat[c + w] == -1 && passable[c + w]) { flat[c + w] = region; stack[top++] = c + w; }
                    if (cy > 0 && flat[c - w] == -1 && passable[c - w]) { flat[c - w] = region; stack[top++] = c - w; }
                }

                if (size > largestSize)
                {
                    largestSize = size;
                    largestRegion = region;
                }
            }

            var labels = new int[w, h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    labels[x, y] = flat[y * w + x];
            return labels;
        }

        /// <summary>값 노이즈 여러 겹을 더해 0~1 로 정규화한 격자.</summary>
        private static float[,] FractalNoise(LegacyRandom rng, int width, int height, float cellsPerLattice, int octaves)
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
                    for (int x = 0; x < width; x++)
                    {
                        float fx = x / scale, fy = y / scale;
                        int ix = (int)fx, iy = (int)fy;
                        float tx = Smooth(fx - ix), ty = Smooth(fy - iy);
                        float top = Lerp(lattice[ix, iy], lattice[ix + 1, iy], tx);
                        float bottom = Lerp(lattice[ix, iy + 1], lattice[ix + 1, iy + 1], tx);
                        result[x, y] += Lerp(top, bottom, ty) * amplitude;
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
}
