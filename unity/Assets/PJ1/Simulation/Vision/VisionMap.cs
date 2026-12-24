using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>칸의 탐색 상태 (팀마다 따로).</summary>
    public enum Visibility : byte
    {
        /// <summary>한 번도 본 적 없음 (검게 가림).</summary>
        Unexplored = 0,

        /// <summary>본 적은 있지만 지금은 시야 밖 (지형만 회색으로, 적은 안 보임).</summary>
        Explored = 1,

        /// <summary>지금 시야 안.</summary>
        Visible = 2,
    }

    /// <summary>
    /// 한 팀의 시야 격자 (지형 칸 단위, core VisionMap 과 같은 규칙). 그 팀 유닛의 시야(높이 보정 포함) 원 안의 칸이 "보임",
    /// 한 번이라도 보인 칸은 이후 "탐색됨" 으로 남는다. 수천 기를 감당하도록 같은 칸에 선 유닛은 가장 넓은 시야 하나로만 칠한다.
    /// 계산은 Burst 잡(<see cref="VisionUpdateJob"/>)으로 하고, <see cref="Battlefield"/> 가 몇 틱마다 부른다.
    /// </summary>
    public sealed partial class VisionMap : IDisposable
    {
        readonly int _width, _height;
        readonly float2 _half;
        readonly float _cellSize;
        NativeArray<byte> _state;
        NativeList<int> _visibleCells;
        NativeArray<int> _cellRadius;   // 이번 갱신에서 칸별 가장 큰 시야 반경 (칸 수), 0 = 없음
        NativeList<int> _sources;
        NativeArray<int> _edges;        // 줄마다 원이 시작(+1)·끝(-1)나는 칸, 폭 + 1 칸씩. 갱신이 끝나면 늘 0
        NativeArray<int2> _rowSpans;    // 줄마다 _edges 를 쓴 범위 (처음, 끝)

        public VisionMap(TerrainMap map, byte team)
        {
            Team = team;
            _width = map.Width;
            _height = map.Height;
            _cellSize = map.CellSize;
            _half = new float2(map.HalfWidth, map.HalfHeight);
            _state = new NativeArray<byte>(map.Width * map.Height, Allocator.Persistent);
            _cellRadius = new NativeArray<int>(map.Width * map.Height, Allocator.Persistent);
            _visibleCells = new NativeList<int>(256, Allocator.Persistent);
            _sources = new NativeList<int>(64, Allocator.Persistent);
            _edges = new NativeArray<int>((map.Width + 1) * map.Height, Allocator.Persistent);
            _rowSpans = new NativeArray<int2>(map.Height, Allocator.Persistent);
        }

        public byte Team { get; }

        /// <summary>갱신할 때마다 1 씩 는다 (화면 쪽이 다시 그릴지 판단).</summary>
        public int Version { get; private set; }

        /// <summary>모든 칸을 보임으로 (시뮬레이터·관전용). 이후 갱신해도 계속 보인다.</summary>
        public bool RevealAll { get; set; }

        /// <summary>칸 상태 배열 (행 우선, 화면 갱신용). RevealAll 이면 의미 없음.</summary>
        public NativeArray<byte>.ReadOnly States => _state.AsReadOnly();

        public Visibility At(int x, int y)
            => RevealAll ? Visibility.Visible
             : x >= 0 && y >= 0 && x < _width && y < _height ? (Visibility)_state[y * _width + x] : Visibility.Unexplored;

        public Visibility At(float2 p)
        {
            var c = (int2)math.floor((p + _half) / _cellSize);
            return At(c.x, c.y);
        }

        public bool IsVisible(float2 p) => At(p) == Visibility.Visible;

        /// <summary>갱신 잡을 만든다 (유닛 위치·팀·능력치 배열은 여러 팀이 같이 읽는다).</summary>
        internal VisionUpdateJob CreateJob(in TerrainGrid terrain, NativeArray<Position> positions, NativeArray<Team> teams, NativeArray<UnitCore> cores,
                                           NativeArray<UnitStrategy> strategies, NativeArray<SightSource> extra)
        {
            Version++;
            return new VisionUpdateJob
            {
                Terrain = terrain, Positions = positions, Teams = teams, Cores = cores, Strategies = strategies, Extra = extra, Team = Team,
                State = _state, VisibleCells = _visibleCells, CellRadius = _cellRadius, Sources = _sources, Edges = _edges, RowSpans = _rowSpans,
            };
        }

        public void Dispose()
        {
            _state.Dispose();
            _cellRadius.Dispose();
            _visibleCells.Dispose();
            _sources.Dispose();
            _edges.Dispose();
            _rowSpans.Dispose();
        }
    }

    /// <summary>유닛이 아닌 시야 출처 (건물). 시야는 지형 높이와 상관없이 정해진 반경.</summary>
    public struct SightSource
    {
        public float2 Position;
        public float Sight;
        public byte Team;
    }

    /// <summary>
    /// 한 팀의 시야를 다시 계산한다: 지난번 보이던 칸은 "탐색됨", 칸마다 가장 넓은 시야 원을 "보임" 으로 칠한다.
    /// 원이 많이 겹치므로 칸마다 칠하지 않고, 줄마다 원의 시작·끝만 적은 뒤 한 번 훑어 칠한다 (2026-12-24).
    /// </summary>
    [BurstCompile]
    public struct VisionUpdateJob : IJob
    {
        [ReadOnly] public TerrainGrid Terrain;
        [ReadOnly] public NativeArray<Position> Positions;
        [ReadOnly] public NativeArray<Team> Teams;
        [ReadOnly] public NativeArray<UnitCore> Cores;
        [ReadOnly] public NativeArray<UnitStrategy> Strategies;
        [ReadOnly] public NativeArray<SightSource> Extra;
        public byte Team;
        public NativeArray<byte> State;
        public NativeList<int> VisibleCells;
        public NativeArray<int> CellRadius;
        public NativeList<int> Sources;
        public NativeArray<int> Edges;
        public NativeArray<int2> RowSpans;

        public void Execute()
        {
            int w = Terrain.Width;
            float cs = Terrain.CellSize;

            for (int i = 0; i < VisibleCells.Length; i++) State[VisibleCells[i]] = (byte)Visibility.Explored;
            VisibleCells.Clear();

            for (int i = 0; i < Sources.Length; i++) CellRadius[Sources[i]] = 0;
            Sources.Clear();
            for (int i = 0; i < Positions.Length; i++)
            {
                if (Teams[i].Value != Team) continue;
                var p = Positions[i].Value;
                var c = Terrain.CellOf(p);
                if (!Terrain.InBounds(c)) continue;
                float sight = CombatRules.UnitSight(Cores[i].Stats, Terrain.InfoAt(c), Strategies[i].SightBonus);
                AddSource(c, sight, w, cs);
            }
            for (int i = 0; i < Extra.Length; i++)
            {
                if (Extra[i].Team != Team) continue;
                var c = Terrain.CellOf(Extra[i].Position);
                if (Terrain.InBounds(c)) AddSource(c, Extra[i].Sight, w, cs);
            }

            for (int y = 0; y < Terrain.Height; y++) RowSpans[y] = new int2(int.MaxValue, -1);
            for (int i = 0; i < Sources.Length; i++)
            {
                int index = Sources[i];
                Stamp(index % w, index / w, CellRadius[index]);
            }
            FillRows();
        }

        void AddSource(int2 c, float sight, int w, float cs)
        {
            int r = math.max(1, (int)math.ceil(sight / cs));
            int index = c.y * w + c.x;
            if (CellRadius[index] == 0) Sources.Add(index);
            if (r > CellRadius[index]) CellRadius[index] = r;
        }

        void Stamp(int cx, int cy, int r)
        {
            int w = Terrain.Width, h = Terrain.Height;
            int r2 = r * r;
            for (int dy = -r; dy <= r; dy++)
            {
                int y = cy + dy;
                if ((uint)y >= (uint)h) continue;
                int span = (int)math.sqrt(r2 - dy * dy);
                int x0 = math.max(0, cx - span), x1 = math.min(w - 1, cx + span);
                int row = y * (w + 1);
                Edges[row + x0]++;
                Edges[row + x1 + 1]--;
                var span01 = RowSpans[y];
                RowSpans[y] = new int2(math.min(span01.x, x0), math.max(span01.y, x1 + 1));
            }
        }

        /// <summary>줄마다 시작·끝을 더해 가며 원이 하나라도 덮은 칸을 칠하고, Edges 를 0 으로 되돌린다.</summary>
        void FillRows()
        {
            int w = Terrain.Width;
            for (int y = 0; y < Terrain.Height; y++)
            {
                var range = RowSpans[y];
                int row = y * (w + 1), cells = y * w, covered = 0;
                for (int x = range.x; x <= range.y; x++)
                {
                    covered += Edges[row + x];
                    Edges[row + x] = 0;
                    if (covered <= 0) continue;
                    State[cells + x] = (byte)Visibility.Visible;
                    VisibleCells.Add(cells + x);
                }
            }
        }
    }
}
