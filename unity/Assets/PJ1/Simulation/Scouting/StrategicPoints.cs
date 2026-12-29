using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 숲 은신 규칙 (사용자 결정 2026-12-14). 정찰대가 숲에서 멈춰 있고 싸우지 않으면 숨는다.
    /// 숨은 유닛은 적이 <see cref="RevealRange"/> 안에 들어와야 보이고 공격 대상이 된다.
    /// 숨은 정찰대는 먼저 덤비지 않는다 (맞거나 명령을 받으면 움직이고, 그러면 은신이 풀린다).
    /// 숲 매복 (사용자 결정 2026-12-29, unity/Logs/hold-ambush-plan.md 2부): 보병(일꾼·공성 병기·보급 수레 제외)도 숲에서
    /// <see cref="InfantryConcealDelay"/> 초 멈추고 <see cref="InfantryQuietSeconds"/> 초 동안 치지도 맞지도 않았으면 숨는다.
    /// 숨은 보병은 여느 적에게 <see cref="InfantryRevealRange"/>, 정찰대에게 <see cref="InfantryScoutRevealRange"/> 안에서 보이고,
    /// 정찰대가 아닌 적이 <see cref="AmbushRange"/> 안에 오면 덮친다. 첫 타격 덤은 없다.
    /// </summary>
    public static class ForestStealth
    {
        /// <summary>숲에서 이만큼(초) 멈춰 있어야 숨는다. 공격한 뒤에도 이만큼 지나야 다시 숨는다.</summary>
        public const float ConcealDelay = 1.5f;

        /// <summary>숨은 유닛을 적이 보는 거리 (m).</summary>
        public const float RevealRange = 6f;

        /// <summary>보병이 숲에서 멈춰 있어야 숨는 시간 (초, 임시값).</summary>
        public const float InfantryConcealDelay = 3f;

        /// <summary>보병이 치거나 맞은 뒤 다시 숨기까지 조용해야 하는 시간 (초, 임시값). 멈춰 있는 시간과 함께 흐른다.</summary>
        public const float InfantryQuietSeconds = 5f;

        /// <summary>숨은 보병을 여느 적이 보는 거리 (m, 임시값). 궁병 사거리(14m)보다 짧다.</summary>
        public const float InfantryRevealRange = 12f;

        /// <summary>숨은 보병을 적 정찰대가 보는 거리 (m, 임시값).</summary>
        public const float InfantryScoutRevealRange = 18f;

        /// <summary>숨은 보병이 덮치는 거리 (m): 정찰대가 아닌 적이 이 안에 오면.</summary>
        public const float AmbushRange = 12f;

        /// <summary>측정용 (매복 덕): 드러난 뒤 이 시간(초)까지 준 피해를 매복 피해로 센다. 첫 공격이 드러나게 하므로 덮친 첫 몇 대를 담는 몫이다.</summary>
        public const float AmbushCountSeconds = 3f;

        /// <summary><see cref="AmbushCountSeconds"/> 를 숨김 확인(<see cref="Battlefield.VisionIntervalTicks"/> 틱마다) 횟수로 (올림).</summary>
        public const int AmbushWindowChecks = 18;

        /// <summary>숨을 수 있는 병종: 정찰대(기병 정찰대 포함), 보병(일꾼·공성 병기·보급 수레 제외).</summary>
        public static bool CanConceal(in UnitStats stats, int typeId)
            => stats.IsScout || (!stats.Mounted && stats.Siege == SiegeKind.None && typeId != SquadRules.WorkerTypeId && typeId != SupplyCartRules.TypeId);   // Burst 안에서 부름: UnitCatalog 는 쓰지 않는다

        /// <summary>숨는 데 멈춰 있어야 하는 시간 (초).</summary>
        public static float ConcealDelayFor(in UnitStats stats) => stats.IsScout ? ConcealDelay : InfantryConcealDelay;

        /// <summary>숨은 이 유닛을 보는 적의 거리 (보는 쪽이 정찰대인지에 따라).</summary>
        public static float RevealRangeFor(in UnitStats hidden, bool viewerIsScout)
            => hidden.IsScout ? RevealRange : viewerIsScout ? InfantryScoutRevealRange : InfantryRevealRange;

        /// <summary>
        /// 이번 확인 뒤 숨었는지. 정찰대: 치고 나서 1.5초 지나야 멈춘 시간을 잰다 (전과 같음).
        /// 보병: 멈춘 시간(3초)과 조용한 시간(치거나 맞은 뒤 5초)이 함께 흐른다 → 싸운 뒤 가장 빨라야 5초.
        /// </summary>
        public static bool Concealed(in UnitStats stats, float stillInForest, float sinceAttack, float sinceHit)
            => stats.IsScout ? stillInForest >= ConcealDelay
               : stillInForest >= InfantryConcealDelay && sinceAttack >= InfantryQuietSeconds && sinceHit >= InfantryQuietSeconds;
    }


    /// <summary>요충지 종류.</summary>
    public enum StrategicKind
    {
        /// <summary>주변보다 높은 산 (고지대 보정을 받는 주둔지).</summary>
        HighGround,
        /// <summary>높은 산·절벽 사이의 좁은 길 (소수로 다수를 막는 곳).</summary>
        Pass,
        /// <summary>협곡 지형 (좁은 저지대 통로).</summary>
        Canyon,
    }

    /// <summary>요충지 하나. Value: 고지면 산 단계, 협로·협곡이면 대략의 폭(m).</summary>
    public sealed class StrategicPoint
    {
        public StrategicPoint(int index, StrategicKind kind, float2 position, int value)
        {
            Index = index;
            Kind = kind;
            Position = position;
            Value = value;
        }

        public int Index { get; }
        public StrategicKind Kind { get; }
        public float2 Position { get; }
        public int Value { get; }

        /// <summary>주둔한 유닛의 시야 증가 비율 (고지).</summary>
        public float SightBonus => Kind == StrategicKind.HighGround ? StrategicPoints.HighGroundSightBonus : 0f;

        /// <summary>주둔한 유닛이 받는 피해 배율 (협로·협곡).</summary>
        public float DamageTakenMultiplier => Kind == StrategicKind.HighGround ? 1f : 1f - StrategicPoints.PassDamageReduction;

        /// <summary>주둔 시 붙는 능력치 (화면 표시용).</summary>
        public string BonusLabel => Kind == StrategicKind.HighGround
            ? Lang.F($"주둔 시 시야 +{StrategicPoints.HighGroundSightBonus * 100:0}%")
            : Lang.F($"주둔 시 받는 피해 -{StrategicPoints.PassDamageReduction * 100:0}%");

        /// <summary>화면 표시용 이름.</summary>
        public string Label => Kind switch
        {
            StrategicKind.HighGround => Lang.F($"고지 {Value}단계"),
            StrategicKind.Pass => Lang.F($"협로 폭 {Value}m"),
            _ => Lang.F($"협곡 폭 {Value}m"),
        };
    }

    /// <summary>
    /// 맵의 전략적 요충지 (고지·협로·협곡). 맵이 만들어질 때 한 번 찾는다 (core StrategicPoints 와 같은 규칙).
    /// · 고지: 2단계 이상 산 덩어리마다 가장 높은 단계의 한가운데. 높고 넓은 순으로 <see cref="MaxHighGrounds"/> 개.
    /// · 협로: "막힌 칸"(절벽·2단계 이상 산) 사이 폭이 좁고 양쪽 끝이 넓게 트이는 낮은 땅. 가장 좁은 곳 하나씩.
    /// · 협곡: 협곡 칸 덩어리마다 한가운데.
    /// 팀이 요충지를 아는지는 그 팀 시야 격자가 그 칸을 한 번이라도 봤는지(<see cref="IsDiscovered"/>)로 정한다.
    /// </summary>
    public sealed class StrategicPoints
    {
        public const int MaxHighGrounds = 12;
        public const int MaxPasses = 12;
        public const int MinHighGroundLevel = 2;
        public const int MinHighGroundCells = 30;
        public const int MaxPassHalfWidth = 4;
        const int PassReach = 30;
        const int MergeCells = 20;

        /// <summary>고지 주둔 보너스: 시야 +15% (사용자 결정 2026-12-14).</summary>
        public const float HighGroundSightBonus = 0.15f;

        /// <summary>협로·협곡 주둔 보너스: 받는 피해 -10% (사용자 결정 2026-12-14).</summary>
        public const float PassDamageReduction = 0.10f;

        /// <summary>주둔 판정 반경 (m)과 최소 유닛 수.</summary>
        public const float HoldRadius = 16f;
        public const int HoldMinUnits = 5;

        public StrategicPoints(IReadOnlyList<StrategicPoint> points) => Points = points;

        public IReadOnlyList<StrategicPoint> Points { get; }

        /// <summary>이 팀이 이 요충지를 알고 있는지 (한 번이라도 본 칸).</summary>
        public static bool IsDiscovered(VisionMap vision, StrategicPoint point) => vision.At(point.Position) != Visibility.Unexplored;

        /// <summary>이 팀이 아는 요충지 수.</summary>
        public int DiscoveredCount(VisionMap vision) => Points.Count(p => IsDiscovered(vision, p));

        /// <summary>
        /// 요충지마다 주둔한 팀 (반경 안 유닛이 가장 많고 <see cref="HoldMinUnits"/> 이상인 팀, 없으면 -1).
        /// 요충지끼리는 40m 이상 떨어져 반경이 겹치지 않으므로 유닛 하나는 요충지 하나에만 센다 — 비용은 유닛 수 × 요충지 수.
        /// </summary>
        public int[] Holders(IEnumerable<UnitView> units)
        {
            var counts = new Dictionary<(int Point, int Team), int>();
            float r2 = HoldRadius * HoldRadius;
            foreach (var u in units)
            {
                foreach (var p in Points)
                {
                    if (math.distancesq(u.Position, p.Position) > r2) continue;
                    counts.TryGetValue((p.Index, u.Team), out int n);
                    counts[(p.Index, u.Team)] = n + 1;
                    break;
                }
            }
            var holders = new int[Points.Count];
            Array.Fill(holders, -1);
            var best = new int[Points.Count];
            foreach (var kv in counts.OrderBy(kv => kv.Key.Team))
            {
                int point = kv.Key.Point, n = kv.Value;
                if (n < HoldMinUnits || n <= best[point]) continue;
                best[point] = n;
                holders[point] = kv.Key.Team;
            }
            return holders;
        }

        /// <summary>이 유닛이 주둔 보너스를 받는 요충지 (주둔 팀 유닛이고 반경 안). 없으면 null.</summary>
        public StrategicPoint HeldBy(float2 position, int team, int[] holders)
        {
            float r2 = HoldRadius * HoldRadius;
            foreach (var p in Points)
                if (holders[p.Index] == team && math.distancesq(position, p.Position) <= r2) return p;
            return null;
        }

        /// <summary>맵에서 요충지를 찾는다.</summary>
        public static StrategicPoints Find(TerrainMap map)
        {
            var found = new List<(StrategicKind Kind, int Cell, int Value, float Score)>();
            FindHighGrounds(map, found);
            FindCanyons(map, found);
            FindPasses(map, found);

            // 가까운 것끼리는 점수 높은 하나만
            var kept = new List<(StrategicKind Kind, int Cell, int Value, float Score)>();
            foreach (var f in found.OrderByDescending(f => f.Score))
            {
                int fx = f.Cell % map.Width, fy = f.Cell / map.Width;
                bool near = kept.Any(k =>
                {
                    int dx = k.Cell % map.Width - fx, dy = k.Cell / map.Width - fy;
                    return dx * dx + dy * dy < MergeCells * MergeCells;
                });
                if (!near) kept.Add(f);
            }

            var points = kept
                .OrderBy(k => k.Kind).ThenBy(k => k.Cell)
                .Select((k, i) => new StrategicPoint(i, k.Kind, map.CenterOf(k.Cell % map.Width, k.Cell / map.Width), k.Value))
                .ToList();
            return new StrategicPoints(points);
        }

        static readonly int2[] Neighbors4 = { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };

        static void FindHighGrounds(TerrainMap map, List<(StrategicKind, int, int, float)> found)
        {
            int w = map.Width, h = map.Height;
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            var comp = new List<int>();
            var candidates = new List<(int Cell, int Level, float Score)>();
            for (int start = 0; start < w * h; start++)
            {
                if (seen[start] || map.MountainLevelAt(start % w, start / w) < MinHighGroundLevel) continue;
                comp.Clear();
                seen[start] = true;
                stack.Push(start);
                int top = 0;
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    comp.Add(c);
                    int x = c % w, y = c / w;
                    top = Math.Max(top, map.MountainLevelAt(x, y));
                    foreach (var d in Neighbors4)
                    {
                        int nx = x + d.x, ny = y + d.y;
                        if (!map.InBounds(nx, ny)) continue;
                        int n = ny * w + nx;
                        if (seen[n] || map.MountainLevelAt(nx, ny) < MinHighGroundLevel) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                if (comp.Count < MinHighGroundCells) continue;

                // 가장 높은 단계 칸들의 무게중심에 가장 가까운 칸 (정상 한가운데)
                var peak = comp.Where(c => map.MountainLevelAt(c % w, c / w) == top).ToList();
                float mx = (float)peak.Average(c => c % w), my = (float)peak.Average(c => c / w);
                int center = MinBy(peak, c => (c % w - mx) * (c % w - mx) + (c / w - my) * (c / w - my));
                candidates.Add((center, top, top * 1000f + Math.Min(comp.Count, 999)));
            }
            foreach (var c in candidates.OrderByDescending(c => c.Score).Take(MaxHighGrounds))
                found.Add((StrategicKind.HighGround, c.Cell, c.Level, c.Score));
        }

        static void FindCanyons(TerrainMap map, List<(StrategicKind, int, int, float)> found)
        {
            int w = map.Width, h = map.Height;
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            var comp = new List<int>();
            for (int start = 0; start < w * h; start++)
            {
                if (seen[start] || map[start % w, start / w] != TerrainType.Canyon) continue;
                comp.Clear();
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    comp.Add(c);
                    foreach (var d in Neighbors4)
                    {
                        int nx = c % w + d.x, ny = c / w + d.y;
                        if (!map.InBounds(nx, ny)) continue;
                        int n = ny * w + nx;
                        if (seen[n] || map[nx, ny] != TerrainType.Canyon) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                if (comp.Count < 10) continue;
                float mx = (float)comp.Average(c => c % w), my = (float)comp.Average(c => c / w);
                int center = MinBy(comp, c => (c % w - mx) * (c % w - mx) + (c / w - my) * (c / w - my));
                int spanX = comp.Max(c => c % w) - comp.Min(c => c % w) + 1;
                int spanY = comp.Max(c => c / w) - comp.Min(c => c / w) + 1;
                int width = Math.Max(1, (int)MathF.Round(comp.Count / (float)Math.Max(spanX, spanY) * map.CellSize));
                found.Add((StrategicKind.Canyon, center, width, 30000f + comp.Count));
            }
        }

        /// <summary>협로 판정에서 "막힌 칸": 절벽, 또는 2단계 이상 산.</summary>
        static bool Blocks(TerrainMap map, int x, int y)
            => map[x, y] == TerrainType.Cliff || map.MountainLevelAt(x, y) >= MinHighGroundLevel;

        static void FindPasses(TerrainMap map, List<(StrategicKind, int, int, float)> found)
        {
            int w = map.Width, h = map.Height;
            var clearance = Clearance(map);
            var candidates = new List<(int Cell, int Width, float Score)>();
            int2[] axes = { new int2(1, 0), new int2(0, 1), new int2(1, 1), new int2(1, -1) };
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int d = clearance[y * w + x];
                    if (d < 1 || d > MaxPassHalfWidth) continue;
                    foreach (var axis in axes)
                    {
                        int ax = axis.x, ay = axis.y;
                        int a = StepsToBlock(map, x, y, ax, ay, d + 2), b = StepsToBlock(map, x, y, -ax, -ay, d + 2);
                        if (a < 0 || b < 0) continue;
                        if (!OpensUp(map, clearance, x, y, -ay, ax, d) || !OpensUp(map, clearance, x, y, ay, -ax, d)) continue;
                        int widthCells = a + b - 1;
                        float diag = ax != 0 && ay != 0 ? 1.414f : 1f;
                        int widthM = Math.Max(1, (int)MathF.Round(widthCells * diag * map.CellSize));
                        candidates.Add((y * w + x, widthM, 20000f - widthM * 10f));
                        break;
                    }
                }
            }
            var kept = new List<(int Cell, int Width, float Score)>();
            foreach (var c in candidates.OrderBy(c => c.Width).ThenBy(c => c.Cell))
            {
                int cx = c.Cell % w, cy = c.Cell / w;
                if (kept.Any(k => (k.Cell % w - cx) * (k.Cell % w - cx) + (k.Cell / w - cy) * (k.Cell / w - cy) < MergeCells * MergeCells)) continue;
                kept.Add(c);
                if (kept.Count >= MaxPasses) break;
            }
            foreach (var k in kept) found.Add((StrategicKind.Pass, k.Cell, k.Width, k.Score));
        }

        static int StepsToBlock(TerrainMap map, int x, int y, int dx, int dy, int max)
        {
            for (int s = 1; s <= max; s++)
            {
                int nx = x + dx * s, ny = y + dy * s;
                if (!map.InBounds(nx, ny)) return -1;
                if (Blocks(map, nx, ny)) return s;
            }
            return -1;
        }

        static bool OpensUp(TerrainMap map, int[] clearance, int x, int y, int dx, int dy, int d)
        {
            for (int s = 1; s <= PassReach; s++)
            {
                int nx = x + dx * s, ny = y + dy * s;
                if (!map.InBounds(nx, ny) || Blocks(map, nx, ny)) return false;
                if (clearance[ny * map.Width + nx] >= d * 2 + 2) return true;
            }
            return false;
        }

        /// <summary>칸마다 가장 가까운 막힌 칸까지 거리 (칸, 체스판 거리).</summary>
        static int[] Clearance(TerrainMap map)
        {
            int w = map.Width, h = map.Height;
            const int Far = 1 << 20;
            var d = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    d[y * w + x] = Blocks(map, x, y) ? 0 : Far;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (x > 0) d[i] = Math.Min(d[i], d[i - 1] + 1);
                    if (y > 0)
                    {
                        d[i] = Math.Min(d[i], d[i - w] + 1);
                        if (x > 0) d[i] = Math.Min(d[i], d[i - w - 1] + 1);
                        if (x < w - 1) d[i] = Math.Min(d[i], d[i - w + 1] + 1);
                    }
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = y * w + x;
                    if (x < w - 1) d[i] = Math.Min(d[i], d[i + 1] + 1);
                    if (y < h - 1)
                    {
                        d[i] = Math.Min(d[i], d[i + w] + 1);
                        if (x < w - 1) d[i] = Math.Min(d[i], d[i + w + 1] + 1);
                        if (x > 0) d[i] = Math.Min(d[i], d[i + w - 1] + 1);
                    }
                }
            return d;
        }

        static int MinBy(List<int> items, Func<int, float> key)
        {
            int best = items[0];
            float bestKey = key(best);
            foreach (int i in items)
            {
                float k = key(i);
                if (k < bestKey)
                {
                    bestKey = k;
                    best = i;
                }
            }
            return best;
        }
    }
}
