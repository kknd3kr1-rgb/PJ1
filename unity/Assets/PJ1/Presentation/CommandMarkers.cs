using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>명령 표시 종류 (고리 색).</summary>
    public enum CommandMarkKind : byte { Move, AttackMove, Patrol }

    /// <summary>
    /// 명령이 보이게 (docs/graphics-plan.md 6단계): 오른쪽 클릭한 땅에 퍼지는 고리(이동 초록·공격 이동 빨강·순찰 노랑, 1초)와
    /// 명령 직후 1.5초 동안 고른 유닛의 도착 자리(<see cref="UnitOrder"/>.Slot)에 역할 색 점(근접 흰색·궁병 초록·기병 금색 — 진형 아이콘·부대 카드와 같은 색).
    /// 시뮬레이션은 읽기만 한다. 고리·점 모두 인스턴싱 한 번씩. 명령을 내리는 곳(SelectionController·GameHud)은 <see cref="Notify"/> 한 줄만 부른다.
    /// 짓기 자리 칸 (사용자 요청 2026-12-18 "못 짓는 부분은 빨간색"): 짓기 자리를 고르는 동안 마우스 아래 건물이 덮을 칸마다 땅에 네모 틀 —
    /// 지을 수 있는 칸은 초록 틀, 못 짓는 칸(풀밭·흙바닥이 아님·탐색 안 함·다른 건물과 겹침)은 빨간 틀 + 빨간 속 (<see cref="Battlefield.SiteCells"/>).
    /// </summary>
    public sealed class CommandMarkers : MonoBehaviour
    {
        public const float RingSeconds = 1f, DotSeconds = 1.5f;
        const int MaxRings = 8;
        const float DotRadius = 0.22f;

        static readonly Color MoveColor = new(0.35f, 1f, 0.35f), AttackColor = new(1f, 0.3f, 0.22f), PatrolColor = new(1f, 0.85f, 0.2f);
        // 진형 아이콘(FormationIcons)·부대 카드와 같은 역할 색
        static readonly Color MeleeColor = new(0.91f, 0.91f, 0.88f), RangedColor = new(0.62f, 0.85f, 0.54f), CavalryColor = new(0.91f, 0.78f, 0.38f), SupportColor = new(0.7f, 0.7f, 0.66f);

        /// <summary>지금 화면의 명령 표시 (게임마다 하나).</summary>
        public static CommandMarkers Current { get; private set; }

        /// <summary>명령을 내린 곳에서 부른다: target 에 고리, units 의 도착 자리에 점. 화면이 없으면(시험 등) 아무것도 안 한다.</summary>
        public static void Notify(float2 target, CommandMarkKind kind, IEnumerable<Entity> units)
        {
            GameSound.Play(kind == CommandMarkKind.AttackMove ? SoundKind.Attack : SoundKind.Move, 0.7f);
            if (Current != null) Current.Add(target, kind, units);
        }

        /// <summary>방금 내린 명령이 뛰기로 바뀌었다 (같은 곳 두 번 클릭, 12장): 그 고리를 두 겹으로 처음부터 다시 퍼뜨린다.</summary>
        public static void NotifySprint()
        {
            if (Current != null) Current.MarkSprint();
        }

        /// <summary>시계 (초). 에디터 미리보기는 시뮬레이션 시간을 넣는다. 없으면 Time.time.</summary>
        public System.Func<float> Clock { get; set; }
        float Now => Clock?.Invoke() ?? Time.time;

        /// <summary>마지막 명령 표시 (시험용): 종류·지점, 점 수(도착 자리를 받은 유닛 수).</summary>
        public CommandMarkKind LastKind => _markCount > 0 ? _marks[_markCount - 1].Kind : default;
        public float2 LastTarget => _markCount > 0 ? _marks[_markCount - 1].At : default;
        /// <summary>마지막 명령 표시가 뛰기(두 겹 고리)인지 (시험용).</summary>
        public bool LastSprint => _markCount > 0 && _marks[_markCount - 1].Sprint;
        public int PendingDots => _dotTotal;

        /// <summary>지난 프레임에 그린 고리·점 수, 점 올리기·그리기에 쓴 시간(ms) (측정용).</summary>
        public int RingCount { get; private set; }
        public int DotCount { get; private set; }
        public double LastDotMs { get; private set; }

        /// <summary>짓기 자리 칸 색: 지을 수 있음 초록, 못 지음 빨강.</summary>
        public static readonly Color SiteOkColor = new(0.35f, 0.95f, 0.4f), SiteBadColor = new(1f, 0.16f, 0.1f);

        /// <summary>지난번 그린 짓기 자리 칸 수와 그중 못 짓는 칸 수 (시험용).</summary>
        public int SiteCellCount => _siteCells.Count;
        public int SiteBadCount { get; private set; }

        PlayGame _game;
        TerrainRenderer _terrain;
        InstanceBatch _siteFrames, _siteFills;
        NativeArray<InstanceData> _siteFrameData, _siteFillData;
        readonly List<(int2 Cell, bool Ok)> _siteCells = new();
        InstanceBatch _rings, _dots, _route;
        NativeArray<InstanceData> _routeData;
        Mesh _dotMesh;
        Material _dotMaterial;
        MaterialPropertyBlock _measureProps;
        NativeArray<InstanceData> _ringData, _dotData, _dotShow;
        readonly (float2 At, CommandMarkKind Kind, float Start, bool Sprint)[] _marks = new (float2, CommandMarkKind, float, bool)[MaxRings];
        int _markCount;
        int _dotTotal;
        float _dotStart = float.NegativeInfinity;
        float2 _dotMin, _dotMax;

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            _game = game;
            _terrain = terrain;
            var ringMat = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Command Rings" };
            ringMat.SetFloat("_WalkFreq", 0f);
            var dotMat = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Command Dots" };
            dotMat.SetFloat("_WalkFreq", 0f);
            _rings = new InstanceBatch(BuildRingMesh(), ringMat);
            _dotMesh = BuildDotMesh();
            _dotMaterial = dotMat;
            _dots = new InstanceBatch(_dotMesh, dotMat);
            _route = new InstanceBatch(_dotMesh, dotMat);
            _queueDots = new InstanceBatch(_dotMesh, dotMat);
            _queueData = new NativeArray<InstanceData>(MaxQueueDots, Allocator.Persistent);
            _routeData = new NativeArray<InstanceData>(MaxRouteDots, Allocator.Persistent);
            _ringData = new NativeArray<InstanceData>(MaxRings * 2, Allocator.Persistent);
            float cs = game != null && game.Battlefield != null ? game.Battlefield.Terrain.CellSize : 2f;
            _siteFrames = new InstanceBatch(BuildSiteFrameMesh(cs), ringMat);
            var fillMat = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Build Site Fill", renderQueue = 3100 };
            fillMat.SetFloat("_WalkFreq", 0f);
            fillMat.SetFloat("_ZTest", (float)CompareFunction.Always);   // 못 짓는 칸은 건물·나무에 가려도 보이게
            _siteFills = new InstanceBatch(BuildSiteFillMesh(cs), fillMat);
            _siteFrameData = new NativeArray<InstanceData>(512, Allocator.Persistent);
            _siteFillData = new NativeArray<InstanceData>(512, Allocator.Persistent);
            Current = this;
        }

        /// <summary>표시 하나 더하기: 고리는 최근 8개까지, 점은 마지막 명령 것만 (새 명령이 바꾼다).</summary>
        public void Add(float2 target, CommandMarkKind kind, IEnumerable<Entity> units)
        {
            float now = Now;
            if (_markCount == MaxRings) { System.Array.Copy(_marks, 1, _marks, 0, MaxRings - 1); _markCount--; }
            _marks[_markCount++] = (target, kind, now, false);

            var field = _game != null ? _game.Battlefield : null;
            if (field == null || units == null) return;
            var em = field.EntityManager;
            int n = 0;
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (var e in units)
            {
                if (!em.Exists(e) || !em.HasComponent<UnitOrder>(e) || !em.HasComponent<UnitCore>(e)) continue;
                var order = em.GetComponentData<UnitOrder>(e);
                if (order.Kind == OrderKind.None || order.Joining || order.Sally || order.Returning) continue;   // 명령을 받지 않은 유닛 (서 있거나, 부대로 가거나, 성·제자리로 돌아가는 중)
                var core = em.GetComponentData<UnitCore>(e);
                Color role = Formation.RoleOf(core.Stats, core.TypeId) switch
                {
                    FormationRole.Ranged => RangedColor,
                    FormationRole.Cavalry => CavalryColor,
                    FormationRole.Support => SupportColor,
                    _ => MeleeColor,
                };
                var color = role.linear;
                if (!_dotData.IsCreated || _dotData.Length <= n)
                {
                    var bigger = new NativeArray<InstanceData>(math.ceilpow2(math.max(n + 1, 256)), Allocator.Persistent);
                    if (_dotData.IsCreated) { NativeArray<InstanceData>.Copy(_dotData, bigger, n); _dotData.Dispose(); _dotShow.Dispose(); }
                    _dotData = bigger;
                    _dotShow = new NativeArray<InstanceData>(bigger.Length, Allocator.Persistent);
                }
                var slot = order.Slot;
                _dotData[n++] = new InstanceData
                {
                    PosYaw = new float4(slot.x, HeightAt(slot) + 0.07f, slot.y, 0f),
                    Color = new float4(color.r, color.g, color.b, DotRadius),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                min = math.min(min, slot); max = math.max(max, slot);
            }
            _dotTotal = n;
            _dotStart = now;
            _dotMin = min; _dotMax = max;
        }

        /// <summary>마지막 고리를 뛰기 표시로 바꾼다. 방금 것이 아니면(적을 눌러 고리가 없던 명령) 그대로 둔다. 바꿨으면 true.</summary>
        public bool MarkSprint()
        {
            float now = Now;
            if (_markCount == 0 || now - _marks[_markCount - 1].Start > SprintMarkSeconds) return false;
            _marks[_markCount - 1].Start = now;
            _marks[_markCount - 1].Sprint = true;
            _dotStart = now;   // 도착 자리는 같으니 점도 그대로 다시 보인다
            return true;
        }

        /// <summary>두 번째 클릭 때 앞 고리로 치는 시간 (두 번 클릭 0.35초보다 조금 길게).</summary>
        const float SprintMarkSeconds = 0.5f;

        /// <summary>
        /// 고리 반지름 (m, 줌 배율 전). t 는 0~1. Inner 가 0 이면 안쪽 고리 없음: 보통 명령은 앞 0.25 만, 뛰기는 끝까지 바깥 고리의 0.6배로 함께 퍼진다.
        /// </summary>
        public static (float Outer, float Inner) RingRadii(float t, bool sprint)
        {
            float outer = math.lerp(0.4f, 2f, 1f - (1f - t) * (1f - t));
            return (outer, sprint ? outer * 0.6f : t < 0.25f ? math.lerp(0.25f, 0.9f, t / 0.25f) : 0f);
        }

        float HeightAt(float2 p) => _terrain != null ? _terrain.HeightAt(p) : 0f;

        /// <summary>
        /// 줌 배율: 줌인(직교 크기 24 이하)은 1, 기본 화면(60)은 2.5 → 멀리서도 고리·점이 보이게 화면 크기를 비슷하게 지킨다.
        /// 점은 유닛 간격(1.1m)을 넘지 않게 반지름 0.42m 까지만.
        /// </summary>
        float ZoomScale()
        {
            var cam = _game != null && _game.Selection != null ? _game.Selection.Camera : null;
            if (cam == null) cam = Camera.main;
            return cam != null && cam.orthographic ? math.max(1f, cam.orthographicSize / 24f) : 1f;
        }

        void LateUpdate()
        {
            if (_rings == null) return;
            float now = Now, zoom = ZoomScale();
            DrawRings(now, zoom);
            DrawDots(now, zoom);
            DrawSupplyRoutes(zoom);
            DrawQueues(zoom);
            var hud = GameHud.Instance;
            if (hud != null && hud.PlacingKind is BuildingKind kind && hud.PlacingGround is { } ground) ShowBuildSite(kind, ground);
            else _siteCells.Clear();
        }

        // ── 명령 예약·집결 지점 (13-20) ──

        const int MaxQueueDots = 1024;
        const float QueueDotEvery = 2.5f;
        InstanceBatch _queueDots;
        NativeArray<InstanceData> _queueData;

        /// <summary>지난 프레임에 그린 예약 깃발(단계·집결 지점) 수와 점선·깃발 점 수 (시험용).</summary>
        public int QueueFlagCount { get; private set; }
        public int QueueDotCount { get; private set; }

        static Color StepColor(QueuedOrderKind kind) => kind switch
        {
            QueuedOrderKind.Move => MoveColor,
            QueuedOrderKind.Patrol => PatrolColor,
            _ => AttackColor,
        };

        void DrawQueues(float zoom)
        {
            QueueFlagCount = QueueDotCount = 0;
            if (_game == null || _game.Battlefield == null) return;
            var hud = GameHud.Instance;
            ShowQueues(_game.Selection != null ? _game.Selection.Selected : null, hud != null ? hud.SelectedBuilding : Entity.Null, zoom);
        }

        /// <summary>
        /// 고른 무리의 예약 차례를 무리 중심에서 단계마다 점선으로 잇고 단계 자리에 큰 점(깃발)을 둔다 (이동 초록·공격 빨강·순찰 노랑).
        /// 고른 병영·마구간의 집결 지점은 건물에서 초록 점선과 깃발로. 미리보기·시험은 직접 부른다.
        /// </summary>
        public void ShowQueues(IReadOnlyList<Entity> selected, Entity building, float zoom)
        {
            var field = _game.Battlefield;
            int n = 0, flags = 0;
            float2 lo = float.MaxValue, hi = float.MinValue;
            void Dot(float2 p, Color color, float radius)
            {
                if (n >= MaxQueueDots) return;
                var c = color.linear;
                _queueData[n++] = new InstanceData
                {
                    PosYaw = new float4(p.x, HeightAt(p) + 0.12f, p.y, 0f), Color = new float4(c.r, c.g, c.b, radius), Anim = new float4(0f, 1f, 0f, 0f),
                };
                lo = math.min(lo, p); hi = math.max(hi, p);
            }
            void Line(float2 a, float2 b, Color color)
            {
                int steps = math.max(1, (int)(math.distance(a, b) / (QueueDotEvery * zoom)));
                for (int k = 1; k < steps; k++) Dot(math.lerp(a, b, k / (float)steps), color, 0.16f * zoom);
            }
            void Flag(float2 p, Color color) { Dot(p, color, 0.5f * zoom); flags++; }

            if (selected != null && selected.Count > 0)
                foreach (var q in field.QueuesOf(selected))
                {
                    var from = float2.zero;
                    int alive = 0;
                    foreach (var u in q.Units)
                        if (field.IsAlive(u)) { from += field.PositionOf(u); alive++; }
                    if (alive == 0) continue;
                    from /= alive;
                    for (int i = math.max(0, q.Index); i < q.Steps.Count; i++)
                    {
                        var s = q.Steps[i];
                        bool live = s.Kind == QueuedOrderKind.Attack && (field.IsAlive(s.Target) || field.IsBuilding(s.Target));
                        float2 at = live ? field.PositionOf(s.Target) : s.At;
                        if (s.Kind == QueuedOrderKind.Attack && !live) continue;   // 이미 쓰러진 대상은 건너뛴다
                        var color = StepColor(s.Kind);
                        Line(from, at, color);
                        Flag(at, color);
                        from = at;
                    }
                }
            if (building != Entity.Null && field.IsBuilding(building) && field.RallyPointOf(building) is float2 rally)
            {
                Line(field.PositionOf(building), rally, MoveColor);
                Flag(rally, MoveColor);
            }
            QueueFlagCount = flags;
            QueueDotCount = n;
            if (n == 0) return;
            _queueDots.Upload(_queueData, n);
            var center = (lo + hi) * 0.5f;
            _queueDots.Draw(new Bounds(new Vector3(center.x, 0, center.y), new Vector3(hi.x - lo.x + 6f, 400f, hi.y - lo.y + 6f)));
        }

        /// <summary>보급 경로 점의 간격 (m)과 한 번에 그리는 최대 수.</summary>
        const float RouteDotEvery = 4f;
        const int MaxRouteDots = 2048;
        static readonly Color RouteColor = new(1f, 0.78f, 0.25f), WaypointColor = new(0.4f, 0.85f, 1f);

        /// <summary>지난 프레임에 그린 보급 경로 점 수 (시험용).</summary>
        public int RouteDotCount { get; private set; }

        void DrawSupplyRoutes(float zoom)
        {
            RouteDotCount = 0;
            var hud = GameHud.Instance;
            if (hud != null && _game != null && _game.Battlefield != null) ShowSupplyRoutes(hud.SelectedSquads, zoom);
        }

        /// <summary>고른 부대의 보급 경로를 금색 점선으로, 플레이어가 찍은 경유지를 큰 하늘색 점으로 그린다 (13-18).</summary>
        public void ShowSupplyRoutes(IReadOnlyList<Squad> squads, float zoom)
        {
            var field = _game.Battlefield;
            int n = 0;
            float2 lo = float.MaxValue, hi = float.MinValue;
            void Dot(float2 p, Color color, float radius)
            {
                if (n >= MaxRouteDots) return;
                var c = color.linear;
                _routeData[n++] = new InstanceData
                {
                    PosYaw = new float4(p.x, HeightAt(p) + 0.1f, p.y, 0f), Color = new float4(c.r, c.g, c.b, radius), Anim = new float4(0f, 1f, 0f, 0f),
                };
                lo = math.min(lo, p); hi = math.max(hi, p);
            }
            foreach (var s in squads)
            {
                if (field.SupplyRouteOf(_game.PlayerTeam, s.Index) is { } route)
                    for (int i = 0; i + 1 < route.Path.Count; i++)
                    {
                        float2 a = route.Path[i], b = route.Path[i + 1];
                        int steps = math.max(1, (int)(math.distance(a, b) / RouteDotEvery));
                        for (int k = 0; k < steps; k++) Dot(math.lerp(a, b, k / (float)steps), RouteColor, 0.3f * zoom);
                    }
                foreach (var p in s.SupplyWaypoints) Dot(p, WaypointColor, 0.6f * zoom);
            }
            RouteDotCount = n;
            if (n == 0) return;
            _route.Upload(_routeData, n);
            var center = (lo + hi) * 0.5f;
            _route.Draw(new Bounds(new Vector3(center.x, 0, center.y), new Vector3(hi.x - lo.x + 6f, 400f, hi.y - lo.y + 6f)));
        }

        /// <summary>이 자리에 이 건물을 놓을 때의 칸을 다시 세고 그린다 (미리보기·시험은 직접 부른다).</summary>
        public void ShowBuildSite(BuildingKind kind, float2 position)
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null) return;
            field.SiteCells(_game.PlayerTeam, kind, position, _siteCells);
            SiteBadCount = 0;
            if (_siteCells.Count == 0) return;
            if (_siteCells.Count > _siteFrameData.Length)
            {
                _siteFrameData.Dispose(); _siteFillData.Dispose();
                _siteFrameData = new NativeArray<InstanceData>(math.ceilpow2(_siteCells.Count), Allocator.Persistent);
                _siteFillData = new NativeArray<InstanceData>(_siteFrameData.Length, Allocator.Persistent);
            }
            var map = field.Terrain;
            var ok = SiteOkColor.linear;
            var bad = SiteBadColor.linear;
            float2 lo = float.MaxValue, hi = float.MinValue;
            int frames = 0;
            foreach (var (cell, good) in _siteCells)
            {
                var p = map.CenterOf(cell.x, cell.y);
                float y = (_terrain != null ? _terrain.HeightAt(p) : _game.HeightAt != null ? _game.HeightAt(p) : 0f) + 0.12f;
                var c = good ? ok : bad;
                var inst = new InstanceData { PosYaw = new float4(p.x, y, p.y, 0f), Color = new float4(c.r, c.g, c.b, 1f), Anim = new float4(0f, 1f, 0f, 0f) };
                _siteFrameData[frames++] = inst;
                if (!good) _siteFillData[SiteBadCount++] = inst;
                lo = math.min(lo, p); hi = math.max(hi, p);
            }
            var center = (lo + hi) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(hi.x - lo.x + 6f, 400f, hi.y - lo.y + 6f));
            _siteFrames.Upload(_siteFrameData, frames);
            _siteFrames.Draw(bounds);
            _siteFills.Upload(_siteFillData, SiteBadCount);
            _siteFills.Draw(bounds);
        }

        /// <summary>고리: 0.4m 에서 2m 로 퍼지며 1초 뒤 사라진다 (앞 0.25초는 안쪽 고리 하나 더). 뛰기는 두 겹이 끝까지 함께 퍼진다.</summary>
        void DrawRings(float now, float zoom)
        {
            int keep = 0, n = 0;
            float2 min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < _markCount; i++)
            {
                var m = _marks[i];
                float t = (now - m.Start) / RingSeconds;
                if (t >= 1f || t < 0f) continue;
                _marks[keep++] = m;
                var c = (m.Kind switch { CommandMarkKind.AttackMove => AttackColor, CommandMarkKind.Patrol => PatrolColor, _ => MoveColor }).linear;
                var (outer, inner) = RingRadii(t, m.Sprint);
                float y = HeightAt(m.At) + 0.08f;
                _ringData[n++] = Ring(m.At, y, outer * zoom, c);
                if (inner > 0f) _ringData[n++] = Ring(m.At, y, inner * zoom, c);
                min = math.min(min, m.At); max = math.max(max, m.At);
            }
            _markCount = keep;
            RingCount = n;
            if (n == 0) return;
            _rings.Upload(_ringData, n);
            var center = (min + max) * 0.5f;
            _rings.Draw(new Bounds(new Vector3(center.x, 0, center.y), new Vector3(max.x - min.x + 6f * zoom, 400f, max.y - min.y + 6f * zoom)));
        }

        static InstanceData Ring(float2 at, float y, float radius, Color c) => new()
        {
            PosYaw = new float4(at.x, y, at.y, 0f),
            Color = new float4(c.r, c.g, c.b, radius),
            Anim = new float4(0f, 1f, 0f, 0f),
        };

        /// <summary>점: 1.5초 동안, 마지막 0.3초에 작아지며 사라진다.</summary>
        void DrawDots(float now, float zoom)
        {
            float t = now - _dotStart;
            if (_dotTotal == 0 || t < 0f || t >= DotSeconds) { DotCount = 0; return; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float scale = math.saturate((DotSeconds - t) / 0.3f) * math.min(DotRadius * zoom, 0.42f);
            for (int i = 0; i < _dotTotal; i++)
            {
                var d = _dotData[i];
                d.Color.w = scale;
                _dotShow[i] = d;
            }
            _dots.Upload(_dotShow, _dotTotal);
            var center = (_dotMin + _dotMax) * 0.5f;
            _dots.Draw(new Bounds(new Vector3(center.x, 0, center.y), new Vector3(_dotMax.x - _dotMin.x + 4f, 400f, _dotMax.y - _dotMin.y + 4f)));
            DotCount = _dotTotal;
            LastDotMs = sw.Elapsed.TotalMilliseconds;
        }

        /// <summary>측정용: 지금 점(마지막으로 그린 크기)을 cb 에 그린다. buffer 는 부르는 쪽이 만들고 지운다 (점 수 이상).</summary>
        public void DrawDotsTo(CommandBuffer cb, GraphicsBuffer buffer)
        {
            if (DotCount == 0) return;
            buffer.SetData(_dotShow, 0, 0, DotCount);
            _measureProps ??= new MaterialPropertyBlock();
            _measureProps.SetBuffer("_Instances", buffer);
            cb.DrawMeshInstancedProcedural(_dotMesh, 0, _dotMaterial, 0, DotCount, _measureProps);
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            _rings?.Dispose();
            _dots?.Dispose();
            _route?.Dispose();
            _queueDots?.Dispose();
            if (_queueData.IsCreated) _queueData.Dispose();
            if (_routeData.IsCreated) _routeData.Dispose();
            if (_ringData.IsCreated) _ringData.Dispose();
            if (_dotData.IsCreated) { _dotData.Dispose(); _dotShow.Dispose(); }
            _siteFrames?.Dispose();
            _siteFills?.Dispose();
            if (_siteFrameData.IsCreated) _siteFrameData.Dispose();
            if (_siteFillData.IsCreated) _siteFillData.Dispose();
        }

        /// <summary>칸 하나 크기의 네모 틀 (바닥에 눕힘, 개체 색으로 물들임).</summary>
        static Mesh BuildSiteFrameMesh(float cs)
        {
            var k = new MeshKit { TeamTint = true };
            float h = cs * 0.46f, t = cs * 0.07f;
            void Bar(float x0, float z0, float x1, float z1) => k.Quad(new Vector3(x0, 0, z0), new Vector3(x0, 0, z1), new Vector3(x1, 0, z1), new Vector3(x1, 0, z0), Color.white);
            Bar(-h, -h, h, -h + t);
            Bar(-h, h - t, h, h);
            Bar(-h, -h + t, -h + t, h - t);
            Bar(h - t, -h + t, h, h - t);
            return k.ToMesh("BuildSiteFrame");
        }

        /// <summary>못 짓는 칸 속을 채우는 조금 작은 네모.</summary>
        static Mesh BuildSiteFillMesh(float cs)
        {
            var k = new MeshKit { TeamTint = true };
            float h = cs * 0.3f;
            k.Quad(new Vector3(-h, 0, -h), new Vector3(-h, 0, h), new Vector3(h, 0, h), new Vector3(h, 0, -h), new Color(0.75f, 0.75f, 0.75f));
            return k.ToMesh("BuildSiteFill");
        }

        /// <summary>반지름 1m 의 고리 (바닥에 눕힘, 양면, 개체 색으로 물들임). 개체 배율 = 반지름.</summary>
        static Mesh BuildRingMesh()
        {
            var k = new MeshKit { TeamTint = true };
            const int segs = 32;
            const float r0 = 0.88f, r1 = 1f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * math.PI * 2f / segs, a1 = (i + 1) * math.PI * 2f / segs;
                var i0 = new Vector3(math.cos(a0) * r0, 0, math.sin(a0) * r0);
                var o0 = new Vector3(math.cos(a0) * r1, 0, math.sin(a0) * r1);
                var i1 = new Vector3(math.cos(a1) * r0, 0, math.sin(a1) * r0);
                var o1 = new Vector3(math.cos(a1) * r1, 0, math.sin(a1) * r1);
                k.Quad(i0, o0, o1, i1, Color.white);
                k.Quad(i0, i1, o1, o0, Color.white);
            }
            return k.ToMesh("CommandRing");
        }

        /// <summary>반지름 1m 의 납작한 원판 (양면). 가장자리는 어둡게 → 풀밭·흙 위에서도 테두리가 보인다. 개체 배율 = 반지름.</summary>
        static Mesh BuildDotMesh()
        {
            var k = new MeshKit { TeamTint = true };   // 꼭짓점 색 × 개체 색(역할 색)
            var inner = new Color(0.78f, 0.78f, 0.78f);
            var rim = new Color(0.28f, 0.28f, 0.28f);
            const int segs = 10;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * math.PI * 2f / segs, a1 = (i + 1) * math.PI * 2f / segs;
                var p0 = new Vector3(math.cos(a0) * 0.72f, 0, math.sin(a0) * 0.72f);
                var p1 = new Vector3(math.cos(a1) * 0.72f, 0, math.sin(a1) * 0.72f);
                var o0 = new Vector3(math.cos(a0), 0, math.sin(a0));
                var o1 = new Vector3(math.cos(a1), 0, math.sin(a1));
                k.Tri(Vector3.zero, p0, p1, inner);
                k.Tri(Vector3.zero, p1, p0, inner);
                k.Quad(p0, o0, o1, p1, rim);
                k.Quad(p0, p1, o1, o0, rim);
            }
            return k.ToMesh("CommandDot");
        }
    }
}
