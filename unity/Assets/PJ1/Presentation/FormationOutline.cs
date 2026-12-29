using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 진형 덩어리 테두리 (graphics-plan 7단계 19번, 2026-12-18): 고른 부대마다 병사 무리의 바깥선을 선택 고리와 같은 색(초록, 색약용은 하늘색)으로 그린다.
    /// 적과 맞붙은 쪽도 끊기지 않게 유닛 위에 겹쳐 그린다 (2026-12-29 가독성 점검: 옅은 팀 색은 난전에서 묻혔다).
    /// 부대 하나 = 한 덩어리 (전군 진형이면 덩어리마다). 부대가 바라보는 쪽에 맞춘 격자(1.4m)에 병사를 찍고 한 칸 넓힌 뒤
    /// 마칭 스퀘어로 바깥선을 뽑는다 — 학익진처럼 오목한 모양도 그대로 나온다.
    /// 선 조각은 두 길이(곧은 조각·모서리 조각)뿐이라 메시 두 개를 인스턴싱으로 한 번씩 그린다 (그리기 호출 2번).
    /// 몇 프레임마다 다시 센다. 선 굵기는 줌에 따라 (기본 화면에서도 보이게).
    /// </summary>
    public sealed class FormationOutline : MonoBehaviour
    {
        public static FormationOutline Current { get; private set; }

        public const float Cell = 1.4f;
        const int MaxGrid = 96, MinUnits = 3;
        const float Width = 0.18f;

        /// <summary>그리는 차례: 유닛과 가려진 유닛 실루엣 다음 (깊이는 보지도 쓰지도 않는다).</summary>
        public const int Queue = UnitRenderer.SilhouetteQueue + 10;

        PlayGame _game;
        TerrainRenderer _terrain;
        InstanceBatch _straight, _corner;
        Mesh _straightMesh, _cornerMesh;   // InstanceBatch.Dispose 는 버퍼만 풀어 메시는 직접 지운다
        Material _material;
        NativeArray<InstanceData> _straightData, _cornerData;
        int _straightCount, _cornerCount, _cursor;
        float _builtZoom = -1f;
        float2 _min, _max;
        // 부대마다 선 조각 (곧은 조각·모서리 조각). 한 프레임에 한 부대씩 돌아가며 다시 센다.
        readonly List<(List<InstanceData> S, List<InstanceData> C)> _per = new();
        List<InstanceData> _curS, _curC;
        readonly bool[] _grid = new bool[MaxGrid * MaxGrid];
        readonly bool[] _fill = new bool[MaxGrid * MaxGrid];
        readonly List<float2> _points = new();
        readonly HashSet<Entity> _selected = new();
        int _selectionVersion = -1;

        /// <summary>지금 그리는 덩어리 수와 선 조각 수 (시험용).</summary>
        public int Blobs { get { int n = 0; foreach (var p in _per) if (p.S.Count + p.C.Count > 0) n++; return n; } }
        public int Segments { get { int n = 0; foreach (var p in _per) n += p.S.Count + p.C.Count; return n; } }
        public double LastRefreshMs { get; private set; }

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            _game = game;
            _terrain = terrain;
            _material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Formation Outline", renderQueue = Queue };
            _material.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            _material.SetFloat("_ZWrite", 0f);
            _material.SetFloat("_WalkFreq", 0f);
            _straightData = new NativeArray<InstanceData>(1024, Allocator.Persistent);
            _cornerData = new NativeArray<InstanceData>(1024, Allocator.Persistent);
            Current = this;
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            _straight?.Dispose();
            _corner?.Dispose();
            Free(_straightMesh); Free(_cornerMesh);
            if (_straightData.IsCreated) _straightData.Dispose();
            if (_cornerData.IsCreated) _cornerData.Dispose();
        }

        // 시험(PlayAutoTest)은 재생 중이 아닌 에디터에서도 부른다
        static void Free(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m);
            else DestroyImmediate(m);
        }

        Battlefield Field => _game != null ? _game.Battlefield : null;
        float HeightAt(float2 p) => _terrain != null ? _terrain.HeightAt(p) : 0f;

        float ZoomScale()
        {
            var cam = _game != null && _game.Selection != null && _game.Selection.Camera != null ? _game.Selection.Camera : Camera.main;
            return cam != null && cam.orthographic ? math.max(1f, cam.orthographicSize / 24f) : 1f;
        }

        void LateUpdate()
        {
            if (Field == null || _material == null) return;
            // 고른 유닛이 바뀌면 모두 바로, 아니면 한 프레임에 한 부대씩 (프레임마다 고르게 가볍게)
            var sel = _game.Selection;
            if (sel != null && sel.Version != _selectionVersion) Refresh();
            else
            {
                int n = Field.SquadsOf(_game.PlayerTeam).Squads.Count;
                if (n > 0) RefreshSquad(_cursor++ % n);
            }
            Draw();
        }

        /// <summary>그린다 (줌이 바뀌면 선 메시 굵기를 다시 만든다).</summary>
        public void Draw()
        {
            Gather();
            if (_straightCount + _cornerCount == 0) return;
            float zoom = math.round(ZoomScale() * 4f) / 4f;
            if (zoom != _builtZoom || _straight == null)
            {
                _builtZoom = zoom;
                _straight?.Dispose();
                _corner?.Dispose();
                Free(_straightMesh); Free(_cornerMesh);
                _straightMesh = SegmentMesh(Cell, Width * zoom);
                _cornerMesh = SegmentMesh(Cell * 0.70710678f, Width * zoom);
                _straight = new InstanceBatch(_straightMesh, _material);
                _corner = new InstanceBatch(_cornerMesh, _material);
            }
            _straight.Upload(_straightData, _straightCount);
            _corner.Upload(_cornerData, _cornerCount);
            var center = (_min + _max) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0, center.y), new Vector3(_max.x - _min.x + 6f, 400f, _max.y - _min.y + 6f));
            _straight.Draw(bounds);
            _corner.Draw(bounds);
        }

        /// <summary>부대마다 모은 선 조각을 그리기 버퍼로 옮긴다.</summary>
        void Gather()
        {
            _straightCount = _cornerCount = 0;
            _min = float.MaxValue; _max = float.MinValue;
            foreach (var (S, C) in _per)
            {
                Copy(S, ref _straightData, ref _straightCount);
                Copy(C, ref _cornerData, ref _cornerCount);
            }
        }

        void Copy(List<InstanceData> from, ref NativeArray<InstanceData> to, ref int count)
        {
            if (count + from.Count > to.Length)
            {
                var bigger = new NativeArray<InstanceData>(math.ceilpow2(count + from.Count), Allocator.Persistent);
                NativeArray<InstanceData>.Copy(to, bigger, count);
                to.Dispose();
                to = bigger;
            }
            foreach (var d in from)
            {
                to[count++] = d;
                _min = math.min(_min, d.PosYaw.xz); _max = math.max(_max, d.PosYaw.xz);
            }
        }

        /// <summary>고른 부대 모두의 바깥선을 다시 뽑는다 (고른 유닛이 바뀌었을 때·미리보기).</summary>
        public void Refresh()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var field = Field;
            if (field == null) return;
            int n = field.SquadsOf(_game.PlayerTeam).Squads.Count;
            for (int s = 0; s < n; s++) RefreshSquad(s);
            LastRefreshMs = sw.Elapsed.TotalMilliseconds;
        }

        /// <summary>부대 하나의 바깥선을 다시 뽑는다 (골라지지 않았으면 비운다).</summary>
        public void RefreshSquad(int s)
        {
            var field = Field;
            var sel = _game.Selection;
            if (field == null || sel == null) return;
            if (sel.Version != _selectionVersion)   // 고른 유닛 집합은 바뀔 때만 다시 만든다
            {
                _selectionVersion = sel.Version;
                _selected.Clear();
                foreach (var e in sel.Selected) _selected.Add(e);
            }
            while (_per.Count <= s) _per.Add((new List<InstanceData>(), new List<InstanceData>()));
            (_curS, _curC) = _per[s];
            _curS.Clear(); _curC.Clear();
            if (_selected.Count == 0) return;

            byte me = _game.PlayerTeam;
            var squad = field.SquadsOf(me).Squads[s];
            if (squad.Count < MinUnits) return;
            var color = SelectionRenderer.RingColor.linear;
            var em = field.EntityManager;
            // 고른 부대: 살아 있는 부대원 중 골라진 병사만 (부대 단위로 고르므로 보통 전원)
            _points.Clear();
            var facing = float2.zero;
            int facings = 0;
            foreach (var u in squad.Units)
            {
                if (!_selected.Contains(u) || !em.Exists(u) || !em.HasComponent<Position>(u)) continue;
                _points.Add(em.GetComponentData<Position>(u).Value);
                if (facings < 16 && em.HasComponent<Facing>(u)) { facing += em.GetComponentData<Facing>(u).Value; facings++; }   // 방향은 몇 명만
            }
            if (_points.Count < MinUnits) return;
            Outline(_points, facing, color);
        }

        /// <summary>점 무리 하나의 바깥선을 선 조각으로 더한다.</summary>
        void Outline(List<float2> points, float2 facing, Color color)
        {
            var f = math.normalizesafe(facing, new float2(0, 1));
            var r = new float2(f.y, -f.x);
            var c = float2.zero;
            foreach (var p in points) c += p;
            c /= points.Count;
            // 부대 쪽 좌표 (u = 오른쪽, v = 앞)
            float2 lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in points)
            {
                var q = new float2(math.dot(p - c, r), math.dot(p - c, f));
                lo = math.min(lo, q); hi = math.max(hi, q);
            }
            int nx = math.min(MaxGrid, (int)math.ceil((hi.x - lo.x) / Cell) + 5);
            int ny = math.min(MaxGrid, (int)math.ceil((hi.y - lo.y) / Cell) + 5);
            var origin = lo - Cell * 2f;   // 칸 (0,0) 가운데의 부대 쪽 좌표
            System.Array.Clear(_grid, 0, nx * ny);
            System.Array.Clear(_fill, 0, nx * ny);
            foreach (var p in points)
            {
                var q = new float2(math.dot(p - c, r), math.dot(p - c, f));
                int gx = (int)math.round((q.x - origin.x) / Cell), gy = (int)math.round((q.y - origin.y) / Cell);
                if (gx > 0 && gy > 0 && gx < nx - 1 && gy < ny - 1) _grid[gy * nx + gx] = true;
            }
            // 한 칸 넓히기 (병사 사이 틈을 메워 한 덩어리로)
            for (int y = 1; y < ny - 1; y++)
                for (int x = 1; x < nx - 1; x++)
                {
                    if (!_grid[y * nx + x]) continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            _fill[(y + dy) * nx + x + dx] = true;
                }

            // 마칭 스퀘어: 칸 가운데를 표본으로, 네 표본 사이 네모마다 선 조각
            for (int y = 0; y < ny - 1; y++)
                for (int x = 0; x < nx - 1; x++)
                {
                    int k = (_fill[y * nx + x] ? 1 : 0) | (_fill[y * nx + x + 1] ? 2 : 0) | (_fill[(y + 1) * nx + x + 1] ? 4 : 0) | (_fill[(y + 1) * nx + x] ? 8 : 0);
                    if (k == 0 || k == 15) continue;
                    // 네모 변 가운데: 0 아래, 1 오른쪽, 2 위, 3 왼쪽 (부대 쪽 좌표)
                    var b = origin + new float2(x, y) * Cell;
                    float2 E(int e) => e switch
                    {
                        0 => b + new float2(0.5f, 0f) * Cell,
                        1 => b + new float2(1f, 0.5f) * Cell,
                        2 => b + new float2(0.5f, 1f) * Cell,
                        _ => b + new float2(0f, 0.5f) * Cell,
                    };
                    void Seg(int e0, int e1)
                    {
                        var a = E(e0); var d = E(e1);
                        var wa = c + r * a.x + f * a.y;
                        var wd = c + r * d.x + f * d.y;
                        Add(wa, wd, (e0 + e1) % 2 == 0, color);
                    }
                    switch (k)
                    {
                        case 1: case 14: Seg(3, 0); break;
                        case 2: case 13: Seg(0, 1); break;
                        case 3: case 12: Seg(3, 1); break;
                        case 4: case 11: Seg(1, 2); break;
                        case 6: case 9: Seg(0, 2); break;
                        case 7: case 8: Seg(3, 2); break;
                        case 5: Seg(3, 0); Seg(1, 2); break;
                        case 10: Seg(0, 1); Seg(3, 2); break;
                    }
                }
        }

        void Add(float2 a, float2 b, bool straight, Color color)
        {
            var mid = (a + b) * 0.5f;
            var d = b - a;
            var inst = new InstanceData
            {
                PosYaw = new float4(mid.x, HeightAt(mid) + 0.06f, mid.y, math.atan2(-d.y, d.x)),
                Color = new float4(color.r, color.g, color.b, 1f),
                Anim = new float4(0f, 1f, 0f, 0f),
            };
            (straight ? _curS : _curC).Add(inst);
        }

        /// <summary>바닥에 눕힌 가는 띠 (+X 방향 길이 len, 폭 width, 양 끝을 폭만큼 늘려 이음매 틈을 메움, 양면).</summary>
        static Mesh SegmentMesh(float len, float width)
        {
            var k = new MeshKit { TeamTint = true };
            float hx = len * 0.5f + width * 0.5f, hz = width * 0.5f;
            var p0 = new Vector3(-hx, 0, -hz); var p1 = new Vector3(hx, 0, -hz);
            var p2 = new Vector3(hx, 0, hz); var p3 = new Vector3(-hx, 0, hz);
            k.Quad(p0, p1, p2, p3, Color.white);
            k.Quad(p0, p3, p2, p1, Color.white);
            return k.ToMesh("FormationOutlineSegment");
        }
    }
}
