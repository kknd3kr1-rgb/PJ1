using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 실제 플레이 한 판: 맵 생성 → <see cref="Battlefield"/> → 팀별 군대 → 다른 팀 AI·정찰 자동 탐색 → 고정 틱 진행.
    /// 화면·입력과 상관없는 순수 규칙 쪽 준비라 batchmode 자동 테스트에서도 그대로 쓴다 (Godot Main 의 시작 부분을 옮긴 것).
    /// </summary>
    public sealed class PlaySession : IDisposable
    {
        public const int DefaultMapCells = 512;          // 512칸 × 2m = 1024m
        public const int DefaultUnitsPerTeam = 2000;
        public const float FormationSpacing = 1.1f;      // 유닛 크기(반지름)에 맞춘 시작 대열 간격

        /// <summary>한 프레임에 따라잡는 틱 수 상한 (느린 프레임에서 몰아 돌려 더 느려지지 않게).</summary>
        public const int MaxTicksPerFrame = 4;

        public sealed class Options
        {
            public int Seed = 12345;
            public int Teams = 2;
            public int UnitsPerTeam = DefaultUnitsPerTeam;
            public int MapCells = DefaultMapCells;
            public byte PlayerTeam = 0;

            /// <summary>플레이어 팀에도 AI 를 붙인다 (자동 테스트·관전용).</summary>
            public bool PlayerAi;

            /// <summary>다른 팀 AI 가 시야(안개)로만 판단하고 요충지를 잡는다 (실제 게임 모드).</summary>
            public bool RealGame = true;

            /// <summary>자원·건물: 팀마다 식량·사령부·일꾼으로 시작하고 AI 가 짓고 훈련한다 (<see cref="EconomySetup"/>).</summary>
            public bool Economy = true;

            /// <summary>
            /// 실제 지형 고도 파일(SRTM .hgt) 전체 경로. 있으면 무작위 맵 대신 이 고도로 맵을 만든다 (<see cref="RealTerrainImport"/>).
            /// </summary>
            public string RealTerrainPath;

            /// <summary>실제 지형 파일의 칸 간격 (m). SRTM 1초 ≈ 30, 3초 ≈ 90.</summary>
            public float RealTerrainCellMeters = 30f;
        }

        public TerrainMap Map { get; }
        public Battlefield Battlefield { get; }
        public byte PlayerTeam { get; }
        public int Teams { get; }
        public int UnitsPerTeam { get; }
        public IReadOnlyList<TeamAi> Ais => _ais;
        public IReadOnlyList<ScoutExplorer> Explorers => _explorers;

        /// <summary>지금까지 진행한 게임 시간 (초).</summary>
        public float GameTime => Battlefield.TickNumber * SimTime.TickSeconds;

        /// <summary>마지막 <see cref="Advance"/> 에서 따라잡지 못하고 버린 실제 시간 (초, 성능 지표).</summary>
        public float DroppedTime { get; private set; }

        readonly List<TeamAi> _ais = new List<TeamAi>();
        readonly List<ScoutExplorer> _explorers = new List<ScoutExplorer>();
        readonly float _startOffset;
        float _accumulator;

        public PlaySession(Options o)
        {
            Teams = math.clamp(o.Teams, 2, 4);
            UnitsPerTeam = math.max(1, o.UnitsPerTeam);
            PlayerTeam = o.PlayerTeam;

            // 시작 위치: 맵 중심에서 같은 거리의 모서리 방향. 군대 크기에 맞춰 평지 반경과 거리를 정한다
            float half = o.MapCells * 2f / 2f;
            float side = math.ceil(math.sqrt(UnitsPerTeam)) * FormationSpacing;
            float flatRadius = side * 0.71f + 10f;
            _startOffset = math.min(half - flatRadius - 8f, math.max(flatRadius + 30f, half * 0.3f));

            var flatZones = Enumerable.Range(0, Teams).Select(t => (StartOf(t), flatRadius)).ToArray();
            Map = !string.IsNullOrEmpty(o.RealTerrainPath)
                ? RealTerrainImport.FromHgtFile(o.RealTerrainPath, new RealTerrainOptions
                {
                    Width = o.MapCells,
                    Height = o.MapCells,
                    SourceCellMeters = o.RealTerrainCellMeters,
                    FlatZones = flatZones,
                })
                : MapGenerator.Generate(new MapGenOptions
                {
                    Width = o.MapCells,
                    Height = o.MapCells,
                    Seed = o.Seed,
                    MountainStepCells = 3,   // 넓은 맵: 산 한 단계 폭 6m
                    FlatZones = flatZones,
                });
            if (!string.IsNullOrEmpty(o.RealTerrainPath))   // 실제 지형은 높이만 있으므로 숲은 무작위로 (사용자 결정 2026-12-16)
                MapGenerator.ScatterForest(Map, o.Seed, flatZones);
            Battlefield = new Battlefield(Map) { Strategic = StrategicPoints.Find(Map) };

            for (int t = 0; t < Teams; t++) SpawnArmy((byte)t);
            for (int t = 0; t < Teams; t++)   // 시작 군대는 부대(F1 부터, 부대당 최대 200기)로 나눠 넣는다 (부대 단위 운용)
            {
                var roster = Battlefield.SquadsOf((byte)t);
                foreach (var u in Battlefield.UnitsOf((byte)t)) roster.EnlistNew(u, _ => true);
            }
            if (o.Economy)   // 사령부는 군대 대열 뒤쪽 시작 평지 안에 (EconomySetup.cs)
                for (int t = 0; t < Teams; t++)
                    EconomySetup.StartTeam(Battlefield, (byte)t, EconomySetup.HomeBehind(Map, StartOf(t), -StartOf(t), side / 2f + 8f), -StartOf(t));
            for (int t = 0; t < Teams; t++)
                if (t != PlayerTeam || o.PlayerAi)
                    _ais.Add(new TeamAi(Battlefield, (byte)t) { UseFog = o.RealGame, SeizeStrategicPoints = o.RealGame });
            for (int t = 0; t < Teams; t++) _explorers.Add(new ScoutExplorer(Battlefield, (byte)t));
        }

        /// <summary>팀의 시작 지점 (군대 대열 중심).</summary>
        public float2 StartOf(int team) => team switch
        {
            0 => new float2(-_startOffset, _startOffset),
            1 => new float2(_startOffset, -_startOffset),
            2 => new float2(_startOffset, _startOffset),
            _ => new float2(-_startOffset, -_startOffset),
        };

        void SpawnArmy(byte team)
        {
            var types = UnitCatalog.All
                .OrderBy(s => s.Stats.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
                .ToList();
            var center = StartOf(team);
            var forward = -center;   // 맵 중심을 바라본다
            var offsets = Formation.Grid(UnitsPerTeam, FormationSpacing, forward);
            for (int i = 0; i < UnitsPerTeam; i++)
                Battlefield.Spawn(types[(int)((long)i * types.Count / UnitsPerTeam)], team, center + offsets[i], forward);
        }

        /// <summary>한 틱: AI·정찰 판단 → 규칙 진행.</summary>
        public void Tick()
        {
            foreach (var ai in _ais) ai.Update(SimTime.TickSeconds);
            foreach (var e in _explorers) e.Update(SimTime.TickSeconds);
            Battlefield.Tick();
        }

        /// <summary>
        /// 실제 시간 realDt 초만큼 고정 틱을 돌린다 (틱 간격 <see cref="SimTime.TickSeconds"/>, 결정성·재현성).
        /// 한 번에 <see cref="MaxTicksPerFrame"/> 틱까지만 따라잡고 나머지는 버린다. 돌린 틱 수를 돌려준다.
        /// </summary>
        public int Advance(float realDt)
        {
            _accumulator += math.max(0f, realDt);
            int ticks = 0;
            while (_accumulator >= SimTime.TickSeconds && ticks < MaxTicksPerFrame)
            {
                Tick();
                _accumulator -= SimTime.TickSeconds;
                ticks++;
            }
            DroppedTime = 0f;
            if (_accumulator >= SimTime.TickSeconds)
            {
                DroppedTime = _accumulator;
                _accumulator = 0f;
            }
            return ticks;
        }

        /// <summary>마지막 틱 뒤로 흐른 시간의 비율 (0~1). 화면이 두 틱 사이를 부드럽게 이어 그릴 때 쓴다 (TickStart → Position).</summary>
        public float TickAlpha => math.saturate(_accumulator / SimTime.TickSeconds);

        /// <summary>살아 있는 팀 수.</summary>
        public int TeamsAlive => Enumerable.Range(0, Teams).Count(t => Battlefield.CountAlive((byte)t) > 0);

        public void Dispose() => Battlefield.Dispose();
    }
}
