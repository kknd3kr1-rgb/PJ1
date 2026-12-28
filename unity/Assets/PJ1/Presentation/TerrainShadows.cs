using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 정적 햇빛 그림자·지형 AO 굽기 (그래픽 재설계 R6, docs/graphics-rebuild.md 3장 5·8번).
    /// 칸당 <see cref="Scale"/>픽셀(0.5m) 텍스처 하나: R = 햇빛 받음(0 = 그림자), G = AO(오목한 곳·절벽 밑·나무 밑 어둡게).
    /// 나무는 실제 메시(nature.bytes LOD1) 모양을 위에서 본 높이 구간(아래~위)으로 바꿔 두고, 해 쪽으로 광선을 따라가며
    /// 지형 높이·나무 구간에 걸리는지 본다 → 나무 모양 그림자. 산·절벽은 지형 높이로 가린다.
    /// 실시간 그림자 맵 대신 시작할 때 한 번, 지형이 바뀌면(길·벤 숲) 바뀐 둘레만 다시 굽는다 (8,000기 성능, 셰이더는 텍스처 읽기 한 번).
    /// 나무 자리는 <see cref="ForestRenderer.PlaceTrees"/> (숲 그리기와 같은 놓기 규칙)에서 받는다.
    /// 건물은 원기둥 가림으로 넣는다 (<see cref="CheckBuildings"/> 가 1초마다 건물 목록을 비교해 달라진 건물 둘레만 다시 굽는다).
    /// 게임 중 다시 굽기는 줄을 세워 한 번에 하나씩, 무거운 계산은 작업 스레드에서 하고 다음 프레임들에 마무리한다 (<see cref="Tick"/>, 사용자 결정 2026-12-23 "나눠 굽기").
    /// </summary>
    public sealed class TerrainShadows : IDisposable
    {
        /// <summary>칸 한 변의 그림자 텍스처 픽셀 수 (칸 2m → 0.5m).</summary>
        public const int Scale = 4;

        /// <summary>해 높이 50° 의 tan: 수평 1m 마다 광선이 1.19m 오른다 (PJ1Common.hlsl PJ1_SUN_DIR 와 같음, 0.766 / 0.6435).</summary>
        private const float TanSun = 1.19f;
        /// <summary>해가 있는 쪽 (세계 x·z 단위 벡터, PJ1Common.hlsl PJ1_SUN_DIR 의 xz 와 같은 방향). 해는 화면 왼쪽(−x·+z), 그림자는 +x·−z 로 진다 (2026-12-22 순광 → 옆빛). Burst Job 이 읽으므로 static readonly 대신 상수</summary>
        private const float ToSunX = -0.70710678f, ToSunZ = 0.70710678f;
        /// <summary>광선을 일찍 끝내는 구역 크기 (칸).</summary>
        private const int Tile = 8;
        private const float TreeTop = 7f;   // 나무 최대 키 + 여유 (가장 높은 가림 높이 계산용)

        // 나무 모양 종류 = ForestRenderer.ModelNames 번호
        private static int Species => ForestRenderer.Species;

        /// <summary>나무 모양 격자 한 변 칸 수. 키 6m 나무에서 칸 하나 ≈ 0.4m.</summary>
        private const int ProfileCells = 16;

        public Texture2D Texture { get; }

        private readonly TerrainMap _map;
        private readonly int _texW, _texH;
        private int[] _chunkSig = Array.Empty<int>();   // 32칸 조각마다 벤 나무 양 단계 합 (ForestRenderer.CutSignature)
        private const int SigChunk = 32;
        private List<float3> _buildings = new();   // 지금 구워진 건물 (x, z, 반경) — PropRenderer.BuildingsOf 형식
        private bool _buildingsSeen;              // 건물 목록을 한 번이라도 받았는지
        private readonly List<ForestRenderer.TreePlacement> _placeBuffer = new();

        // 종류별 나무 모양: [종류 × P × P] = (아래, 위) 높이 (키 1 기준, 비면 x > y), 반지름 (키 1 기준)
        private static float2[] _profiles;
        private static float[] _radius;

        public TerrainShadows(TerrainMap map)
        {
            _map = map;
            _texW = map.Width * Scale; _texH = map.Height * Scale;
            Texture = new Texture2D(_texW, _texH, TextureFormat.RG16, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "PJ1 Terrain Shadows" };
            var px = Texture.GetPixelData<byte>(0);
            for (int i = 0; i < px.Length; i++) px[i] = 255;
            BuildProfiles();
        }

        public void Dispose()
        {
            _queue.Clear();
            if (_running != null) { _running.Handle.Complete(); _running.Free(); _running = null; }
            if (Texture == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(Texture); else UnityEngine.Object.DestroyImmediate(Texture);
        }

        /// <summary>맵 전체를 굽는다 (시작할 때 한 번).</summary>
        public void BakeAll(NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            BeginAll(corner, woodLeft);
            FinishAll(woodLeft);
        }

        private System.Diagnostics.Stopwatch _allTime;

        /// <summary><see cref="BakeAll"/> 의 앞부분: 작업 스레드에서 굽기 시작한다. <see cref="AllReady"/> 가 되면 <see cref="FinishAll"/>.</summary>
        public void BeginAll(NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            _allTime = System.Diagnostics.Stopwatch.StartNew();
            _running = Begin(new RectInt(0, 0, _map.Width, _map.Height), corner, woodLeft, 0);
            JobHandle.ScheduleBatchedJobs();
        }

        /// <summary>굽기가 끝나 <see cref="FinishAll"/> 이 기다리지 않아도 되는지.</summary>
        public bool AllReady => _running == null || _running.Handle.IsCompleted;

        /// <summary>굽기를 끝내고 (안 끝났으면 기다림) 텍스처에 넣는다.</summary>
        public void FinishAll(Func<int, int, float> woodLeft)
        {
            var sw = _allTime;
            var run = _running;
            _running = null;
            Finish(run);
            int trees = run.TreeCount;
            _chunkSig = new int[((_map.Width + SigChunk - 1) / SigChunk) * ((_map.Height + SigChunk - 1) / SigChunk)];
            for (int i = 0; i < _chunkSig.Length; i++) _chunkSig[i] = Signature(i, woodLeft);
            Debug.Log($"[그림자] {_texW}×{_texH} 굽기 {sw.ElapsedMilliseconds}ms (나무 {trees}그루)");
        }

        // ---------- 나눠 굽기 ----------

        private const int MaxWaitTicks = 8;   // 작업 스레드가 밀려도 이만큼 기다린 뒤엔 끝날 때까지 기다린다
        private readonly List<RectInt> _queue = new();
        private BakeRun _running;
        private RectInt _runningRect;
        private int _waited;
        private double _prepareMs;
        private bool _spread;   // Tick 이 한 번이라도 불렸는지. 안 불리면(batchmode 촬영 도구) 예전처럼 그 자리에서 굽는다

        /// <summary>아직 텍스처에 들어가지 않은 다시 굽기 수 (시험·측정용).</summary>
        public int Pending => _queue.Count + (_running != null ? 1 : 0);

        /// <summary>
        /// 프레임마다 부른다: 굽던 것이 끝났으면 텍스처에 넣고, 아니면 줄에서 하나를 꺼내 시작한다 (한 프레임에 둘 중 하나만).
        /// 처음 부른 뒤부터 <see cref="BakeChanged"/> 는 바로 굽지 않고 줄을 세운다.
        /// </summary>
        public void Tick(NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            _spread = true;
            if (_running != null)
            {
                _waited++;
                if (!_running.Handle.IsCompleted && _waited < MaxWaitTicks) return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Finish(_running);
                _running = null;
                Debug.Log($"[그림자] 칸 {_runningRect.width}×{_runningRect.height} 둘레 나눠 굽기: 준비 {_prepareMs:0.0}ms, 마무리 {sw.Elapsed.TotalMilliseconds:0.0}ms, {_waited + 1}프레임 (남은 줄 {_queue.Count})");
                return;
            }
            if (_queue.Count == 0) return;
            var prepare = System.Diagnostics.Stopwatch.StartNew();
            _runningRect = _queue[0];
            _queue.RemoveAt(0);
            _running = Begin(_runningRect, corner, woodLeft, -1);
            JobHandle.ScheduleBatchedJobs();
            _waited = 0;
            _prepareMs = prepare.Elapsed.TotalMilliseconds;
        }

        /// <summary>바뀐 칸 사각형의 그림자를 다시 굽는다: 그 칸이 드리우는 그림자·AO 가 닿는 둘레까지. 게임 중(<see cref="Tick"/>)에는 줄만 세운다.</summary>
        public void BakeChanged(RectInt changed, NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            if (_spread)
            {
                if (!_queue.Contains(changed)) _queue.Add(changed);   // 굽는 중인 것과 같아도 넣는다 (그 사이 또 바뀐 것이라)
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Bake(changed, corner, woodLeft, -1);
            Debug.Log($"[그림자] 칸 {changed.width}×{changed.height} 둘레 다시 굽기 {sw.ElapsedMilliseconds}ms");
        }

        /// <summary>벤 나무가 생긴 32칸 조각만 다시 굽는다 (ForestRenderer 가 나무를 지우는 것과 같은 판정, 1초마다 부른다).</summary>
        public void CheckCutTrees(NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            if (woodLeft == null || _chunkSig.Length == 0) return;
            int cw = (_map.Width + SigChunk - 1) / SigChunk;
            for (int i = 0; i < _chunkSig.Length; i++)
            {
                int sig = Signature(i, woodLeft);
                if (sig == _chunkSig[i]) continue;
                _chunkSig[i] = sig;
                int x0 = i % cw * SigChunk, y0 = i / cw * SigChunk;
                BakeChanged(new RectInt(x0, y0, math.min(SigChunk, _map.Width - x0), math.min(SigChunk, _map.Height - y0)), corner, woodLeft);
            }
        }

        private int Signature(int chunk, Func<int, int, float> woodLeft)
        {
            int cw = (_map.Width + SigChunk - 1) / SigChunk;
            return ForestRenderer.CutSignature(_map, new RectInt(chunk % cw * SigChunk, chunk / cw * SigChunk, SigChunk, SigChunk), woodLeft);
        }

        // ---------- 건물 (원기둥 가림) ----------

        /// <summary>
        /// 건물 목록(buildings: x, z, 반경)을 지난번과 비교해, 새로 섰거나 사라진 건물 둘레만 다시 굽는다 (1초마다 부른다).
        /// 시작할 때 맵 전체를 구운 뒤 처음 받은 목록의 건물도 여기서 하나씩 굽는다.
        /// </summary>
        public void CheckBuildings(NativeArray<float> corner, Func<int, int, float> woodLeft, Func<List<float3>> buildings)
        {
            if (buildings == null) return;
            List<float3> now;
            try { now = buildings(); } catch (Exception) { return; }   // 전장이 이미 정리된 경우
            if (now == null) return;
            bool same = _buildingsSeen && now.Count == _buildings.Count;
            for (int i = 0; same && i < now.Count; i++) same = now[i].Equals(_buildings[i]);
            _buildingsSeen = true;
            if (same) return;
            var before = new HashSet<float3>(_buildings);
            var after = new HashSet<float3>(now);
            _buildings = now;   // Bake 가 새 목록으로 굽는다 (사라진 건물 자리는 그림자가 지워진다)
            foreach (var b in after) if (!before.Contains(b)) BakeChanged(BuildingCells(b), corner, woodLeft);
            foreach (var b in before) if (!after.Contains(b)) BakeChanged(BuildingCells(b), corner, woodLeft);
        }

        private RectInt BuildingCells(float3 b)
        {
            float r = b.z + 1f;
            var c0 = _map.CellOf(b.xy - r);
            var c1 = _map.CellOf(b.xy + r);
            return Grow(new RectInt(c0.x, c0.y, c1.x - c0.x + 1, c1.y - c0.y + 1), 0, _map.Width, _map.Height);
        }

        /// <summary>
        /// 건물 가림 원기둥 (반경 m, 키 m). 건물 메시(Hud/BuildingRenderer)의 지붕 높이에 대충 맞춘 근사:
        /// 사령부(6m) 2층 지붕, 병영·기마병영(5m) 긴 지붕, 저장소(4m) 높은 창고, 작은 작업장(3m) 헛간. 성(반경 8m 이상)은 안이 비어 있으니 가운데 망루만.
        /// 목록에 반경만 있어 반경이 같은 건물은 같은 키다: 4m 는 높은 저장소(지붕 5.6m)와 낮은 밭·숙소 사이 값으로 둔다.
        /// 성벽 둘레는 넣지 않는다 (조각마다 땅 높이가 달라 원기둥 하나로 나타낼 수 없다).
        /// </summary>
        private static float2 BuildingBlock(float radius)
            => radius >= 8f ? new float2(2.5f, 7.5f)
            : radius >= 6f ? new float2(3f, 6f)
            : radius >= 5f ? new float2(2.5f, 3.8f)
            : radius >= 4f ? new float2(2f, 4f)
            : new float2(1.5f, 2.4f);

        /// <summary>area(칸) 근처 건물 → (x, z, 원기둥 반경, 꼭대기 세계 높이). 바닥은 SplatJob 이 땅 속 깊이 잡는다.</summary>
        private NativeArray<float4> GatherBuildings(RectInt area, NativeArray<float> corner)
        {
            var list = new List<float4>();
            float cs = _map.CellSize;
            foreach (var b in _buildings)
            {
                var blk = BuildingBlock(b.z);
                float2 lo = new float2(area.xMin * cs - _map.HalfWidth, area.yMin * cs - _map.HalfHeight) - blk.x;
                float2 hi = new float2(area.xMax * cs - _map.HalfWidth, area.yMax * cs - _map.HalfHeight) + blk.x;
                if (math.any(b.xy < lo) || math.any(b.xy > hi)) continue;
                float g = TerrainRenderer.HeightAt(corner, _map.Width, _map.Height, cs, b.xy);
                list.Add(new float4(b.xy, blk.x, g + blk.y));
            }
            var arr = new NativeArray<float4>(list.Count, Allocator.Persistent);
            for (int i = 0; i < list.Count; i++) arr[i] = list[i];
            return arr;
        }

        /// <summary>맵 전체 땅의 가장 낮은·높은 높이.</summary>
        [BurstCompile]
        private struct RangeJob : IJob
        {
            [ReadOnly] public NativeArray<float> Corner;
            public NativeArray<float> Range;   // [0] 최저, [1] 최고
            public void Execute()
            {
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = 0; i < Corner.Length; i++) { lo = math.min(lo, Corner[i]); hi = math.max(hi, Corner[i]); }
                Range[0] = lo; Range[1] = hi;
            }
        }

        private static RectInt Grow(RectInt r, int m, int w, int h)
        {
            int x0 = math.max(r.xMin - m, 0), y0 = math.max(r.yMin - m, 0);
            return new RectInt(x0, y0, math.min(r.xMax + m, w) - x0, math.min(r.yMax + m, h) - y0);
        }

        /// <summary>굽는 중인 한 번: 작업 스레드가 쓰는 배열과 끝나면 텍스처에 넣을 창.</summary>
        private sealed class BakeRun
        {
            public JobHandle Handle;
            public NativeArray<byte> Out;
            public int4 OutWin;
            public int TreeCount;
            public Action Free;
        }

        /// <summary>그 자리에서 끝까지 굽는다. 반환 = 나무 높이 구간에 넣은 나무 수.</summary>
        private int Bake(RectInt changed, NativeArray<float> corner, Func<int, int, float> woodLeft, int margin)
        {
            var run = Begin(changed, corner, woodLeft, margin);
            Finish(run);
            return run.TreeCount;
        }

        /// <summary>
        /// changed 를 margin 칸(음수면 그림자가 닿는 거리 + 3) 넓힌 사각형을 굽기 시작한다. 그 안을 비추는 광선이 지나는 곳(+닿는 거리)까지 나무 높이 구간을 새로 만든다.
        /// 땅 높이·나무·건물은 여기서 베껴 두므로, 끝나기 전에 지형이 바뀌어도 된다 (바뀐 곳은 따로 줄을 선다).
        /// </summary>
        private BakeRun Begin(RectInt changed, NativeArray<float> cornerNow, Func<int, int, float> woodLeft, int margin)
        {
            int w = _map.Width, h = _map.Height;
            var range = new NativeArray<float>(2, Allocator.TempJob);
            new RangeJob { Corner = cornerNow, Range = range }.Run();
            float lo = range[0], maxH = range[1] + TreeTop;
            range.Dispose();
            int reach = (int)math.ceil((maxH - lo) / TanSun / _map.CellSize) + 1;   // 가장 높은 가림에서 가장 낮은 땅까지 그림자가 닿는 거리 (칸)
            var shade = Grow(changed, margin < 0 ? reach + 3 : margin, w, h);
            var crownArea = Grow(shade, reach + 1, w, h);

            // 여러 프레임에 걸칠 수 있어 TempJob(4프레임 제한) 대신 Persistent
            const Allocator Keep = Allocator.Persistent;
            var corner = new NativeArray<float>(cornerNow, Keep);

            // 1) 나무 높이 구간 (crownArea 픽셀 창)
            var crownWin = new int4(crownArea.xMin * Scale, crownArea.yMin * Scale, crownArea.width * Scale, crownArea.height * Scale);
            var crown = new NativeArray<uint>(crownWin.z * crownWin.w, Keep, NativeArrayOptions.UninitializedMemory);
            var trees = GatherTrees(Grow(crownArea, 3, w, h), cornerNow, woodLeft);
            int treeCount = trees.Length;
            var buildings = GatherBuildings(crownArea, cornerNow);
            var profiles = new NativeArray<float2>(_profiles, Keep);
            var radius = new NativeArray<float>(_radius, Keep);
            var splat = new SplatJob
            {
                Trees = trees.AsArray(), Buildings = buildings, Profiles = profiles, Radius = radius, P = ProfileCells,
                Crown = crown, Win = crownWin, Cs = _map.CellSize, Half = new float2(_map.HalfWidth, _map.HalfHeight),
            }.Schedule();

            var tileReach = TileReach(cornerNow, reach, shade);

            // 2) 햇빛·AO 날값 (shade 둘레 1픽셀 더: 흐림용)
            int rx0 = math.max(shade.xMin * Scale - 1, 0), ry0 = math.max(shade.yMin * Scale - 1, 0);
            int rx1 = math.min(shade.xMax * Scale + 1, _texW), ry1 = math.min(shade.yMax * Scale + 1, _texH);
            var rawWin = new int4(rx0, ry0, rx1 - rx0, ry1 - ry0);
            var raw = new NativeArray<byte>(rawWin.z * rawWin.w * 2, Keep, NativeArrayOptions.UninitializedMemory);
            var shadeJob = new ShadeJob
            {
                Corner = corner, MapW = w, MapH = h, Cs = _map.CellSize, Half = new float2(_map.HalfWidth, _map.HalfHeight),
                Crown = crown, CrownWin = crownWin, Raw = raw, RawWin = rawWin, MaxH = maxH,
                TileReach = tileReach, TilesX = (w + Tile - 1) / Tile,
            }.Schedule(rawWin.w, 8, splat);

            // 3) 3×3 흐림 → shade 픽셀 창 (텍스처에는 Finish 가 넣는다)
            var outWin = new int4(shade.xMin * Scale, shade.yMin * Scale, shade.width * Scale, shade.height * Scale);
            var output = new NativeArray<byte>(outWin.z * outWin.w * 2, Keep, NativeArrayOptions.UninitializedMemory);
            var handle = new BlurJob { Raw = raw, RawWin = rawWin, Out = output, OutWin = outWin }.Schedule(outWin.w, 8, shadeJob);
            return new BakeRun
            {
                Handle = handle, Out = output, OutWin = outWin, TreeCount = treeCount,
                Free = () =>
                {
                    corner.Dispose(); crown.Dispose(); trees.Dispose(); buildings.Dispose(); profiles.Dispose(); radius.Dispose();
                    tileReach.Dispose(); raw.Dispose(); output.Dispose();
                },
            };
        }

        /// <summary>굽기를 끝내고 (안 끝났으면 기다림) 텍스처에 넣는다.</summary>
        private void Finish(BakeRun run)
        {
            run.Handle.Complete();
            var px = Texture.GetPixelData<byte>(0);
            int stride = run.OutWin.z * 2;
            for (int row = 0; row < run.OutWin.w; row++)
                NativeArray<byte>.Copy(run.Out, row * stride, px, ((run.OutWin.y + row) * _texW + run.OutWin.x) * 2, stride);
            run.Free();
            Texture.Apply(false, false);   // 길이 지어지면 부분만 다시 굽도록 읽기 가능하게 둔다
        }

        /// <summary>
        /// 구역(Tile×Tile칸)마다 "이 구역 픽셀로 오는 광선이 지나는 해 쪽 구역들의 가장 높은 가림" (땅 + 숲이면 나무 키).
        /// 광선이 이보다 높아지면 더 가릴 것이 없으니 걷기를 멈춘다 (평지 풀밭은 한두 걸음).
        /// 나무는 칸 밖으로 수관이 2칸까지 나오므로 구역 둘레 2칸까지 본다.
        /// 굽는 사각형 shade 가 걸친 구역만 채운다 (맵 전체를 훑으면 작은 건물 하나에도 늘 같은 큰 시간이 든다). 나머지 구역은 0 이고 읽지 않는다.
        /// </summary>
        private NativeArray<float> TileReach(NativeArray<float> corner, int reach, RectInt shade)
        {
            int w = _map.Width, h = _map.Height, w1 = w + 1;
            int tw = (w + Tile - 1) / Tile, th = (h + Tile - 1) / Tile;
            int n = reach / Tile + 1;
            // 채울 구역 (흐림용 1픽셀 둘레까지) 과, 거기로 오는 광선이 지나는 해 쪽 구역까지 넓힌 범위
            int rx0 = math.max(shade.xMin - 1, 0) / Tile, rx1 = math.min(shade.xMax, w - 1) / Tile;
            int ry0 = math.max(shade.yMin - 1, 0) / Tile, ry1 = math.min(shade.yMax, h - 1) / Tile;
            int sx0 = ToSunX < 0 ? math.max(rx0 - n, 0) : rx0, sx1 = ToSunX < 0 ? rx1 : math.min(rx1 + n, tw - 1);
            int sy0 = ToSunZ < 0 ? math.max(ry0 - n, 0) : ry0, sy1 = ToSunZ < 0 ? ry1 : math.min(ry1 + n, th - 1);
            var tileMax = new float[tw * th];
            for (int i = 0; i < tileMax.Length; i++) tileMax[i] = float.MinValue;
            for (int y = math.max(sy0 * Tile - 2, 0); y < math.min((sy1 + 1) * Tile + 2, h); y++)
                for (int x = math.max(sx0 * Tile - 2, 0); x < math.min((sx1 + 1) * Tile + 2, w); x++)
                {
                    int k = y * w1 + x;
                    float g = math.max(math.max(corner[k], corner[k + 1]), math.max(corner[k + w1], corner[k + w1 + 1]));
                    float top = g + (_map[x, y] == TerrainType.Forest ? TreeTop : 0f);
                    // 이 칸을 둘레 2칸 안에 두는 구역들 (보통 하나, 경계 가까이면 둘·넷)
                    int ty1 = math.min((y + 2) / Tile, th - 1), tx1 = math.min((x + 2) / Tile, tw - 1);
                    for (int ty = math.max(y - 2, 0) / Tile; ty <= ty1; ty++)
                        for (int tx = math.max(x - 2, 0) / Tile; tx <= tx1; tx++)
                            tileMax[ty * tw + tx] = math.max(tileMax[ty * tw + tx], top);
                }
            // 건물 원기둥 꼭대기도 가림 (구역 둘레 2칸 여유는 나무와 같게)
            foreach (var b in _buildings)
            {
                var blk = BuildingBlock(b.z);
                float top = TerrainRenderer.HeightAt(corner, w, h, _map.CellSize, b.xy) + blk.y;
                var c0 = _map.CellOf(b.xy - blk.x);
                var c1 = _map.CellOf(b.xy + blk.x);
                for (int ty = math.max((c0.y - 2) / Tile, 0); ty <= math.min((c1.y + 2) / Tile, th - 1); ty++)
                    for (int tx = math.max((c0.x - 2) / Tile, 0); tx <= math.min((c1.x + 2) / Tile, tw - 1); tx++)
                        tileMax[ty * tw + tx] = math.max(tileMax[ty * tw + tx], top);
            }
            var result = new NativeArray<float>(tw * th, Allocator.Persistent);
            for (int ty = ry0; ty <= ry1; ty++)
                for (int tx = rx0; tx <= rx1; tx++)
                {
                    float m = float.MinValue;
                    // 광선이 지나는 해 쪽 구역들 (해 방향 부호를 따라 n 구역까지)
                    int x0 = ToSunX < 0 ? tx - n : tx, x1 = ToSunX < 0 ? tx : tx + n;
                    int y0 = ToSunZ < 0 ? ty - n : ty, y1 = ToSunZ < 0 ? ty : ty + n;
                    for (int y = math.max(y0, 0); y <= math.min(y1, th - 1); y++)
                        for (int x = math.max(x0, 0); x <= math.min(x1, tw - 1); x++) m = math.max(m, tileMax[y * tw + x]);
                    result[ty * tw + tx] = m;
                }
            return result;
        }

        // ---------- 나무 자리 (ForestRenderer.PlaceTrees) ----------

        private struct TreeSpot
        {
            public float2 Pos;
            public float Base, Size, Yaw;
            public int Kind;
        }

        /// <summary>칸 사각형 area 안에 서는 나무·덤불 (숲 그리기와 같은 자리).</summary>
        private NativeList<TreeSpot> GatherTrees(RectInt area, NativeArray<float> corner, Func<int, int, float> woodLeft)
        {
            _placeBuffer.Clear();
            ForestRenderer.PlaceTrees(_map, area, woodLeft, _placeBuffer);
            var list = new NativeList<TreeSpot>(math.max(_placeBuffer.Count, 1), Allocator.Persistent);
            float cs = _map.CellSize;
            foreach (var t in _placeBuffer)
                list.Add(new TreeSpot { Pos = t.Pos, Base = TerrainRenderer.HeightAt(corner, _map.Width, _map.Height, cs, t.Pos), Size = t.Size, Yaw = t.Yaw, Kind = t.Kind });
            return list;
        }

        // ---------- 나무 모양 (위에서 본 높이 구간) ----------

        /// <summary>
        /// 종류마다 nature.bytes LOD1 메시(기본 줌에 그리는 것)를 키 1 로 줄여, 위에서 본 P×P 격자 칸마다 메시가 차지하는 높이 아래·위를 잰다.
        /// 삼각형을 촘촘히 점으로 찍어 채운다. 모델이 없으면 둥근 수관으로 대신한다.
        /// </summary>
        private static void BuildProfiles()
        {
            if (_profiles != null) return;
            int P = ProfileCells;
            _profiles = new float2[Species * P * P];
            _radius = new float[Species];
            Dictionary<string, NatureModel> models = null;
            try { models = NatureModels.Shared; } catch (Exception e) { Debug.LogWarning($"[그림자] nature.bytes 를 읽지 못함: {e.Message}"); }
            for (int k = 0; k < Species; k++)
            {
                for (int i = 0; i < P * P; i++) _profiles[k * P * P + i] = new float2(1e6f, -1e6f);
                if (models == null || !models.TryGetValue(ForestRenderer.ModelNames[k] + "@1", out var m))
                {
                    _radius[k] = 0.35f;   // 둥근 수관 (키 0.35~1)
                    for (int gy = 0; gy < P; gy++)
                        for (int gx = 0; gx < P; gx++)
                        {
                            float2 u = (new float2(gx, gy) + 0.5f) / P * 2f - 1f;
                            float d2 = math.lengthsq(u);
                            if (d2 > 1f) continue;
                            float half = math.sqrt(1f - d2) * 0.32f;
                            _profiles[k * P * P + gy * P + gx] = new float2(0.67f - half, 0.67f + half);
                        }
                    continue;
                }
                m = ForestRenderer.ShapeOf(m, k);   // 화면에 그리는 모양과 같게 (넓힌 수관, 키 1)
                float inv = 1f / m.Height, r = 0.05f;
                foreach (var v in m.Positions) r = math.max(r, math.max(math.abs(v.x), math.abs(v.z)) * inv);
                r *= 1.02f;
                _radius[k] = r;
                float cell = 2f * r / P;
                var idx = m.Indices;
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    float3 a = (float3)m.Positions[idx[t]] * inv, b = (float3)m.Positions[idx[t + 1]] * inv, c = (float3)m.Positions[idx[t + 2]] * inv;
                    float edge = math.max(math.distance(a.xz, b.xz), math.max(math.distance(b.xz, c.xz), math.distance(c.xz, a.xz)));
                    int n = math.clamp((int)math.ceil(edge / (cell * 0.5f)), 1, 64);
                    for (int i = 0; i <= n; i++)
                        for (int j = 0; j <= n - i; j++)
                        {
                            float3 q = a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
                            int gx = (int)math.floor((q.x + r) / cell), gy = (int)math.floor((q.z + r) / cell);
                            if (gx < 0 || gy < 0 || gx >= P || gy >= P) continue;
                            ref var pr = ref _profiles[k * P * P + gy * P + gx];
                            pr = new float2(math.min(pr.x, q.y), math.max(pr.y, q.y));
                        }
                }
            }
        }

        // ---------- 굽기 Job ----------

        /// <summary>높이 구간 한 픽셀 = 아래 16비트 | 위 16비트 (0.01m 단위, +50m). 빈 칸 = 아래 0xffff, 위 0.</summary>
        private const uint EmptyCrown = 0x0000ffffu;
        private static uint Enc(float hm) => (uint)math.clamp((hm + 50f) * 100f, 0f, 65535f);
        private static float Dec(uint q) => q * 0.01f - 50f;

        [BurstCompile]
        private struct SplatJob : IJob
        {
            [ReadOnly] public NativeArray<TreeSpot> Trees;
            [ReadOnly] public NativeArray<float4> Buildings;   // (x, z, 원기둥 반경, 꼭대기 높이)
            [ReadOnly] public NativeArray<float2> Profiles;
            [ReadOnly] public NativeArray<float> Radius;
            public int P;
            public NativeArray<uint> Crown;
            public int4 Win;   // 픽셀 창 (x0, y0, 폭, 높이)
            public float Cs;
            public float2 Half;

            public void Execute()
            {
                for (int i = 0; i < Crown.Length; i++) Crown[i] = EmptyCrown;
                float px = Cs / Scale;
                for (int t = 0; t < Trees.Length; t++)
                {
                    var tr = Trees[t];
                    float r = Radius[tr.Kind] * tr.Size, cell = 2f * Radius[tr.Kind] / P;
                    math.sincos(tr.Yaw, out float s, out float c);
                    int gx0 = (int)math.floor((tr.Pos.x - r + Half.x) / px) - Win.x, gx1 = (int)math.ceil((tr.Pos.x + r + Half.x) / px) - Win.x;
                    int gy0 = (int)math.floor((tr.Pos.y - r + Half.y) / px) - Win.y, gy1 = (int)math.ceil((tr.Pos.y + r + Half.y) / px) - Win.y;
                    gx0 = math.max(gx0, 0); gy0 = math.max(gy0, 0); gx1 = math.min(gx1, Win.z - 1); gy1 = math.min(gy1, Win.w - 1);
                    int pBase = tr.Kind * P * P;
                    for (int gy = gy0; gy <= gy1; gy++)
                        for (int gx = gx0; gx <= gx1; gx++)
                        {
                            float2 d = new float2((Win.x + gx + 0.5f) * px - Half.x, (Win.y + gy + 0.5f) * px - Half.y) - tr.Pos;
                            // 셰이더(Instanced): 세계 = (x c + z s, −x s + z c) → 로컬 = (wx c − wz s, wx s + wz c), 키 1 기준으로
                            float lx = (d.x * c - d.y * s) / tr.Size, lz = (d.x * s + d.y * c) / tr.Size;
                            int ix = (int)math.floor((lx + Radius[tr.Kind]) / cell), iz = (int)math.floor((lz + Radius[tr.Kind]) / cell);
                            if (ix < 0 || iz < 0 || ix >= P || iz >= P) continue;
                            float2 pr = Profiles[pBase + iz * P + ix];
                            if (pr.x > pr.y) continue;
                            int o = gy * Win.z + gx;
                            uint v = Crown[o];
                            uint lo = math.min(v & 0xffffu, Enc(tr.Base + pr.x * tr.Size));
                            uint hi = math.max(v >> 16, Enc(tr.Base + pr.y * tr.Size));
                            Crown[o] = lo | hi << 16;
                        }
                }
                // 건물: 원기둥. 바닥은 땅 속 깊이 잡아(꼭대기 − 30m) 비탈에서도 밑이 뜨지 않게 한다
                for (int b = 0; b < Buildings.Length; b++)
                {
                    float4 bd = Buildings[b];
                    float r = bd.z;
                    int gx0 = math.max((int)math.floor((bd.x - r + Half.x) / px) - Win.x, 0), gx1 = math.min((int)math.ceil((bd.x + r + Half.x) / px) - Win.x, Win.z - 1);
                    int gy0 = math.max((int)math.floor((bd.y - r + Half.y) / px) - Win.y, 0), gy1 = math.min((int)math.ceil((bd.y + r + Half.y) / px) - Win.y, Win.w - 1);
                    uint encLo = Enc(bd.w - 30f), encHi = Enc(bd.w);   // 바닥은 넉넉히 아래로 (아래 높이는 위 높이 − 30m)
                    for (int gy = gy0; gy <= gy1; gy++)
                        for (int gx = gx0; gx <= gx1; gx++)
                        {
                            float2 d = new float2((Win.x + gx + 0.5f) * px - Half.x, (Win.y + gy + 0.5f) * px - Half.y) - bd.xy;
                            if (math.lengthsq(d) > r * r) continue;
                            int o = gy * Win.z + gx;
                            uint v = Crown[o];
                            Crown[o] = math.min(v & 0xffffu, encLo) | math.max(v >> 16, encHi) << 16;
                        }
                }
            }
        }

        [BurstCompile]
        private struct ShadeJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> Corner;
            public int MapW, MapH;
            public float Cs;
            public float2 Half;
            [ReadOnly] public NativeArray<uint> Crown;
            public int4 CrownWin;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Raw;
            public int4 RawWin;
            public float MaxH;
            [ReadOnly] public NativeArray<float> TileReach;
            public int TilesX;

            private float Ground(float2 p) => TerrainRenderer.HeightAt(Corner, MapW, MapH, Cs, p);

            /// <summary>세계 p 픽셀의 나무 높이 구간 (없으면 x > y).</summary>
            private float2 CrownAt(float2 p)
            {
                float px = Cs / Scale;
                int gx = (int)math.floor((p.x + Half.x) / px) - CrownWin.x, gy = (int)math.floor((p.y + Half.y) / px) - CrownWin.y;
                if (gx < 0 || gy < 0 || gx >= CrownWin.z || gy >= CrownWin.w) return new float2(1, 0);
                uint v = Crown[gy * CrownWin.z + gx];
                return v == EmptyCrown ? new float2(1, 0) : new float2(Dec(v & 0xffffu), Dec(v >> 16));
            }

            public void Execute(int row)
            {
                float px = Cs / Scale;
                int gy = RawWin.y + row;
                for (int col = 0; col < RawWin.z; col++)
                {
                    int gx = RawWin.x + col;
                    float2 p = new float2((gx + 0.5f) * px - Half.x, (gy + 0.5f) * px - Half.y);
                    float g0 = Ground(p), h0 = g0 + 0.3f;

                    // 햇빛: 해 쪽으로 반 픽셀씩 걸으며 땅(산·절벽)이 광선보다 높은지, 나무 높이 구간에 광선이 들어가는지
                    float hill = 0f, tree = 0f;
                    int cx = math.clamp((int)math.floor((p.x + Half.x) / Cs), 0, MapW - 1), cy = math.clamp((int)math.floor((p.y + Half.y) / Cs), 0, MapH - 1);
                    float top = math.min(MaxH, TileReach[cy / Tile * TilesX + cx / Tile]);
                    for (int k = 1; k < 256; k++)
                    {
                        float d = k * px * 0.5f, ray = h0 + d * TanSun;   // 반 픽셀 걸음: 흐림을 뺀 뒤 수관 가장자리가 점점이 빠지지 않게
                        if (ray > top || hill >= 1f) break;
                        float2 q = p + new float2(ToSunX, ToSunZ) * d;
                        float rise = Ground(q) - ray;
                        if (rise > 0f) hill = math.max(hill, math.saturate(rise / 1.5f));
                        if (tree < 1f)
                        {
                            float2 cr = CrownAt(q);
                            if (cr.x < ray && ray < cr.y) tree = 1f;
                        }
                    }
                    float sun = (1f - 0.85f * hill) * (1f - 0.82f * tree);   // 잎 사이로 빛이 조금 샌다

                    // 지형 AO: 네 축으로 양쪽 땅 평균이 가운데보다 높으면 오목 (고른 비탈은 0 — 산비탈 전체가 어두워지지 않게)
                    float conc = 0f;
                    for (int a = 0; a < 4; a++)
                    {
                        float2 dir = a == 0 ? new float2(1, 0) : a == 1 ? new float2(0, 1) : a == 2 ? new float2(0.7071f, 0.7071f) : new float2(0.7071f, -0.7071f);
                        for (int ri = 0; ri < 2; ri++)
                        {
                            float r = ri == 0 ? 2f : 5f;
                            float mid = (Ground(p + dir * r) + Ground(p - dir * r)) * 0.5f;
                            conc += math.saturate((mid - g0) / (r * 0.6f));
                        }
                    }
                    conc /= 8f;
                    // 나무 AO: 수관 밑·바로 옆 땅 (가운데 2배 + 1.25m 둘레 8곳)
                    float cover = CrownAt(p).x < CrownAt(p).y ? 2f : 0f;
                    for (int a = 0; a < 8; a++)
                    {
                        math.sincos(a * (math.PI / 4f), out float s, out float c);
                        float2 cr = CrownAt(p + new float2(c, s) * 1.25f);
                        if (cr.x < cr.y) cover += 1f;
                    }
                    float ao = (1f - 0.4f * conc) * (1f - 0.3f * cover / 10f);

                    int o = (row * RawWin.z + col) * 2;
                    Raw[o] = (byte)(math.saturate(sun) * 255f + 0.5f);
                    Raw[o + 1] = (byte)(math.saturate(ao) * 255f + 0.5f);
                }
            }
        }

        /// <summary>AO 만 3×3 텐트 흐림 → 굽는 창(OutWin) 픽셀. 햇빛(R)은 흐리지 않는다: 흐리면 나무 그림자가 이어진 얼룩이 됐다 (R6b, 사용자 요청 2026-12-22). 0.5m 계단은 텍스처 쌍선형 보간이 다듬는다.</summary>
        [BurstCompile]
        private struct BlurJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<byte> Raw;
            public int4 RawWin;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Out;   // OutWin 크기
            public int4 OutWin;

            public void Execute(int row)
            {
                int gy = OutWin.y + row;
                for (int col = 0; col < OutWin.z; col++)
                {
                    int gx = OutWin.x + col;
                    float s1 = 0f, wsum = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = gx + dx - RawWin.x, y = gy + dy - RawWin.y;
                            if (x < 0 || y < 0 || x >= RawWin.z || y >= RawWin.w) continue;
                            float wt = (dx == 0 ? 2f : 1f) * (dy == 0 ? 2f : 1f);
                            int i = (y * RawWin.z + x) * 2;
                            s1 += Raw[i + 1] * wt; wsum += wt;
                        }
                    int o = (row * OutWin.z + col) * 2;
                    Out[o] = Raw[((gy - RawWin.y) * RawWin.z + gx - RawWin.x) * 2];
                    Out[o + 1] = (byte)(s1 / wsum + 0.5f);
                }
            }
        }
    }
}
