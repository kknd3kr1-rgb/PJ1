using System.Collections.Generic;
using System.IO;
using System.Text;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 실제 장면(지형·숲·소품·유닛·건물) 그리기 시간 측정 (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 4팀 × 팀당 N기(기본 2,000)를 들판 한가운데 네 덩어리로 세우고, 같은 카메라 자리에서 줌마다
    /// 소품 끔 → 켬 → 끔 순서로 cam.Render 한 장당 시간(렌더러 LateUpdate + 그리기 + GPU 끝날 때까지)을 잰다.
    /// 두 번째 "끔" 은 batchmode 에서 그리기 대기열이 쌓이지 않는지 확인용 (첫 "끔" 과 비슷해야 정상).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.ScenePerfProbe.Run -logFile 로그 -- -out 폴더 [-units 2000] [-zooms 40,20] [-frames 30] [-toggle props|silhouettes|softfx] [-cells 512]
    /// softfx: 전투를 2초 돌려 붙게 한 뒤 멈춰 두고, 화면 안 유닛 자리에 효과를 상한(틱마다 FxEffects.MaxSpawnPerTick 번)만큼 계속 띄운다 (끔 = 예전 그림 묶음, 켬 = 부드러운 입자).
    /// 효과만의 CPU 시간(갱신·그리기 준비)은 fx_update_ms·fx_draw_ms 로 따로 적는다. GPU 시간은 한 장 전체 시간에만 들어 있다.
    /// -scene base: 들판 대신 건물 44채(종류 8가지 × 완성·조금 부서짐·많이 부서짐·짓는 중 둘, 산성·평야 성채)를 화면 가운데 모으고 그 둘레와 사이에 유닛을 세운다.
    /// -toggle buildings: 소품은 늘 켜고 건물만 끔→켬→끔으로 바꾼다. 켬 - 끔 = 건물 값. 건물 메시 묶음 수·개체·삼각형을 "[ScenePerf] 건물" 줄에 따로 적는다.
    /// -pairs N (-toggle buildings 와 함께): 줌마다 끔·켬을 한 장씩 번갈아 N쌍 재고, 이웃한 두 장의 차이(켬 - 끔)의 중앙값과 사분위를 "[ScenePerf] 짝" 줄과 pairs.tsv 에 적는다.
    /// 결과: scene_perf.tsv·scene_perf.txt, 단계마다 워밍업 뒤 한 장(stepN_zoomZ_on|off.png), 로그 "[ScenePerf]" 줄.
    /// 그리기 호출·삼각형 기록기 값은 RenderMeshPrimitives(인스턴싱)를 세지 않아 실제보다 훨씬 적다 — 참고만.
    /// (측정 뒤 Finish 에서 읽는 렌더 텍스처는 에디터 업데이트 경계를 넘어 비어 있으므로 저장하지 않는다.)
    /// </summary>
    public static class ScenePerfProbe
    {
        const int W = 1920, H = 1080;
        const int Warmup = 4;
        static int Frames = 30;

        public static void Run()
        {
            try { Measure(); }   // 끝나면 Tick 이 EditorApplication.Exit 를 부른다
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        /// <summary>LateUpdate 를 리플렉션으로 바로 부른다 (편집 모드 SendMessage 는 부를 때마다 'ShouldRunBehaviour' 어서션 로그를 남겨 시간이 부푼다).</summary>
        static void Late(MonoBehaviour b) =>
            b.GetType().GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Invoke(b, null);

        static void Measure()
        {
            string dir = Arg("-out", "Temp/ScenePerfProbe");
            int perTeam = int.Parse(Arg("-units", "2000"));
            Frames = int.Parse(Arg("-frames", "30"));
            var zooms = System.Array.ConvertAll(Arg("-zooms", "40,20").Split(','), float.Parse);
            Directory.CreateDirectory(dir);
            Debug.Log($"[ScenePerf] 그래픽 장치: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), 화면 {W}×{H}");

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("측정 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 4, UnitsPerTeam = 1, MapCells = int.Parse(Arg("-cells", "512")) }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            units.ViewerTeam = -1;   // 안개 없이 모두
            UnitPortrait.ClearFog();
            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            var forest = root.GetComponentInChildren<ForestRenderer>();
            var props = root.GetComponentInChildren<PropRenderer>();
            if (props == null) throw new System.Exception("[ScenePerf] PropRenderer 가 없습니다");
            var map = field.Terrain;

            // 맵 한가운데, 네 팀이 2×2 덩어리 (덩어리마다 1.1m 간격 정사각형, 덩어리 사이 6m)
            var c = map.CenterOf(map.Width / 2, map.Height / 2);
            var types = UnitCatalog.All;
            int side = (int)math.ceil(math.sqrt(perTeam));
            bool baseScene = Arg("-scene", "field") == "base";
            if (baseScene) BaseScene(field, game.PlayerTeam, c, perTeam);
            float gap = 1.1f, block = side * gap;
            for (int t = 0; t < 4 && !baseScene; t++)
            {
                var corner = c + new float2(t % 2 == 0 ? -block - 3f : 3f, t / 2 == 0 ? -block - 3f : 3f);
                for (int i = 0; i < perTeam; i++)
                    field.Spawn(types[i % types.Count], (byte)t, corner + new float2(i % side, i / side) * gap + gap / 2f, new float2(0, t / 2 == 0 ? 1 : -1));
            }
            for (int i = 0; i < 3; i++) { game.Session.Tick(); ticks++; }
            rts.CenterOn(c);
            Debug.Log($"[ScenePerf] 자리 {c}, 팀당 {perTeam}기 × 4팀, 소품 {props.PropCount}개 / 나무 {forest.TreeCount}그루");

            var drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            var batchesRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            var trisRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");

            // -toggle silhouettes: 소품은 늘 켜고 가려진 유닛 실루엣(GraphicsOptions.Silhouettes)을 끔→켬→끔으로 바꾼다
            bool silToggle = Arg("-toggle", "props") == "silhouettes";
            bool fxToggle = Arg("-toggle", "props") == "softfx";
            bool buildingToggle = Arg("-toggle", "props") == "buildings";
            // -speed <배율>: 프레임마다 시뮬레이션도 (1/60초 × 배율)만큼 돌려 함께 잰다 (게임 속도 13-20 성능 확인). 없으면 그리기만.
            float speed = float.Parse(Arg("-speed", "0"), System.Globalization.CultureInfo.InvariantCulture);
            double simMs = 0, simMax = 0; long simTicks = 0; double dropped = 0;
            bool silBefore = GraphicsOptions.Silhouettes, softBefore = FxEffects.SoftMode;
            string what = fxToggle ? "부드러운 효과" : buildingToggle ? "건물" : silToggle ? "실루엣" : "소품";
            FxEffects fx = null;
            var fxSpots = new List<float2>();
            var fxKinds = new[] { FxKind.Hit, FxKind.Sword, FxKind.Heavy, FxKind.Spear, FxKind.Hoof };
            const float FxFrame = 1f / 60f;
            float fxDebt = 0f;
            int fxNext = 0;
            double fxUpdate = 0, fxDraw = 0;
            long fxAlive = 0;
            if (fxToggle)
            {
                fx = new GameObject("Fx").AddComponent<FxEffects>();
                fx.Init(game);
                FxEffects.SoftMode = true;
                cam.orthographicSize = zooms[0];
                int peak = 0;
                for (int i = 0; i < (int)(2f / SimTime.TickSeconds); i++)
                {
                    game.Session.Tick(); ticks++;
                    fx.Advance(SimTime.TickSeconds);
                    peak = math.max(peak, fx.Active);
                }
                foreach (var u in field.Units()) if (math.distance(u.Position, c) < 25f) fxSpots.Add(u.Position);
                if (fxSpots.Count == 0) throw new System.Exception("[ScenePerf] 화면 안에 유닛이 없습니다");
                Debug.Log($"[ScenePerf] 실제 전투 2초 동안 가장 많이 뜬 알 {peak}개, 효과 자리 {fxSpots.Count}곳");
            }
            // 게임 한 프레임(1/60초)만큼: 상한 속도로 효과를 띄운다. 켬·끔 모두 같은 자리·종류·횟수
            void FeedFx()
            {
                fxDebt += FxEffects.MaxSpawnPerTick * FxFrame / SimTime.TickSeconds;
                for (; fxDebt >= 1f; fxDebt -= 1f, fxNext++)
                    fx.Spawn(fxKinds[fxNext % fxKinds.Length], fxSpots[(int)(fxNext * 7919L % fxSpots.Count)], (fxNext & 1) == 0, 1f, new float2(1f, 0f));
            }
            var tsv = new StringBuilder($"zoom\t{(fxToggle ? "softfx" : buildingToggle ? "buildings" : silToggle ? "silhouettes" : "props")}\tunits_drawn\tavg_ms\tmedian_ms\tmax_ms\tmin_ms\tdraw_calls\tbatches\ttris_M{(fxToggle ? "\tfx_update_ms\tfx_draw_ms\tfx_alive" : "")}\n");
            var summary = new StringBuilder();
            terrain.CheckChangesNow();
            if (baseScene) terrain.CheckBuildingsNow();
            // -quality 0|1|2: 저장하지 않고 이 품질 단계로 잰다 (docs/graphics-quality.md)
            if (int.TryParse(Arg("-quality", ""), out int quality))
            {
                camObject.tag = "MainCamera";   // GraphicsOptions.Apply 는 Camera.main 에 넣는다
                GraphicsOptions.UseForNow(quality);
                Debug.Log($"[ScenePerf] 품질 {GraphicsOptions.QualityNames[GraphicsOptions.Quality]} (유니티 단계 {QualitySettings.names[QualitySettings.GetQualityLevel()]})");
            }

            // batchmode 에디터는 프레임이 넘어가지 않으면 Graphics.RenderMeshPrimitives 대기열이 비워지지 않고 쌓인다
            // → 한 장을 에디터 업데이트 한 번(EditorApplication.update)마다 그려 프레임을 넘긴다.
            int pairs = buildingToggle ? int.Parse(Arg("-pairs", "0")) : 0;
            if (pairs > 0) Frames = pairs * 2;
            var pairTsv = new StringBuilder("zoom\tpair\toff_ms\ton_ms\n");
            var order = new List<double>();   // 잰 차례대로 끔, 켬, 끔, 켬 …
            var steps = new List<(float Zoom, bool On)>();
            foreach (float z in zooms) foreach (bool on in pairs > 0 ? new[] { true } : new[] { false, true, false }) steps.Add((z, on));
            int step = 0, frame = 0;
            double sum = 0, max = 0, min = double.MaxValue;
            var samples = new List<double>();
            long dc = 0, bc = 0, tc = 0;
            void Tick()
            {
                try
                {
                    if (step >= steps.Count) { Finish(); return; }
                    var (zoom, on) = steps[step];
                    if (pairs > 0) on = (frame & 1) == 1;   // Warmup 이 짝수라 재는 첫 장은 끔
                    cam.orthographicSize = zoom;
                    if (silToggle) GraphicsOptions.SetSilhouettes(on);
                    if (fxToggle)
                    {
                        if (frame == 0)   // 앞 단계 효과를 비우고 같은 양이 떠 있게 2초치 채운다
                        {
                            FxEffects.SoftMode = on;
                            fx.Advance(10f); fx.Draw();
                            fxDebt = 0f; fxNext = 0;
                            for (int i = 0; i < 120; i++) { fx.Advance(FxFrame); FeedFx(); fx.Draw(); }
                        }
                        FeedFx();
                    }
                    var sw = Stopwatch.StartNew();
                    if (speed > 0f)
                    {
                        int n = game.Session.Advance(speed / 60f); ticks += n;
                        double sm = sw.Elapsed.TotalMilliseconds;
                        if (frame >= Warmup) { simMs += sm; simMax = System.Math.Max(simMax, sm); simTicks += n; dropped += game.Session.DroppedTime; }
                    }
                    DrawTally.Reset();
                    Late(forest);
                    if (on || silToggle || fxToggle || buildingToggle) Late(props);
                    Late(units);
                    if (on || !buildingToggle) Late(buildings);
                    double fx0 = sw.Elapsed.TotalMilliseconds, fx1 = fx0, fx2 = fx0;
                    if (fxToggle)
                    {
                        fx.Advance(FxFrame); fx1 = sw.Elapsed.TotalMilliseconds;
                        fx.Draw(); fx2 = sw.Elapsed.TotalMilliseconds;
                    }
                    cam.Render();
                    AsyncGPUReadback.Request(target, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    if (frame == Warmup || pairs > 0 && frame == Warmup + 1) SavePng($"step{step}_zoom{zoom}_{(on ? "on" : "off")}.png");   // 그린 것이 맞는지 단계마다 한 장
                    if (frame >= Warmup)
                    {
                        sum += ms; samples.Add(ms); if (pairs > 0) order.Add(ms); max = System.Math.Max(max, ms); min = System.Math.Min(min, ms);
                        fxUpdate += fx1 - fx0; fxDraw += fx2 - fx1; if (fxToggle) fxAlive += fx.Active;
                        // 기록기 값은 앞 프레임 것 (워밍업 뒤라 같은 조건)
                        dc = System.Math.Max(dc, drawCalls.LastValue); bc = System.Math.Max(bc, batchesRec.LastValue); tc = System.Math.Max(tc, trisRec.LastValue);
                    }
                    if (++frame < Warmup + Frames) return;
                    double avg = sum / Frames;
                    samples.Sort();
                    double med = samples[samples.Count / 2];
                    tsv.Append($"{zoom}\t{(on ? 1 : 0)}\t{units.DrawnCount}\t{avg:F2}\t{med:F2}\t{max:F2}\t{min:F2}\t{dc}\t{bc}\t{tc / 1e6:F2}{(fxToggle ? $"\t{fxUpdate / Frames:F3}\t{fxDraw / Frames:F3}\t{fxAlive / Frames}" : "")}\n");
                    string line = $"[ScenePerf] 줌 {zoom} {what} {(on ? "켬" : "끔")}: 평균 {avg:F2}ms · 중앙 {med:F2}ms · 최대 {max:F2}ms · 최소 {min:F2}ms, 그린 유닛 {units.DrawnCount} (LOD{units.Lod}), 그리기 호출 {dc} · 배치 {bc} · 삼각형 {tc / 1e6:F2}M (기록기 값은 직접 cam.Render 를 못 세어 참고만) / 인스턴싱 그리기 {DrawTally.Calls}번 · 삼각형 {DrawTally.Triangles / 1e6:F2}M (땅 빼고)";
                    if (speed > 0f) line += $" / 속도 ×{speed}: 시뮬레이션 평균 {simMs / Frames:F2}ms · 최대 {simMax:F2}ms, 프레임당 {(double)simTicks / Frames:F2}틱, 버린 게임 시간 {dropped:F2}초, 게임 시간 {game.Session.GameTime:F1}초, 살아 있는 유닛 {field.Units().Count}";
                    if (fxToggle) line += $" / 효과만: 갱신 {fxUpdate / Frames:F3}ms · 그리기 준비 {fxDraw / Frames:F3}ms · 떠 있는 {(on ? "알" : "그림")} {fxAlive / Frames}개";
                    Debug.Log(line);
                    summary.AppendLine(line);
                    if (pairs > 0)
                    {
                        var off = new List<double>(); var lit = new List<double>(); var gap = new List<double>();
                        for (int i = 0; i + 1 < order.Count; i += 2)
                        {
                            off.Add(order[i]); lit.Add(order[i + 1]); gap.Add(order[i + 1] - order[i]);
                            pairTsv.Append($"{zoom}\t{i / 2}\t{order[i]:F3}\t{order[i + 1]:F3}\n");
                        }
                        off.Sort(); lit.Sort(); gap.Sort();
                        double At(List<double> l, float q) => l[(int)((l.Count - 1) * q)];
                        string pl = $"[ScenePerf] 짝 줌 {zoom}: {gap.Count}쌍, 켬-끔 중앙 {At(gap, 0.5f):F2}ms (사분위 {At(gap, 0.25f):F2} ~ {At(gap, 0.75f):F2}), 끔 중앙 {At(off, 0.5f):F2}ms, 켬 중앙 {At(lit, 0.5f):F2}ms";
                        Debug.Log(pl);
                        summary.AppendLine(pl);
                        File.WriteAllText(Path.Combine(dir, "pairs.tsv"), pairTsv.ToString(), new UTF8Encoding(false));
                        order.Clear();
                    }
                    if (buildingToggle && on)
                    {
                        string b = $"[ScenePerf] 건물: {BuildingTally(buildings)}";
                        Debug.Log(b);
                        summary.AppendLine(b);
                    }
                    step++; frame = 0; sum = 0; samples.Clear(); max = 0; min = double.MaxValue; dc = bc = tc = 0; fxUpdate = fxDraw = 0; fxAlive = 0; simMs = simMax = dropped = 0; simTicks = 0;
                }
                catch (System.Exception e) { Debug.LogException(e); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
            }
            void SavePng(string name)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            void Finish()
            {
                EditorApplication.update -= Tick;
                GraphicsOptions.SetSilhouettes(silBefore);
                FxEffects.SoftMode = softBefore;
                drawCalls.Dispose(); batchesRec.Dispose(); trisRec.Dispose();
                File.WriteAllText(Path.Combine(dir, "scene_perf.tsv"), tsv.ToString(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, "scene_perf.txt"), summary.ToString(), new UTF8Encoding(false));
                Debug.Log($"[ScenePerf] → {Path.GetFullPath(dir)}");
                EditorApplication.Exit(0);
            }
            EditorApplication.update += Tick;
        }

        /// <summary>건물이 많은 본진: 가운데부터 겹치지 않는 가장 가까운 자리에 건물을 하나씩 놓고, 남은 땅에 유닛을 1.1m 간격으로 채운다.</summary>
        static void BaseScene(Battlefield field, byte me, float2 c, int perTeam)
        {
            field.VisionOf(me).RevealAll = true;   // 다른 팀 건물도 그리게
            var placed = new List<(float2 At, float R)>();
            void Put(BuildingKind kind, byte team, float health, float progress)
            {
                var type = BuildingCatalog.Of(kind);
                for (float d = 0f; d < 120f; d += 1f)
                    for (int k = 0; k < 24; k++)
                    {
                        var at = c + d * new float2(math.cos(k * math.PI / 12f), math.sin(k * math.PI / 12f));
                        bool free = true;
                        foreach (var o in placed) if (math.distance(o.At, at) < o.R + type.Radius + 1.5f) { free = false; break; }
                        if (!free) continue;
                        placed.Add((at, type.Radius));
                        bool done = progress >= 1f;
                        var e = field.SpawnBuilding(kind, team, at, done);
                        field.EntityManager.SetComponentData(e, new Health { Value = type.MaxHp * health });
                        if (!done)
                        {
                            var b = field.EntityManager.GetComponentData<Building>(e);
                            b.Progress = progress;
                            field.EntityManager.SetComponentData(e, b);
                        }
                        return;
                    }
                throw new System.Exception($"[ScenePerf] {kind} 놓을 자리가 없습니다");
            }
            var kinds = new[] { BuildingKind.CommandCenter, BuildingKind.Barracks, BuildingKind.Stable, BuildingKind.Storehouse, BuildingKind.Farm, BuildingKind.Lodge, BuildingKind.LumberCamp, BuildingKind.Quarry };
            var states = new[] { (Health: 1f, Progress: 1f), (Health: 0.5f, Progress: 1f), (Health: 0.2f, Progress: 1f), (Health: 1f, Progress: 0.3f), (Health: 1f, Progress: 0.7f) };
            foreach (var fort in new[] { BuildingKind.Fortress, BuildingKind.PlainFort })
            {
                Put(fort, 0, 1f, 1f);
                Put(fort, 1, 0.4f, 1f);
            }
            for (int s = 0; s < states.Length; s++)
                for (int k = 0; k < kinds.Length; k++) Put(kinds[k], (byte)((s + k) % 4), states[s].Health, states[s].Progress);

            var types = UnitCatalog.All;
            var map = field.Terrain;
            int n = 0, want = perTeam * 4;
            for (int ring = 0; n < want && ring < 200; ring++)   // 가운데에서 바깥으로 네모 고리를 넓히며
                for (int y = -ring; y <= ring && n < want; y++)
                    for (int x = -ring; x <= ring && n < want; x += math.abs(y) == ring ? 1 : math.max(1, 2 * ring))
                    {
                        var at = c + new float2(x, y) * 1.1f;
                        var cell = map.CellOf(at);
                        if (!map.InBounds(cell.x, cell.y) || !map.IsPassable(cell.x, cell.y)) continue;
                        bool free = true;
                        foreach (var o in placed) if (math.distance(o.At, at) < o.R + 0.6f) { free = false; break; }
                        if (!free) continue;
                        field.Spawn(types[n % types.Count], (byte)(n % 4), at, new float2(0, 1));
                        n++;
                    }
            Debug.Log($"[ScenePerf] 본진 장면: 건물 {placed.Count}채, 유닛 {n}기");
        }

        /// <summary>방금 그린 건물 메시 묶음(= 그리기 횟수)·개체·삼각형. 옛 판에서도 쓰도록 필드를 이름으로 읽는다.</summary>
        static string BuildingTally(BuildingRenderer buildings)
        {
            const System.Reflection.BindingFlags I = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var batches = (InstanceBatch[])typeof(BuildingRenderer).GetField("_batches", I).GetValue(buildings);
            var meshOf = typeof(InstanceBatch).GetField("_mesh", I);
            int calls = 0, instances = 0; long tris = 0;
            foreach (var b in batches)
            {
                if (b == null || b.Count == 0) continue;
                calls++; instances += b.Count;
                tris += (long)((Mesh)meshOf.GetValue(b)).GetIndexCount(0) / 3 * b.Count;
            }
            return $"그리기 {calls}번 · 개체 {instances} · 삼각형 {tris / 1e6:F2}M (연기는 뺌)";
        }
    }
}
