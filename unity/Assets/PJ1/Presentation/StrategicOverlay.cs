using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 전략 정보 표시 (docs/graphics-plan.md 2단계, 2026-12-17). 시뮬레이션을 읽기만 하고, 인스턴싱 한 번으로 그린다.
    /// · 요충지: 본 적 있는 곳만 깃발(▲ 고지 = 삼각 깃발, ◆ 협로·협곡 = 마름모 깃발) + 주둔 반경 점선. 깃발 색 = 주둔 팀
    ///   (지금 안 보이면 마지막으로 본 주둔 팀, 없으면 흰색). 마우스를 올리면 이름·주둔 시 효과.
    /// · 적 마지막 목격: 지금 안 보이는 기록만 팀 색 점선 원 + "적 N · M초 전", 오래될수록 회색으로.
    /// · 산성: 성문이 닫혔으면 동서남북 성문에 팀 색 빗장, 점령이 진행 중이면 목책 밖 주황 고리가 진행만큼 찬다.
    /// · 내 유닛: 숲에 숨은 정찰대 머리 위 초록 잎, 굶주린 유닛 머리 위 빨간 역삼각형 (적 유닛은 표시하지 않음).
    /// </summary>
    public sealed class StrategicOverlay : MonoBehaviour
    {
        private const float DashLength = 1.6f, DashGap = 1.1f, LiftAboveGround = 0.35f;
        private const float MarkHeight = 1.75f, MountedMarkHeight = 2.4f;   // 체력 막대(1.25·1.9m) 위
        private const float SightingBaseRadius = 6f;
        private const float HoverPixels = 28f;

        private static readonly Color Neutral = new(0.85f, 0.85f, 0.8f);
        private static readonly Color Stale = new(0.45f, 0.45f, 0.45f);
        private static readonly Color CaptureColor = new(1f, 0.55f, 0.1f);
        private static readonly Color StealthColor = new(0.35f, 0.85f, 0.35f);
        private static readonly Color StarvingColor = new(0.95f, 0.15f, 0.1f), Starving1Color = new(1f, 0.86f, 0.18f);   // 굶주림 2단계 빨강·1단계 노랑 (부대 카드·깃발과 같은 색)

        private PlayGame _game;
        private TerrainRenderer _terrain;
        private EnemySightings _sightings;
        private float _lastGameTime;
        private int[] _lastHolders = new int[0];
        private bool[] _discovered = new bool[0];

        private InstanceBatch _dashes, _triFlags, _diamondFlags, _gateBars, _leaves, _starving;
        private NativeArray<InstanceData> _bufDash, _bufTri, _bufDiamond, _bufGate, _bufLeaf, _bufStarve;
        private EntityQuery _unitQuery;
        private bool _queryReady;
        private GUIStyle _label;

        /// <summary>지금 게임의 전략 정보 표시 (미니맵이 같은 정보를 그리려고 읽는다).</summary>
        public static StrategicOverlay Current { get; private set; }

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            Current = this;
            _game = game;
            _terrain = terrain;
            var shader = Resources.Load<Shader>("PJ1/Instanced");
            Material Mat(string name)
            {
                var m = new Material(shader) { name = name };
                m.SetFloat("_WalkFreq", 0f);
                return m;
            }
            _dashes = new InstanceBatch(BuildDash(), Mat("PJ1 Overlay Dashes"));
            _triFlags = new InstanceBatch(BuildFlag(diamond: false), Mat("PJ1 HighGround Flags"));
            _diamondFlags = new InstanceBatch(BuildFlag(diamond: true), Mat("PJ1 Pass Flags"));
            _gateBars = new InstanceBatch(BuildGateBar(), Mat("PJ1 Gate Bars"));
            _leaves = new InstanceBatch(BuildDiamondMark(), Mat("PJ1 Stealth Marks"));
            _starving = new InstanceBatch(BuildDownTriangle(), Mat("PJ1 Starving Marks"));
            _bufDash = new NativeArray<InstanceData>(4096, Allocator.Persistent);
            _bufTri = new NativeArray<InstanceData>(64, Allocator.Persistent);
            _bufDiamond = new NativeArray<InstanceData>(64, Allocator.Persistent);
            _bufGate = new NativeArray<InstanceData>(64, Allocator.Persistent);
            _bufLeaf = new NativeArray<InstanceData>(256, Allocator.Persistent);
            _bufStarve = new NativeArray<InstanceData>(1024, Allocator.Persistent);
        }

        private void LateUpdate()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null || _dashes == null) return;
            byte me = _game.PlayerTeam;
            var vision = field.VisionOf(me);

            int dash = 0, tri = 0, diamond = 0, gate = 0, leaf = 0, starve = 0;
            DrawStrategicPoints(field, vision, ref dash, ref tri, ref diamond);
            DrawSightings(field, vision, ref dash);
            DrawFortresses(field, vision, me, ref dash, ref gate);
            DrawOwnUnitMarks(field, me, ref leaf, ref starve);

            var bounds = new Bounds(Vector3.zero, new Vector3(field.Terrain.HalfWidth * 2f + 50f, 400f, field.Terrain.HalfHeight * 2f + 50f));
            Draw(_dashes, _bufDash, dash, bounds);
            Draw(_triFlags, _bufTri, tri, bounds);
            Draw(_diamondFlags, _bufDiamond, diamond, bounds);
            Draw(_gateBars, _bufGate, gate, bounds);
            Draw(_leaves, _bufLeaf, leaf, bounds);
            Draw(_starving, _bufStarve, starve, bounds);
        }

        private static void Draw(InstanceBatch batch, NativeArray<InstanceData> buf, int n, Bounds bounds)
        {
            batch.Upload(buf, n);
            batch.Draw(bounds);
        }

        // ── 요충지 ─────────────────────────────────────────────

        private void DrawStrategicPoints(Battlefield field, VisionMap vision, ref int dash, ref int tri, ref int diamond)
        {
            var strategic = field.Strategic;
            if (strategic == null) return;
            int count = strategic.Points.Count;
            if (_lastHolders.Length != count)
            {
                _lastHolders = new int[count];
                _discovered = new bool[count];
                for (int i = 0; i < count; i++) _lastHolders[i] = -1;
            }
            var holders = field.StrategicHolders;
            foreach (var p in strategic.Points)
            {
                if (!_discovered[p.Index]) _discovered[p.Index] = StrategicPoints.IsDiscovered(vision, p);
                if (!_discovered[p.Index]) continue;
                // 지금 보이면 주둔 팀을 새로 기억하고, 안 보이면 마지막으로 본 주둔 팀을 보여 준다
                if (vision.IsVisible(p.Position) && p.Index < holders.Length) _lastHolders[p.Index] = holders[p.Index];
                var color = TeamColor(_lastHolders[p.Index]);
                float ground = _terrain.HeightAt(p.Position);
                var inst = new InstanceData
                {
                    PosYaw = new float4(p.Position.x, ground, p.Position.y, 0.6f),
                    Color = new float4(color.r, color.g, color.b, 1f),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                if (p.Kind == StrategicKind.HighGround) Put(ref _bufTri, ref tri, inst);
                else Put(ref _bufDiamond, ref diamond, inst);
                DashedCircle(p.Position, StrategicPoints.HoldRadius, color * 0.85f, ref dash);
            }
        }

        // ── 적 마지막 목격 ─────────────────────────────────────

        private void DrawSightings(Battlefield field, VisionMap vision, ref int dash)
        {
            float now = _game.Session.GameTime;
            _sightings ??= new EnemySightings(field, vision);
            float dt = math.max(0f, now - _lastGameTime);
            _lastGameTime = now;
            if (dt > 0f) _sightings.Update(dt);
            foreach (var s in _sightings.All)
            {
                if (!_sightings.IsStale(s)) continue;   // 지금 보이는 적은 유닛이 그대로 보인다
                float fade = math.saturate(_sightings.AgeOf(s) / EnemySightings.MaxAge);
                var color = Color.Lerp(TeamColor(s.Team), Stale.linear, 0.25f + 0.6f * fade);
                DashedCircle(s.Position, SightingRadius(s.Count), color, ref dash);
            }
        }

        private static float SightingRadius(int count) => SightingBaseRadius + math.sqrt(math.max(count, 1)) * 0.6f;

        // ── 산성: 성문 빗장·점령 진행 ───────────────────────────

        private readonly List<Entity> _forts = new();
        private int _fortScan;

        private void DrawFortresses(Battlefield field, VisionMap vision, byte me, ref int dash, ref int gate)
        {
            var em = field.EntityManager;
            if (_fortScan-- <= 0)
            {
                _fortScan = MarkScanFrames;
                _forts.Clear();
                foreach (var b0 in field.AllBuildingEntities())
                    if (EconomyRules.IsFort(em.GetComponentData<Building>(b0).Kind)) _forts.Add(b0);   // 산성·평야 성채
            }
            foreach (var e in _forts)
            {
                if (!em.Exists(e) || !em.HasComponent<Building>(e)) continue;
                var b = em.GetComponentData<Building>(e);
                if (!EconomyRules.IsFort(b.Kind) || !b.Complete) continue;
                float2 center = em.GetComponentData<Position>(e).Value;
                if (!vision.IsVisible(center)) continue;   // 성문·점령은 지금 보일 때만 (상태가 바뀌므로)
                byte team = em.GetComponentData<Team>(e).Value;
                float r = b.Radius;   // 지금 목책 반경 (산성 10/14/18m, 평야 성채 14/18/22m — 증설하면 바뀜)
                if (!field.GateOpen(e))
                {
                    var tc = TeamColor(team);
                    for (int g = 0; g < 4; g++)
                    {
                        float yaw = math.radians(90f * g);
                        float2 at = center + Rotate(new float2(0f, -r), yaw);
                        Put(ref _bufGate, ref gate, new InstanceData
                        {
                            PosYaw = new float4(at.x, _terrain.HeightAt(at), at.y, yaw),
                            Color = new float4(tc.r, tc.g, tc.b, 1f),
                            Anim = new float4(0f, 1f, 0f, 0f),
                        });
                    }
                }
                float progress = field.CaptureProgress(e);
                if (progress > 0f) DashedArc(center, r + 2f, progress, CaptureColor.linear, ref dash);
            }
        }

        // ── 내 유닛: 은신·굶주림 ───────────────────────────────

        /// <summary>표시할 내 유닛(숨음·굶주림)을 다시 찾는 간격 (프레임). 그 사이에는 찾아 둔 유닛의 위치만 읽는다 (8,000기 전체를 매 프레임 훑지 않음).</summary>
        private const int MarkScanFrames = 15;
        private readonly List<(Entity Entity, bool Hidden, bool Hungry, byte Stage)> _marked = new();
        private int _markScan;

        private void DrawOwnUnitMarks(Battlefield field, byte me, ref int leaf, ref int starve)
        {
            var em = field.EntityManager;
            if (!_queryReady)
            {
                _unitQuery = em.CreateEntityQuery(ComponentType.ReadOnly<UnitCore>(), ComponentType.ReadOnly<Team>(),
                    ComponentType.ReadOnly<UnitStealth>(), ComponentType.ReadOnly<UnitStrategy>());
                _queryReady = true;
            }
            if (_markScan-- <= 0)
            {
                _markScan = MarkScanFrames;
                _marked.Clear();
                using var entities = _unitQuery.ToEntityArray(Allocator.Temp);
                using var teams = _unitQuery.ToComponentDataArray<Team>(Allocator.Temp);
                using var stealth = _unitQuery.ToComponentDataArray<UnitStealth>(Allocator.Temp);
                using var strategy = _unitQuery.ToComponentDataArray<UnitStrategy>(Allocator.Temp);
                for (int i = 0; i < entities.Length; i++)
                {
                    if (teams[i].Value != me) continue;
                    bool hidden = stealth[i].Concealed, hungry = strategy[i].Starving;
                    if (hidden || hungry) _marked.Add((entities[i], hidden, hungry, strategy[i].StarvationStage));
                }
            }
            float alpha = _game.TickAlpha;
            var sc = StealthColor.linear;
            var hc2 = StarvingColor.linear;
            var hc1 = Starving1Color.linear;
            foreach (var (e, hidden, hungry, stage) in _marked)
            {
                if (!em.Exists(e) || !em.HasComponent<UnitCore>(e)) continue;   // 그사이 죽음
                float2 p = math.lerp(em.GetComponentData<TickStart>(e).Value, em.GetComponentData<Position>(e).Value, alpha);
                bool mounted = em.GetComponentData<UnitCore>(e).Stats.Mounted;
                float y = _terrain.HeightAt(p) + (mounted ? MountedMarkHeight : MarkHeight);
                if (hidden)
                    Put(ref _bufLeaf, ref leaf, new InstanceData { PosYaw = new float4(p.x, y + (hungry ? 0.45f : 0f), p.y, 0f), Color = new float4(sc.r, sc.g, sc.b, 1f), Anim = new float4(0f, 1f, 0f, 0f) });
                if (hungry)
                    { var hc = stage >= 2 ? hc2 : hc1; Put(ref _bufStarve, ref starve, new InstanceData { PosYaw = new float4(p.x, y, p.y, 0f), Color = new float4(hc.r, hc.g, hc.b, stage >= 2 ? 1.2f : 1f), Anim = new float4(0f, 1f, 0f, 0f) }); }
            }
        }

        // ── 글자: 요충지 이름(마우스 올림)·적 목격 ─────────────────

        /// <summary>요충지 깃발에 마우스를 올려 이름을 띄우는 중 (땅의 칸 정보와 겹치지 않게 <see cref="GameHud"/> 가 읽는다).</summary>
        public bool ShowsPointName { get; private set; }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            ShowsPointName = false;
            var field = _game != null ? _game.Battlefield : null;
            var cam = Camera.main;
            if (field == null || cam == null) return;
            _label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            float s1 = AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight);   // HUD 와 같은 배율 (큰 화면에서 글자가 작아지지 않게)
            _label.fontSize = Mathf.RoundToInt(15f * s1);

            if (_sightings != null)
                foreach (var s in _sightings.All)
                {
                    if (!_sightings.IsStale(s)) continue;
                    if (!ToGui(cam, s.Position, 0.5f, out var at)) continue;
                    Floating(new Rect(at.x - 90f * s1, at.y - 12f * s1, 180f * s1, 24f * s1), Lang.F($"적 {s.Count} · {_sightings.AgeOf(s):0}초 전"));
                }

            var strategic = field.Strategic;
            if (strategic == null) return;
            var mouse = Event.current.mousePosition;
            foreach (var p in strategic.Points)
            {
                if (p.Index >= _discovered.Length || !_discovered[p.Index]) continue;
                if (!ToGui(cam, p.Position, 4.5f, out var at) || Vector2.Distance(at, mouse) > HoverPixels * Mathf.Max(1f, s1)) continue;
                ShowsPointName = true;
                int holder = _lastHolders[p.Index];
                string who = holder < 0 ? Lang.T("주둔 없음") : holder == _game.PlayerTeam ? Lang.T("우리 주둔") : Lang.F($"적 {holder + 1}팀 주둔");
                Floating(new Rect(at.x - 150f * s1, at.y - 58f * s1, 300f * s1, 50f * s1), $"{p.Label} · {who}\n{p.BonusLabel}");
            }
        }

        private void Floating(Rect r, string text)
        {
            HudArt.FloatingLabel(r, text, _label);
        }

        private bool ToGui(Camera cam, float2 p, float lift, out Vector2 gui)
        {
            var sp = cam.WorldToScreenPoint(new Vector3(p.x, _terrain.HeightAt(p) + lift, p.y));
            gui = new Vector2(sp.x, GameHud.ScreenHeight - sp.y);
            return sp.z > 0 && sp.x >= -50 && sp.x <= GameHud.ScreenWidth + 50 && sp.y >= -50 && sp.y <= GameHud.ScreenHeight + 50;
        }

        // ── 점선 ───────────────────────────────────────────────

        private void DashedCircle(float2 center, float radius, Color color, ref int n) => DashedArc(center, radius, 1f, color, ref n);

        /// <summary>색은 선형. 원(또는 앞쪽부터 fraction 만큼의 호)을 짧은 토막으로 그린다. 토막마다 그 자리 땅 높이에 놓아 산에서도 묻히지 않는다.</summary>
        private void DashedArc(float2 center, float radius, float fraction, Color linear, ref int n)
        {
            var c = linear;
            int dashes = math.max(8, (int)(2f * math.PI * radius / (DashLength + DashGap)));
            int shown = (int)math.ceil(dashes * math.saturate(fraction));
            for (int i = 0; i < shown; i++)
            {
                float a = 2f * math.PI * i / dashes;
                float2 at = center + new float2(math.sin(a), -math.cos(a)) * radius;   // 앞쪽(-z)에서 시작해 시계 방향
                Put(ref _bufDash, ref n, new InstanceData
                {
                    PosYaw = new float4(at.x, _terrain.HeightAt(at) + LiftAboveGround, at.y, -a),
                    Color = new float4(c.r, c.g, c.b, 1f),
                    Anim = new float4(0f, 1f, 0f, 0f),
                });
            }
        }

        // ── 미니맵 ─────────────────────────────────────────────

        /// <summary>
        /// 미니맵 그림에 같은 정보를 찍는다 (<see cref="GameHud"/> 가 0.2초마다 유닛 점 다음에 부름):
        /// 본 요충지 = 주둔 팀 색 ▲(고지)·◆(협로·협곡), 지금 안 보이는 적 목격 = 팀 색 고리 (오래될수록 회색).
        /// </summary>
        public void DrawMinimap(Color32[] pixels, int size, TerrainMap map)
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null) return;
            if (_sightings != null)
                foreach (var s in _sightings.All)
                {
                    if (!_sightings.IsStale(s)) continue;
                    float fade = math.saturate(_sightings.AgeOf(s) / EnemySightings.MaxAge);
                    Color32 c = Color.Lerp(UnitRenderer.TeamColors[math.min(s.Team, UnitRenderer.TeamColors.Length - 1)], Stale, 0.2f + 0.6f * fade);
                    int r = math.max(2, (int)math.round(SightingRadius(s.Count) / (2f * map.HalfWidth) * size));
                    MinimapRing(pixels, size, MinimapImage.PixelOf(map, size, s.Position), r, c);
                }
            var strategic = field.Strategic;
            if (strategic == null) return;
            foreach (var p in strategic.Points)
            {
                if (p.Index >= _discovered.Length || !_discovered[p.Index]) continue;
                int h = _lastHolders[p.Index];
                Color32 c = h >= 0 && h < UnitRenderer.TeamColors.Length ? UnitRenderer.TeamColors[h] : Neutral;
                MinimapMark(pixels, size, MinimapImage.PixelOf(map, size, p.Position), p.Kind == StrategicKind.HighGround, c);
            }
        }

        private static void Pixel(Color32[] pixels, int size, int x, int y, Color32 c)
        {
            if (x >= 0 && y >= 0 && x < size && y < size) pixels[y * size + x] = c;
        }

        /// <summary>테두리가 검은 ▲(고지) 또는 ◆(협로·협곡), 높이 9픽셀 (그림은 아래가 y=0 = 남쪽).</summary>
        private static void MinimapMark(Color32[] pixels, int size, int2 p, bool triangle, Color32 c)
        {
            var edge = new Color32(0, 0, 0, 255);
            int u = MinimapImage.Unit(size);
            Shape(3 * u + 1, edge);   // 검은 테두리 (한 픽셀 큰 모양)를 먼저
            Shape(3 * u, c);

            void Shape(int r, Color32 color)
            {
                for (int y = -r; y <= r; y++)
                {
                    int half = triangle ? (r - y) / 2 : r - math.abs(y);   // ▲: 아래가 넓고 위가 뾰족, ◆: 가운데가 넓음
                    for (int x = -half; x <= half; x++) Pixel(pixels, size, p.x + x, p.y + y, color);
                }
            }
        }

        /// <summary>반지름 r 픽셀 고리 (한 픽셀 두께).</summary>
        private static void MinimapRing(Color32[] pixels, int size, int2 p, int r, Color32 c)
        {
            int steps = math.max(12, r * 7);
            for (int i = 0; i < steps; i++)
            {
                float a = 2f * math.PI * i / steps;
                Pixel(pixels, size, p.x + (int)math.round(math.cos(a) * r), p.y + (int)math.round(math.sin(a) * r), c);
            }
        }

        // ── 도움 ───────────────────────────────────────────────

        private static void Put(ref NativeArray<InstanceData> buf, ref int n, InstanceData d)
        {
            if (n >= buf.Length)
            {
                var bigger = new NativeArray<InstanceData>(buf.Length * 2, Allocator.Persistent);
                NativeArray<InstanceData>.Copy(buf, bigger, buf.Length);
                buf.Dispose();
                buf = bigger;
            }
            buf[n++] = d;
        }

        /// <summary>팀 색 (선형, 셰이더가 1.3 배로 밝히므로 조금 낮춤). -1 = 주둔 없음(흰색).</summary>
        private static Color TeamColor(int team)
        {
            var c = team >= 0 && team < UnitRenderer.TeamColors.Length ? UnitRenderer.TeamColors[team] : Neutral;
            return c.linear;
        }

        /// <summary>셰이더와 같은 회전 (yaw 라디안, 로컬 +Z → (sin, cos)).</summary>
        private static float2 Rotate(float2 v, float yaw)
        {
            float s = math.sin(yaw), c = math.cos(yaw);
            return new float2(v.x * c + v.y * s, -v.x * s + v.y * c);
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            _dashes?.Dispose(); _triFlags?.Dispose(); _diamondFlags?.Dispose();
            _gateBars?.Dispose(); _leaves?.Dispose(); _starving?.Dispose();
            foreach (var b in new[] { _bufDash, _bufTri, _bufDiamond, _bufGate, _bufLeaf, _bufStarve })
                if (b.IsCreated) b.Dispose();
        }

        // ── 메시 ───────────────────────────────────────────────

        /// <summary>점선 토막: 원의 접선(로컬 X) 방향으로 눕힌 얇은 판, 길이 <see cref="DashLength"/>m.</summary>
        private static Mesh BuildDash()
        {
            var k = new MeshKit { TeamTint = true };
            float h = DashLength * 0.5f, w = 0.18f;
            k.Quad(new Vector3(-h, 0, -w), new Vector3(h, 0, -w), new Vector3(h, 0, w), new Vector3(-h, 0, w), Color.white);
            return k.ToMesh("OverlayDash");
        }

        /// <summary>요충지 깃발: 갈색 깃대 4.5m + 팀 색 깃발 (삼각형 = 고지, 마름모 = 협로·협곡).</summary>
        private static Mesh BuildFlag(bool diamond)
        {
            var k = new MeshKit();
            var pole = new Color(0.35f, 0.25f, 0.15f);
            k.Bar(Vector3.zero, Vector3.up * 4.5f, 0.14f, pole);
            k.TeamTint = true;
            if (diamond)
            {
                Vector3 top = new(0, 4.4f, 0), right = new(0.9f, 3.6f, 0), bottom = new(0, 2.8f, 0), far = new(1.8f, 3.6f, 0);
                k.Quad(top, far, bottom, Vector3.Lerp(top, bottom, 0.5f), Color.white);
                k.Tri(top, right, far, Color.white);
            }
            else k.Tri(new Vector3(0, 4.4f, 0), new Vector3(2.0f, 3.75f, 0), new Vector3(0, 3.1f, 0), Color.white);
            return k.ToMesh(diamond ? "PassFlag" : "HighGroundFlag");
        }

        /// <summary>닫힌 성문 빗장: 성문 폭(4.8m)을 가로지르는 굵은 가로대 두 줄, 팀 색.</summary>
        private static Mesh BuildGateBar()
        {
            var k = new MeshKit { TeamTint = true };
            k.Bar(new Vector3(-2.3f, 0.9f, 0), new Vector3(2.3f, 0.9f, 0), 0.35f, Color.white);
            k.Bar(new Vector3(-2.3f, 2.1f, 0), new Vector3(2.3f, 2.1f, 0), 0.35f, Color.white);
            return k.ToMesh("GateBar");
        }

        /// <summary>머리 위 작은 마름모 (은신 표시, 잎 모양).</summary>
        private static Mesh BuildDiamondMark()
        {
            var k = new MeshKit { TeamTint = true };
            Vector3 t = new(0, 0.3f, 0), b = new(0, -0.3f, 0), l = new(-0.2f, 0, 0), r = new(0.2f, 0, 0), f = new(0, 0, -0.2f), bk = new(0, 0, 0.2f);
            k.Tri(t, l, f, Color.white); k.Tri(t, f, r, Color.white); k.Tri(t, r, bk, Color.white); k.Tri(t, bk, l, Color.white);
            k.Tri(b, f, l, Color.white); k.Tri(b, r, f, Color.white); k.Tri(b, bk, r, Color.white); k.Tri(b, l, bk, Color.white);
            return k.ToMesh("StealthMark");
        }

        /// <summary>머리 위 작은 역삼각뿔 (굶주림 표시).</summary>
        private static Mesh BuildDownTriangle()
        {
            var k = new MeshKit { TeamTint = true };
            Vector3 tip = new(0, -0.25f, 0), a = new(-0.22f, 0.15f, -0.13f), b = new(0.22f, 0.15f, -0.13f), c = new(0, 0.15f, 0.25f);
            k.Tri(tip, a, b, Color.white); k.Tri(tip, b, c, Color.white); k.Tri(tip, c, a, Color.white); k.Tri(a, c, b, Color.white);
            return k.ToMesh("StarvingMark");
        }
    }
}
