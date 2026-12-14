using System.Numerics;

namespace PJ1.Core;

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

/// <summary>요충지 하나.</summary>
/// <param name="Value">고지면 산 단계, 협로·협곡이면 대략의 폭(m).</param>
public sealed record StrategicPoint(int Index, StrategicKind Kind, Vector2 Position, int Value)
{
    /// <summary>주둔한 유닛의 시야 증가 비율 (고지).</summary>
    public float SightBonus => Kind == StrategicKind.HighGround ? StrategicPoints.HighGroundSightBonus : 0f;

    /// <summary>주둔한 유닛이 받는 피해 배율 (협로·협곡).</summary>
    public float DamageTakenMultiplier => Kind == StrategicKind.HighGround ? 1f : 1f - StrategicPoints.PassDamageReduction;

    /// <summary>주둔 시 붙는 능력치 (화면 표시용).</summary>
    public string BonusLabel => Kind == StrategicKind.HighGround
        ? $"주둔 시 시야 +{StrategicPoints.HighGroundSightBonus * 100:0}%"
        : $"주둔 시 받는 피해 -{StrategicPoints.PassDamageReduction * 100:0}%";

    /// <summary>화면 표시용 이름.</summary>
    public string Label => Kind switch
    {
        StrategicKind.HighGround => $"고지 {Value}단계",
        StrategicKind.Pass => $"협로 폭 {Value}m",
        _ => $"협곡 폭 {Value}m",
    };
}

/// <summary>
/// 맵의 전략적 요충지 (고지·협로·협곡). 맵이 만들어질 때 한 번 찾는다.
/// · 고지: 2단계 이상 산 덩어리마다 가장 높은 단계의 한가운데. 높고 넓은 순으로 <see cref="MaxHighGrounds"/> 개.
/// · 협로: "막힌 칸"(절벽·2단계 이상 산) 사이 폭이 좁고 양쪽 끝이 넓게 트이는 낮은 땅. 가장 좁은 곳 하나씩.
/// · 협곡: 협곡 칸 덩어리마다 한가운데.
/// 팀이 요충지를 아는지는 그 팀 시야 격자가 그 칸을 한 번이라도 봤는지(<see cref="IsDiscovered"/>)로 정한다.
/// 계산은 칸 수에 비례 (거리 변환 2번 + 좁은 칸 후보만 짧게 훑기).
/// </summary>
public sealed class StrategicPoints
{
    public const int MaxHighGrounds = 12;
    public const int MaxPasses = 12;

    /// <summary>고지로 칠 최소 산 단계.</summary>
    public const int MinHighGroundLevel = 2;

    /// <summary>고지로 칠 최소 넓이 (칸).</summary>
    public const int MinHighGroundCells = 30;

    /// <summary>협로로 칠 최대 반폭 (칸). 2m 칸이면 폭 약 18m 까지.</summary>
    public const int MaxPassHalfWidth = 4;

    /// <summary>협로 양쪽 끝이 트였는지 볼 최대 거리 (칸).</summary>
    private const int PassReach = 30;

    /// <summary>요충지끼리 이보다 가까우면 하나만 남긴다 (칸).</summary>
    private const int MergeCells = 20;

    /// <summary>고지 주둔 보너스: 시야 +15% (처음 제안 +30% 의 절반, 사용자 결정 2026-12-14).</summary>
    public const float HighGroundSightBonus = 0.15f;

    /// <summary>협로·협곡 주둔 보너스: 받는 피해 -10% (처음 제안 -20% 의 절반, 사용자 결정 2026-12-14).</summary>
    public const float PassDamageReduction = 0.10f;

    /// <summary>주둔 판정 반경 (m)과 최소 유닛 수. 주둔 팀 유닛 중 이 반경 안에 있는 유닛만 보너스를 받는다.</summary>
    public const float HoldRadius = 16f;
    public const int HoldMinUnits = 5;

    private readonly TerrainMap _map;

    public StrategicPoints(TerrainMap map, IReadOnlyList<StrategicPoint> points)
    {
        _map = map;
        Points = points;
    }

    public IReadOnlyList<StrategicPoint> Points { get; }

    /// <summary>이 팀이 이 요충지를 알고 있는지 (한 번이라도 본 칸).</summary>
    public static bool IsDiscovered(VisionMap vision, StrategicPoint point) => vision.At(point.Position) != Visibility.Unexplored;

