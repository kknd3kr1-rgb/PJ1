using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>계곡 칸의 물 종류 (설계 13-12). None = 강가(모래·얕은 곳)나 물 없는 계곡.</summary>
    public enum WaterKind : byte { None, Stream, Ford, Bridge }

    /// <summary>
    /// 강 건너기 (사용자 결정 2026-12-23, docs/game-design.md 13-12): 계곡 가장자리에서 <see cref="StreamInset"/> 넘게 들어간 칸이 물줄기다
    /// (화면의 모래 띠 안쪽, TerrainRenderer 물 거리장과 같은 거리 계산). 물줄기는 느리고 취약하며, 강마다 여울 2~3곳은 얕다.
    /// 칸 종류(계곡)는 바꾸지 않고 <see cref="TerrainMap.WaterAt"/> 표시만 얹는다. 난수를 쓰지 않아 같은 맵이면 늘 같은 자리다.
    /// </summary>
    public static class Waterways
    {
        /// <summary>계곡 가장자리에서 물줄기까지 거리 (m).</summary>
        public const float StreamInset = 5f;

        /// <summary>여울 띠의 반폭 (강을 따라, 칸).</summary>
        public const int FordHalfWidth = 3;

        /// <summary>이보다 짧은 물(칸)은 돌아가면 되므로 여울을 두지 않는다. LongRiver 이상이면 2~3곳, 그 사이는 1곳.</summary>
        public const int ShortRiver = 15, LongRiver = 60;

        const int MergeGap = 10;      // 길이 가른 강을 한 강으로 보는 간격 (칸)
        const int MaxFordRun = 14;    // 여울로 건너는 물줄기 폭 상한 (칸). 넘으면 강을 따라가는 방향이다

        /// <summary>계곡 칸에 물줄기와 여울을 표시한다 (맵을 다 만든 뒤 한 번).</summary>
        public static void Mark(TerrainMap map)
        {
            int w = map.Width, h = map.Height;
            var distance = ValleyDistance(map);
            var stream = new bool[w * h];
            for (int i = 0; i < stream.Length; i++)
            {
                stream[i] = distance[i] > 0f && (distance[i] - 0.5f) * map.CellSize >= StreamInset;
                map.SetWater(i % w, i / w, stream[i] ? WaterKind.Stream : WaterKind.None);
            }
            var seen = new bool[w * h];
            for (int i = 0; i < stream.Length; i++)
                if (stream[i] && !seen[i]) PlaceFords(map, stream, River(stream, seen, w, h, i));
        }

        /// <summary>계곡 칸마다 가장 가까운 계곡 아닌 칸까지 거리 (칸, 모따기 1·√2). 계곡이 아니면 0. 맵 밖은 세지 않는다.</summary>
        static float[] ValleyDistance(TerrainMap map)
        {
            const float Big = 1e6f, D2 = 1.41421356f;
            int w = map.Width, h = map.Height;
            var d = new float[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = map[i % w, i / w] == TerrainType.Valley ? Big : 0f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    float v = d[i];
                    if (v == 0f) continue;
                    if (x > 0) v = math.min(v, d[i - 1] + 1f);
                    if (y > 0)
                    {
                        v = math.min(v, d[i - w] + 1f);
                        if (x > 0) v = math.min(v, d[i - w - 1] + D2);
                        if (x < w - 1) v = math.min(v, d[i - w + 1] + D2);
                    }
                    d[i] = v;
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = y * w + x;
                    float v = d[i];
                    if (v == 0f) continue;
                    if (x < w - 1) v = math.min(v, d[i + 1] + 1f);
                    if (y < h - 1)
                    {
                        v = math.min(v, d[i + w] + 1f);
                        if (x < w - 1) v = math.min(v, d[i + w + 1] + D2);
                        if (x > 0) v = math.min(v, d[i + w - 1] + D2);
                    }
                    d[i] = v;
                }
            return d;
        }

        /// <summary>한 강의 물줄기 칸 (MergeGap 안으로 떨어진 물줄기는 이어진 것으로 본다).</summary>
        static List<int2> River(bool[] stream, bool[] seen, int w, int h, int start)
        {
            var cells = new List<int2> { new int2(start % w, start / w) };
            seen[start] = true;
            for (int k = 0; k < cells.Count; k++)
            {
                var c = cells[k];
                for (int y = math.max(0, c.y - MergeGap); y <= math.min(h - 1, c.y + MergeGap); y++)
                    for (int x = math.max(0, c.x - MergeGap); x <= math.min(w - 1, c.x + MergeGap); x++)
                    {
                        int i = y * w + x;
                        if (!stream[i] || seen[i]) continue;
                        seen[i] = true;
                        cells.Add(new int2(x, y));
                    }
            }
            return cells;
        }

        static void PlaceFords(TerrainMap map, bool[] stream, List<int2> river)
        {
            int2 lo = river[0], hi = river[0];
            foreach (var c in river) { lo = math.min(lo, c); hi = math.max(hi, c); }
            var size = hi - lo + 1;
            bool alongX = size.x >= size.y;
            FordsAlong(map, stream, alongX, lo, hi);
            // 가로·세로 강이 만나 한 덩이가 된 곳: 다른 축으로도 놓는다 (강을 따라가는 방향은 폭 상한에 걸려 저절로 빠진다)
            if (math.cmin(size) >= 0.6f * math.cmax(size)) FordsAlong(map, stream, !alongX, lo, hi);
        }

        static void FordsAlong(TerrainMap map, bool[] stream, bool alongX, int2 lo, int2 hi)
        {
            int from = alongX ? lo.x : lo.y, to = alongX ? hi.x : hi.y, length = to - from + 1;
            if (length < ShortRiver) return;
            int n = length < LongRiver ? 1 : 2 + (length + from) % 2;
            int c0 = alongX ? lo.y : lo.x, c1 = alongX ? hi.y : hi.x;
            for (int k = 1; k <= n; k++)
            {
                int target = from + length * k / (n + 1), reach = length / (2 * (n + 1));
                for (int o = 0; o <= reach * 2; o++)   // 0, +1, −1, +2, … 가까운 곳부터
                {
                    int t = target + ((o & 1) == 1 ? (o + 1) / 2 : -o / 2);
                    if (!Crossing(map, stream, alongX, t, c0, c1, out int a, out int b)) continue;
                    for (int s = t - FordHalfWidth; s <= t + FordHalfWidth; s++)
                        for (int c = a - FordHalfWidth; c <= b + FordHalfWidth; c++)
                        {
                            int x = alongX ? s : c, y = alongX ? c : s;
                            if (map.InBounds(x, y) && stream[y * map.Width + x]) map.SetWater(x, y, WaterKind.Ford);
                        }
                    break;
                }
            }
        }

        /// <summary>강 위 자리 t 에서 물줄기를 가로지르는 첫 구간 [a, b]. 폭이 알맞고 양쪽 강가로 걸어 나갈 수 있어야 한다.</summary>
        static bool Crossing(TerrainMap map, bool[] stream, bool alongX, int t, int c0, int c1, out int a, out int b)
        {
            bool Wet(int c) { int x = alongX ? t : c, y = alongX ? c : t; return map.InBounds(x, y) && stream[y * map.Width + x]; }
            bool Bank(int c, int step)
            {
                for (int i = 0; i < 12; i++, c += step)
                {
                    int x = alongX ? t : c, y = alongX ? c : t;
                    if (map[x, y] == TerrainType.Valley) continue;
                    return map[x, y] is TerrainType.Field or TerrainType.Forest or TerrainType.DirtRoad or TerrainType.PavedRoad;
                }
                return false;
            }
            for (a = c0; a <= c1; a++)
            {
                b = a;
                if (!Wet(a)) continue;
                while (Wet(b + 1)) b++;
                if (b - a + 1 <= MaxFordRun && Bank(a - 1, -1) && Bank(b + 1, 1)) return true;
                a = b;
            }
            b = a;
            return false;
        }

        /// <summary>
        /// 이 계곡 칸에서 강을 건너는 방향이 y 축인지 (계곡이 더 짧게 이어지는 축). 다리 그림의 방향.
        /// </summary>
        public static bool CrossesAlongY(TerrainMap map, int2 cell)
        {
            int Run(int2 step)
            {
                int n = 0;
                for (int dir = -1; dir <= 1; dir += 2)
                    for (var c = cell + step * dir; n < 64 && map.InBounds(c.x, c.y) && map[c.x, c.y] == TerrainType.Valley; c += step * dir) n++;
                return n;
            }
            return Run(new int2(0, 1)) <= Run(new int2(1, 0));
        }
    }

    public sealed partial class TerrainMap
    {
        const byte BridgeBit = 4;

        /// <summary>물 표시: 아래 2비트 = 물줄기·여울, <see cref="BridgeBit"/> = 완성된 다리. 물이 없는 맵은 null.</summary>
        private byte[] _water;

        /// <summary>다리가 놓이거나 부서질 때마다 늘어난다 (화면의 걷는 높이).</summary>
        public int BridgeVersion { get; private set; }

        /// <summary>칸의 물 종류. 계곡이 아니게 된 칸(길을 깐 여울)은 None.</summary>
        public WaterKind WaterAt(int x, int y)
        {
            if (_water == null || this[x, y] != TerrainType.Valley) return WaterKind.None;
            byte v = _water[y * Width + x];
            return (v & BridgeBit) != 0 ? WaterKind.Bridge : (WaterKind)v;
        }

        /// <summary>물줄기·여울을 정한다 (다리는 <see cref="SetBridge"/>).</summary>
        public void SetWater(int x, int y, WaterKind kind)
        {
            if (!InBounds(x, y) || (_water == null && kind == WaterKind.None)) return;
            _water ??= new byte[_cells.Length];
            _water[y * Width + x] = (byte)kind;
            _version++;
        }

        /// <summary>완성된 다리를 놓거나 걷는다. 걷으면 원래 물줄기·여울로 돌아간다.</summary>
        public void SetBridge(int x, int y, bool on)
        {
            if (!InBounds(x, y)) return;
            _water ??= new byte[_cells.Length];
            int i = y * Width + x;
            _water[i] = (byte)(on ? _water[i] | BridgeBit : _water[i] & ~BridgeBit);
            _version++;
            BridgeVersion++;
        }
    }
}
