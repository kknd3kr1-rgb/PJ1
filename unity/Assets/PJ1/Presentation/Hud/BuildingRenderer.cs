using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 건물 그리기 (1차, 단순한 모양): 종류마다 메시 하나(기와 지붕 + 팀 색 깃발·천), 인스턴싱으로 한 번에.
    /// 짓는 중: 기초(다진 땅·주춧돌·말뚝·팀 깃발) 위로 비계를 두르고 진행만큼 벽·지붕이 올라간다. 손상은 두 단계 (<see cref="BuildingLook"/>).
    /// 짓는 중인 길: 아직 안 지은 칸마다 말뚝, 짓기 시작한 칸은 진행만큼 흙더미.
    /// 내 건물은 늘, 적 건물은 내 시야 안일 때만 그린다.
    /// </summary>
    public sealed partial class BuildingRenderer : MonoBehaviour
    {
        private PlayGame _game;
        private InstanceBatch[] _batches;
        private NativeArray<InstanceData>[] _instances;
        private int _foundation, _scaffold, _debris, _wallBroken, _logBroken, _roadStakes, _roadMound, _wall, _log, _gate, _logGate, _shadow, _bridgeSite;
        /// <summary>짓는 중·손상 건물은 자르기·구멍을 그리는 재질(PJ1_CUT)로 따로 묶는다: 묶음 번호 + _cut. 멀쩡한 건물은 전과 같은 값싼 재질.</summary>
        private int _cut;
        private Body[] _bodies;
        private BuildingSmoke _smoke;
        /// <summary>연기 시계(초). 비우면 Time.time. 창 없는 촬영 도구는 시뮬레이션 시간을 넣는다.</summary>
        public System.Func<float> Clock;

        /// <summary>피해 표시 (docs/building-design.md 4장): 체력이 이 비율 아래면 그을림, 다음 비율 아래면 연기 기둥.</summary>
        public const float ScorchBelow = 0.66f, SmokeBelow = 0.33f;   // 기획 기준 (graphics-plan): 그을림 66%·연기 33% 아래

        /// <summary>이 진행 비율부터는 기초(말뚝·줄)를 걷는다.</summary>
        public const float ShellAt = 0.75f;

        public void Init(PlayGame game)
        {
            _game = game;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Buildings" };
            material.SetFloat("_WalkFreq", 0f);
            // 종류마다 하나 + 산성 2단계 이상은 반경이 달라 단계마다 하나 더
            int kinds = BuildingCatalog.All.Count, batches = kinds + EconomyRules.MaxFortressLevel - 1 + 13;   // 짓는 중 다리 + 기초·비계·잔해 더미·무너진 성벽·부러진 목책·길 말뚝·길 흙더미·성벽 조각·목책 조각·성문·통나무 성문·발밑 그림자
            _logBroken = batches - 13; _wallBroken = batches - 12; _debris = batches - 11; _logGate = batches - 10; _bridgeSite = batches - 9; _shadow = batches - 8; _foundation = batches - 7; _scaffold = batches - 6; _roadStakes = batches - 5; _roadMound = batches - 4; _wall = batches - 3; _log = batches - 2; _gate = batches - 1;
            _smoke = new BuildingSmoke();
            _cut = batches;
            var cutMaterial = new Material(material) { name = "PJ1 Buildings Cut" };
            cutMaterial.EnableKeyword("PJ1_CUT");
            _bodies = new Body[batches];
            _batches = new InstanceBatch[batches * 2];
            _instances = new NativeArray<InstanceData>[batches * 2];
            // 발밑 그림자 (그래픽 2단계): 건물은 지형 칸이 아니라 구운 그늘(SunVisibility)에 안 들어가 유닛 발밑 그림자 판을 크게 쓴다
            var shadowMat = new Material(Resources.Load<Shader>("PJ1/UnitShadow")) { name = "PJ1 Building Shadow" };
            for (int k = 0; k < batches; k++)
            {
                var mesh = k == _shadow ? new Mesh { name = "PJ1 Building Shadow", vertices = new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) }, triangles = new[] { 0, 2, 1, 0, 3, 2 } }
                    : k == _bridgeSite ? BridgeMeshes.Build(BridgeShape.Building).ToMesh("PJ1 Bridge Site") : k == _wall ? WallMesh() : k == _log ? LogWallMesh() : k == _gate ? GateMesh() : k == _logGate ? LogGateMesh() : k == _foundation ? FoundationMesh() : k == _scaffold ? Make("Building_Scaffold", ScaffoldShape) : k == _debris ? Make("Building_Debris", DebrisShape) : k == _wallBroken ? Make("FortWallBroken", WallBrokenShape) : k == _logBroken ? Make("LogWallBroken", LogBrokenShape) : k == _roadStakes ? RoadStakesMesh() : k == _roadMound ? RoadMoundMesh()
                    : k < kinds ? BuildMesh((BuildingKind)k) : FortressMesh(k - kinds + 2);
                _batches[k] = new InstanceBatch(mesh, k == _shadow ? shadowMat : material);
                _instances[k] = new NativeArray<InstanceData>(64, Allocator.Persistent);
                _batches[k + _cut] = new InstanceBatch(mesh, cutMaterial);
                _instances[k + _cut] = new NativeArray<InstanceData>(64, Allocator.Persistent);
                if (k != _shadow) _bodies[k] = Measure(mesh);
            }
        }

        private void LateUpdate()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null || _batches == null) return;
            var vision = field.VisionOf(_game.PlayerTeam);
            var counts = new int[_batches.Length];
            _smoke.Clear();
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (var e in field.AllBuildingEntities())
            {
                var b = field.BuildingOf(e);
                byte team = field.TeamOf(e);
                var p = field.PositionOf(e);
                if (team != _game.PlayerTeam && !vision.IsVisible(p)) continue;
                int k = b.Kind == BuildingKind.Fortress && b.Level >= 2 ? BuildingCatalog.All.Count + b.Level - 2 : (int)b.Kind;   // 평야 성채는 단계와 상관없이 곡식 창고 하나 (목책은 반경을 따라 커진다)
                var teamC = (Color)UnitRenderer.TeamColors[math.min(team, UnitRenderer.TeamColors.Length - 1)];
                var tc = teamC.linear;
                float y = _game.HeightAt(p);
                if (b.Kind == BuildingKind.Bridge)
                {
                    float cell = field.Terrain.CellSize;
                    float yaw = Waterways.CrossesAlongY(field.Terrain, field.Terrain.CellOf(p)) ? 0f : math.PI * 0.5f;
                    float health = math.saturate(field.HealthOf(e) / BuildingCatalog.Bridge.MaxHp);
                    Add(b.Complete ? (int)BuildingKind.Bridge : _bridgeSite, counts, new float4(p.x, TerrainRenderer.BridgeDeckHeight - BridgeMeshes.DeckY * cell, p.y, yaw),
                        new float4(tc.r, tc.g, tc.b, cell), b.Complete && health < ScorchBelow ? 0.35f + 0.65f * (ScorchBelow - health) / ScorchBelow : 0f);
                    min = math.min(min, p);
                    max = math.max(max, p);
                    continue;
                }
                var c = b.Complete ? teamC : Color.Lerp(teamC, Color.gray, 0.3f) * 0.9f;
                c = c.linear;
                var body = _bodies[k];
                bool raised = b.Complete || b.Progress > BuildingLook.RiseFrom;   // 벽이 올라가기 시작했는지
                float cut = b.Complete ? BuildingLook.NoCut : BuildingLook.CutHeight(b.Progress, body.Top);
                // 피해: 66% 아래 지붕 구멍·그을림·가는 연기, 33% 아래 내려앉은 지붕·불씨·연기 기둥 (BuildingLook)
                float hp = math.saturate(field.HealthOf(e) / math.max(1f, BuildingCatalog.Of(b.Kind).MaxHp));
                int stage = b.Complete ? BuildingLook.Stage(hp) : 0;
                float scorch = stage > 0 ? BuildingLook.Scorch(hp) : 0f;
                if (!b.Complete && b.Progress < ShellAt) Add(_foundation, counts, new float4(p.x, y, p.y, 0f), new float4(tc.r, tc.g, tc.b, b.Radius));
                if (!b.Complete && raised || b.Upgrading) Scaffold(p, y, body, cut, counts);
                if (raised)
                {
                    Add(k, counts, new float4(p.x, y, p.y, 0f), new float4(c.r, c.g, c.b, 1f), scorch, cut);
                    // 그림자 판 반경 = 0.6 × a (UnitShadow.shader). 산성은 목책 안이 통째로 어두워져 뺀다.
                    // shortcut: 판이 건물 중심 높이에 평평해 비탈에선 일부가 땅에 묻힌다, 비탈 건물이 어색해 보이면 지형 투영으로.
                    if (GraphicsOptions.Shadows && !EconomyRules.IsFort(b.Kind)) Add(_shadow, counts, new float4(p.x, y, p.y, 0f), new float4(1f, 1f, 1f, b.Radius * 1.4f));   // R6 구운 건물 그림자가 생겨 발밑 판은 닿는 곳 그늘만 (×2.2 는 겹쳐 너무 검었다, R7a ④)
                    if (stage > 0) { Smoke(p, y, b, stage); Debris(p, body, stage, counts); }
                    if (EconomyRules.IsFort(b.Kind)) Palisade(p, b.Radius, b.Kind == BuildingKind.PlainFort, new float4(c.r, c.g, c.b, 1f), counts, ref min, ref max, stage, scorch, b.Complete ? 1f : BuildingLook.Rise(b.Progress));
                }
                min = math.min(min, p);
                max = math.max(max, p);
            }
            // 짓는 중인 길: 내 길, 또는 지금 보이는 칸의 적 길
            var map = field.Terrain;
            foreach (var site in field.RoadSites)
            {
                if (site.Complete) continue;
                var mine = site.Team == _game.PlayerTeam;
                var rc = ((Color)UnitRenderer.TeamColors[math.min(site.Team, UnitRenderer.TeamColors.Length - 1)]).linear;
                for (int i = 0; i < site.Cells.Count; i++)
                {
                    float done = site.Progress[i];
                    if (done >= 1f) continue;
                    var cell = site.Cells[i];
                    var cp = map.CenterOf(cell.x, cell.y);
                    if (!mine && !vision.IsVisible(cp)) continue;
                    var pos = new float4(cp.x, _game.HeightAt(cp), cp.y, 0f);
                    Add(_roadStakes, counts, pos, new float4(rc.r, rc.g, rc.b, map.CellSize));
                    if (done > 0f) Add(_roadMound, counts, pos, new float4(1f, 1f, 1f, map.CellSize * (0.35f + 0.65f * done)));
                    min = math.min(min, cp); max = math.max(max, cp);
                }
            }

            var center = (min + max) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0, center.y), new Vector3(max.x - min.x + 20f, 200f, max.y - min.y + 20f));
            for (int k = 0; k < _batches.Length; k++)
            {
                _batches[k].Upload(_instances[k], counts[k]);
                if (counts[k] > 0) _batches[k].Draw(bounds);
            }
            _smoke.Draw();
        }

        /// <summary>셰이더와 같은 방향 돌리기 (yaw: +Z 기준, 위에서 볼 때 시계 방향).</summary>
        private static float2 Rotate(float2 v, float yaw)
        {
            float s = math.sin(yaw), c = math.cos(yaw);
            return new float2(v.x * c + v.y * s, -v.x * s + v.y * c);
        }

        /// <summary>
        /// 연기 기둥: 지붕 위에서 피어올라 커지며 올라가는 부드러운 연기 (<see cref="BuildingSmoke"/>, 매 프레임 시간으로 자리만 정한다).
        /// </summary>
        private void Smoke(float2 p, float ground, Building b, int stage)
        {
            // 건물마다 연기가 나는 지붕 자리·높이 (BuildMesh 모양에 맞춤)
            float2 at = p; float top;
            switch (b.Kind)
            {
                case BuildingKind.CommandCenter: at += new float2(0, 1.0f); top = 6.0f; break;
                case BuildingKind.Barracks: at += new float2(1.5f, 1.4f); top = 3.6f; break;
                case BuildingKind.Stable: at += new float2(1.5f, 1.8f); top = 3.2f; break;
                case BuildingKind.Storehouse: at += new float2(0.4f, 0.6f); top = 5.6f; break;
                case BuildingKind.Farm: at += new float2(-1.7f, 2.3f); top = 2.0f; break;
                case BuildingKind.PlainFort: at += new float2(8.1f, 8.1f); top = 3.0f; break;
                case BuildingKind.Lodge: at += new float2(0f, 0.8f); top = 3.2f; break;
                case BuildingKind.LumberCamp: case BuildingKind.Quarry: at += new float2(-1.2f, 1.2f); top = 2.6f; break;
                default: top = 6.5f + 1.8f * (b.Level - 1); break;   // 산성 망루
            }
            _smoke.Column(new float3(at.x, ground + top - (stage == 2 ? 0.6f : 0f), at.y), stage, GraphicsOptions.Quality, math.abs(p.x * 0.37f + p.y * 0.71f) % 1f, Clock?.Invoke() ?? Time.time);   // 건물마다 어긋나게
        }

        /// <summary>cut 을 주면(짓는 중 높이, 또는 손상 = NoCut) 필요할 때만 자르기 재질 묶음에 넣는다.</summary>
        private void Add(int k, int[] counts, float4 posYaw, float4 color, float scorch = 0f, float cut = 0f)
        {
            if (cut > 0f && (cut < BuildingLook.NoCut || scorch > 0f)) k += _cut;
            if (counts[k] == _instances[k].Length)
            {
                var bigger = new NativeArray<InstanceData>(_instances[k].Length * 2, Allocator.Persistent);
                NativeArray<InstanceData>.Copy(_instances[k], bigger, _instances[k].Length);
                _instances[k].Dispose();
                _instances[k] = bigger;
            }
            _instances[k][counts[k]++] = new InstanceData { PosYaw = posYaw, Color = color, Anim = new float4(0f, 1f, cut, scorch) };
        }

        // ── 짓는 중 모양 (반경 1 기준, 개체 크기 배율 = 건물 반경) ──

        /// <summary>기초: 다진 흙 바닥 + 둘레 주춧돌 + 모서리 말뚝과 줄 + 팀 색 깃발.</summary>
        private static Mesh FoundationMesh()
        {
            var k = NewKit();
            const float h = 0.82f;
            Box(k, new Vector3(0, 0.02f, 0), new Vector3(h * 2f, 0.04f, h * 2f), SoilCol);
            for (int i = 0; i < 12; i++)   // 둘레 주춧돌
            {
                float t = i / 12f * 4f; int side = (int)t; float f = t - side;
                var e = side switch { 0 => new Vector3(-h + 2 * h * f, 0, -h), 1 => new Vector3(h, 0, -h + 2 * h * f), 2 => new Vector3(h - 2 * h * f, 0, h), _ => new Vector3(-h, 0, h - 2 * h * f) };
                Box(k, e + new Vector3(0, 0.05f, 0), new Vector3(0.14f, 0.1f, 0.14f), i % 2 == 0 ? StoneCol : StoneDark);
            }
            foreach (var c in new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) })
            {
                k.Bar(c, c + new Vector3(0, 0.32f, 0), 0.05f, TimberCol);   // 말뚝
                k.TeamTint = true;
                k.Tri(c + new Vector3(0, 0.32f, 0), c + new Vector3(0, 0.22f, 0), c + new Vector3(0.14f, 0.28f, 0), Color.white);   // 팀 깃발
                k.Tri(c + new Vector3(0, 0.32f, 0), c + new Vector3(0.14f, 0.28f, 0), c + new Vector3(0, 0.22f, 0), Color.white);
                k.TeamTint = false;
            }
            for (int side = 0; side < 4; side++)   // 말뚝 사이 줄
            {
                var rot = Quaternion.Euler(0, 90f * side, 0);
                k.Bar(rot * new Vector3(-h, 0.2f, -h), rot * new Vector3(h, 0.2f, -h), 0.015f, new Color(0.9f, 0.88f, 0.8f));
            }
            return k.ToMesh("Building_Foundation");
        }

        /// <summary>길 공사 칸 (칸 크기 1 기준): 양쪽 말뚝 두 개와 팀 색 끈.</summary>
        private static Mesh RoadStakesMesh()
        {
            var k = NewKit();
            foreach (float x in new[] { -0.42f, 0.42f })
            {
                k.Bar(new Vector3(x, 0, 0), new Vector3(x, 0.28f, 0), 0.05f, TimberCol);
                k.TeamTint = true;
                k.Bar(new Vector3(x, 0.2f, -0.06f), new Vector3(x, 0.24f, 0.06f), 0.05f, Color.white);   // 팀 색 매듭
                k.TeamTint = false;
            }
            return k.ToMesh("RoadStakes");
        }

        /// <summary>길 공사 흙더미 (칸 크기 1 기준, 진행만큼 커진다).</summary>
        private static Mesh RoadMoundMesh()
        {
            var k = NewKit();
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(0.8f, 0.06f, 0.8f), SoilCol);
            Cone(k, new Vector3(0.12f, 0f, 0.1f), 7, 0.28f, 0f, 0.2f, new Color(0.52f, 0.4f, 0.26f));
            Box(k, new Vector3(-0.2f, 0.04f, -0.18f), new Vector3(0.16f, 0.08f, 0.12f), StoneCol);
            return k.ToMesh("RoadMound");
        }

        private void OnDestroy()
        {
            if (_batches == null) return;
            foreach (var b in _batches) b.Dispose();
            _smoke.Dispose();
            foreach (var i in _instances) if (i.IsCreated) i.Dispose();
        }

        // 건물 색 (sRGB). 팀 색은 깃발과 벽·대문에 드리운 천에만 (TeamTint)
        private static readonly Color StoneCol = new(0.66f, 0.63f, 0.57f);
        private static readonly Color StoneDark = new(0.5f, 0.47f, 0.43f);
        private static readonly Color TimberCol = new(0.55f, 0.4f, 0.25f);
        private static readonly Color TimberDark = new(0.36f, 0.25f, 0.15f);
        private static readonly Color PlasterCol = new(0.86f, 0.8f, 0.66f);
        private static readonly Color ThatchCol = new(0.66f, 0.55f, 0.36f);    // 묵은 짚 색 (샛노란 지붕이 혼자 튀어서 낮춤, 2026-12-26)
        private static readonly Color ShingleCol = new(0.5f, 0.31f, 0.21f);    // 너와(나무 조각) 지붕: 기마병영·통나무 성문 (짚 지붕인 일꾼 숙소와 다르게)
        private static readonly Color RockCol = new(0.74f, 0.73f, 0.69f);       // 채석장 바위 (갓 깎아 밝은 돌)
        private static readonly Color LogEndCol = new(0.86f, 0.7f, 0.46f);     // 통나무 자른 면
        private static readonly Color SoilCol = new(0.45f, 0.33f, 0.2f);
        private static readonly Color WheatCol = new(0.85f, 0.72f, 0.33f);
        private static readonly Color CourtCol = new(0.62f, 0.52f, 0.38f);
        // 동아시아 양식 (사용자 결정 2026-12-18, docs/building-design.md A안): 석축·붉은 기둥·단청 띠·기와 지붕
        private static readonly Color GraniteCol = new(0.7f, 0.68f, 0.63f);    // 석축 (화강암)
        private static readonly Color LacquerCol = new(0.6f, 0.22f, 0.16f);    // 붉은 칠 기둥
        private static readonly Color GreenTrim = new(0.24f, 0.5f, 0.44f);     // 처마 밑 단청 띠
        private static readonly Color RidgeCol = new(0.26f, 0.26f, 0.28f);     // 용마루·지붕 끝 검은 기와
        private static readonly Color TileCol = new(0.40f, 0.41f, 0.44f);      // 지붕 경사면 먹회색 기와 (팀 색은 깃발·드리운 천에만, G4)

        /// <summary>R9 건물 재질: 면 색으로 셰이더 무늬(Instanced.shader _Building)를 고른다. 1 기와·2 회벽·3 목재·4 돌·5 초가.</summary>
        private static int MaterialOf(Color c)
        {
            bool Is(Color a) => Mathf.Abs(a.r - c.r) + Mathf.Abs(a.g - c.g) + Mathf.Abs(a.b - c.b) < 0.003f;
            if (Is(TileCol) || Is(RidgeCol)) return 1;
            if (Is(PlasterCol)) return 2;
            if (Is(TimberCol) || Is(TimberDark) || Is(LacquerCol) || Is(ShingleCol)) return 3;
            if (Is(StoneCol) || Is(StoneDark) || Is(GraniteCol) || Is(RockCol)) return 4;
            if (Is(ThatchCol)) return 5;
            return 0;
        }

        private static MeshKit NewKit() => new MeshKit { MaterialOf = MaterialOf };

        /// <summary>
        /// 종류별 모양 (동아시아 목조·석축 양식 로우폴리, docs/building-design.md): 석축·나무·회벽은 고정 색, 기와 지붕은 먹회색, 깃발·지붕에 걸친 천·차양이 팀 색이다 (기본 줌에서도 어느 팀인지 보이게). 크기는 건물 반경에 맞춘다.
        /// 사령부 = 석축 담장·솟을대문·모서리 누각 넷·석축 기단 위 2층 본채(겹처마), 병영 = 긴 맞배지붕 막사·붉은 홍살문·앞마당 울타리·창 걸이·짚 과녁,
        /// 기마병영 = ㄱ자 마구간(붉은 갈색 너와지붕)·나무 울타리 마당의 말 두 마리·건초 더미·물통,
        /// 밭 = 이랑 + 초가 헛간, 저장소 = 높은 기둥 위 곡식 창고(솟을지붕)와 둥근 짚 뒤주 둘,
        /// 일꾼 숙소 = 초가 두 채와 연장 걸이, 벌목장 = 큰 통나무 더미 둘과 톱질 받침, 채석장 = 밝은 바위 벼랑·다듬은 돌 더미와 높은 거중기.
        /// </summary>
        private static Mesh BuildMesh(BuildingKind kind)
        {
            if (kind == BuildingKind.Bridge) return BridgeMeshes.Build(BridgeShape.Built).ToMesh("Building_Bridge");
            var k = NewKit();
            float r = BuildingCatalog.Of(kind).Radius;
            switch (kind)
            {
                case BuildingKind.CommandCenter: CommandCenter(k, r); break;
                case BuildingKind.Barracks: Barracks(k, r); break;
                case BuildingKind.Stable: Stable(k, r); break;
                case BuildingKind.Farm: Farm(k, r); break;
                case BuildingKind.Fortress: return FortressMesh(1);
                case BuildingKind.Lodge: Lodge(k, r); break;
                case BuildingKind.LumberCamp: LumberCamp(k, r); break;
                case BuildingKind.Quarry: Quarry(k, r); break;
                case BuildingKind.PlainFort: PlainFortGranary(k); break;
                default: Storehouse(k, r); break;
            }
            return k.ToMesh("Building_" + kind);
        }

        /// <summary>사령부 (관아·본영): 석축 담장과 솟을대문, 모서리 누각 넷, 석축 기단 위 2층 본채(겹처마·팔작지붕), 마당 큰 깃발.</summary>
        private static void CommandCenter(MeshKit k, float r)
        {
            float h = r * 0.82f;                    // 담장 반 변
            const float wallH = 1.7f, wallT = 0.6f, gate = 1.3f;
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(h * 2f, 0.06f, h * 2f), CourtCol);   // 안마당 흙
            // 석축 담장 네 변 (앞쪽은 대문 자리를 비운다) + 검은 기와 담 머리
            for (int side = 0; side < 4; side++)
            {
                var rot = Quaternion.Euler(0, 90f * side, 0);
                if (side == 0)
                {
                    float seg = h - gate;
                    foreach (float sx in new[] { -1f, 1f }) StoneWall(k, rot, new Vector3(sx * (gate + seg * 0.5f), 0, -h), seg, wallH, wallT);
                }
                else StoneWall(k, rot, new Vector3(0, 0, -h), h * 2f, wallH, wallT);
            }
            // 솟을대문: 붉은 기둥 넷 + 나무 문 + 기와 지붕 (담보다 높게)
            foreach (float sx in new[] { -gate, gate })
                foreach (float sz in new[] { -h - 0.4f, -h + 0.4f })
                    k.Bar(new Vector3(sx, 0, sz), new Vector3(sx, 2.6f, sz), 0.24f, LacquerCol);
            Box(k, new Vector3(0, 1.1f, -h), new Vector3(gate * 2f - 0.2f, 2.2f, 0.12f), TimberDark);
            Box(k, new Vector3(0, 2.6f, -h), new Vector3(gate * 2f + 0.5f, 0.2f, 1.1f), GreenTrim);
            HipRoof(k, new Vector3(0, 2.7f, -h), gate + 0.9f, 0.95f, 0.9f, 0.55f, 0.3f);
            // 모서리 누각: 석축 받침 + 붉은 기둥 + 모임지붕
            foreach (var c in new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) })
            {
                Box(k, c + new Vector3(0, 1.0f, 0), new Vector3(2.0f, 2.0f, 2.0f), GraniteCol);
                foreach (var o in new[] { new Vector3(-0.75f, 0, -0.75f), new Vector3(0.75f, 0, -0.75f), new Vector3(0.75f, 0, 0.75f), new Vector3(-0.75f, 0, 0.75f) })
                    k.Bar(c + o + Vector3.up * 2.0f, c + o + Vector3.up * 3.5f, 0.18f, LacquerCol);
                Box(k, c + new Vector3(0, 3.45f, 0), new Vector3(1.8f, 0.14f, 1.8f), GreenTrim);
                HipRoof(k, c + new Vector3(0, 3.5f, 0), 1.45f, 1.45f, 1.3f, 0f, 0.35f);
            }
            // 본채: 높은 석축 기단 + 붉은 기둥 회벽 1층 + 겹처마 + 2층 + 팔작지붕 (가장 높다)
            var keep = new Vector3(0, 0, h * 0.18f);
            Box(k, keep + new Vector3(0, 0.5f, 0), new Vector3(6.2f, 1.0f, 4.6f), GraniteCol);
            Box(k, keep + new Vector3(0, 0.12f, -2.6f), new Vector3(1.6f, 0.24f, 0.8f), GraniteCol);   // 돌계단
            Hall(k, keep + new Vector3(0, 1.0f, 0), 5.0f, 3.4f, 2.0f);
            HipRoof(k, keep + new Vector3(0, 3.05f, 0), 3.4f, 2.5f, 0.75f, 0.8f, 0.3f);   // 아래 처마
            Hall(k, keep + new Vector3(0, 3.5f, 0), 3.6f, 2.3f, 1.3f);
            HipRoof(k, keep + new Vector3(0, 4.85f, 0), 2.9f, 2.0f, 1.6f, 0.5f, 0.45f);   // 위 팔작지붕
            RoofCloth(k, keep + new Vector3(0, 4.85f, 0), 2.0f, 1.6f, 0f, 1.5f);
            RoofCloth(k, new Vector3(0, 2.7f, -h), 0.95f, 0.9f, 0f, 1.1f);
            // 깃대와 큰 깃발 (마당)
            var pole = new Vector3(-h * 0.55f, 0, -h * 0.45f);
            k.Bar(pole, pole + Vector3.up * 9.0f, 0.16f, TimberDark);
            k.TeamTint = true;
            Flag(k, pole + Vector3.up * 8.9f, 3.8f, 2.2f);
            k.TeamTint = false;
            // 팀 색 천: 담장 바깥 네 면(어느 쪽에서 봐도 하나는 보이게)과 2층 벽
            ClothPair(k, new Vector3(0, wallH - 0.05f, 0), h + wallT * 0.5f + 0.06f, 0.9f, 1.4f, h * 0.55f);
            foreach (float z in new[] { -h * 0.45f, h * 0.45f }) ClothSides(k, new Vector3(0, wallH - 0.05f, z), h + wallT * 0.5f + 0.06f, 0.9f, 1.4f);
            ClothPair(k, keep + new Vector3(0, 4.7f, 0), 1.3f, 0.7f, 1.0f, 1.1f);
        }

        /// <summary>병영 (군영 막사): 낮은 석축 위 붉은 기둥 회벽 긴 집과 기와 맞배지붕, 앞마당 홍살문·대나무 울타리·창 걸이·짚 과녁·입구 깃발.</summary>
        private static void Barracks(MeshKit k, float r)
        {
            float len = r * 1.5f, dep = r * 0.7f;
            var hall = new Vector3(0, 0, r * 0.28f);
            Box(k, hall + new Vector3(0, 0.25f, 0), new Vector3(len + 0.8f, 0.5f, dep + 0.9f), GraniteCol);   // 낮은 석축 기단
            Hall(k, hall + new Vector3(0, 0.5f, 0), len, dep, 2.0f);
            // 긴 맞배지붕 (기와, 처마 끝 살짝 들림) + 검은 용마루
            HipRoof(k, hall + new Vector3(0, 2.5f, 0), len * 0.5f + 0.7f, dep * 0.5f + 0.8f, 1.5f, 1f, 0.2f);
            foreach (float x in new[] { -len * 0.27f, len * 0.27f }) RoofCloth(k, hall + new Vector3(0, 2.5f, 0), dep * 0.5f + 0.8f, 1.5f, x, 1.15f);
            // 앞마당: 다진 흙 + 대나무 울타리 (앞쪽 가운데 열림)
            float fz = -r * 0.85f, fx = r * 0.85f;
            Box(k, new Vector3(0, 0.03f, (fz + hall.z) * 0.5f), new Vector3(fx * 2f, 0.06f, hall.z - fz), CourtCol);
            var bamboo = new Color(0.62f, 0.62f, 0.38f);
            for (int i = 0; i <= 10; i++)
            {
                float x = -fx + i * fx * 2f / 10f;
                if (math.abs(x) < 1f) continue;
                k.Bar(new Vector3(x, 0, fz), new Vector3(x, 0.9f, fz), 0.1f, bamboo);
            }
            k.Bar(new Vector3(-fx, 0.7f, fz), new Vector3(-1f, 0.7f, fz), 0.08f, bamboo);
            k.Bar(new Vector3(1f, 0.7f, fz), new Vector3(fx, 0.7f, fz), 0.08f, bamboo);
            k.Bar(new Vector3(-fx, 0.7f, fz), new Vector3(-fx, 0.7f, hall.z - dep * 0.5f - 0.4f), 0.08f, bamboo);
            k.Bar(new Vector3(fx, 0.7f, fz), new Vector3(fx, 0.7f, hall.z - dep * 0.5f - 0.4f), 0.08f, bamboo);
            // 창 걸이 (붉은 틀)
            var rack = new Vector3(-r * 0.45f, 0, fz * 0.45f);
            k.Bar(rack + new Vector3(-0.9f, 0, 0), rack + new Vector3(-0.9f, 1.3f, 0), 0.1f, LacquerCol);
            k.Bar(rack + new Vector3(0.9f, 0, 0), rack + new Vector3(0.9f, 1.3f, 0), 0.1f, LacquerCol);
            k.Bar(rack + new Vector3(-0.9f, 1.15f, 0), rack + new Vector3(0.9f, 1.15f, 0), 0.1f, LacquerCol);
            for (int i = 0; i < 5; i++)
            {
                var sp = rack + new Vector3(-0.8f + i * 0.4f, 0, 0);
                k.Bar(sp + new Vector3(0, 0, 0.15f), sp + new Vector3(0, 2.0f, -0.05f), 0.06f, TimberCol);
                k.Bar(sp + new Vector3(0, 2.0f, -0.05f), sp + new Vector3(0, 2.3f, -0.07f), 0.09f, new Color(0.8f, 0.8f, 0.84f));
            }
            // 짚 과녁 둘: 크고 둥근 흰 판에 붉은 가운데 (활·창 연습장)
            foreach (float x in new[] { r * 0.44f, r * 0.76f })
            {
                var t = new Vector3(x, 0, fz * 0.62f);
                k.Bar(t + new Vector3(-0.4f, 0, 0.3f), t + new Vector3(0, 1.5f, 0.05f), 0.1f, TimberDark);
                k.Bar(t + new Vector3(0.4f, 0, 0.3f), t + new Vector3(0, 1.5f, 0.05f), 0.1f, TimberDark);
                Target(k, t + new Vector3(0, 1.1f, 0), 0.72f);
            }
            // 붉은 홍살문 (마당 입구): 기둥 둘, 가로대 둘, 살 — 기마병영과 윤곽이 다르게
            foreach (float x in new[] { -1f, 1f }) k.Bar(new Vector3(x, 0, fz), new Vector3(x, 3.5f, fz), 0.22f, LacquerCol);
            foreach (float y in new[] { 2.7f, 3.2f }) k.Bar(new Vector3(-1.4f, y, fz), new Vector3(1.4f, y, fz), 0.16f, LacquerCol);
            for (int i = 0; i < 5; i++) k.Bar(new Vector3(-0.7f + i * 0.35f, 2.7f, fz), new Vector3(-0.7f + i * 0.35f, 3.9f, fz), 0.07f, LacquerCol);
            // 팀 색 깃발 둘 (마당 양 귀)과 막사 벽의 천
            foreach (float x in new[] { -fx, fx })
            {
                var pole = new Vector3(x, 0, fz);
                k.Bar(pole, pole + Vector3.up * 5.0f, 0.12f, TimberDark);
                k.TeamTint = true; Flag(k, pole + Vector3.up * 4.95f, 2.6f, 1.5f); k.TeamTint = false;
            }
            ClothPair(k, hall + new Vector3(0, 2.2f, 0), dep * 0.5f + 0.16f, 0.8f, 1.4f, len * 0.3f);
            ClothSides(k, hall + new Vector3(0, 2.2f, 0), len * 0.5f + 0.16f, 0.9f, 1.4f);
        }

        /// <summary>기마병영 (마구간): 앞이 트여 칸막이가 보이는 낮은 ㄱ자 너와집, 가로대 울타리를 두른 흙 마당에 말 두 마리·건초 더미·물통·깃발.</summary>
        private static void Stable(MeshKit k, float r)
        {
            float len = r * 1.55f, dep = r * 0.55f, h = 1.9f;
            var house = new Vector3(0, 0, r * 0.42f);
            float back = house.z + dep * 0.5f, front = house.z - dep * 0.5f;
            float fx = r * 0.85f, fz = -r * 0.85f;
            Box(k, new Vector3(0, 0.03f, (fz + front) * 0.5f), new Vector3(fx * 2f, 0.06f, front - fz), SoilCol);   // 흙 마당
            Box(k, house + new Vector3(0, 0.12f, 0), new Vector3(len + 0.5f, 0.24f, dep + 0.5f), GraniteCol);       // 낮은 석축
            Box(k, new Vector3(0, 0.24f + h * 0.5f, back), new Vector3(len, h, 0.2f), TimberCol);                   // 뒷벽
            for (int i = 0; i <= 4; i++)   // 칸막이와 앞 기둥
            {
                float x = -len * 0.5f + i * len / 4f;
                Box(k, new Vector3(x, 0.24f + h * 0.35f, house.z), new Vector3(0.14f, h * 0.7f, dep), TimberDark);
                k.Bar(new Vector3(x, 0.24f, front), new Vector3(x, 0.24f + h, front), 0.2f, LacquerCol);
            }
            HipRoof(k, new Vector3(0, 0.24f + h, house.z), len * 0.5f + 0.6f, dep * 0.5f + 0.7f, 1.3f, 0.8f, 0f, ShingleCol);
            RoofCloth(k, new Vector3(0, 0.24f + h, house.z), dep * 0.5f + 0.7f, 1.3f, len * 0.2f, 1.3f);
            StableWing(k, r, h, front);
            // 가로대 울타리 (앞 가운데 열림)
            for (int i = 0; i <= 8; i++)
            {
                float x = -fx + i * fx * 2f / 8f;
                if (math.abs(x) > 0.9f) k.Bar(new Vector3(x, 0, fz), new Vector3(x, 1.1f, fz), 0.14f, TimberDark);
            }
            foreach (float y in new[] { 0.5f, 0.95f })
            {
                k.Bar(new Vector3(-fx, y, fz), new Vector3(-1f, y, fz), 0.1f, TimberCol);
                k.Bar(new Vector3(1f, y, fz), new Vector3(fx, y, fz), 0.1f, TimberCol);
                foreach (float x in new[] { -fx, fx }) k.Bar(new Vector3(x, y, fz), new Vector3(x, y, front), 0.1f, TimberCol);
            }
            StableHorse(k, new Vector3(-r * 0.06f, 0.06f, fz * 0.42f), 1f, new Color(0.45f, 0.29f, 0.18f));
            StableHorse(k, new Vector3(r * 0.52f, 0.06f, fz * 0.22f), -1f, new Color(0.78f, 0.74f, 0.66f));
            // 건초 더미와 물통
            Prism(k, new Vector3(-r * 0.1f, 0.06f, fz * 0.8f), 7, 0.65f, 0f, 0.7f, ThatchCol);
            Box(k, new Vector3(r * 0.6f, 0.3f, fz * 0.8f), new Vector3(1.5f, 0.5f, 0.6f), TimberDark);
            Box(k, new Vector3(r * 0.6f, 0.56f, fz * 0.8f), new Vector3(1.3f, 0.04f, 0.42f), new Color(0.32f, 0.5f, 0.62f));
            var pole = new Vector3(fx, 0, fz);
            k.Bar(pole, pole + Vector3.up * 5.0f, 0.12f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 4.95f, 2.6f, 1.5f); k.TeamTint = false;
            ClothPair(k, new Vector3(0, 2.0f, house.z), dep * 0.5f + 0.18f, 0.8f, 1.2f, len * 0.375f);
        }

        /// <summary>기마병영 앞으로 꺾인 왼쪽 날개 (ㄱ자): 여물간. 지붕은 z 로 길어 HipRoof 를 못 쓰고 박공으로 덮는다.</summary>
        private static void StableWing(MeshKit k, float r, float h, float front)
        {
            float x0 = -r * 0.8f, x1 = -r * 0.38f, z0 = -r * 0.62f, mid = (x0 + x1) * 0.5f, top = 0.24f + h - 0.1f, over = 0.4f, rise = 0.95f;
            Box(k, new Vector3(mid, 0.12f, (z0 + front) * 0.5f), new Vector3(x1 - x0 + 0.4f, 0.24f, front - z0 + 0.4f), GraniteCol);
            Box(k, new Vector3(mid, (0.24f + top) * 0.5f, (z0 + front) * 0.5f), new Vector3(x1 - x0, top - 0.24f, front - z0), TimberCol);
            Box(k, new Vector3(mid, 0.95f, z0 - 0.03f), new Vector3(0.9f, 1.4f, 0.08f), TimberDark);   // 문
            Vector3 a = new(x0 - over, top - 0.1f, z0 - over), b = new(x1 + over, top - 0.1f, z0 - over), up = new(mid, top + rise, z0 - over);
            var back = new Vector3(0, 0, front - z0 + over + 0.5f);
            k.Quad(a, up, up + back, a + back, ShingleCol);
            k.Quad(up, b, b + back, up + back, ShingleCol);
            var d = Vector3.down * 0.26f;
            k.Quad(a, a + back, a + back + d, a + d, ShingleCol * 0.78f);
            k.Quad(b, b + back, b + back + d, b + d, ShingleCol * 0.78f);
            k.Quad(a, up, up + d, a + d, ShingleCol * 0.78f);
            k.Quad(up, b, b + d, up + d, ShingleCol * 0.78f);
            k.Tri(new Vector3(x0, top, z0), new Vector3(x1, top, z0), new Vector3(mid, top + rise - 0.2f, z0), TimberCol);
            k.Bar(up + Vector3.up * 0.04f, up + back + Vector3.up * 0.04f, 0.16f, RidgeCol);
            Cloth(k, new Vector3(x0 - 0.06f, top - 0.25f, (z0 + front) * 0.5f), Vector3.forward, 0.9f, 1.2f);
        }

        /// <summary>마당에 선 말 (움직이지 않는 장식). dir = 머리가 향하는 x 방향.</summary>
        private static void StableHorse(MeshKit k, Vector3 at, float dir, Color coat)
        {
            const float Size = 1.3f;   // 기본 줌에서도 말이 보이게 실제보다 크게
            var mane = new Color(0.2f, 0.15f, 0.12f);
            Box(k, at + Size * new Vector3(0, 1.05f, 0), Size * new Vector3(1.5f, 0.6f, 0.5f), coat);
            k.TeamTint = true; Box(k, at + Size * new Vector3(-dir * 0.05f, 1.12f, 0), Size * new Vector3(0.85f, 0.55f, 0.58f), Color.white * 0.9f); k.TeamTint = false;   // 팀 색 덮개
            foreach (float x in new[] { -0.6f, 0.6f })
                foreach (float z in new[] { -0.17f, 0.17f })
                    k.Bar(at + Size * new Vector3(x, 0, z), at + Size * new Vector3(x, 0.85f, z), 0.16f * Size, coat);
            k.Bar(at + Size * new Vector3(dir * 0.65f, 1.2f, 0), at + Size * new Vector3(dir * 1.05f, 1.85f, 0), 0.34f * Size, coat);
            k.Bar(at + Size * new Vector3(dir * 0.98f, 1.85f, 0), at + Size * new Vector3(dir * 1.45f, 1.62f, 0), 0.26f * Size, coat);
            k.Bar(at + Size * new Vector3(dir * 0.5f, 1.4f, 0), at + Size * new Vector3(dir * 0.9f, 2.02f, 0), 0.12f * Size, mane);
            k.Bar(at + Size * new Vector3(-dir * 0.75f, 1.25f, 0), at + Size * new Vector3(-dir * 0.95f, 0.6f, 0), 0.14f * Size, mane);
        }

        /// <summary>밭: 갈아 놓은 흙 위에 이랑과 곡식 포기 + 한쪽 모서리 작은 초가 헛간과 팀 색 깃발.</summary>
        private static void Farm(MeshKit k, float r)
        {
            float h = r * 0.95f;
            Box(k, new Vector3(0, 0.04f, 0), new Vector3(h * 2f, 0.08f, h * 2f), SoilCol);
            // 이랑: 낮은 흙 두둑 위에 곡식 포기를 한 줄씩 (포기마다 키·색·자리를 조금씩 다르게)
            const int rows = 8;
            var ridge = new Color(0.36f, 0.26f, 0.15f);
            for (int i = 0; i < rows; i++)
            {
                float x = -h + 0.5f + i * (h * 2f - 1.0f) / (rows - 1), z0 = -h + 0.25f;
                float z1 = i >= rows - 3 ? h - 0.25f : h * 0.2f;   // 헛간 앞 줄은 짧게
                Vector3 a = new(x - 0.36f, 0.08f, z0), b = new(x + 0.36f, 0.08f, z0), t0 = new(x - 0.16f, 0.24f, z0 + 0.1f), t1 = new(x + 0.16f, 0.24f, z0 + 0.1f);
                var along = new Vector3(0, 0, z1 - z0); var inner = new Vector3(0, 0, z1 - z0 - 0.2f);
                k.Quad(a, t0, t0 + inner, a + along, ridge); k.Quad(t1, b, b + along, t1 + inner, ridge * 0.9f);
                k.Quad(t0, t1, t1 + inner, t0 + inner, ridge * 1.1f); k.Quad(a, b, t1, t0, ridge);
                int plants = (int)((z1 - z0) / 0.42f);
                for (int j = 0; j < plants; j++)
                {
                    float n = math.frac(math.sin(i * 12.9898f + j * 78.233f) * 43758.547f), m = math.frac(n * 17.31f);
                    WheatClump(k, new Vector3(x + (n - 0.5f) * 0.14f, 0.2f, z0 + 0.3f + j * 0.42f + (m - 0.5f) * 0.16f), 0.72f + 0.26f * m, n * 1.5f, WheatCol * (0.84f + 0.2f * n));
                }
            }
            var hut = new Vector3(-h * 0.45f, 0, h * 0.6f);
            Box(k, hut + new Vector3(0, 0.7f, 0), new Vector3(2.0f, 1.4f, 1.5f), TimberCol);
            Box(k, hut + new Vector3(0, 0.55f, -0.78f), new Vector3(0.6f, 1.1f, 0.06f), TimberDark);
            HipRoof(k, hut + new Vector3(0, 1.35f, 0), 1.35f, 1.1f, 1.0f, 0.3f, 0f, ThatchCol);   // 둥근 초가지붕
            var pole = new Vector3(h - 0.3f, 0, h - 0.3f);
            k.Bar(pole, pole + Vector3.up * 3.8f, 0.1f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 3.75f, 2.3f, 1.35f); k.TeamTint = false;
        }

        /// <summary>곡식 한 포기: 초록 밑동에서 벌어져 이삭 끝이 모이는 네모 다발 (20면).</summary>
        private static void WheatClump(MeshKit k, Vector3 at, float height, float turn, Color grain)
        {
            var stem = new Color(0.46f, 0.5f, 0.2f);
            Vector3 P(int i, float rad, float y) => at + new Vector3(math.cos(turn + i * math.PI * 0.5f) * rad, y, math.sin(turn + i * math.PI * 0.5f) * rad);
            for (int i = 0; i < 4; i++)
            {
                k.Quad(P(i, 0.1f, 0f), P(i + 1, 0.1f, 0f), P(i + 1, 0.24f, height * 0.55f), P(i, 0.24f, height * 0.55f), stem);
                k.Quad(P(i, 0.24f, height * 0.55f), P(i + 1, 0.24f, height * 0.55f), P(i + 1, 0.19f, height * 0.78f), P(i, 0.19f, height * 0.78f), grain);
                k.Tri(P(i, 0.19f, height * 0.78f), P(i + 1, 0.19f, height * 0.78f), at + Vector3.up * height, grain * 1.08f);
            }
        }

        /// <summary>일꾼 숙소 (13-18): 흙 마당에 초가집 두 채, 앞마당 연장 걸이와 물동이, 팀 색 차양과 깃발.</summary>
        private static void Lodge(MeshKit k, float r)
        {
            float h = r * 0.85f;
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(h * 2f, 0.06f, h * 2f), CourtCol);
            foreach (float sx in new[] { -1f, 1f })
            {
                var hut = new Vector3(sx * r * 0.42f, 0, r * (sx < 0f ? 0.3f : 0.1f));
                Box(k, hut + new Vector3(0, 0.12f, 0), new Vector3(r * 0.72f, 0.24f, r * 0.85f), GraniteCol);
                Box(k, hut + new Vector3(0, 0.95f, 0), new Vector3(r * 0.62f, 1.5f, r * 0.75f), PlasterCol);
                Box(k, hut + new Vector3(0, 0.75f, -r * 0.385f), new Vector3(0.6f, 1.1f, 0.06f), TimberDark);
                HipRoof(k, hut + new Vector3(0, 1.65f, 0), r * 0.44f, r * 0.52f, 1.3f, 0.35f, 0f, ThatchCol);
            }
            // 연장 걸이: 가로대에 도끼·곡괭이 자루
            var rack = new Vector3(-r * 0.3f, 0, -h * 0.75f);
            foreach (float x in new[] { -0.9f, 0.9f }) k.Bar(rack + new Vector3(x, 0, 0), rack + new Vector3(x, 1.2f, 0), 0.1f, TimberDark);
            k.Bar(rack + new Vector3(-0.9f, 1.1f, 0), rack + new Vector3(0.9f, 1.1f, 0), 0.1f, TimberDark);
            for (int i = 0; i < 4; i++)
            {
                var at = rack + new Vector3(-0.6f + i * 0.4f, 0, 0);
                k.Bar(at + new Vector3(0, 0, -0.2f), at + new Vector3(0, 1.45f, 0.03f), 0.06f, TimberCol);
                Box(k, at + new Vector3(0, 1.42f, 0.03f), new Vector3(0.28f, 0.12f, 0.1f), StoneCol);
            }
            Prism(k, new Vector3(r * 0.12f, 0, -h * 0.35f), 8, 0.32f, 0f, 0.6f, TimberDark);   // 물동이
            Awning(k, new Vector3(r * 0.42f, 0, -h * 0.62f), 1.25f, 0.85f, 1.9f);   // 일꾼들이 쉬는 차양
            var pole = new Vector3(h - 0.3f, 0, -h + 0.3f);
            k.Bar(pole, pole + Vector3.up * 4.2f, 0.1f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 4.15f, 2.3f, 1.35f); k.TeamTint = false;
        }

        /// <summary>벌목장 (13-18): 자른 면이 보이는 큰 통나무 더미 둘, 톱질 받침, 그루터기, 팀 색 차양과 깃발.</summary>
        private static void LumberCamp(MeshKit k, float r)
        {
            float h = r * 0.9f;
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(h * 2f, 0.06f, h * 2f), SoilCol);
            // 큰 더미: 아래 넷부터 넷 층 (자른 면이 카메라 쪽 -z), 작은 더미: 옆으로 누인 두 층 (-x)
            const float d = 0.62f;
            for (int row = 0; row < 4; row++)
                for (int i = 0; i < 4 - row; i++)
                {
                    float x = r * 0.42f + (i - (3 - row) * 0.5f) * d, y = 0.06f + d * 0.5f + row * d * 0.86f, off = (i * 7 + row * 5) % 3 * 0.12f;
                    Log(k, new Vector3(x, y, -r * 0.22f - off), new Vector3(x, y, r * 0.86f - off), d * 0.5f, (i + row) % 2 == 0 ? TimberCol : TimberCol * 0.84f);
                }
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 3 - row; i++)
                {
                    float z = r * 0.52f + (i - (2 - row) * 0.5f) * d, y = 0.06f + d * 0.5f + row * d * 0.86f;
                    Log(k, new Vector3(-r * 0.86f, y, z), new Vector3(-r * 0.08f, y, z), d * 0.5f, i % 2 == 0 ? TimberCol * 0.9f : TimberCol);
                }
            // 톱질 받침: X 다리 둘 위에 통나무 하나
            var saw = new Vector3(r * 0.3f, 0, -r * 0.62f);
            foreach (float x in new[] { -0.55f, 0.55f })
                foreach (float z in new[] { -0.4f, 0.4f })
                    k.Bar(saw + new Vector3(x, 0, z), saw + new Vector3(x, 1.0f, -z), 0.12f, TimberDark);
            Log(k, saw + new Vector3(-1.1f, 0.85f, 0), saw + new Vector3(1.1f, 0.85f, 0), 0.24f, TimberCol);
            Awning(k, new Vector3(-r * 0.46f, 0, -r * 0.42f), 1.15f, 0.95f, 1.9f);
            CampFlag(k, h);
        }

        /// <summary>채석장 (13-18): 깎아 낸 밝은 바위 벼랑, 다듬은 돌 더미, 바위보다 높은 거중기, 팀 색 차양과 깃발.</summary>
        private static void Quarry(MeshKit k, float r)
        {
            float h = r * 0.9f;
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(h * 2f, 0.06f, h * 2f), StoneCol);
            // 바위 벼랑: 뒤쪽이 높고 앞으로 층층이 낮아진다
            Rock(k, new Vector3(r * 0.42f, 0, r * 0.52f), r * 0.44f, 2.9f, 0.3f, RockCol);
            Rock(k, new Vector3(-r * 0.32f, 0, r * 0.6f), r * 0.36f, 2.0f, 1.1f, RockCol * 0.92f);
            Rock(k, new Vector3(r * 0.66f, 0, -r * 0.08f), r * 0.27f, 1.35f, 0.7f, RockCol * 0.96f);
            Rock(k, new Vector3(r * 0.08f, 0, r * 0.12f), r * 0.24f, 0.85f, 1.9f, RockCol * 0.88f);
            for (int i = 0; i < 6; i++)   // 다듬은 돌: 셋·둘·하나로 쌓음
            {
                int row = i < 3 ? 0 : i < 5 ? 1 : 2, at = i < 3 ? i : i < 5 ? i - 3 : 0;
                Box(k, new Vector3(r * 0.3f + (at - (2 - row) * 0.5f) * 0.78f, 0.31f + row * 0.5f, -r * 0.64f), new Vector3(0.72f, 0.48f, 0.62f), row == 1 ? RockCol * 0.93f : RockCol);
            }
            // 거중기: 기울인 긴 팔과 받침 기둥, 끝에 매단 돌
            Vector3 foot = new(-r * 0.1f, 0, -r * 0.12f), tip = new(-r * 0.78f, 4.4f, r * 0.12f);
            foreach (var o in new[] { new Vector3(-1.3f, 0, -0.5f), new Vector3(-1.1f, 0, 0.9f) }) k.Bar(foot + o, foot + 0.62f * (tip - foot), 0.17f, TimberDark);
            k.Bar(foot, tip, 0.22f, TimberCol);
            k.Bar(tip, tip + Vector3.down * 1.5f, 0.07f, TimberDark);
            Box(k, tip + Vector3.down * 1.75f, new Vector3(0.72f, 0.5f, 0.62f), RockCol);
            Awning(k, new Vector3(-r * 0.48f, 0, -r * 0.56f), 1.05f, 0.85f, 1.7f);
            CampFlag(k, h);
        }

        /// <summary>뉘어 놓은 통나무: 여섯모 기둥과 밝은 자른 면.</summary>
        private static void Log(MeshKit k, Vector3 a, Vector3 b, float radius, Color bark)
        {
            var dir = (b - a).normalized;
            var side = Vector3.Cross(dir, Vector3.up).normalized;
            Vector3 P(int i) => side * (math.cos(i * math.PI / 3f) * radius) + Vector3.up * (math.sin(i * math.PI / 3f) * radius);
            for (int i = 0; i < 6; i++)
            {
                k.Quad(a + P(i), b + P(i), b + P(i + 1), a + P(i + 1), bark);
                k.Tri(a, a + P(i), a + P(i + 1), LogEndCol);
                k.Tri(b, b + P(i + 1), b + P(i), LogEndCol);
            }
        }

        /// <summary>깎인 바위: 위가 좁고 비스듬한 일곱모 기둥 (turn 으로 모양을 조금씩 다르게).</summary>
        private static void Rock(MeshKit k, Vector3 at, float radius, float height, float turn, Color col)
        {
            const int n = 7;
            Vector3 P(int i, bool up)
            {
                float a = turn + i % n * math.PI * 2f / n, w = radius * (0.86f + 0.2f * math.frac(math.sin(i % n * 12.9898f + turn * 78.233f) * 437.58f)) * (up ? 0.72f : 1f);
                return at + new Vector3(math.cos(a) * w, up ? height * (0.84f + 0.16f * math.sin(a + turn)) : 0f, math.sin(a) * w);
            }
            var top = at + Vector3.up * height * 0.94f;
            for (int i = 0; i < n; i++)
            {
                k.Quad(P(i, false), P(i + 1, false), P(i + 1, true), P(i, true), i % 2 == 0 ? col : col * 0.93f);
                k.Tri(top, P(i, true), P(i + 1, true), col * 1.08f);
            }
        }

        /// <summary>팀 색 차양: 기둥 넷에 앞이 낮게 맨 천 (hx·hz 반폭, h 뒤쪽 높이).</summary>
        private static void Awning(MeshKit k, Vector3 at, float hx, float hz, float h)
        {
            float low = h - 0.45f, sag = 0.12f;
            foreach (float x in new[] { -hx, hx })
            {
                k.Bar(at + new Vector3(x, 0, -hz), at + new Vector3(x, low, -hz), 0.11f, TimberDark);
                k.Bar(at + new Vector3(x, 0, hz), at + new Vector3(x, h, hz), 0.11f, TimberDark);
            }
            Vector3 P(float u, float v) => at + new Vector3(u * hx * 1.1f, math.lerp(low, h, v * 0.5f + 0.5f) - sag * (1f - u * u) + 0.06f, v * hz * 1.12f);
            k.TeamTint = true;
            for (int i = 0; i < 4; i++)
            {
                float u0 = -1f + i * 0.5f, u1 = u0 + 0.5f;
                k.Quad(P(u0, -1f), P(u0, 1f), P(u1, 1f), P(u1, -1f), Color.white * (i % 2 == 0 ? 0.96f : 0.84f));
                k.Quad(P(u0, -1f), P(u1, -1f), P(u1, -1f) + Vector3.down * 0.22f, P(u0, -1f) + Vector3.down * 0.22f, Color.white * 0.74f);   // 앞에 늘어진 자락
            }
            k.TeamTint = false;
        }

        /// <summary>
        /// 지붕에 걸친 팀 색 천: c·hz·rise 는 <see cref="HipRoof"/> 에 준 값, x = 용마루를 따라 옮긴 자리. 용마루를 넘어 앞뒤 처마 아래까지 드리운다.
        /// 지붕 전체나 테두리를 물들이지 않고 폭을 좁게 해 기와가 그대로 보인다.
        /// </summary>
        private static void RoofCloth(MeshKit k, Vector3 c, float hz, float rise, float x, float width)
        {
            float w = width * 0.5f, over = 0.13f;
            k.TeamTint = true;
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 t0 = c + new Vector3(x - w, rise + 0.2f, 0), t1 = c + new Vector3(x + w, rise + 0.2f, 0);
                Vector3 n0 = c + new Vector3(x - w, rise * 0.88f + over, s * hz * 0.12f), n1 = n0 + new Vector3(width, 0, 0);
                Vector3 e0 = c + new Vector3(x - w, over + 0.05f, s * (hz + 0.06f)), e1 = e0 + new Vector3(width, 0, 0);
                k.Quad(t0, t1, n1, n0, Color.white);
                k.Quad(n0, n1, e1, e0, Color.white * 0.95f);
                k.Quad(e0, e1, e1 + Vector3.down * 0.4f, e0 + Vector3.down * 0.4f, Color.white * 0.82f);
                k.Tri(e0 + Vector3.down * 0.4f, e1 + Vector3.down * 0.4f, (e0 + e1) * 0.5f + Vector3.down * 0.75f, Color.white * 0.82f);
            }
            k.TeamTint = false;
        }

        /// <summary>둥근 과녁 (앞 -z 를 봄): 흰 판, 붉은 고리와 가운데.</summary>
        private static void Target(MeshKit k, Vector3 c, float radius)
        {
            foreach (var (size, z, col) in new[] { (1f, 0f, new Color(0.93f, 0.9f, 0.82f)), (0.66f, -0.03f, new Color(0.78f, 0.2f, 0.15f)), (0.3f, -0.06f, new Color(0.95f, 0.86f, 0.5f)) })
                for (int i = 0; i < 10; i++)
                {
                    float a0 = i * math.PI * 0.2f, a1 = a0 + math.PI * 0.2f, w = radius * size;
                    var m = c + new Vector3(0, 0, z);
                    k.Tri(m, m + new Vector3(math.cos(a1) * w, math.sin(a1) * w, 0), m + new Vector3(math.cos(a0) * w, math.sin(a0) * w, 0), col);
                }
        }

        private static void CampFlag(MeshKit k, float h)
        {
            var pole = new Vector3(h - 0.25f, 0, -h + 0.25f);
            k.Bar(pole, pole + Vector3.up * 3.8f, 0.1f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 3.75f, 2.2f, 1.3f); k.TeamTint = false;
        }

        /// <summary>저장소 (고상식 곡식 창고): 주춧돌 위 높은 기둥에 올린 판벽 창고·솟을지붕(용마루 위 작은 지붕)·사다리, 앞에 둥근 짚 뒤주 둘과 자루 더미.</summary>
        private static void Storehouse(MeshKit k, float r)
        {
            float len = r * 1.1f, dep = r * 0.8f;
            var house = new Vector3(r * 0.1f, 0, r * 0.15f);
            for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz += 2)
                {
                    var leg = house + new Vector3(ix * len * 0.42f, 0, iz * dep * 0.4f);
                    Box(k, leg + new Vector3(0, 0.15f, 0), new Vector3(0.45f, 0.3f, 0.45f), GraniteCol);   // 주춧돌
                    k.Bar(leg + Vector3.up * 0.3f, leg + Vector3.up * 2.0f, 0.24f, TimberDark);            // 높은 기둥
                }
            Box(k, house + new Vector3(0, 2.05f, 0), new Vector3(len + 0.9f, 0.18f, dep + 0.9f), TimberDark);   // 마루
            Box(k, house + new Vector3(0, 2.9f, 0), new Vector3(len, 1.6f, dep), TimberCol);               // 판벽
            for (int i = 0; i <= 4; i++)   // 판자 결
            {
                float x = -len * 0.5f + i * len / 4f;
                k.Bar(house + new Vector3(x, 2.12f, -dep * 0.5f - 0.03f), house + new Vector3(x, 3.7f, -dep * 0.5f - 0.03f), 0.1f, TimberDark);
            }
            Box(k, house + new Vector3(0, 2.7f, -dep * 0.5f - 0.05f), new Vector3(0.9f, 1.1f, 0.08f), TimberDark);   // 문
            k.Bar(house + new Vector3(-0.3f, 0, -dep * 0.5f - 1.6f), house + new Vector3(-0.3f, 2.15f, -dep * 0.5f - 0.4f), 0.08f, TimberCol);   // 사다리
            k.Bar(house + new Vector3(0.3f, 0, -dep * 0.5f - 1.6f), house + new Vector3(0.3f, 2.15f, -dep * 0.5f - 0.4f), 0.08f, TimberCol);
            HipRoof(k, house + new Vector3(0, 3.7f, 0), len * 0.5f + 0.6f, dep * 0.5f + 0.6f, 1.9f, 0.4f, 0.3f);   // 팔작지붕
            Box(k, house + new Vector3(0, 5.55f, 0), new Vector3(1.7f, 0.7f, 1.1f), TimberCol);                    // 바람구멍 솟을지붕
            HipRoof(k, house + new Vector3(0, 5.9f, 0), 1.25f, 0.9f, 0.6f, 0.6f, 0.15f);
            RoofCloth(k, house + new Vector3(0, 3.7f, 0), dep * 0.5f + 0.6f, 1.9f, 0f, 1.4f);
            ClothPair(k, house + new Vector3(0, 3.5f, 0), dep * 0.5f + 0.12f, 0.75f, 1.25f, len * 0.32f);
            ClothSides(k, house + new Vector3(0, 3.5f, 0), len * 0.5f + 0.06f, 0.9f, 1.25f);
            var pole = new Vector3(-r * 0.75f, 0, r * 0.55f);
            k.Bar(pole, pole + Vector3.up * 5.6f, 0.12f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 5.55f, 2.6f, 1.5f); k.TeamTint = false;
            // 둥근 짚 뒤주 둘 (곡식을 담는 통): 멀리서도 다른 건물과 헷갈리지 않는 윤곽
            foreach (var (at, size) in new[] { (new Vector3(-r * 0.62f, 0, -r * 0.3f), 1.1f), (new Vector3(-r * 0.12f, 0, -r * 0.72f), 0.95f) })
            {
                Prism(k, at, 9, 1.05f * size, 0f, 0.2f, GraniteCol);
                Prism(k, at, 9, 0.92f * size, 0.2f, 1.75f * size, WheatCol * 0.92f);
                Prism(k, at, 9, 0.96f * size, 0.95f * size, 1.1f * size, TimberDark);   // 두른 띠
                Cone(k, at, 9, 1.3f * size, 1.7f * size, 2.95f * size, ThatchCol);
            }
            // 자루 더미
            var pile = new Vector3(r * 0.55f, 0, -r * 0.72f);
            foreach (var o in new[] { new Vector3(0, 0.35f, 0), new Vector3(0.75f, 0.35f, 0.15f), new Vector3(0.35f, 0.85f, 0.1f) }) k.Blob(pile + o, 0.48f, PlasterCol);
        }

        // ---------- 도형 도우미 (MeshKit 위) ----------

        /// <summary>축에 맞춘 상자 (아랫면 없음). 면마다 햇빛 음영.</summary>
        private static void Box(MeshKit k, Vector3 c, Vector3 size, Color col)
        {
            var e = size * 0.5f;
            Vector3 P(float x, float y, float z) => c + new Vector3(x * e.x, y * e.y, z * e.z);
            k.Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), MeshKit.Lit(col, Vector3.up));
            k.Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), MeshKit.Lit(col, Vector3.back));
            k.Quad(P(1, -1, 1), P(-1, -1, 1), P(-1, 1, 1), P(1, 1, 1), MeshKit.Lit(col, Vector3.forward));
            k.Quad(P(-1, -1, 1), P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), MeshKit.Lit(col, Vector3.left));
            k.Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), MeshKit.Lit(col, Vector3.right));
        }

        /// <summary>박공지붕: x 방향 용마루, base = 처마 높이의 가운데. 양쪽 경사면 + 앞뒤 박공 삼각형.</summary>
        private static void Gable(MeshKit k, Vector3 b, float len, float dep, float rise, Color col)
        {
            float hx = len * 0.5f, hz = dep * 0.5f;
            Vector3 r0 = b + new Vector3(-hx, rise, 0), r1 = b + new Vector3(hx, rise, 0);
            Vector3 f0 = b + new Vector3(-hx, 0, -hz), f1 = b + new Vector3(hx, 0, -hz), k0 = b + new Vector3(-hx, 0, hz), k1 = b + new Vector3(hx, 0, hz);
            k.Quad(f0, f1, r1, r0, MeshKit.Lit(col, new Vector3(0, hz, -rise).normalized));
            k.Quad(k1, k0, r0, r1, MeshKit.Lit(col, new Vector3(0, hz, rise).normalized));
            bool tint = k.TeamTint;
            k.TeamTint = false;   // 박공 벽은 회벽 색
            float inset = 0.3f;
            k.Tri(f0 + new Vector3(inset, 0, inset), k0 + new Vector3(inset, 0, -inset), r0 + new Vector3(inset, -inset, 0), MeshKit.Lit(PlasterCol, Vector3.left));
            k.Tri(f1 + new Vector3(-inset, 0, inset), k1 + new Vector3(-inset, 0, -inset), r1 + new Vector3(-inset, -inset, 0), MeshKit.Lit(PlasterCol, Vector3.right));
            k.TeamTint = tint;
            k.Bar(r0 + Vector3.up * 0.05f, r1 + Vector3.up * 0.05f, 0.18f, TimberDark);   // 용마루
        }

        /// <summary>
        /// 기와 지붕 (팔작·우진각·모임): c = 처마 높이 가운데, hx·hz = 처마 반폭(내민 처마 포함, hx ≥ hz), rise = 용마루 높이,
        /// ridgeFrac = 용마루 길이 비율(0 이면 모임지붕), lift = 처마 네 귀가 들린 높이 (동아시아 지붕의 휜 처마).
        /// col 을 주지 않으면 먹회색 기와. 용마루·추녀마루는 가는 검은 기와, 처마 끝은 두께 있는 띠 (G4: 팀 색 없음).
        /// </summary>
        private static void HipRoof(MeshKit k, Vector3 c, float hx, float hz, float rise, float ridgeFrac, float lift, Color? col = null)
        {
            var tile = col ?? TileCol;
            Vector3 E(float sx, float sz) => c + new Vector3(sx * hx, lift, sz * hz);   // 들린 네 귀
            Vector3 fl = E(-1, -1), fr = E(1, -1), br = E(1, 1), bl = E(-1, 1);
            Vector3 mf = c + new Vector3(0, 0, -hz), mb = c + new Vector3(0, 0, hz), ml = c + new Vector3(-hx, 0, 0), mr = c + new Vector3(hx, 0, 0);
            float rh = math.min(hx * ridgeFrac, hx - 0.05f);
            Vector3 r0 = c + new Vector3(-rh, rise, 0), r1 = c + new Vector3(rh, rise, 0);
            // 앞·뒤 경사면 (가운데 처마가 낮아 휜 모양)
            LitTri(k, fl, mf, r0, tile); LitTri(k, mf, r1, r0, tile); LitTri(k, mf, fr, r1, tile);
            LitTri(k, br, mb, r1, tile); LitTri(k, mb, r0, r1, tile); LitTri(k, mb, bl, r0, tile);
            // 옆 경사면
            LitTri(k, bl, ml, r0, tile); LitTri(k, ml, fl, r0, tile);
            LitTri(k, fr, mr, r1, tile); LitTri(k, mr, br, r1, tile);
            var line = RidgeCol;
            float t = math.clamp(hz * 0.055f, 0.07f, 0.15f);
            if (rh > 0.01f) k.Bar(r0 + Vector3.up * 0.05f, r1 + Vector3.up * 0.05f, t * 1.8f, line);   // 용마루
            foreach (var (e, rr) in new[] { (fl, r0), (bl, r0), (fr, r1), (br, r1) })
            {
                k.Bar(e, rr, t, line);                                           // 추녀마루
                k.Bar(e, e + new Vector3(0, lift * 0.35f + 0.05f, 0) + (e - c).normalized * 0.1f, t * 0.9f, line);   // 들린 귀 끝
            }
            // 처마 두께: 끝 띠 (기와 끝 검은 줄 + 그 밑 서까래 끝 나무 띠), 초가는 두툼한 짚 한 겹
            float thick = col == null ? 0.11f : 0.26f;
            foreach (var (a, m, b) in new[] { (fl, mf, fr), (br, mb, bl), (bl, ml, fl), (fr, mr, br) })
                foreach (var (p, q) in new[] { (a, m), (m, b) })
                {
                    var d = Vector3.down * thick;
                    k.Quad(p, q, q + d, p + d, col == null ? line : tile * 0.78f);
                    if (col != null) continue;
                    var into = (c - (p + q) * 0.5f); into.y = 0f; into = into.normalized * 0.12f;
                    k.Quad(p + d + into, q + d + into, q + d * 2.1f + into, p + d * 2.1f + into, TimberDark);
                }
            if (rh > 0.01f)
                foreach (var (rr, sx) in new[] { (r0, -1f), (r1, 1f) })
                    k.Bar(rr, rr + new Vector3(sx * 0.18f, t * 3.5f, 0), t * 1.5f, line);   // 용마루 끝 치미
        }

        /// <summary>면 방향으로 햇빛 음영을 넣은 삼각형 (위를 향하게).</summary>
        private static void LitTri(MeshKit k, Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            if (n.y < 0f) n = -n;
            k.Tri(a, b, c, MeshKit.Lit(col, n));
        }

        /// <summary>목조 건물 몸체: bottom = 바닥 가운데. 붉은 기둥(칸마다) + 회벽 + 처마 밑 단청 띠.</summary>
        private static void Hall(MeshKit k, Vector3 bottom, float len, float dep, float h)
        {
            Box(k, bottom + new Vector3(0, h * 0.5f, 0), new Vector3(len - 0.2f, h, dep - 0.2f), PlasterCol);
            int bays = math.max(2, (int)math.round(len / 1.4f));
            for (int i = 0; i <= bays; i++)
            {
                float x = -len * 0.5f + i * len / bays;
                foreach (float z in new[] { -dep * 0.5f, dep * 0.5f })
                    k.Bar(bottom + new Vector3(x, 0, z), bottom + new Vector3(x, h, z), 0.2f, LacquerCol);
            }
            foreach (float x in new[] { -len * 0.5f, len * 0.5f })
                k.Bar(bottom + new Vector3(x, 0, 0), bottom + new Vector3(x, h, 0), 0.2f, LacquerCol);
            Box(k, bottom + new Vector3(0, h - 0.12f, 0), new Vector3(len + 0.1f, 0.24f, dep + 0.1f), GreenTrim);   // 단청 띠
            Box(k, bottom + new Vector3(0, h * 0.42f, -dep * 0.5f - 0.02f), new Vector3(1.0f, h * 0.8f, 0.08f), TimberDark);   // 앞문
        }

        /// <summary>석축 담 한 변 (rot 로 돌린 뒤 local 가운데에 길이 len): 화강암 담 + 위 검은 기와 담 머리.</summary>
        private static void StoneWall(MeshKit k, Quaternion rot, Vector3 local, float len, float h, float t)
        {
            bool sideways = math.abs((rot * Vector3.right).x) < 0.5f;
            var c = rot * local;
            Box(k, c + new Vector3(0, h * 0.5f, 0), sideways ? new Vector3(t, h, len) : new Vector3(len, h, t), GraniteCol);
            Box(k, c + new Vector3(0, h + 0.12f, 0), sideways ? new Vector3(t + 0.35f, 0.24f, len + 0.1f) : new Vector3(len + 0.1f, 0.24f, t + 0.35f), RidgeCol);
        }

        /// <summary>깃발: 깃대 끝 top 에서 +x 로 나부끼는 긴 네모 천 (끝이 제비꼬리, 요충지 삼각 깃발·부대 세로 깃발과 다른 모양).</summary>
        private static void Flag(MeshKit k, Vector3 top, float len, float height)
        {
            Vector3 P(float u, float v) => top + new Vector3(len * u, -height * v - 0.12f * len * u * u, 0.13f * len * math.sin(u * 5f));
            const int n = 4;
            for (int i = 0; i < n; i++)
            {
                float u0 = i * 0.78f / n, u1 = (i + 1) * 0.78f / n;
                k.Quad(P(u0, 0), P(u1, 0), P(u1, 1), P(u0, 1), Color.white * (i % 2 == 0 ? 1f : 0.86f));   // 접힌 주름
            }
            k.Tri(P(0.78f, 0), P(1f, 0.05f), P(0.78f, 0.5f), Color.white);
            k.Tri(P(0.78f, 0.5f), P(1f, 0.95f), P(0.78f, 1), Color.white);
        }

        /// <summary>벽·대문에 드리운 팀 색 천: top = 윗변 가운데, side = 천이 펼쳐진 방향(단위), out 쪽으로 조금 띄운다. 아래 끝은 뾰족하다.</summary>
        private static void Cloth(MeshKit k, Vector3 top, Vector3 side, float width, float height)
        {
            var h = side * (width * 0.5f); var d = Vector3.down * height;
            k.Bar(top - h * 1.12f, top + h * 1.12f, 0.09f, TimberDark);   // 거는 막대
            k.TeamTint = true;
            k.Quad(top - h, top + h, top + h + d * 0.8f, top - h + d * 0.8f, Color.white * 0.94f);
            k.Tri(top - h + d * 0.8f, top + h + d * 0.8f, top + d, Color.white * 0.94f);
            k.TeamTint = false;
        }

        /// <summary>앞뒤(±z) 벽에 천 둘씩: c = 벽 윗변 높이의 건물 가운데, z = 벽까지 거리, x = 가운데에서 좌우로 떨어진 거리.</summary>
        private static void ClothPair(MeshKit k, Vector3 c, float z, float width, float height, float x)
        {
            foreach (float sz in new[] { -z, z })
                foreach (float sx in new[] { -x, x })
                    Cloth(k, c + new Vector3(sx, 0, sz), Vector3.right, width, height);
        }

        /// <summary>좌우(±x) 벽에 천 하나씩.</summary>
        private static void ClothSides(MeshKit k, Vector3 c, float x, float width, float height)
        {
            foreach (float sx in new[] { -x, x }) Cloth(k, c + new Vector3(sx, 0, 0), Vector3.forward, width, height);
        }

        /// <summary>자리 c 에 세운 각기둥 / 원뿔 (MeshKit 은 원점 기준이라 옮겨 붙인다).</summary>
        private static void Prism(MeshKit k, Vector3 c, int sides, float radius, float y0, float y1, Color col)
        {
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.PI * 2f * i / sides, a1 = Mathf.PI * 2f * (i + 1) / sides;
                Vector3 p0 = new(Mathf.Cos(a0) * radius, 0, Mathf.Sin(a0) * radius), p1 = new(Mathf.Cos(a1) * radius, 0, Mathf.Sin(a1) * radius);
                var n = ((p0 + p1) * 0.5f).normalized;
                k.Quad(c + p0 + Vector3.up * y0, c + p1 + Vector3.up * y0, c + p1 + Vector3.up * y1, c + p0 + Vector3.up * y1, MeshKit.Lit(col, n));
                k.Tri(c + Vector3.up * y1, c + p0 + Vector3.up * y1, c + p1 + Vector3.up * y1, MeshKit.Lit(col, Vector3.up));   // 윗면
            }
        }

        private static void Cone(MeshKit k, Vector3 c, int sides, float radius, float baseY, float tipY, Color col)
        {
            var tip = c + Vector3.up * tipY;
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.PI * 2f * i / sides, a1 = Mathf.PI * 2f * (i + 1) / sides;
                Vector3 p0 = c + new Vector3(Mathf.Cos(a0) * radius, baseY, Mathf.Sin(a0) * radius);
                Vector3 p1 = c + new Vector3(Mathf.Cos(a1) * radius, baseY, Mathf.Sin(a1) * radius);
                var mid = (p0 + p1) * 0.5f - c;
                var n = new Vector3(mid.x, radius * radius / Mathf.Max(0.01f, tipY - baseY), mid.z).normalized;
                k.Tri(tip, p1, p0, MeshKit.Lit(col, n));
            }
        }

        /// <summary>
        /// 평야 성채 (통나무 울타리·성문은 <see cref="Palisade"/> 로): 망루 대신 울타리 안 한쪽 구석에 곡식 창고 (기둥 위 창고·볏단 더미·팀 깃발).
        /// 안쪽(중심 9m)은 밭 자리라 비워 둔다.
        /// </summary>
        private static void PlainFortGranary(MeshKit k)
        {
            var at = new Vector3(8.1f, 0f, 8.1f);   // 뒤쪽 오른 구석, 목책 바로 안 (중심에서 약 11.5m: 1단계 밭 셋이 중심 9m 안에 들어간다)
            foreach (var leg in new[] { new Vector3(-1.4f, 0, -1.1f), new Vector3(1.4f, 0, -1.1f), new Vector3(1.4f, 0, 1.1f), new Vector3(-1.4f, 0, 1.1f) })
                Box(k, at + leg + new Vector3(0, 0.45f, 0), new Vector3(0.3f, 0.9f, 0.3f), TimberDark);
            Box(k, at + new Vector3(0, 1.55f, 0), new Vector3(3.2f, 1.3f, 2.6f), TimberCol);       // 창고 몸통
            HipRoof(k, at + new Vector3(0, 2.2f, 0), 1.95f, 1.6f, 1.1f, 0.5f, 0.3f);            // 팔작지붕
            RoofCloth(k, at + new Vector3(0, 2.2f, 0), 1.6f, 1.1f, 0f, 1.2f);
            ClothPair(k, at + new Vector3(0, 2.1f, 0), 1.36f, 0.7f, 1.0f, 1.05f);
            Box(k, at + new Vector3(0, 1.4f, -1.32f), new Vector3(0.8f, 0.9f, 0.06f), TimberDark);   // 문
            // 볏단 더미 셋
            foreach (var sheaf in new[] { new Vector3(2.2f, 0, -2.2f), new Vector3(-2.2f, 0, 2.2f), new Vector3(3.2f, 0, -3.3f) })   // 목책을 따라
            {
                Prism(k, at + sheaf, 6, 0.55f, 0f, 0.7f, ThatchCol);
                Cone(k, at + sheaf, 6, 0.6f, 0.7f, 1.3f, WheatCol);
            }
            // 깃대와 팀 깃발
            k.Bar(at + new Vector3(-1.9f, 0, -1.6f), at + new Vector3(-1.9f, 5.2f, -1.6f), 0.12f, TimberDark);
            k.TeamTint = true;
            Flag(k, at + new Vector3(-1.9f, 5.1f, -1.6f), 2.6f, 1.5f);
            k.TeamTint = false;
        }

        private static Mesh FortressMesh(int level)
        {
            var k = NewKit();
            Fortress(k, new Color(0.52f, 0.38f, 0.24f), level);
            return k.ToMesh("Building_Fortress" + level);
        }

        private static void Fortress(MeshKit k, Color wood, int level)
        {
            // 성벽·성문은 땅 높이를 따라 따로 세운다 (Palisade)
            // 망루 (누각형 장대): 석축 받침 + 붉은 기둥 + 난간 두른 마루 + 모임지붕, 마루 네 면에 팀 색 천과 꼭대기 깃발. 단계가 오를수록 크고 높고 지붕이 겹으로
            float s = 1.4f + 0.2f * (level - 1), top = 5.5f + 1.8f * (level - 1);
            Box(k, new Vector3(0, 0.6f, 0), new Vector3(s * 2.6f, 1.2f, s * 2.6f), GraniteCol);
            var legs = new[] { new Vector3(-s, 0, -s), new Vector3(s, 0, -s), new Vector3(s, 0, s), new Vector3(-s, 0, s) };
            for (int i = 0; i < 4; i++)
            {
                var a = legs[i]; var b = legs[(i + 1) % 4];
                k.Bar(a + Vector3.up * 1.2f, a * 0.9f + Vector3.up * (top + 1.6f), 0.3f, LacquerCol);
                k.Bar(a * 1.05f + Vector3.up * 1.6f, b * 1.05f + Vector3.up * (top - 1.2f), 0.12f, wood);   // 버팀대
                k.Bar(a * 1.1f + Vector3.up * (top + 0.55f), b * 1.1f + Vector3.up * (top + 0.55f), 0.09f, TimberDark);   // 난간
            }
            Box(k, new Vector3(0, top, 0), new Vector3(s * 2.4f, 0.3f, s * 2.4f), TimberDark);   // 마루
            Box(k, new Vector3(0, top + 1.55f, 0), new Vector3(s * 2.1f, 0.14f, s * 2.1f), GreenTrim);
            if (level >= 2) HipRoof(k, new Vector3(0, top + 1.6f, 0), s * 1.55f, s * 1.55f, 0.6f, 0.45f, 0.3f);   // 겹처마
            HipRoof(k, new Vector3(0, top + (level >= 2 ? 2.2f : 1.6f), 0), s * 1.35f, s * 1.35f, 1.6f, 0f, 0.45f);
            // 팀 색: 마루 난간에 드리운 천 네 면과 꼭대기 깃발
            ClothPair(k, new Vector3(0, top + 0.5f, 0), s * 1.24f, 0.8f, 1.7f, s * 0.6f);
            foreach (float z in new[] { -s * 0.6f, s * 0.6f }) ClothSides(k, new Vector3(0, top + 0.5f, z), s * 1.24f, 0.8f, 1.7f);
            float peak = top + (level >= 2 ? 3.8f : 3.2f);
            k.Bar(new Vector3(0, peak - 0.2f, 0), new Vector3(0, peak + 2.6f, 0), 0.13f, TimberDark);
            k.TeamTint = true; Flag(k, new Vector3(0, peak + 2.55f, 0), 3.4f, 1.9f); k.TeamTint = false;
        }
    }
}