    /// <summary>이 팀이 아는 요충지 수.</summary>
    public int DiscoveredCount(VisionMap vision) => Points.Count(p => IsDiscovered(vision, p));

    /// <summary>
    /// 요충지마다 주둔한 팀 (반경 <see cref="HoldRadius"/> 안 유닛이 가장 많고 <see cref="HoldMinUnits"/> 이상인 팀, 없으면 -1).
    /// 요충지끼리는 40m 이상 떨어져 반경이 겹치지 않으므로 유닛 하나는 요충지 하나에만 센다 — 비용은 유닛 수 × 요충지 수 (요충지는 수십 개).
    /// </summary>
    public int[] Holders(IEnumerable<Unit> units)
    {
        var counts = new Dictionary<(int Point, int Team), int>();
        float r2 = HoldRadius * HoldRadius;
        foreach (var u in units)
        {
            if (u.IsDead) continue;
            foreach (var p in Points)
            {
                if (Vector2.DistanceSquared(u.Position, p.Position) > r2) continue;
                counts[(p.Index, u.Team)] = counts.GetValueOrDefault((p.Index, u.Team)) + 1;
                break;
            }
        }
        var holders = new int[Points.Count];
        Array.Fill(holders, -1);
        var best = new int[Points.Count];
        foreach (var ((point, team), n) in counts.OrderBy(kv => kv.Key.Team))
        {
            if (n < HoldMinUnits || n <= best[point]) continue;
            best[point] = n;
            holders[point] = team;
        }
        return holders;
    }

    /// <summary>
    /// 주둔 팀을 정하고, 주둔 팀 유닛 중 반경 안에 있는 유닛에 <see cref="Unit.HeldPoint"/> 를 붙인다 (나머지는 지운다).
    /// 반환값은 <see cref="Holders"/> 와 같다.
    /// </summary>
    public int[] ApplyHolds(IReadOnlyList<Unit> units)
    {
        var holders = Holders(units);
        float r2 = HoldRadius * HoldRadius;
        foreach (var u in units)
        {
            StrategicPoint? held = null;
            if (!u.IsDead)
            {
                foreach (var p in Points)
                {
                    if (holders[p.Index] != u.Team || Vector2.DistanceSquared(u.Position, p.Position) > r2) continue;
                    held = p;
                    break;
                }
            }
            u.HeldPoint = held;
        }
        return holders;
    }

    /// <summary>맵에서 요충지를 찾는다.</summary>
    public static StrategicPoints Find(TerrainMap map)
    {
        var found = new List<(StrategicKind Kind, int Cell, int Value, float Score)>();
        FindHighGrounds(map, found);
        FindCanyons(map, found);
        FindPasses(map, found);

        // 가까운 것끼리는 점수 높은 하나만 (협곡 > 협로 > 고지 순으로 같은 자리면 통로를 남김)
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
        return new StrategicPoints(map, points);
    }

    // ── 고지 ──────────────────────────────────────────────

