using System;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 격자 지형 (맵 생성·길찾기용 관리 객체. 잡에서는 <see cref="TerrainGrid"/> 로 바꿔 쓴다).
    /// 맵은 원점을 중심으로 하며, 칸 (0,0) 이 (-폭/2, -높이/2) 모서리다. 맵 밖은 통행 불가(절벽)로 취급한다.
    /// 산 칸은 1~<see cref="MaxMountainLevel"/> 높이 단계를 따로 가진다.
    /// </summary>
    public sealed partial class TerrainMap
    {
        /// <summary>산의 최대 높이 단계.</summary>
        public const int MaxMountainLevel = TerrainTable.MaxMountainLevel;

        private readonly TerrainType[] _cells;
        private readonly byte[] _levels;
        private int _version;
        private float[] _infantryCost, _cavalryCost;
        private int _costVersion = -1;

        public TerrainMap(int width, int height, float cellSize, TerrainType fill = TerrainType.Field)
        {
            Width = width;
            Height = height;
            CellSize = cellSize;
            _cells = new TerrainType[width * height];
            _levels = new byte[width * height];
            if (fill != TerrainType.Field) Array.Fill(_cells, fill);
        }

        public int Width { get; }
        public int Height { get; }
        public float CellSize { get; }

        /// <summary>원점에서 맵 가장자리까지 거리 (X 방향, m).</summary>
        public float HalfWidth => Width * CellSize / 2f;

        /// <summary>원점에서 맵 가장자리까지 거리 (Y 방향, m).</summary>
        public float HalfHeight => Height * CellSize / 2f;

        public TerrainType this[int x, int y]
        {
            get => InBounds(x, y) ? _cells[y * Width + x] : TerrainType.Cliff;
            set
            {
                if (InBounds(x, y))
                {
                    _cells[y * Width + x] = value;
                    _version++;
                }
            }
        }

        /// <summary>칸이 바뀔 때마다 늘어나는 번호 (미니맵 등이 다시 그릴지 판단).</summary>
        public int Version => _version;

        /// <summary>막힌 칸 수 (산성 목책). 지형 종류는 그대로 두고 통행만 막는다. 겹쳐 막으면 센다. 처음 막을 때 만든다.</summary>
        private byte[] _blocked;

        /// <summary>닫힌 산성 성문 칸 = 주인 팀 + 1 (그 팀만 지나감), 0 = 열림. 길찾기 비용에는 넣지 않는다 (잡의 이동 판정만).</summary>
        private byte[] _gates;

        public byte GateAt(int x, int y) => _gates != null && InBounds(x, y) ? _gates[y * Width + x] : (byte)0;

        public void SetGate(int x, int y, byte ownerPlusOne)
        {
            if (!InBounds(x, y)) return;
            _gates ??= new byte[_cells.Length];
            _gates[y * Width + x] = ownerPlusOne;
            _gateChanges++;
        }

        private int _gateChanges;

        /// <summary>
        /// 길찾기·이동에 쓰는 내용(칸 종류·산 단계·막힘·성문·물)이 바뀔 때마다 늘어나는 번호.
        /// <see cref="Version"/> 은 성문 여닫기에 오르지 않으므로(미니맵용) 지형 사본은 이 번호로 다시 만들지 판단한다.
        /// </summary>
        public int ContentVersion => _version + _gateChanges;

        /// <summary>건물(산성 목책)이 막은 칸인지.</summary>
        public bool IsBlocked(int x, int y) => _blocked != null && InBounds(x, y) && _blocked[y * Width + x] > 0;

        /// <summary>칸을 막거나(on) 막은 것을 하나 푼다. 바뀌면 <see cref="Version"/> 이 올라 비용표를 다시 만든다.</summary>
        public void Block(int x, int y, bool on)
        {
            if (!InBounds(x, y)) return;
            _blocked ??= new byte[_cells.Length];
            int i = y * Width + x;
            if (on) _blocked[i] = (byte)Math.Min(255, _blocked[i] + 1);
            else if (_blocked[i] > 0) _blocked[i]--;
            else return;
            _version++;
        }

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public int2 CellOf(float2 p)
            => new int2((int)MathF.Floor((p.x + HalfWidth) / CellSize), (int)MathF.Floor((p.y + HalfHeight) / CellSize));

        public float2 CenterOf(int x, int y)
            => new float2((x + 0.5f) * CellSize - HalfWidth, (y + 0.5f) * CellSize - HalfHeight);

        public TerrainType TypeAt(float2 p)
        {
            var c = CellOf(p);
            return this[c.x, c.y];
        }

        /// <summary>산의 높이 단계 (1~5). 산이 아니면 0.</summary>
        public int MountainLevelAt(int x, int y)
            => this[x, y] == TerrainType.Mountain ? Math.Clamp((int)_levels[y * Width + x], 1, MaxMountainLevel) : 0;

        /// <summary>산의 높이 단계를 정한다 (1~5). 산이 아닌 칸에는 효과가 없다.</summary>
        public void SetMountainLevel(int x, int y, int level)
        {
            if (InBounds(x, y))
            {
                _levels[y * Width + x] = (byte)Math.Clamp(level, 1, MaxMountainLevel);
                _version++;
            }
        }

        /// <summary>칸의 지형 효과. 산은 높이 단계가 반영된다.</summary>
        public TerrainInfo InfoAt(int x, int y)
        {
            var type = this[x, y];
            var info = type == TerrainType.Mountain ? TerrainTable.Mountain(MountainLevelAt(x, y)) : TerrainTable.Of(type);
            if (_water != null) info = TerrainTable.WithWater(info, WaterAt(x, y));
            if (IsBlocked(x, y)) info.Passable = false;
            return info;
        }

        public TerrainInfo InfoAt(float2 p)
        {
            var c = CellOf(p);
            return InfoAt(c.x, c.y);
        }

        /// <summary>
        /// 칸별 1m 이동 비용 (= 1 / 속도 배율, 통행 불가면 +∞). 인덱스는 y * Width + x.
        /// 길찾기·흐름장이 칸마다 지형표를 찾지 않도록 한 번 계산해 두고, 지형이 바뀌면 다시 만든다.
        /// </summary>
        public float[] CostGrid(bool mounted)
        {
            if (_costVersion != _version || _infantryCost == null || _cavalryCost == null)
            {
                _infantryCost = new float[_cells.Length];
                _cavalryCost = new float[_cells.Length];
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                    {
                        var info = InfoAt(x, y);
                        int i = y * Width + x;
                        _infantryCost[i] = info.PassableFor(false) && info.InfantrySpeed > 0 ? 1f / info.InfantrySpeed : float.PositiveInfinity;
                        _cavalryCost[i] = info.PassableFor(true) ? 1f / info.CavalrySpeed : float.PositiveInfinity;
                    }
                _costVersion = _version;
            }
            return mounted ? _cavalryCost : _infantryCost;
        }

        /// <summary>높이 단계 (계곡 -1, 평지와 다리 위 0, 산 1~5).</summary>
        public int ElevationAt(int x, int y) => InfoAt(x, y).Elevation;

        /// <summary>통행 가능 여부. mounted 면 기병 기준 (높은 산은 못 올라간다).</summary>
        public bool IsPassable(float2 p, bool mounted = false) => InfoAt(p).PassableFor(mounted);

        public bool IsPassable(int x, int y, bool mounted = false) => InfoAt(x, y).PassableFor(mounted);

        /// <summary>사각형 영역(양 끝 포함)을 한 지형으로 채운다.</summary>
        public void Fill(int x0, int y0, int x1, int y1, TerrainType type)
        {
            for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
                for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++)
                    this[x, y] = type;
        }

        /// <summary>p 가 (mounted 기준) 통행 불가 칸이면 가장 가까운 통행 가능 칸의 중심을, 아니면 p 를 그대로 돌려준다.</summary>
        public float2 NearestPassable(float2 p, bool mounted = false)
        {
            if (IsPassable(p, mounted)) return p;
            var c = CellOf(p);
            for (int r = 1; r < Math.Max(Width, Height); r++)
            {
                bool found = false;
                float2 best = default;
                float bestDist = float.MaxValue;
                for (int y = c.y - r; y <= c.y + r; y++)
                {
                    for (int x = c.x - r; x <= c.x + r; x++)
                    {
                        if (Math.Max(Math.Abs(x - c.x), Math.Abs(y - c.y)) != r) continue;
                        if (!InBounds(x, y) || !IsPassable(x, y, mounted)) continue;
                        var center = CenterOf(x, y);
                        float d = math.distancesq(center, p);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = center;
                            found = true;
                        }
                    }
                }
                if (found) return best;
            }
            return p;
        }
    }
}
