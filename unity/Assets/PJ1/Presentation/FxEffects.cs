using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 전투·작업 효과 (사용자 요청 2026-12-19 "병종 확인하고 한번에 적용 · 지형지물·건물도", 절제판): pixelfx 로 뽑은 그림 묶음을 카메라를 보는 판에 그린다.
    /// - 맞음 (<see cref="Battlefield.HitsThisTick"/>): 때린 병종에 따라 칼 궤적·창 선(때린 자리) + 흙먼지·핏방울(맞은 자리), 건물이 맞으면 나무 부스러기 (<see cref="FxRules"/>)
    /// - 벌목장·채석장: 나무 부스러기 / 돌 조각 · 짓는 중인 건물: 먼지 · 무너진 건물: 먼지 덩이·연기·불씨 · 달리는 말: 발밑 흙먼지
    /// - (2026-12-20 "pixelfx 게임 전반에") 다 지어진·올려 지은 건물: 둥글게 밀려나는 먼지 · 쓰러진 병사: 바닥 흙먼지 · 뛰는 보병: 작은 발밑 먼지
    /// 시뮬레이션은 읽기만 한다. 종류마다 그리기 호출 1번(최대 9번), 적은 지금 보이는 곳만, 한 프레임에 새로 띄우는 수·동시에 그리는 수에 상한.
    /// </summary>
    public sealed class FxEffects : MonoBehaviour
    {
        public static FxEffects Current { get; private set; }

        /// <summary>true = 그림 묶음 대신 부드러운 입자(<see cref="SoftParticles"/>, R11). 사용자 결정 2026-12-24 "켜기". 셰이더를 못 읽으면 그림 묶음으로 돌아간다.</summary>
        public static bool SoftMode = true;

        /// <summary>픽셀당 m: pixelfx 사람(38px) ≈ 1.7m.</summary>
        public const float MetersPerPixel = 0.045f;
        public const int MaxActive = 1500, MaxSpawnPerTick = 80;
        const float ChipEvery = 0.9f, BuildEvery = 0.8f, HoofEvery = 0.25f;
        const int HoofBudget = 60, MarchBudget = 20;

        [StructLayout(LayoutKind.Sequential)]
        struct FxInstance { public float4 A, B, C, D; public const int Stride = 64; }

        sealed class Sheet
        {
            public int W, H, Frames, Cols, Fps;
            public float PivotX, PivotY, TexW, TexH;
            public Material Material;
            public GraphicsBuffer Buffer;
            public MaterialPropertyBlock Props;
            public NativeArray<FxInstance> Data;
            public int Count;
            public float Seconds => Frames / (float)Fps;
        }

        struct Live { public FxKind Kind; public float3 Pos; public bool Flip; public float Scale; public float Start; }

        PlayGame _game;
        Battlefield _source;
        Mesh _quad;
        Sheet[] _sheets;
        SoftParticles _soft;
        readonly List<Live> _live = new();
        readonly Dictionary<Entity, float> _nextChip = new();
        readonly Dictionary<Entity, float> _buildProgress = new();
        readonly Dictionary<Entity, float> _nextBuild = new();
        EntityQuery _units;
        float _time, _nextHoof, _nextPrune;
        int _spawnedThisTick;
        readonly List<Entity> _gone = new();
        readonly float[] _nextSwing = new float[64 * 64], _nextHit = new float[64 * 64];   // 칸마다 다음에 띄울 수 있는 때 (FxRules.ThrottleIndex)
        EntityQuery _shots;
        readonly List<(float2 At, int Tick)> _landing = new();   // 곧 떨어질 투석기 돌
        int _tick;
        const int StoneScan = 4;   // 몇 틱마다 돌을 훑는지 (1/15초)

        /// <summary>지금 화면이 멀리 본 것인지 (<see cref="FxRules.FarPixels"/>).</summary>
        bool Far
        {
            get
            {
                var cam = _game != null && _game.Selection != null && _game.Selection.Camera != null ? _game.Selection.Camera : Camera.main;
                return cam != null && FxRules.PixelsPerMeter(cam) < FxRules.FarPixels;
            }
        }

        bool Throttle(float[] next, float2 at, float gap)
        {
            int c = FxRules.ThrottleIndex(at);
            if (next[c] > _time) return false;
            next[c] = _time + gap;
            return true;
        }

        /// <summary>지금 살아 있는 효과 수(부드러운 입자는 알 수), 지난 프레임에 그린 수 (시험·측정용).</summary>
        public int Active => _live.Count + (_soft?.Active ?? 0);
        public int Drawn { get; private set; }
        public int CountOf(FxKind kind) { int n = 0; foreach (var l in _live) if (l.Kind == kind) n++; return n; }
        public static int KindCount => Enum.GetValues(typeof(FxKind)).Length;

        public void Init(PlayGame game)
        {
            _game = game;
            _quad = BuildQuad();
            _sheets = LoadSheets();
            _soft?.Dispose();
            _soft = new SoftParticles();
            Attach();
            Current = this;
        }

        static Sheet[] LoadSheets()
        {
            var sheets = new Sheet[KindCount];
            var table = Resources.Load<TextAsset>("PJ1/Fx/fx");
            var shader = Resources.Load<Shader>("PJ1/FxSprite");
            if (table == null || shader == null) return sheets;
            foreach (var raw in table.text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split(',');
                if (!TryKind(f[0], out var kind)) continue;
                var tex = Resources.Load<Texture2D>("PJ1/Fx/fx-" + f[0]);
                if (tex == null) continue;
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
                var mat = new Material(shader) { name = "PJ1 Fx " + f[0], mainTexture = tex };
                sheets[(int)kind] = new Sheet
                {
                    W = int.Parse(f[1]), H = int.Parse(f[2]), Frames = int.Parse(f[3]), Cols = int.Parse(f[4]), Fps = int.Parse(f[5]),
                    PivotX = float.Parse(f[6]), PivotY = float.Parse(f[7]), TexW = float.Parse(f[8]), TexH = float.Parse(f[9]),
                    Material = mat, Props = new MaterialPropertyBlock(), Data = new NativeArray<FxInstance>(64, Allocator.Persistent),
                };
            }
            return sheets;
        }

        /// <summary>표의 이름 → 종류 (fx-sword → Sword).</summary>
        public static bool TryKind(string name, out FxKind kind)
            => Enum.TryParse(name, true, out kind) && Enum.IsDefined(typeof(FxKind), kind);

        /// <summary>그림 묶음이 다 읽혔는지 (시험용).</summary>
        public bool Loaded(FxKind kind) => _sheets != null && _sheets[(int)kind] != null;

        /// <summary>그 종류 한 번의 길이 (초).</summary>
        public float Seconds(FxKind kind) => Loaded(kind) ? _sheets[(int)kind].Seconds : 0f;

        void Attach()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == _source) return;
            if (_source != null) _source.Ticked -= Collect;
            _source = field;
            _live.Clear();
            _soft?.Clear();
            _nextChip.Clear(); _buildProgress.Clear(); _nextBuild.Clear(); _landing.Clear();
            Array.Clear(_nextSwing, 0, _nextSwing.Length); Array.Clear(_nextHit, 0, _nextHit.Length);
            if (_source != null)
            {
                _source.Ticked += Collect;
                _shots = _source.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Projectile>());
                _units = _source.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitCore>(), ComponentType.ReadOnly<Position>(), ComponentType.ReadOnly<TickStart>());
            }
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_source != null) _source.Ticked -= Collect;
            _soft?.Dispose();
            _soft = null;
            if (_sheets != null)
                foreach (var s in _sheets)
                {
                    if (s == null) continue;
                    s.Buffer?.Release();
                    if (s.Data.IsCreated) s.Data.Dispose();
                }
        }

        /// <summary>효과 하나를 띄운다 (적 쪽이 안 보이는 곳이거나 상한이면 버림). 미리보기·시험도 부른다.
        /// dir = 때린 방향·먼지가 날리는 방향 (xz, 부드러운 입자만 씀).</summary>
        public bool Spawn(FxKind kind, float2 at, bool flip = false, float scale = 1f, float2 dir = default)
        {
            var level = GraphicsOptions.Level;
            if (_spawnedThisTick >= level.EffectsPerTick) return false;
            if (_soft != null) _soft.Budget = level.Particles;
            bool soft = SoftMode && _soft != null && _soft.Ready;
            if (soft && FxRules.Common(kind) && _soft.Active > _soft.Budget - FxRules.ReservedParticles) return false;
            if (!soft && (!Loaded(kind) || _live.Count >= MaxActive)) return false;
            float y = _game != null && _game.HeightAt != null ? _game.HeightAt(at) : 0f;
            if (soft)
            {
                if (!_soft.Emit(kind, new float3(at.x, y, at.y), dir, scale)) return false;
                _spawnedThisTick++;
                return true;
            }
            _live.Add(new Live { Kind = kind, Pos = new float3(at.x, y, at.y), Flip = flip, Scale = scale, Start = _time });
            _spawnedThisTick++;
            return true;
        }

        bool Seen(float2 p)
        {
            var field = _game.Battlefield;
            return field.VisionOf(_game.PlayerTeam).IsVisible(p) && OnScreen(p);
        }

        bool OnScreen(float2 p)
        {
            var cam = _game.Selection != null ? _game.Selection.Camera : Camera.main;
            if (cam == null) return true;
            var v = cam.WorldToViewportPoint(new Vector3(p.x, 0f, p.y));
            return v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        /// <summary>틱마다: 맞음·캐기·짓기·무너짐을 모아 효과를 띄운다.</summary>
        void Collect()
        {
            var field = _source;
            _spawnedThisTick = 0;
            var em = field.EntityManager;
            // 무너진 건물: 먼지 덩이·연기. 맨 먼저 띄운다: 전투가 크면 맞음 효과가 한 틱 몫을 다 써서 빠졌다 (그래픽 품질을 낮추면 몫이 더 작다)
            var gone = field.DestroyedBuildingsThisTick;   // IReadOnlyList 를 foreach 로 돌면 틱마다 열거자가 할당된다
            for (int i = 0; i < gone.Count; i++)
            {
                var d = gone[i];
                if (field.VisionOf(_game.PlayerTeam).IsVisible(d.Position)) Spawn(FxKind.Collapse, d.Position, false, math.max(1f, d.Radius / 5f));
            }
            // 맞음: 때린 병종의 휘두름(때린 자리, 맞은 쪽을 보고) + 맞은 자리
            var hits = field.HitsThisTick;
            bool far = Far;
            _tick++;
            Stones(em);
            for (int i = 0; i < hits.Count && _spawnedThisTick < MaxSpawnPerTick; i++)
            {
                var h = hits[i];
                if (!em.Exists(h.Target)) continue;
                bool building = em.HasComponent<Building>(h.Target);
                var at = em.GetComponentData<Position>(h.Target).Value;
                if (!Seen(at)) continue;
                bool flip = h.AttackerType >= 0 && ScreenRight(h.AttackerPosition, at) < 0f;
                float scale = FxRules.Scale(h.AttackerType);
                float2 dir = h.AttackerType >= 0 ? at - h.AttackerPosition : float2.zero;   // 때린 쪽 → 맞은 쪽
                if (!far && h.AttackerType >= 0 && FxRules.Swing(h.AttackerType) is FxKind swing && Throttle(_nextSwing, h.AttackerPosition, FxRules.SwingGap))
                    Spawn(swing, h.AttackerPosition, flip, scale, dir);
                if (!Throttle(_nextHit, at, far ? FxRules.FarHitGap : FxRules.HitGap)) continue;
                if (far) scale *= FxRules.FarHitScale;
                var impact = FxRules.Impact(h.AttackerType, building);
                var p = building ? at + Jitter(i, em.GetComponentData<Building>(h.Target).Radius * 0.6f) : at;
                Spawn(impact, p, flip, scale, dir);
            }
            // 쓰러진 병사: 바닥 흙먼지 (말 탄 병종은 크게)
            var dead = field.DeadThisTick;
            for (int i = 0; i < dead.Length && _spawnedThisTick < MaxSpawnPerTick; i++)
            {
                var d = dead[i];
                if (Seen(d.Position)) Spawn(FxKind.Fall, d.Position, Hash01(d.Id) > 0.5f, FxRules.FallScale(d.TypeId));
            }
        }

        /// <summary>
        /// 투석기 돌이 떨어진 자리: 둥글게 밀려나는 먼지와 튀는 돌 조각. 돌은 자리에 떨어지므로 아무도 안 맞아도 난다.
        /// 몇 틱마다 훑어, 다음에 훑기 전에 닿을 돌의 자리와 때를 적어 두었다가 띄운다.
        /// </summary>
        void Stones(EntityManager em)
        {
            for (int i = _landing.Count - 1; i >= 0; i--)
            {
                if (_landing[i].Tick > _tick) continue;
                var at = _landing[i].At;
                _landing.RemoveAt(i);
                if (!Seen(at)) continue;
                Spawn(FxKind.Done, at, false, 1.2f);
                Spawn(FxKind.Build, at, false, 1.6f);
                Spawn(FxKind.Stone, at, false, 1.7f);
            }
            if (_tick % StoneScan != 0 || _shots.IsEmptyIgnoreFilter) return;
            using var shots = _shots.ToComponentDataArray<Projectile>(Allocator.Temp);
            for (int i = 0; i < shots.Length; i++)
            {
                var s = shots[i];
                if (s.Splash <= 0f) continue;
                int left = math.max(1, (int)math.ceil(math.distance(s.Position, s.TargetPosition) / math.max(0.01f, s.Speed * SimTime.TickSeconds)));
                if (left <= StoneScan) _landing.Add((s.TargetPosition, _tick + left));
            }
        }

        /// <summary>무너진 건물에서 피어오르는 옅은 연기 한 모금 (<see cref="BuildingRubble"/>). 부드러운 입자를 못 쓰면 false (부른 쪽이 옛 덩이로 바꾼다). 입자 자리가 거의 찼을 때는 이번 한 모금만 건너뛰고 true (옛 덩이로 돌아가지 않게).</summary>
        public bool Smoke(float3 at, float scale)
            => SoftMode && _soft != null && _soft.Ready && (_soft.Active > _soft.Budget - 100 || _soft.EmitSmoke(at, scale));

        static float2 Jitter(int i, float r)
        {
            float a = i * 2.39996f;
            return new float2(math.cos(a), math.sin(a)) * r;
        }

        /// <summary>from → to 가 화면에서 오른쪽(+)인지 왼쪽(-)인지.</summary>
        float ScreenRight(float2 from, float2 to)
        {
            var cam = _game.Selection != null ? _game.Selection.Camera : Camera.main;
            var right = cam != null ? cam.transform.right : Vector3.right;
            return (to.x - from.x) * right.x + (to.y - from.y) * right.z;
        }

        /// <summary>프레임마다: 캐기·짓기·말 먼지를 띄우고, 살아 있는 효과를 그린다.</summary>
        void LateUpdate()
        {
            if (_sheets == null) return;
            Attach();
            Advance(Time.deltaTime);
            Draw();
        }

        void Prune(Dictionary<Entity, float> map, EntityManager em)
        {
            _gone.Clear();
            foreach (var e in map.Keys) if (!em.Exists(e)) _gone.Add(e);
            foreach (var e in _gone) map.Remove(e);
        }

        /// <summary>시간을 흘리며 벌목·채석·짓기·말 먼지를 띄운다 (미리보기·시험은 직접 부른다).</summary>
        public void Advance(float dt)
        {
            _time += dt;
            _spawnedThisTick = 0;
            _soft?.Update(dt);
            if (_source == null) return;
            var field = _source;
            var em = field.EntityManager;
            // 5초마다 부서진 건물 항목을 지운다 (안 지우면 사전이 계속 커짐)
            if (_time >= _nextPrune)
            {
                _nextPrune = _time + 5f;
                Prune(_nextChip, em); Prune(_buildProgress, em); Prune(_nextBuild, em);
            }
            // 짓는 중인 건물: 진척이 오르면 둘레에 먼지
            foreach (var e in field.AllBuildingEntities())
            {
                var b = em.GetComponentData<Building>(e);
                if (b.Complete && !b.Upgrading)
                {
                    // 짓던(올리던) 건물이 방금 끝남: 둥글게 밀려나는 먼지
                    if (_buildProgress.Remove(e) && Seen(field.PositionOf(e))) Spawn(FxKind.Done, field.PositionOf(e), false, math.clamp(b.Radius / 4f, 1f, 2.2f));
                    // 벌목장·채석장이 일하는 중: 마당에 나무 부스러기·돌 조각
                    if (BuildingCatalog.Of(b.Kind).Needs is ResourceKind kind && (!_nextChip.TryGetValue(e, out float next) || next <= _time))
                    {
                        _nextChip[e] = _time + ChipEvery * (0.8f + 0.4f * Hash01(e.Index));
                        var chip = field.PositionOf(e) + Jitter((int)(_time * 10f) + e.Index, b.Radius * 0.6f);
                        if (Seen(chip)) Spawn(FxRules.Chips(kind), chip, Hash01(e.Index + 7) > 0.5f);
                    }
                    continue;
                }
                bool rising = _buildProgress.TryGetValue(e, out float last) && b.Progress > last;
                _buildProgress[e] = b.Progress;
                if (!rising || (_nextBuild.TryGetValue(e, out float nb) && nb > _time)) continue;
                _nextBuild[e] = _time + BuildEvery;
                var at = field.PositionOf(e) + Jitter((int)(_time * 10f) + e.Index, b.Radius * 0.8f);
                if (Seen(at)) Spawn(FxKind.Build, at, false, math.clamp(b.Radius / 5f, 0.8f, 1.6f));
            }
            // 달리는 말·뛰는 보병: 발밑 흙먼지 (0.25초마다 한 번 훑음, 보병은 작게·적게)
            if (_time >= _nextHoof)
            {
                _nextHoof = _time + HoofEvery;
                using var cores = _units.ToComponentDataArray<UnitCore>(Allocator.Temp);
                using var pos = _units.ToComponentDataArray<Position>(Allocator.Temp);
                using var start = _units.ToComponentDataArray<TickStart>(Allocator.Temp);
                float hoofStep = FxRules.HoofSpeed * SimTime.TickSeconds, marchStep = FxRules.MarchSpeed * SimTime.TickSeconds;
                int hoof = HoofBudget, march = MarchBudget;
                float hoofScale = Far ? FxRules.FarHoofScale : 1f;
                int offset = (int)(_time * 37f) % math.max(1, cores.Length);   // 보병은 매번 다른 자리부터 훑어 앞쪽 무리만 먼지를 내지 않게
                for (int n = 0; n < cores.Length && (hoof > 0 || march > 0); n++)
                {
                    int i = (n + offset) % cores.Length;
                    bool mounted = cores[i].Stats.Mounted;
                    if (mounted ? hoof <= 0 : march <= 0) continue;
                    if (!mounted && Hash01(i + (int)(_time * 4f)) > 0.35f) continue;   // 보병은 느리고 많아 일부만
                    var step = pos[i].Value - start[i].Value;
                    float min = mounted ? hoofStep : marchStep;
                    if (math.lengthsq(step) < min * min || !Seen(pos[i].Value)) continue;
                    // 지난번 훑은 뒤 지나온 길 위 아무 데나: 모두 발밑이면 줄 맞춘 점무늬가 된다
                    float back = (mounted ? 0.8f : 0.4f) + math.length(step) / SimTime.TickSeconds * HoofEvery * Hash01(i * 7 + (int)(_time * 10f) * 131);
                    var at = pos[i].Value - math.normalize(step) * back;
                    if (Spawn(FxKind.Hoof, at, ScreenRight(start[i].Value, pos[i].Value) < 0f, (mounted ? 1f : 0.6f) * hoofScale, -step))
                    {
                        if (mounted) hoof--; else march--;
                    }
                }
            }
        }

        static float Hash01(int i) => (uint)(i * 2654435761u) / 4294967296f;

        public void Draw()
        {
            Drawn = _soft?.Draw() ?? 0;
            for (int s = 0; s < _sheets.Length; s++) if (_sheets[s] != null) _sheets[s].Count = 0;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var l = _live[i];
                var sh = _sheets[(int)l.Kind];
                int frame = (int)((_time - l.Start) * sh.Fps);
                if (frame >= sh.Frames) { _live.RemoveAt(i); continue; }
                if (sh.Count == sh.Data.Length)
                {
                    var bigger = new NativeArray<FxInstance>(sh.Data.Length * 2, Allocator.Persistent);
                    NativeArray<FxInstance>.Copy(sh.Data, bigger, sh.Data.Length);
                    sh.Data.Dispose();
                    sh.Data = bigger;
                }
                int col = frame % sh.Cols, row = frame / sh.Cols;
                float u = col * sh.W / sh.TexW, v = 1f - (row + 1) * sh.H / sh.TexH;
                float m = MetersPerPixel * l.Scale * (l.Flip ? -1f : 1f);
                sh.Data[sh.Count++] = new FxInstance
                {
                    A = new float4(l.Pos, m),
                    B = new float4(u, v, sh.W / sh.TexW, sh.H / sh.TexH),
                    C = new float4(sh.W, sh.H, sh.PivotX, sh.PivotY),   // 뒤집기는 m 의 부호로 기준점 둘레에서
                    D = new float4(1f, 0f, 0f, 0f),
                };
                lo = math.min(lo, l.Pos.xz); hi = math.max(hi, l.Pos.xz);
            }
            if (_live.Count == 0) return;
            var center = (lo + hi) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(hi.x - lo.x + 20f, 400f, hi.y - lo.y + 20f));
            foreach (var sh in _sheets)
            {
                if (sh == null || sh.Count == 0) continue;
                if (sh.Buffer == null || sh.Buffer.count < sh.Count)
                {
                    sh.Buffer?.Release();
                    sh.Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(64, math.ceilpow2(sh.Count)), FxInstance.Stride);
                    sh.Props.SetBuffer("_Instances", sh.Buffer);
                }
                sh.Buffer.SetData(sh.Data, 0, 0, sh.Count);
                var rp = new RenderParams(sh.Material) { worldBounds = bounds, matProps = sh.Props, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                Graphics.RenderMeshPrimitives(rp, _quad, 0, sh.Count);
                Drawn += sh.Count;
            }
        }

        /// <summary>0..1 네모 판 (x 오른쪽, y 위).</summary>
        static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "PJ1 Fx Quad" };
            mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) });
            mesh.SetIndices(new[] { 0, 2, 1, 0, 3, 2 }, MeshTopology.Triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return mesh;
        }
    }
}
