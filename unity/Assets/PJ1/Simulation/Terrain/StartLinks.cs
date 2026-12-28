using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 시작 자리끼리 저장소로 이어지는지 보고, 숲에 막혀 이을 수 없는 지도에만 숲에 작은 빈터를 낸다 (기획 2026-12-28, 분석 unity/Logs/supply-stuck-4001.md).
    /// 이을 수 있다 = AI 가 저장소를 잇는 간격(<see cref="HopMeters"/>) 안의 자리를 밟아 한 시작 평지에서 다른 시작 평지까지 갈 수 있다.
    /// 이미 이어진 지도는 한 칸도 바꾸지 않는다. 숲만 들판으로 바꾸고, 무작위를 쓰지 않고 정수로만 견줘 같은 지도면 늘 같은 자리에 낸다.
    /// </summary>
    public static class StartLinks
    {
        /// <summary>저장소에서 다음 저장소까지의 거리 (AI 가 한 번에 나가는 만큼, 규칙의 한도 60m 보다 조금 짧다).</summary>
        public static float HopMeters => BuildingCatalog.Storehouse.SupplyRadius * (1f + TeamAi.FrontStep);

        /// <summary>빈터는 앞 저장소에서 이만큼 안에 낸다. <see cref="HopMeters"/> 보다 짧아 꼭 맞는 자리가 아니어도 이어진다.</summary>
        public const float ClearingHopMeters = 48f;

        /// <summary>빈터 반경. 저장소 반경 4m + AI 가 6m 간격으로 자리를 볼 때 가장 많이 어긋나는 거리 4.3m 보다 크다.</summary>
        public const float ClearingRadius = 9f;

        /// <summary>
        /// 빈터 하나를 저장소 몇 채만큼 돌아가는 것과 같게 치는지. 빈터 수만 줄이면 적의 반대쪽 숲을 터서 17채를 돌아가는 길이 나온다 (시드 4001).
        /// </summary>
        public const int ClearingCost = 2;

        /// <summary>마지막 <see cref="Ensure"/> 에서 숲을 터도 이을 수 없던 시작 자리 수 (확인용).</summary>
        public static int LastUnlinkedZones { get; private set; }

        /// <summary>마지막 <see cref="Ensure"/> 에서 낸 빈터 수 (확인용).</summary>
        public static int LastClearings { get; private set; }

        /// <summary>첫 시작 평지에서 저장소로 이을 수 없는 시작 평지 수.</summary>
        public static int CountUnlinked(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            if (zones.Length < 2 || PlainlyLinked(map, zones)) return 0;
            var search = new Search(map, zones);
            search.LinkAll();
            return search.MissingZones();
        }

        /// <summary>이어지지 않는 시작 평지마다 저장소와 빈터(하나를 저장소 <see cref="ClearingCost"/> 채로 침)가 가장 적게 드는 길을 골라 숲을 튼다. 바꾼 칸 수를 돌려준다.</summary>
        public static int Ensure(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            LastUnlinkedZones = LastClearings = 0;
            if (zones.Length < 2 || PlainlyLinked(map, zones)) return 0;
            int cleared = 0;
            for (int round = 1; round < zones.Length; round++)   // 한 번에 시작 평지 하나 이상이 이어진다
            {
                var search = new Search(map, zones);
                search.LinkAll();
                LastUnlinkedZones = search.MissingZones();
                if (LastUnlinkedZones == 0) return cleared;
                var clearings = search.ClearingsToMissing();
                if (clearings.Count == 0) return cleared;   // 산·물에 막혀 숲을 터도 못 잇는다
                LastClearings += clearings.Count;
                foreach (int c in clearings) cleared += Clear(map, c);
            }
            LastUnlinkedZones = CountUnlinked(map, zones);
            return cleared;
        }

        /// <summary>빠른 확인에서 보는 자리 간격 (칸).</summary>
        const int QuickStep = 4;

        /// <summary>
        /// 대부분의 지도는 여기서 끝난다: <see cref="QuickStep"/> 칸마다 한 자리씩만 보고 옆 자리(<see cref="HopMeters"/> 보다 훨씬 가깝다)로 퍼져
        /// 모든 시작 평지에 닿으면 이어진 것이 확실하다. false 는 모른다는 뜻이라 꼼꼼히 다시 본다.
        /// </summary>
        static bool PlainlyLinked(TerrainMap map, (float2 Center, float Radius)[] zones)
        {
            int w = map.Width / QuickStep, h = map.Height / QuickStep;
            if (QuickStep * 1.5f * map.CellSize > HopMeters) return false;
            var foot = Footprint(map).ToArray();
            var seen = new bool[w * h];
            var reached = new bool[zones.Length];
            int left = zones.Length;
            var open = new Stack<int>();

            void Visit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h || seen[y * w + x]) return;
                seen[y * w + x] = true;
                foreach (var (dx, dy) in foot)
                {
                    int cx = x * QuickStep + dx, cy = y * QuickStep + dy;
                    if (!map.InBounds(cx, cy) || !EconomyRules.Buildable(map[cx, cy])) return;
                }
                open.Push(y * w + x);
            }

            int InZone(int x, int y)
            {
                var p = map.CenterOf(x * QuickStep, y * QuickStep);
                for (int z = 0; z < zones.Length; z++)
                    if (math.distancesq(p, zones[z].Center) <= zones[z].Radius * zones[z].Radius) return z;
                return -1;
            }

            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (InZone(x, y) == 0) Visit(x, y);
            while (open.Count > 0)
            {
                int at = open.Pop(), x = at % w, y = at / w, z = InZone(x, y);
                if (z >= 0 && !reached[z])
                {
                    reached[z] = true;
                    if (--left == 0) return true;
                }
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) Visit(x + dx, y + dy);
            }
            return false;
        }

        static int Clear(TerrainMap map, int cell)
        {
            int cx = cell % map.Width, cy = cell / map.Width, n = 0;
            foreach (var (dx, dy) in Disc(map, ClearingRadius))
            {
                int x = cx + dx, y = cy + dy;
                if (!map.InBounds(x, y) || map[x, y] != TerrainType.Forest) continue;
                map[x, y] = TerrainType.Field;
                n++;
            }
            return n;
        }

        /// <summary>칸 가운데에서 radius m 안에 가운데가 드는 칸들.</summary>
        static List<(int Dx, int Dy)> Disc(TerrainMap map, float radius)
        {
            var list = new List<(int, int)>();
            int n = (int)(radius / map.CellSize);
            for (int dy = -n; dy <= n; dy++)
                for (int dx = -n; dx <= n; dx++)
                    if ((dx * dx + dy * dy) * map.CellSize * map.CellSize <= radius * radius) list.Add((dx, dy));
            return list;
        }

        /// <summary>칸 가운데에 저장소를 놓으면 덮는 칸들 (건물을 놓을 때의 규칙과 같다: 원에 닿는 칸 모두).</summary>
        static List<(int Dx, int Dy)> Footprint(TerrainMap map)
        {
            var list = new List<(int, int)>();
            float r = BuildingCatalog.Storehouse.Radius, half = map.CellSize / 2f;
            int n = (int)math.ceil(r / map.CellSize);
            for (int dy = -n; dy <= n; dy++)
                for (int dx = -n; dx <= n; dx++)
                {
                    float x = math.max(0f, math.abs(dx) * map.CellSize - half), y = math.max(0f, math.abs(dy) * map.CellSize - half);
                    if (x * x + y * y <= r * r) list.Add((dx, dy));
                }
            return list;
        }

        sealed class Search
        {
            const int None = -1;
            readonly int _w, _h, _hop, _hopSq, _clearHopSq;
            readonly byte[] _site;          // 1 지금 지을 수 있음, 2 숲을 트면 지을 수 있음, 0 안 됨
            readonly int[] _patch;          // 서로 붙은 지을 자리 묶음 번호
            readonly List<List<int>> _cells = new List<List<int>>();
            readonly bool[] _patchIn;
            readonly HashSet<int>[] _zones;   // 시작 평지마다 그 안에 있는 묶음
            readonly List<int>[] _starts;   // 시작 평지마다 그 안의 지을 자리
            readonly bool[] _in;            // 이어진 자리

            public Search(TerrainMap map, (float2 Center, float Radius)[] zones)
            {
                _w = map.Width;
                _h = map.Height;
                _hop = (int)(HopMeters / map.CellSize);
                _hopSq = _hop * _hop;
                int c = (int)(ClearingHopMeters / map.CellSize);
                _clearHopSq = c * c;
                _site = new byte[_w * _h];
                _patch = new int[_w * _h];
                Array.Fill(_patch, None);
                var ground = new byte[_w * _h];
                for (int y = 0; y < _h; y++)
                    for (int x = 0; x < _w; x++)
                        ground[y * _w + x] = EconomyRules.Buildable(map[x, y]) ? (byte)1 : map[x, y] == TerrainType.Forest ? (byte)2 : (byte)0;
                var foot = Footprint(map).ToArray();
                for (int y = 0; y < _h; y++)
                    for (int x = 0; x < _w; x++)
                    {
                        byte kind = ground[y * _w + x];
                        if (kind == 0) continue;
                        foreach (var (dx, dy) in foot)
                        {
                            int nx = x + dx, ny = y + dy;
                            byte g = nx < 0 || ny < 0 || nx >= _w || ny >= _h ? (byte)0 : ground[ny * _w + nx];
                            if (g == 0) { kind = 0; break; }
                            if (g == 2) kind = 2;
                        }
                        _site[y * _w + x] = kind;
                    }

                var stack = new Stack<int>();
                for (int i = 0; i < _site.Length; i++)
                {
                    if (_site[i] != 1 || _patch[i] != None) continue;
                    var cells = new List<int>();
                    _patch[i] = _cells.Count;
                    stack.Push(i);
                    while (stack.Count > 0)
                    {
                        int at = stack.Pop();
                        cells.Add(at);
                        int x = at % _w, y = at / _w;
                        for (int ny = math.max(0, y - 1); ny <= math.min(_h - 1, y + 1); ny++)
                            for (int nx = math.max(0, x - 1); nx <= math.min(_w - 1, x + 1); nx++)
                            {
                                int n = ny * _w + nx;
                                if (_site[n] != 1 || _patch[n] != None) continue;
                                _patch[n] = _cells.Count;
                                stack.Push(n);
                            }
                    }
                    _cells.Add(cells);
                }
                _patchIn = new bool[_cells.Count];
                _in = new bool[_site.Length];
                _zones = new HashSet<int>[zones.Length];
                _starts = new List<int>[zones.Length];
                for (int z = 0; z < zones.Length; z++)
                {
                    _zones[z] = new HashSet<int>();
                    _starts[z] = new List<int>();
                    var (center, radius) = zones[z];
                    var lo = map.CellOf(center - radius);
                    var hi = map.CellOf(center + radius);
                    for (int y = math.max(0, lo.y); y <= math.min(_h - 1, hi.y); y++)
                        for (int x = math.max(0, lo.x); x <= math.min(_w - 1, hi.x); x++)
                        {
                            if (_site[y * _w + x] != 1 || math.distancesq(map.CenterOf(x, y), center) > radius * radius) continue;
                            _zones[z].Add(_patch[y * _w + x]);
                            _starts[z].Add(y * _w + x);
                        }
                }
            }

            /// <summary>아직 이어지지 않은 시작 평지 수 (<see cref="LinkAll"/> 뒤).</summary>
            public int MissingZones()
            {
                int n = 0;
                foreach (var zone in _zones)
                    if (!Linked(zone)) n++;
                return n;
            }

            bool Linked(HashSet<int> zone)
            {
                foreach (int p in zone)
                    if (_patchIn[p]) return true;
                return false;
            }

            /// <summary>첫 시작 평지에서 <see cref="HopMeters"/> 안의 지을 자리 묶음을 더 없을 때까지 잇는다.</summary>
            public void LinkAll()
            {
                foreach (int p in _zones[0]) Join(p);
                var near = new int[_site.Length];
                bool grew = true;
                while (grew && MissingZones() > 0)
                {
                    grew = false;
                    Nearest(near);
                    for (int i = 0; i < _site.Length; i++)
                    {
                        if (_site[i] != 1 || near[i] == None || _patchIn[_patch[i]]) continue;
                        Join(_patch[i]);
                        grew = true;
                    }
                }
            }

            void Join(int patch)
            {
                _patchIn[patch] = true;
                foreach (int c in _cells[patch]) _in[c] = true;
            }

            /// <summary>
            /// 이어진 시작 평지들에서 막힌 시작 평지 하나까지, 저장소 한 채 = 1 · 빈터 = 1 + <see cref="ClearingCost"/> 로 가장 적게 드는 길의 빈터 칸들.
            /// 숲을 터도 길이 없으면 빈 목록. 한 단계에 저장소 한 채만큼 퍼져 나간다 (막힌 지도에서만 돈다).
            /// </summary>
            public List<int> ClearingsToMissing()
            {
                var cost = new int[_site.Length];
                var from = new int[_site.Length];
                Array.Fill(cost, int.MaxValue);
                Array.Fill(from, None);
                Array.Clear(_in, 0, _in.Length);
                var goal = new bool[_cells.Count];
                foreach (var zone in _zones)
                    if (!Linked(zone))
                        foreach (int p in zone) goal[p] = true;
                foreach (var start in _starts)
                    foreach (int i in start)
                        if (_patchIn[_patch[i]]) cost[i] = 0;

                var near = new int[_site.Length];
                int last = 0;   // 마지막으로 새 자리가 잡힌 단계
                for (int level = 0; level <= last; level++)
                {
                    for (int i = 0; i < _site.Length; i++)
                    {
                        if (cost[i] != level) continue;
                        _in[i] = true;
                        if (_site[i] != 1 || !goal[_patch[i]]) continue;
                        var clearings = new List<int>();
                        for (int at = i; at != None; at = from[at])
                            if (_site[at] == 2) clearings.Add(at);
                        return clearings;
                    }
                    Nearest(near);
                    for (int i = 0; i < _site.Length; i++)
                    {
                        if (near[i] == None || (_site[i] == 2 && DistSq(i, near[i]) > _clearHopSq)) continue;
                        int c = level + 1 + (_site[i] == 2 ? ClearingCost : 0);
                        if (c >= cost[i]) continue;
                        cost[i] = c;
                        from[i] = near[i];
                        last = math.max(last, c);
                    }
                }
                return new List<int>();
            }

            int DistSq(int a, int b)
            {
                int dx = a % _w - b % _w, dy = a / _w - b / _w;
                return dx * dx + dy * dy;
            }

            /// <summary>칸마다 <see cref="_hop"/> 칸 안에서 가장 가까운 이어진 자리 (없으면 -1). 세로로 가장 가까운 칸을 먼저 찾고 가로로 견준다.</summary>
            void Nearest(int[] near)
            {
                var up = new int[_site.Length];   // 같은 세로줄에서 가장 가까운 이어진 칸의 y (없으면 -1)
                for (int x = 0; x < _w; x++)
                {
                    int last = None;
                    for (int y = 0; y < _h; y++)
                    {
                        if (_in[y * _w + x]) last = y;
                        up[y * _w + x] = last;
                    }
                    last = None;
                    for (int y = _h - 1; y >= 0; y--)
                    {
                        int i = y * _w + x;
                        if (_in[i]) last = y;
                        if (last != None && (up[i] == None || last - y < y - up[i])) up[i] = last;
                    }
                }
                for (int y = 0; y < _h; y++)
                    for (int x = 0; x < _w; x++)
                    {
                        int i = y * _w + x, bestD = _hopSq + 1;
                        near[i] = None;
                        if (_site[i] == 0 || _in[i]) continue;
                        for (int k = 0; k <= _hop && k * k < bestD; k++)
                            for (int side = -1; side <= 1; side += 2)
                            {
                                int nx = x + k * side;
                                if (nx < 0 || nx >= _w) continue;
                                int ny = up[y * _w + nx];
                                if (ny == None) continue;
                                int d = k * k + (ny - y) * (ny - y);
                                if (d >= bestD) continue;
                                bestD = d;
                                near[i] = ny * _w + nx;
                            }
                    }
            }
        }
    }
}
