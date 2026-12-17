using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 건물 그리기 (1차, 단순한 모양): 종류마다 메시 하나(벽 + 팀 색 지붕), 인스턴싱으로 한 번에.
    /// 짓는 중: 진행 35% 전 = 기초(다진 땅·주춧돌·말뚝·팀 깃발), 75% 전 = 기초 + 나무 뼈대, 그 뒤 = 완성 모양(조금 어둡게).
    /// 짓는 중인 길: 아직 안 지은 칸마다 말뚝, 짓기 시작한 칸은 진행만큼 흙더미.
    /// 내 건물은 늘, 적 건물은 내 시야 안일 때만 그린다.
    /// </summary>
    public sealed class BuildingRenderer : MonoBehaviour
    {
        private PlayGame _game;
        private InstanceBatch[] _batches;
        private NativeArray<InstanceData>[] _instances;
        private int _foundation, _frame, _roadStakes, _roadMound, _post, _gate;

        /// <summary>짓는 중 단계 경계 (진행 비율): 기초만 → 뼈대 → 완성 모양.</summary>
        public const float FrameAt = 0.35f, ShellAt = 0.75f;

        public void Init(PlayGame game)
        {
            _game = game;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Buildings" };
            material.SetFloat("_WalkFreq", 0f);
            // 종류마다 하나 + 산성 2단계 이상은 반경이 달라 단계마다 하나 더
            int kinds = BuildingCatalog.All.Count, batches = kinds + EconomyRules.MaxFortressLevel - 1 + 6;   // + 기초·뼈대·길 말뚝·길 흙더미·목책 기둥·성문
            _foundation = batches - 6; _frame = batches - 5; _roadStakes = batches - 4; _roadMound = batches - 3; _post = batches - 2; _gate = batches - 1;
            _batches = new InstanceBatch[batches];
            _instances = new NativeArray<InstanceData>[batches];
            for (int k = 0; k < batches; k++)
            {
                var mesh = k == _post ? PostMesh() : k == _gate ? GateMesh() : k == _foundation ? FoundationMesh() : k == _frame ? FrameMesh() : k == _roadStakes ? RoadStakesMesh() : k == _roadMound ? RoadMoundMesh()
                    : k < kinds ? BuildMesh((BuildingKind)k) : FortressMesh(k - kinds + 2);
                _batches[k] = new InstanceBatch(mesh, material);
                _instances[k] = new NativeArray<InstanceData>(64, Allocator.Persistent);
            }
        }

        private void LateUpdate()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null || _batches == null) return;
            var vision = field.VisionOf(_game.PlayerTeam);
            var counts = new int[_batches.Length];
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (var e in field.AllBuildingEntities())
            {
                var b = field.BuildingOf(e);
                byte team = field.TeamOf(e);
                var p = field.PositionOf(e);
                if (team != _game.PlayerTeam && !vision.IsVisible(p)) continue;
                int k = EconomyRules.IsFort(b.Kind) && b.Level >= 2 ? BuildingCatalog.All.Count + b.Level - 2 : (int)b.Kind;
                var teamC = (Color)UnitRenderer.TeamColors[math.min(team, UnitRenderer.TeamColors.Length - 1)];
                var tc = teamC.linear;
                float y = _game.HeightAt(p);
                if (!b.Complete && b.Progress < ShellAt)
                {
                    // 기초 (+ 뼈대): 크기는 건물 반경, 팀 색 깃발
                    Add(_foundation, counts, new float4(p.x, y, p.y, 0f), new float4(tc.r, tc.g, tc.b, b.Radius));
                    if (b.Progress >= FrameAt) Add(_frame, counts, new float4(p.x, y, p.y, 0f), new float4(tc.r, tc.g, tc.b, b.Radius));
                }
                else
                {
                    var c = b.Complete ? teamC : Color.Lerp(teamC, Color.gray, 0.3f) * 0.9f;
                    c = c.linear;
                    Add(k, counts, new float4(p.x, y, p.y, 0f), new float4(c.r, c.g, c.b, 1f));
                    if (EconomyRules.IsFort(b.Kind)) Palisade(p, b.Radius, counts, ref min, ref max);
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
        }

        /// <summary>
        /// 산성 목책: 기둥마다 그 자리 땅 높이에 세운다 (산비탈에서 한 메시로 세우면 높은 쪽 기둥이 땅에 묻힌다).
        /// 동서남북 성문 자리(시뮬레이션 성문 2~3칸)는 비우고 성문 기둥·가로대를 세운다.
        /// </summary>
        private void Palisade(float2 center, float r, int[] counts, ref float2 min, ref float2 max)
        {
            int posts = (int)(r * 7.2f);   // 기둥 간격 약 0.87m
            for (int i = 0; i < posts; i++)
            {
                float a = i * math.PI * 2f / posts;
                var d = new float2(math.sin(a), -math.cos(a));   // i = 0 이 앞쪽(-z)
                var q = d * r;
                if (math.abs(q.x) < 2.4f || math.abs(q.y) < 2.4f) continue;
                var w = center + q;
                Add(_post, counts, new float4(w.x, _game.HeightAt(w), w.y, a + (i % 2) * 0.4f), new float4(1f, 1f, 1f, 1f));
            }
            for (int g = 0; g < 4; g++)
            {
                float yaw = g * math.PI * 0.5f;
                var w = center + Rotate(new float2(0f, -r), yaw);
                Add(_gate, counts, new float4(w.x, _game.HeightAt(w), w.y, yaw), new float4(1f, 1f, 1f, 1f));
            }
            min = math.min(min, center - r); max = math.max(max, center + r);
        }

        /// <summary>셰이더와 같은 방향 돌리기 (yaw: +Z 기준, 위에서 볼 때 시계 방향).</summary>
        private static float2 Rotate(float2 v, float yaw)
        {
            float s = math.sin(yaw), c = math.cos(yaw);
            return new float2(v.x * c + v.y * s, -v.x * s + v.y * c);
        }

        /// <summary>목책 기둥 하나 (땅속 1.5m 부터, 뾰족한 끝).</summary>
        private static Mesh PostMesh()
        {
            var k = new MeshKit();
            var wood = new Color(0.52f, 0.38f, 0.24f);
            k.Bar(Vector3.down * 1.5f, Vector3.up * 2.6f, 0.45f, wood);
            k.Bar(Vector3.up * 2.6f, Vector3.up * 3.1f, 0.2f, wood * 0.75f);
            return k.ToMesh("PalisadePost");
        }

        /// <summary>성문: 굵은 기둥 둘과 위 가로대 (가운데가 원점, 폭 4.8m, +X 방향으로 벌어짐).</summary>
        private static Mesh GateMesh()
        {
            var k = new MeshKit();
            var wood = new Color(0.52f, 0.38f, 0.24f);
            var dark = wood * 0.75f; dark.a = 1f;
            var gl = new Vector3(-2.4f, 0f, 0f); var gr = new Vector3(2.4f, 0f, 0f);
            k.Bar(gl + Vector3.down * 1.5f, gl + Vector3.up * 3.4f, 0.6f, dark);
            k.Bar(gr + Vector3.down * 1.5f, gr + Vector3.up * 3.4f, 0.6f, dark);
            k.Bar(gl + Vector3.up * 3.2f, gr + Vector3.up * 3.2f, 0.5f, wood);
            return k.ToMesh("PalisadeGate");
        }

        private void Add(int k, int[] counts, float4 posYaw, float4 color)
        {
            if (counts[k] == _instances[k].Length)
            {
                var bigger = new NativeArray<InstanceData>(_instances[k].Length * 2, Allocator.Persistent);
                NativeArray<InstanceData>.Copy(_instances[k], bigger, _instances[k].Length);
                _instances[k].Dispose();
                _instances[k] = bigger;
            }
            _instances[k][counts[k]++] = new InstanceData { PosYaw = posYaw, Color = color, Anim = new float4(0f, 1f, 0f, 0f) };
        }

        // ── 짓는 중 모양 (반경 1 기준, 개체 크기 배율 = 건물 반경) ──

        /// <summary>기초: 다진 흙 바닥 + 둘레 주춧돌 + 모서리 말뚝과 줄 + 팀 색 깃발.</summary>
        private static Mesh FoundationMesh()
        {
            var k = new MeshKit();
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

        /// <summary>뼈대: 기둥 9개와 위 들보, 가운데 마룻대 (아직 벽·지붕 없음).</summary>
        private static Mesh FrameMesh()
        {
            var k = new MeshKit();
            const float h = 0.7f, top = 0.55f, ridge = 0.85f;
            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                    if (x != 0 || z != 0) k.Bar(new Vector3(x * h, 0, z * h), new Vector3(x * h, top, z * h), 0.06f, TimberCol);
            for (int side = 0; side < 4; side++)
            {
                var rot = Quaternion.Euler(0, 90f * side, 0);
                k.Bar(rot * new Vector3(-h, top, -h), rot * new Vector3(h, top, -h), 0.06f, TimberDark);       // 들보
                k.Bar(rot * new Vector3(-h, 0.08f, -h), rot * new Vector3(h, 0.08f, -h), 0.05f, TimberDark);   // 아래 깔도리
            }
            foreach (float z in new[] { -h, 0f, h })   // 서까래
            {
                k.Bar(new Vector3(-h, top, z), new Vector3(0, ridge, z), 0.045f, TimberCol);
                k.Bar(new Vector3(h, top, z), new Vector3(0, ridge, z), 0.045f, TimberCol);
            }
            k.Bar(new Vector3(0, ridge, -h), new Vector3(0, ridge, h), 0.05f, TimberDark);   // 마룻대
            k.Bar(new Vector3(-h * 0.5f, 0, h), new Vector3(-h * 0.2f, top, h + 0.02f), 0.04f, TimberCol);   // 사다리 기대 놓음
            return k.ToMesh("Building_Frame");
        }

        /// <summary>길 공사 칸 (칸 크기 1 기준): 양쪽 말뚝 두 개와 팀 색 끈.</summary>
        private static Mesh RoadStakesMesh()
        {
            var k = new MeshKit();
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
            var k = new MeshKit();
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(0.8f, 0.06f, 0.8f), SoilCol);
            Cone(k, new Vector3(0.12f, 0f, 0.1f), 7, 0.28f, 0f, 0.2f, new Color(0.52f, 0.4f, 0.26f));
            Box(k, new Vector3(-0.2f, 0.04f, -0.18f), new Vector3(0.16f, 0.08f, 0.12f), StoneCol);
            return k.ToMesh("RoadMound");
        }

        private void OnDestroy()
        {
            if (_batches == null) return;
            foreach (var b in _batches) b.Dispose();
            foreach (var i in _instances) if (i.IsCreated) i.Dispose();
        }

        // 건물 색 (sRGB). 팀 색은 지붕·깃발에만 (TeamTint)
        private static readonly Color StoneCol = new(0.66f, 0.63f, 0.57f);
        private static readonly Color StoneDark = new(0.5f, 0.47f, 0.43f);
        private static readonly Color TimberCol = new(0.55f, 0.4f, 0.25f);
        private static readonly Color TimberDark = new(0.36f, 0.25f, 0.15f);
        private static readonly Color PlasterCol = new(0.86f, 0.8f, 0.66f);
        private static readonly Color ThatchCol = new(0.78f, 0.64f, 0.34f);
        private static readonly Color SoilCol = new(0.45f, 0.33f, 0.2f);
        private static readonly Color WheatCol = new(0.85f, 0.72f, 0.33f);
        private static readonly Color CourtCol = new(0.62f, 0.52f, 0.38f);

        /// <summary>
        /// 종류별 모양 (클래식 쿼터뷰 RTS 풍 로우폴리): 벽·목재는 고정 색, 지붕·깃발은 팀 색으로 물든다. 크기는 건물 반경에 맞춘다.
        /// 사령부 = 돌 성벽·모서리 탑 넷·가운데 본채, 병영 = 목조 회벽 긴 집·박공지붕·앞마당 울타리와 무기 걸이,
        /// 밭 = 고랑과 밀 이랑 + 작은 초가 헛간, 저장소 = 기둥 위 곡물 창고·통과 자루.
        /// </summary>
        private static Mesh BuildMesh(BuildingKind kind)
        {
            var k = new MeshKit();
            float r = BuildingCatalog.Of(kind).Radius;
            switch (kind)
            {
                case BuildingKind.CommandCenter: CommandCenter(k, r); break;
                case BuildingKind.Barracks: Barracks(k, r); break;
                case BuildingKind.Farm: Farm(k, r); break;
                case BuildingKind.Fortress:
                case BuildingKind.PlainFort: return FortressMesh(1);   // 평야 성채 모양은 그래픽 세션이 따로 (지금은 산성과 같음)
                default: Storehouse(k, r); break;
            }
            return k.ToMesh("Building_" + kind);
        }

        /// <summary>사령부: 네모 돌 성벽(앞쪽 성문) + 모서리 둥근 탑 4개(팀 색 원뿔 지붕) + 가운데 2층 본채(팀 색 지붕) + 깃발.</summary>
        private static void CommandCenter(MeshKit k, float r)
        {
            float h = r * 0.82f;                    // 성벽 반 변
            const float wallH = 2.2f, wallT = 0.55f, gate = 1.4f;
            Box(k, new Vector3(0, 0.03f, 0), new Vector3(h * 2f, 0.06f, h * 2f), CourtCol);   // 안마당 흙
            // 성벽 네 변 (앞쪽은 성문 자리를 비운다) + 흉벽 톱니
            for (int side = 0; side < 4; side++)
            {
                var rot = Quaternion.Euler(0, 90f * side, 0);
                if (side == 0)
                {
                    float seg = h - gate;
                    foreach (float sx in new[] { -1f, 1f })
                        Wall(k, rot, new Vector3(sx * (gate + seg * 0.5f), 0, -h), seg, wallH, wallT);
                    Box(k, rot * new Vector3(0, wallH + 0.25f, -h), new Vector3(gate * 2f + 0.6f, 0.5f, wallT + 0.1f), StoneDark);   // 성문 위 상인방
                    Box(k, rot * new Vector3(0, wallH * 0.5f, -h + 0.05f), new Vector3(gate * 2f - 0.2f, wallH, 0.15f), TimberDark);   // 나무 문
                }
                else Wall(k, rot, new Vector3(0, 0, -h), h * 2f, wallH, wallT);
            }
            // 모서리 탑
            foreach (var c in new[] { new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h) })
            {
                Prism(k, c, 8, 1.05f, 0f, 3.3f, StoneCol);
                Prism(k, c, 8, 1.2f, 3.3f, 3.6f, StoneDark);
                k.TeamTint = true; Cone(k, c, 8, 1.3f, 3.6f, 5.4f, Color.white); k.TeamTint = false;
            }
            // 본채: 돌 1층 + 회벽 2층 + 팀 색 박공지붕
            var keep = new Vector3(0, 0, h * 0.2f);
            Box(k, keep + new Vector3(0, 1.4f, 0), new Vector3(4.6f, 2.8f, 3.8f), StoneCol);
            Box(k, keep + new Vector3(0, 3.6f, 0), new Vector3(4.2f, 1.6f, 3.4f), PlasterCol);
            Timbers(k, keep + new Vector3(0, 2.8f, 0), 4.2f, 3.4f, 1.6f);
            k.TeamTint = true; Gable(k, keep + new Vector3(0, 4.4f, 0), 4.8f, 4.0f, 1.9f, Color.white); k.TeamTint = false;
            // 깃대와 깃발
            var pole = keep + new Vector3(1.6f, 0, 0);
            k.Bar(pole + Vector3.up * 5.5f, pole + Vector3.up * 8.2f, 0.12f, TimberDark);
            k.TeamTint = true;
            Flag(k, pole + Vector3.up * 8.1f, 1.5f, 0.9f);
            k.TeamTint = false;
        }

        /// <summary>병영: 돌 기초 위 목조 회벽 긴 집(팀 색 박공지붕·굴뚝) + 앞마당 울타리와 창 걸이.</summary>
        private static void Barracks(MeshKit k, float r)
        {
            float len = r * 1.5f, dep = r * 0.8f;
            var hall = new Vector3(0, 0, r * 0.25f);
            Box(k, hall + new Vector3(0, 0.2f, 0), new Vector3(len + 0.4f, 0.4f, dep + 0.4f), StoneDark);
            Box(k, hall + new Vector3(0, 1.45f, 0), new Vector3(len, 2.1f, dep), PlasterCol);
            Timbers(k, hall + new Vector3(0, 0.4f, 0), len, dep, 2.1f);
            Box(k, hall + new Vector3(0, 0.95f, -dep * 0.5f - 0.03f), new Vector3(1.1f, 1.5f, 0.1f), TimberDark);   // 앞문
            k.TeamTint = true; Gable(k, hall + new Vector3(0, 2.5f, 0), len + 0.7f, dep + 1.0f, 1.8f, Color.white); k.TeamTint = false;
            Box(k, hall + new Vector3(len * 0.32f, 3.6f, dep * 0.2f), new Vector3(0.5f, 1.4f, 0.5f), StoneDark);   // 굴뚝
            // 앞마당: 낮은 울타리 (앞쪽 가운데 열림) + 창 걸이
            float fz = -r * 0.85f, fx = r * 0.85f;
            for (int i = 0; i <= 8; i++)
            {
                float x = -fx + i * fx * 2f / 8f;
                if (math.abs(x) < 1f) continue;
                k.Bar(new Vector3(x, 0, fz), new Vector3(x, 0.8f, fz), 0.14f, TimberCol);
            }
            k.Bar(new Vector3(-fx, 0.6f, fz), new Vector3(-1f, 0.6f, fz), 0.1f, TimberCol);
            k.Bar(new Vector3(1f, 0.6f, fz), new Vector3(fx, 0.6f, fz), 0.1f, TimberCol);
            k.Bar(new Vector3(-fx, 0.6f, fz), new Vector3(-fx, 0.6f, hall.z - dep * 0.5f), 0.1f, TimberCol);
            k.Bar(new Vector3(fx, 0.6f, fz), new Vector3(fx, 0.6f, hall.z - dep * 0.5f), 0.1f, TimberCol);
            var rack = new Vector3(-r * 0.45f, 0, fz * 0.45f);
            k.Bar(rack + new Vector3(-0.9f, 1.1f, 0), rack + new Vector3(0.9f, 1.1f, 0), 0.1f, TimberDark);
            for (int i = 0; i < 5; i++)
            {
                var sp = rack + new Vector3(-0.8f + i * 0.4f, 0, 0);
                k.Bar(sp + new Vector3(0, 0, 0.15f), sp + new Vector3(0, 2.0f, -0.05f), 0.06f, TimberCol);
                k.Bar(sp + new Vector3(0, 2.0f, -0.05f), sp + new Vector3(0, 2.3f, -0.07f), 0.09f, new Color(0.8f, 0.8f, 0.84f));
            }
        }

        /// <summary>밭: 갈아 놓은 흙 위에 밀 이랑 줄 + 한쪽 모서리 작은 초가 헛간과 팀 색 깃발.</summary>
        private static void Farm(MeshKit k, float r)
        {
            float h = r * 0.95f;
            Box(k, new Vector3(0, 0.04f, 0), new Vector3(h * 2f, 0.08f, h * 2f), SoilCol);
            int rows = 9;
            for (int i = 0; i < rows; i++)
            {
                float x = -h + 0.45f + i * (h * 2f - 0.9f) / (rows - 1);
                float z0 = -h + 0.4f, z1 = h * 0.2f;
                if (i >= rows - 3) z1 = h - 0.4f;   // 헛간 옆 줄은 짧게
                Box(k, new Vector3(x, 0.25f, (z0 + z1) * 0.5f), new Vector3(0.42f, 0.4f, z1 - z0), i % 2 == 0 ? WheatCol : WheatCol * 0.88f);
            }
            var hut = new Vector3(-h * 0.45f, 0, h * 0.6f);
            Box(k, hut + new Vector3(0, 0.7f, 0), new Vector3(2.0f, 1.4f, 1.5f), TimberCol);
            Box(k, hut + new Vector3(0, 0.55f, -0.78f), new Vector3(0.6f, 1.1f, 0.06f), TimberDark);
            Gable(k, hut + new Vector3(0, 1.4f, 0), 2.5f, 2.0f, 1.1f, ThatchCol);
            var pole = new Vector3(h - 0.3f, 0, h - 0.3f);
            k.Bar(pole, pole + Vector3.up * 2.6f, 0.1f, TimberDark);
            k.TeamTint = true; Flag(k, pole + Vector3.up * 2.55f, 0.9f, 0.55f); k.TeamTint = false;
        }

        /// <summary>저장소: 기둥 위에 올린 곡물 창고(팀 색 박공지붕·사다리) + 옆에 통과 자루 더미.</summary>
        private static void Storehouse(MeshKit k, float r)
        {
            float len = r * 1.15f, dep = r * 0.85f;
            var house = new Vector3(r * 0.1f, 0, r * 0.15f);
            for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz += 2)
                    Prism(k, house + new Vector3(ix * len * 0.42f, 0, iz * dep * 0.4f), 4, 0.18f, 0f, 0.8f, StoneDark);   // 쥐막이 돌기둥
            Box(k, house + new Vector3(0, 0.88f, 0), new Vector3(len + 0.3f, 0.16f, dep + 0.3f), TimberDark);   // 바닥
            Box(k, house + new Vector3(0, 1.85f, 0), new Vector3(len, 1.8f, dep), TimberCol);
            for (int i = 0; i <= 4; i++)   // 판자 결
            {
                float x = -len * 0.5f + i * len / 4f;
                k.Bar(house + new Vector3(x, 0.96f, -dep * 0.5f - 0.03f), house + new Vector3(x, 2.75f, -dep * 0.5f - 0.03f), 0.1f, TimberDark);
            }
            Box(k, house + new Vector3(0, 1.6f, -dep * 0.5f - 0.05f), new Vector3(0.9f, 1.2f, 0.08f), TimberDark);   // 문
            k.Bar(house + new Vector3(-0.3f, 0, -dep * 0.5f - 1.0f), house + new Vector3(-0.3f, 1.0f, -dep * 0.5f - 0.1f), 0.08f, TimberCol);   // 사다리
            k.Bar(house + new Vector3(0.3f, 0, -dep * 0.5f - 1.0f), house + new Vector3(0.3f, 1.0f, -dep * 0.5f - 0.1f), 0.08f, TimberCol);
            k.TeamTint = true; Gable(k, house + new Vector3(0, 2.75f, 0), len + 0.6f, dep + 0.9f, 1.5f, Color.white); k.TeamTint = false;
            // 통과 자루
            var pile = new Vector3(-r * 0.7f, 0, -r * 0.55f);
            Prism(k, pile, 8, 0.42f, 0f, 0.9f, TimberCol);
            Prism(k, pile + new Vector3(0.9f, 0, 0.1f), 8, 0.42f, 0f, 0.9f, TimberCol);
            Prism(k, pile + new Vector3(0.45f, 0, 0.8f), 8, 0.42f, 0f, 0.9f, TimberCol);
            k.Blob(pile + new Vector3(1.3f, 0.35f, -0.7f), 0.45f, PlasterCol);
            k.Blob(pile + new Vector3(0.6f, 0.35f, -0.9f), 0.42f, PlasterCol);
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

        /// <summary>돌 성벽 한 변 (rot 로 돌린 뒤 local 가운데에 길이 len) + 위 톱니.</summary>
        private static void Wall(MeshKit k, Quaternion rot, Vector3 local, float len, float h, float t)
        {
            bool sideways = math.abs((rot * Vector3.right).x) < 0.5f;
            var size = sideways ? new Vector3(t, h, len) : new Vector3(len, h, t);
            var c = rot * local;
            Box(k, c + new Vector3(0, h * 0.5f, 0), size, StoneCol);
            int teeth = math.max(2, (int)(len / 0.9f));
            var along = rot * Vector3.right;
            for (int i = 0; i < teeth; i += 2)
            {
                float o = -len * 0.5f + (i + 0.5f) * len / teeth;
                var ts = sideways ? new Vector3(t, 0.4f, len / teeth) : new Vector3(len / teeth, 0.4f, t);
                Box(k, c + along * o + new Vector3(0, h + 0.2f, 0), ts, StoneDark);
            }
        }

        /// <summary>회벽 위 목재 뼈대 (반목조): 모서리 기둥 + 위아래 가로대 + 앞뒤 면 대각 버팀.</summary>
        private static void Timbers(MeshKit k, Vector3 bottomCenter, float len, float dep, float h)
        {
            float hx = len * 0.5f + 0.02f, hz = dep * 0.5f + 0.02f;
            const float t = 0.14f;
            foreach (var sz in new[] { -hz, hz })
            {
                var y0 = bottomCenter + new Vector3(0, 0.05f, sz);
                var y1 = bottomCenter + new Vector3(0, h - 0.05f, sz);
                k.Bar(y0 + new Vector3(-hx, 0, 0), y0 + new Vector3(hx, 0, 0), t, TimberDark);
                k.Bar(y1 + new Vector3(-hx, 0, 0), y1 + new Vector3(hx, 0, 0), t, TimberDark);
                int bays = math.max(2, (int)(len / 1.6f));
                for (int i = 0; i <= bays; i++)
                {
                    float x = -hx + i * 2f * hx / bays;
                    k.Bar(y0 + new Vector3(x, 0, 0), y1 + new Vector3(x, 0, 0), t, TimberDark);
                    if (i < bays && i % 2 == 0)
                        k.Bar(y0 + new Vector3(x, 0, 0), y1 + new Vector3(x + 2f * hx / bays, 0, 0), t * 0.8f, TimberDark);
                }
            }
            foreach (var sx in new[] { -hx, hx })
            {
                k.Bar(bottomCenter + new Vector3(sx, 0.05f, -hz), bottomCenter + new Vector3(sx, 0.05f, hz), t, TimberDark);
                k.Bar(bottomCenter + new Vector3(sx, h - 0.05f, -hz), bottomCenter + new Vector3(sx, h - 0.05f, hz), t, TimberDark);
            }
        }

        /// <summary>깃발 (깃대 끝 top 에서 +x 로 나부끼는 두 장 삼각, 양면).</summary>
        private static void Flag(MeshKit k, Vector3 top, float len, float height)
        {
            var a = top; var b = top + Vector3.down * height; var tip = top + new Vector3(len, -height * 0.45f, 0.15f);
            var mid = top + new Vector3(len * 0.5f, -height * 0.5f, -0.1f);
            k.Tri(a, mid, tip, MeshKit.Lit(Color.white, Vector3.back));
            k.Tri(a, b, mid, MeshKit.Lit(Color.white, Vector3.back));
            k.Tri(b, tip, mid, MeshKit.Lit(Color.white, Vector3.back) * 0.85f);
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
        /// 산성: 반경 둘레에 뾰족한 나무 기둥(목책)을 촘촘히 세우고 동서남북에 성문, 한가운데 높은 망루와 팀 색 지붕.
        /// 산은 계단식이라 둘레가 한가운데보다 한 단계쯤 낮으므로 기둥을 땅속 깊이 내려 뜨지 않게 한다.
        /// </summary>
        private static Mesh FortressMesh(int level)
        {
            var k = new MeshKit();
            Fortress(k, EconomyRules.Fortress(level).Radius, new Color(0.52f, 0.38f, 0.24f), level);
            return k.ToMesh("Building_Fortress" + level);
        }

        private static void Fortress(MeshKit k, float r, Color wood, int level)
        {
            var dark = wood * 0.75f;
            dark.a = 1f;
            // 목책 기둥·성문은 땅 높이를 따라 따로 세운다 (Palisade)
            // 망루: 네 기둥, 엇갈린 버팀대, 발판, 팀 색 지붕
            float s = 1.3f + 0.2f * (level - 1), top = 7f + 2f * (level - 1);   // 단계가 오를수록 망루가 크고 높다
            var legs = new[] { new Vector3(-s, 0, -s), new Vector3(s, 0, -s), new Vector3(s, 0, s), new Vector3(-s, 0, s) };
            for (int i = 0; i < 4; i++)
            {
                var a = legs[i]; var b = legs[(i + 1) % 4];
                k.Bar(a * 1.25f + Vector3.down * 2f, a * 0.85f + Vector3.up * top, 0.35f, dark);
                k.Bar(a * 1.15f + Vector3.up * 1f, b * 0.95f + Vector3.up * 5f, 0.15f, wood);
            }
            k.Prism(4, s * 1.6f, top, top + 0.5f, wood);
            k.Cone(4, s * 1.6f, top + 0.5f, top + 0.55f, wood);   // 발판 윗면
            k.TeamTint = true;
            k.Cone(4, s * 1.9f, top + 1.6f, top + 3.4f, Color.white);
        }
    }
}
