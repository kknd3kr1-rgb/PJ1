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
    public sealed partial class PlaySession : IDisposable
    {
        /// <summary>시작 평지 반지름 (m). 30 이면 큰 숲·산 속 시작 자리에서 기마병영 등을 놓을 땅이 모자랐다 (사용자 결정 2026-12-26, 30→36).</summary>
        public const float StartFlatRadius = 36f;

        public const int DefaultMapCells = 512;          // 512칸 × 2m = 1024m
        /// <summary>
        /// 본 게임은 시작 군대 없이 사령부·일꾼 숙소·정찰대 2팀으로 시작한다 (사용자 결정 2026-12-17 "키워 가는 RTS").
        /// 0 보다 크면 그만큼 혼성 부대 군대를 더 놓는다 (테스트·전투 연습용).
        /// </summary>
        public const int DefaultUnitsPerTeam = 0;

        /// <summary>본 게임 시작 정찰대: 보병 정찰병 3명 1팀, 기병 정찰대 3명 1팀.</summary>
        public const int StartScoutsPerTeam = 3;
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

            /// <summary>게임 설정 (13-13): 지형 성격, 시작 자원, 요충지 점령 승리, 팀별 색 번호 (화면이 읽음, 없으면 기본 순서).</summary>
            public TerrainStyle Terrain;
            public StartResources Resources;
            public bool PointVictory;
            public int[] ColorIndices;

            /// <summary>플레이어 부대 번호별 프리셋 (<see cref="SquadPresetPlan"/>). 본 게임에서만 쓴다 (전투 연습은 시작 군대 구성이 프리셋).</summary>
            public SquadPreset[] SquadPresets;

            /// <summary>플레이어 팀에도 AI 를 붙인다 (자동 테스트·관전용).</summary>
            public bool PlayerAi;

            /// <summary>다른 팀 AI 가 시야(안개)로만 판단하고 요충지를 잡는다 (실제 게임 모드).</summary>
            public bool RealGame = true;

            /// <summary>팀 번호별 AI 난이도 (없거나 짧으면 보통, 13-5).</summary>
            public AiDifficulty[] Difficulties;

            public AiDifficulty DifficultyOf(int team) => Difficulties != null && team < Difficulties.Length ? Difficulties[team] : AiDifficulty.Normal;

            /// <summary>자원·건물: 팀마다 식량·사령부·일꾼 숙소로 시작하고 AI 가 짓고 훈련한다 (<see cref="EconomySetup"/>).</summary>
            public bool Economy = true;

            /// <summary>
            /// 실제 지형 고도 파일(SRTM .hgt) 전체 경로. 있으면 무작위 맵 대신 이 고도로 맵을 만든다 (<see cref="RealTerrainImport"/>).
            /// </summary>
            public string RealTerrainPath;

            /// <summary>실제 지형 파일의 칸 간격 (m). SRTM 1초 ≈ 30, 3초 ≈ 90.</summary>
            public float RealTerrainCellMeters = 30f;

            /// <summary>
            /// 연습 미션 번호 (1~4, 0 = 아님, docs/tutorial-missions.md). 켜면 미션의 고정 시드 지도(<see cref="TutorialMaps"/>)에 두 팀,
            /// AI·시작 정찰대·자동 탐색·기본 경제·승패 판정을 끄고 미션의 병력·건물을 놓는다 (<see cref="TutorialMissions.Setup"/>).
            /// </summary>
            public int Mission;
        }

        public TerrainMap Map { get; }
        public Battlefield Battlefield { get; }
        public byte PlayerTeam { get; }
        public int Teams { get; }
        public int UnitsPerTeam { get; }

        /// <summary>맵을 만든 시드 (화면은 AI 팀 스킨을 고를 때도 쓴다).</summary>
        public int Seed { get; }

        /// <summary>팀별 색 번호 (화면이 읽음, null = 기본 순서).</summary>
        public int[] ColorIndices { get; internal set; }

        /// <summary>맵을 만든 지형 성격 (저장 목록에 보이는 용도, 모르면 null). 저장 내용이 아니라 저장 파일의 머리글에 남는다.</summary>
        public TerrainStyle? Terrain { get; set; }

        /// <summary>연습 미션 번호 (0 = 아님). 미션에서는 자동·비상 저장, 저장 단추, 도전과제를 끈다 (화면 쪽).</summary>
        public int Mission { get; }

        /// <summary>연습 미션 진행 (미션이 아니면 null).</summary>
        public MissionRunner MissionRunner { get; }

        public IReadOnlyList<TeamAi> Ais => _ais;
        public IReadOnlyList<ScoutExplorer> Explorers => _explorers;

        /// <summary>지금까지 진행한 게임 시간 (초).</summary>
        public float GameTime => Battlefield.TickNumber * SimTime.TickSeconds;

        /// <summary>마지막 <see cref="Advance"/> 에서 따라잡지 못하고 버린 실제 시간 (초, 성능 지표).</summary>
        public float DroppedTime { get; private set; }

        /// <summary>마지막 <see cref="Advance"/> 에서 돌린 틱 수, 그 틱들에 든 시간 합과 가장 느린 틱 (ms, 성능 지표).</summary>
        public int LastTicks { get; private set; }
        public double LastTickMsSum { get; private set; }
        public double LastTickMsMax { get; private set; }

        readonly List<TeamAi> _ais = new List<TeamAi>();
        readonly List<ScoutExplorer> _explorers = new List<ScoutExplorer>();
        readonly float _startOffset;
        float _accumulator;

        public PlaySession(Options o)
        {
            Mission = o.Mission;
            if (Mission > 0)   // 연습 미션: 384칸 고정 시드, 두 팀, 시작 군대·경제 없음 (미션이 따로 놓는다)
            {
                if (Mission > TutorialMissions.Count) throw new ArgumentOutOfRangeException(nameof(o.Mission));
                o = new Options { Mission = Mission, Seed = TutorialMaps.Seeds[Mission - 1], Teams = 2, UnitsPerTeam = 0, MapCells = TutorialMaps.Cells, PlayerTeam = 0, Economy = false, RealGame = false };
            }
            Teams = math.clamp(o.Teams, 2, 4);
            UnitsPerTeam = math.max(0, o.UnitsPerTeam);
            PlayerTeam = o.PlayerTeam;
            Seed = o.Seed;
            ColorIndices = o.ColorIndices;
            if (string.IsNullOrEmpty(o.RealTerrainPath)) Terrain = o.Terrain;

            // 시작 위치: 맵 중심에서 같은 거리의 모서리 방향. 군대 크기에 맞춰 평지 반경과 거리를 정한다
            float half = o.MapCells * 2f / 2f;
            float side = math.ceil(math.sqrt(UnitsPerTeam)) * FormationSpacing;
            float flatRadius = math.max(side * 0.71f + 10f, StartFlatRadius);   // 군대가 없어도 사령부·정찰대·첫 건물 자리
            _startOffset = math.min(half - flatRadius - 8f, math.max(flatRadius + 30f, half * 0.3f));

            var flatZones = Enumerable.Range(0, Teams).Select(t => (StartOf(t), flatRadius)).ToArray();
            Map = Mission > 0 ? TutorialMaps.Create(Mission, o.Seed)
                : !string.IsNullOrEmpty(o.RealTerrainPath)
                ? RealTerrainImport.FromHgtFile(o.RealTerrainPath, new RealTerrainOptions
                {
                    Width = o.MapCells,
                    Height = o.MapCells,
                    SourceCellMeters = o.RealTerrainCellMeters,
                    FlatZones = flatZones,
                })
                : MapGenerator.Generate(GameSetup.Apply(o.Terrain, new MapGenOptions
                {
                    Width = o.MapCells,
                    Height = o.MapCells,
                    Seed = o.Seed,
                    MountainStepCells = 3,   // 넓은 맵: 산 한 단계 폭 6m
                    FlatZones = flatZones,
                }));
            if (!string.IsNullOrEmpty(o.RealTerrainPath))   // 실제 지형은 높이만 있으므로 숲은 무작위로 (사용자 결정 2026-12-16)
                MapGenerator.ScatterForest(Map, o.Seed, flatZones);
            Battlefield = new Battlefield(Map) { Strategic = StrategicPoints.Find(Map), VictoryRulesOn = o.Economy, PointVictoryOn = o.PointVictory };   // 승리·패배 (13-1 B)

            for (int t = 0; t < Teams; t++)   // 시작 군대(전투 연습·테스트용)는 혼성 부대(F1 부터, 부대당 최대 200기)로 만들어 넣는다 (부대 단위 운용)
            {
                if (UnitsPerTeam == 0) break;
                var roster = Battlefield.SquadsOf((byte)t);
                foreach (var (unit, squad) in SpawnArmy((byte)t))
                    if (squad < roster.Squads.Count) roster.EnlistNew(unit, _ => true, squad);
                    else roster.EnlistNew(unit, _ => false);   // 부대 수를 넘는 병력은 미지정(대기)
                for (int i = 0; i < roster.Squads.Count; i++)
                    if (roster.Squads[i].Count > 0)   // 같은 구성을 프리셋으로: 부대원이 죽으면 같은 병종 새 병력이 채운다
                        roster.SetPreset(i, new SquadPreset(StartSquadName(i), roster.Squads[i].CountsByType.Select(kv => new SquadSlot(kv.Key, kv.Value)).ToList()));
                Battlefield.SetSquadFront(Battlefield.UnitsOf((byte)t), -StartOf(t));   // 후방 공격 판정: 시작 부대 앞 = 맵 가운데 쪽
            }
            if (UnitsPerTeam == 0) SquadPresetPlan.Apply(Battlefield.SquadsOf(PlayerTeam), o.SquadPresets);
            float rich = GameSetup.ResourceScale(o.Resources);
            if (o.Economy)   // 사령부는 군대 대열 뒤쪽 시작 평지 안에 (EconomySetup.cs)
                for (int t = 0; t < Teams; t++)
                    EconomySetup.StartTeam(Battlefield, (byte)t, EconomySetup.HomeBehind(Map, StartOf(t), -StartOf(t), side / 2f + 8f), -StartOf(t),
                        EconomyRules.StartFood * rich, wood: EconomyRules.StartWood * rich, stone: EconomyRules.StartStone * rich);
            if (Mission > 0)   // AI·정찰대·자동 탐색 없이 미션이 놓은 그대로
            {
                Battlefield.VisionOf(PlayerTeam).RevealAll = true;   // 안개는 걷어 둔다 (산성이 처음부터 보이게)
                MissionRunner = new MissionRunner(Battlefield, Mission, TutorialMissions.Setup(Battlefield, Mission));
                return;
            }
            for (int t = 0; t < Teams; t++) SpawnStartScouts((byte)t);
            for (int t = 0; t < Teams; t++)
                if (t != PlayerTeam || o.PlayerAi)
                    _ais.Add(new TeamAi(Battlefield, (byte)t, TeamAi.IntervalFor(o.DifficultyOf(t)))
                        { UseFog = o.RealGame, SeizeStrategicPoints = o.RealGame, Difficulty = o.DifficultyOf(t) });
            for (int t = 0; t < Teams; t++) _explorers.Add(new ScoutExplorer(Battlefield, (byte)t));
        }

        /// <summary>시작 정찰대 2팀 (보병 정찰병 3명 · 기병 정찰대 3명): 시작 지점에서 맵 가운데 쪽으로 조금 나가 선다.</summary>
        void SpawnStartScouts(byte team)
        {
            var center = StartOf(team);
            var forward = math.normalizesafe(-center, new float2(0, 1));
            var side = new float2(-forward.y, forward.x);
            var roster = Battlefield.ScoutsOf(team);
            foreach (var (type, lane) in new[] { (UnitCatalog.Scout, -1f), (UnitCatalog.ScoutCavalry, 1f) })
                for (int i = 0; i < StartScoutsPerTeam; i++)
                {
                    var p = center + forward * 6f + side * (lane * 5f + (i - 1) * 1.6f);
                    roster.Enlist(Battlefield.Spawn(type, team, p, forward));
                }
        }

        /// <summary>팀의 시작 지점 (군대 대열 중심).</summary>
        public float2 StartOf(int team) => team switch
        {
            0 => new float2(-_startOffset, _startOffset),
            1 => new float2(_startOffset, -_startOffset),
            2 => new float2(_startOffset, _startOffset),
            _ => new float2(-_startOffset, -_startOffset),
        };

        /// <summary>
        /// 시작 군대 부대 구성 (혼성, 사용자 요청 2026-12-17, 전투 연습·테스트용). 부대마다 200기, 모든 팀이 같다.
        /// 정찰병·기병 정찰대는 부대에 넣지 않는다 (정찰대 편성, 사용자 결정 2026-12-17).
        /// 2,000기면 보병대 4 · 궁병대 2 · 기병대 2 · 유격대 1 · 혼성대 1 (마지막 보병대는 F 칸이 모자라 대기).
        /// </summary>
        public static readonly (string Name, (string Key, int Count)[] Slots)[] StartSquadTemplates =
        {
            ("보병대", new[] { ("spearman", 65), ("swordsman", 50), ("hammer", 25), ("archer", 40), ("crossbow", 20) }),
            ("궁병대", new[] { ("spearman", 40), ("archer", 60), ("longbow", 60), ("crossbow", 40) }),
            ("기병대", new[] { ("sword_cav", 60), ("lancer", 60), ("heavy_cav", 40), ("horse_archer", 40) }),
            ("유격대", new[] { ("dagger", 80), ("horse_archer", 50), ("archer", 40), ("crossbow", 30) }),
            ("혼성대", new[] { ("spearman", 40), ("swordsman", 40), ("archer", 40), ("sword_cav", 40), ("lancer", 40) }),
        };

        /// <summary>F1 부터 어떤 구성을 쓰는지 (작은 군대도 섞이도록 보병·기병·궁병을 먼저).</summary>
        static readonly int[] StartSquadOrder = { 0, 2, 1, 4, 3, 0, 2, 1, 0, 0 };

        static string StartSquadName(int squad) => $"{StartSquadTemplates[StartSquadOrder[squad % StartSquadOrder.Length]].Name}";

        /// <summary>부대 하나(n 기)의 병종 목록: 구성 비율대로 (큰 나머지 순으로 반올림).</summary>
        public static List<UnitType> StartSquadUnits(int squad, int n)
        {
            var slots = StartSquadTemplates[StartSquadOrder[squad % StartSquadOrder.Length]].Slots;
            int total = slots.Sum(s => s.Count);
            var counts = slots.Select(s => s.Count * n / total).ToArray();
            var order = Enumerable.Range(0, slots.Length).OrderByDescending(i => (slots[i].Count * n) % total).ThenBy(i => i).ToList();
            for (int k = 0; counts.Sum() < n; k++) counts[order[k % order.Count]]++;
            var list = new List<UnitType>(n);
            for (int i = 0; i < slots.Length; i++)
                for (int c = 0; c < counts[i]; c++) list.Add(UnitCatalog.ByKey(slots[i].Key));
            return list;
        }

        /// <summary>
        /// 시작 군대: 맵 중심을 바라보는 네모 대열을 앞에서부터 부대(200기)마다 띠로 나누고, 띠 안에서는 근접 앞·궁병 뒤·기병 양옆 (방진 배치).
        /// (유닛, 부대 번호) 목록을 돌려준다.
        /// </summary>
        List<(Entity Unit, int Squad)> SpawnArmy(byte team)
        {
            var center = StartOf(team);
            var forward = -center;   // 맵 중심을 바라본다
            var offsets = Formation.Grid(UnitsPerTeam, FormationSpacing, forward);   // 첫 줄이 앞
            var result = new List<(Entity, int)>(UnitsPerTeam);
            int start = 0;
            for (int squad = 0; start < UnitsPerTeam; squad++)
            {
                int n = math.min(SquadRoster.MaxSquadSize, UnitsPerTeam - start);
                var types = StartSquadUnits(squad, n);
                var band = offsets.GetRange(start, n);
                var roles = types.Select(t => Formation.RoleOf(t.Stats, t.Id)).ToList();
                var pick = Formation.Assign(FormationKind.Box, band, roles, band, forward, FormationSpacing);
                for (int i = 0; i < n; i++)
                    result.Add((Battlefield.Spawn(types[i], team, center + band[pick[i]], forward), squad));
                start += n;
            }
            return result;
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
            LastTickMsSum = LastTickMsMax = 0;
            while (_accumulator >= SimTime.TickSeconds && ticks < MaxTicksPerFrame)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                Tick();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                LastTickMsSum += ms;
                LastTickMsMax = math.max(LastTickMsMax, ms);
                _accumulator -= SimTime.TickSeconds;
                ticks++;
            }
            LastTicks = ticks;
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

        public void Dispose()
        {
            MissionRunner?.Dispose();
            Battlefield.Dispose();
        }
    }
}