    private static void FindHighGrounds(TerrainMap map, List<(StrategicKind, int, int, float)> found)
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
                foreach (var (nx, ny) in Neighbors4(x, y))
                {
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
            int center = peak.MinBy(c => (c % w - mx) * (c % w - mx) + (c / w - my) * (c / w - my));
            candidates.Add((center, top, top * 1000f + Math.Min(comp.Count, 999)));
        }
        foreach (var c in candidates.OrderByDescending(c => c.Score).Take(MaxHighGrounds))
            found.Add((StrategicKind.HighGround, c.Cell, c.Level, c.Score));
    }

    // ── 협곡 ──────────────────────────────────────────────

    private static void FindCanyons(TerrainMap map, List<(StrategicKind, int, int, float)> found)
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
                foreach (var (nx, ny) in Neighbors4(c % w, c / w))
                {
                    if (!map.InBounds(nx, ny)) continue;
                    int n = ny * w + nx;
                    if (seen[n] || map[nx, ny] != TerrainType.Canyon) continue;
                    seen[n] = true;
                    stack.Push(n);
                }
            }
            if (comp.Count < 10) continue;
            float mx = (float)comp.Average(c => c % w), my = (float)comp.Average(c => c / w);
            int center = comp.MinBy(c => (c % w - mx) * (c % w - mx) + (c / w - my) * (c / w - my));
            // 폭은 대략 넓이 / 길이 (길이 = 가장 긴 변)
            int spanX = comp.Max(c => c % w) - comp.Min(c => c % w) + 1;
            int spanY = comp.Max(c => c / w) - comp.Min(c => c / w) + 1;
            int width = Math.Max(1, (int)MathF.Round(comp.Count / (float)Math.Max(spanX, spanY) * map.CellSize));
            found.Add((StrategicKind.Canyon, center, width, 30000f + comp.Count));
        }
    }

    // ── 협로 ──────────────────────────────────────────────

    /// <summary>협로 판정에서 "막힌 칸": 절벽, 또는 2단계 이상 산 (군대가 지나기 어려운 곳).</summary>
    private static bool Blocks(TerrainMap map, int x, int y)
        => map[x, y] == TerrainType.Cliff || map.MountainLevelAt(x, y) >= MinHighGroundLevel;

    private static void FindPasses(TerrainMap map, List<(StrategicKind, int, int, float)> found)
    {
        int w = map.Width, h = map.Height;
        var clearance = Clearance(map);
        var candidates = new List<(int Cell, int Width, float Score)>();
        (int, int)[] axes = { (1, 0), (0, 1), (1, 1), (1, -1) };
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int d = clearance[y * w + x];
                if (d < 1 || d > MaxPassHalfWidth) continue;
                foreach (var (ax, ay) in axes)
                {
                    // 가로지르는 방향으로 양쪽 모두 가까이 막혀 있고
                    int a = StepsToBlock(map, x, y, ax, ay, d + 2), b = StepsToBlock(map, x, y, -ax, -ay, d + 2);
                    if (a < 0 || b < 0) continue;
                    // 길 방향(수직)으로 양쪽 끝이 넓게 트여야 한다
                    if (!OpensUp(map, clearance, x, y, -ay, ax, d) || !OpensUp(map, clearance, x, y, ay, -ax, d)) continue;
                    int widthCells = a + b - 1;
                    float diag = ax != 0 && ay != 0 ? 1.414f : 1f;
                    int widthM = Math.Max(1, (int)MathF.Round(widthCells * diag * map.CellSize));
                    candidates.Add((y * w + x, widthM, 20000f - widthM * 10f));
                    break;
                }
            }
        }
        // 가장 좁은 곳부터, 가까운 후보는 하나로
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

    /// <summary>(x,y)에서 (dx,dy) 방향으로 max 걸음 안에 막힌 칸이 나오면 그 걸음 수, 없으면 -1. 맵 밖은 막힘이 아니다.</summary>
    private static int StepsToBlock(TerrainMap map, int x, int y, int dx, int dy, int max)
    {
        for (int s = 1; s <= max; s++)
        {
            int nx = x + dx * s, ny = y + dy * s;
            if (!map.InBounds(nx, ny)) return -1;
            if (Blocks(map, nx, ny)) return s;
        }
        return -1;
    }

    /// <summary>길 방향으로 걸어가다 막히기 전에 반폭이 2배 이상으로 넓어지면 트였다고 본다.</summary>
    private static bool OpensUp(TerrainMap map, int[] clearance, int x, int y, int dx, int dy, int d)
    {
        for (int s = 1; s <= PassReach; s++)
        {
            int nx = x + dx * s, ny = y + dy * s;
            if (!map.InBounds(nx, ny) || Blocks(map, nx, ny)) return false;
            if (clearance[ny * map.Width + nx] >= d * 2 + 2) return true;
        }
        return false;
    }

    /// <summary>칸마다 가장 가까운 막힌 칸까지 거리 (칸, 체스판 거리). 막힌 칸이 없으면 큰 값.</summary>
    private static int[] Clearance(TerrainMap map)
    {
        int w = map.Width, h = map.Height;
        const int Far = 1 << 20;
        var d = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                d[y * w + x] = Blocks(map, x, y) ? 0 : Far;
        for (int y = 0; y < h; y++)
        {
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
        }
        for (int y = h - 1; y >= 0; y--)
        {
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
        }
        return d;
    }

    private static IEnumerable<(int, int)> Neighbors4(int x, int y)
    {
        yield return (x + 1, y);
        yield return (x - 1, y);
        yield return (x, y + 1);
        yield return (x, y - 1);
    }
}
