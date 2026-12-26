using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 트레일러 이어 찍기 (docs/trailer-plan.md 2장의 장면 번호): 정해진 장면과 카메라 길을 고정 간격으로 한 장씩 PNG 로 저장한다. 게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 게임 시간은 프레임마다 똑같이 (60틱 ÷ fps) 틱만 흐르고 AI 는 돌리지 않는다 → 같은 시드면 싸움이 매번 같다. 실제로 걸린 시간은 그림에 영향을 주지 않는다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.TrailerShots.Run -logFile 로그 -- -scene 6 [-seconds 2] [-from 0] [-fps 30] [-size 1920x1080] [-seed 12345] [-out Logs/TrailerFrames]
    /// -seconds 는 기본 2초 (한 장이 몇 MB 라 길게 찍으면 용량이 크다), -seconds all 이면 장면 끝까지. -from 은 그 시각까지 찍지 않고 진행만 한다.
    /// 결과: out/장면이름/frame_00000.png …, 로그 "[Trailer]" 줄. 같은 장면을 다시 찍으면 그 폴더의 frame_*.png 만 지우고 새로 쓴다.
    /// 화면 글·소리·영상 합치기는 하지 않는다.
    /// </summary>
    public static class TrailerShots
    {
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>카메라 길의 한 점: 시각(초), 줌(게임 범위 12~40), 돌린 각도(도, 기본 방향에서), 보는 자리에서 벗어난 거리(m).</summary>
        struct Key
        {
            public float T, Zoom, Yaw;
            public float2 Offset;
            public Key(float t, float zoom, float yaw = 0f, float x = 0f, float y = 0f) { T = t; Zoom = zoom; Yaw = yaw; Offset = new float2(x, y); }
        }

        /// <summary>장면 하나. Focus 는 프레임마다 보는 자리, Events 는 장면 시각에 한 번씩 하는 일.</summary>
        sealed class Scene
        {
            public string Name;
            public float Length;
            public Key[] Path;
            public System.Func<float, float2> Focus;
            public readonly List<(float T, System.Action Do)> Events = new List<(float, System.Action)>();
            public bool Hud, Fog, Overlay;
        }

        public static void Run()
        {
            var steps = Render();
            int drawn = -1; double since = 0;
            void Step()
            {
                if (!StoreShots.NextFrame(drawn, since)) return;   // 앞 장을 그린 프레임이 끝난 뒤에 (겹침 방지)
                drawn = Time.frameCount; since = EditorApplication.timeSinceStartup;
                int code = 0;
                try { if (steps.MoveNext()) return; }
                catch (System.Exception e) { Debug.LogException(e); code = 1; }
                EditorApplication.update -= Step;
                EditorApplication.Exit(code);
            }
            EditorApplication.update += Step;
        }

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static float Number(string name, string fallback) => float.Parse(Arg(name, fallback), System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// 셰이더 시각(_Time)을 촬영 시각으로 바꾼다. 에디터는 실제 시각을 넣어서, 한 장에 1초씩 걸리면 나무 흔들림·물결·서 있는 동작만 몇십 배로 빨라진다.
        /// </summary>
        sealed class ClockPass : ScriptableRenderPass
        {
            public float Now;
            sealed class Data { public float T; }
            public ClockPass(RenderPassEvent at) { renderPassEvent = at; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                using (var b = graph.AddUnsafePass<Data>("PJ1 Trailer Clock", out var data))
                {
                    data.T = Now;
                    b.AllowPassCulling(false);
                    b.AllowGlobalStateModification(true);
                    b.SetRenderFunc((Data d, UnsafeGraphContext c) => c.cmd.SetGlobalVector("_Time", new Vector4(d.T / 20f, d.T, d.T * 2f, d.T * 3f)));
                }
            }
        }

        static IEnumerator Render()
        {
            int number = int.Parse(Arg("-scene", "6")), fps = int.Parse(Arg("-fps", "30")), seed = int.Parse(Arg("-seed", "12345"));
            int perSecond = Mathf.RoundToInt(1f / SimTime.TickSeconds);
            if (fps <= 0 || perSecond % fps != 0) throw new System.ArgumentException($"-fps 는 {perSecond} 을 나누어떨어지게 하는 수여야 합니다 (예: 30, 60)");
            int ticksPerFrame = perSecond / fps;
            var size = Arg("-size", "1920x1080").Split('x');
            int w = int.Parse(size[0]), h = int.Parse(size[1]);
            UnityEngine.Random.InitState(seed);

            // ── 화면 차리기 (StoreShots 와 같은 순서) ──
            GameHud.ScreenOverride = new Vector2Int(w, h);
            var target = new RenderTexture(w, h, 24) { antiAliasing = 4 };
            var flat = new RenderTexture(w, h, 24);
            var cam = new GameObject("촬영 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = seed, Teams = 4, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units, SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, me, (uint)seed));
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            var forest = root.GetComponentInChildren<ForestRenderer>();
            var props = root.GetComponentInChildren<PropRenderer>();
            var shots = root.GetComponentInChildren<ProjectileRenderer>();
            game.HeightAt = terrain.HeightAt;
            int ticks = 0;
            System.Func<float> clock = () => ticks * SimTime.TickSeconds;
            units.Clock = clock;
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            buildings.Clock = clock;
            var fx = new GameObject("Fx").AddComponent<FxEffects>();
            fx.Init(game);
            var rings = new GameObject("Selection").AddComponent<SelectionRenderer>();
            rings.Init(game, terrain);
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;
            var clocks = new[] { new ClockPass(RenderPassEvent.BeforeRenderingPrePasses), new ClockPass(RenderPassEvent.AfterRenderingPrePasses) };
            void SetClock(ScriptableRenderContext _, Camera c)
            {
                if (c != cam) return;
                foreach (var p in clocks) { p.Now = clock(); c.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(p); }
            }

            // AI·자동 정찰 없이 규칙만 (세워 둔 병력을 AI 가 데려가지 않게)
            void Tick() { field.Tick(); ticks++; fx.Advance(SimTime.TickSeconds); }
            void Advance(float seconds) { for (int i = Mathf.CeilToInt(seconds * perSecond); i > 0; i--) Tick(); }

            var scene = Build(number, game, Advance);
            string dir = Path.Combine(Arg("-out", "Logs/TrailerFrames"), scene.Name);
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "frame_*.png")) File.Delete(old);

            StrategicOverlay overlay = null;
            if (scene.Overlay) { overlay = new GameObject("Strategic Overlay").AddComponent<StrategicOverlay>(); overlay.Init(game, terrain); }
            if (scene.Fog) units.ViewerTeam = me;   // 안개: 우리 시야만
            else
            {
                units.ViewerTeam = -1;
                field.VisionOf(me).RevealAll = true;
                UnitPortrait.ClearFog();
            }
            GameHud hud = null;
            if (scene.Hud) { hud = new GameObject("HUD").AddComponent<GameHud>(); hud.Attach(game); }
            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var redraw = typeof(GameHud).GetMethod("RedrawMinimap", I);
            var onGui = typeof(GameHud).GetMethod("OnGUI", I);
            var events = scene.Events.OrderBy(e => e.T).ToList();

            float from = Number("-from", "0");
            string wanted = Arg("-seconds", "2");
            float seconds = wanted == "all" ? scene.Length - from : math.min(Number("-seconds", "2"), scene.Length - from);
            int first = Mathf.RoundToInt(from * fps), count = Mathf.RoundToInt(seconds * fps);
            if (count <= 0) throw new System.ArgumentException($"찍을 것이 없음: 장면 길이 {scene.Length}초, -from {from}");
            Debug.Log($"[Trailer] 장면 {number} {scene.Name}: {from}초부터 {seconds}초, 초당 {fps}장, {count}장, {w}x{h}, 시드 {seed}");

            var sheet = new Texture2D(w, h, TextureFormat.RGB24, false);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long bytes = 0;
            int next = 0;
            RenderPipelineManager.beginCameraRendering += SetClock;
            try
            {
                for (int f = 0; f < first + count; f++)
                {
                    float t = f / (float)fps;
                    for (; next < events.Count && events[next].T <= t + 1e-4f; next++) events[next].Do();
                    var focus = scene.Focus(t);   // 따라가는 장면은 앞 프레임을 이어받으므로 찍지 않는 프레임에도 부른다
                    if (f >= first)
                    {
                        Draw(focus, t);
                        string file = Path.Combine(dir, $"frame_{f - first:D5}.png");
                        var png = sheet.EncodeToPNG();
                        File.WriteAllBytes(file, png);
                        bytes += png.Length;
                    }
                    for (int i = 0; i < ticksPerFrame; i++) Tick();
                    if (f >= first) yield return null;
                }
            }
            finally { RenderPipelineManager.beginCameraRendering -= SetClock; }

            int alive = Enumerable.Range(0, 4).Sum(t => field.CountAlive((byte)t));
            Debug.Log($"[Trailer] 끝: {count}장, {bytes / 1048576f:F0}MB (한 장 {bytes / 1048576f / count:F1}MB), 한 장에 {watch.Elapsed.TotalSeconds / count:F2}초, 남은 유닛 {alive}, 상태 {Fingerprint(field)} → {Path.GetFullPath(dir)}");
            GameHud.ScreenOverride = null;
            cam.targetTexture = null;
            target.Release();
            flat.Release();

            void Draw(float2 focus, float t)
            {
                var k = At(scene.Path, t);
                rts.SetYaw(RtsCameraController.DefaultYaw + k.Yaw);
                rts.CenterOn(focus + k.Offset);
                cam.orthographicSize = math.clamp(k.Zoom, rts.MinSize, rts.DefaultSize);   // 게임에서 되는 줌만
                terrain.CheckChangesNow();
                terrain.CheckBuildingsNow();
                terrain.SendMessage("FillWalkHeights");
                forest.SendMessage("LateUpdate");
                props.SendMessage("LateUpdate");
                units.SendMessage("LateUpdate");
                shots.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                rings.SendMessage("LateUpdate");
                if (overlay != null) overlay.SendMessage("LateUpdate");
                fx.Draw();
                cam.Render();
                Graphics.Blit(target, flat);
                var prev = RenderTexture.active;
                if (hud != null) redraw.Invoke(hud, null);
                RenderTexture.active = flat;
                if (hud != null)
                    foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                        withGui.Invoke(null, new object[] { hud, new Vector2(-100, -100), type, (System.Action)(() => onGui.Invoke(hud, null)) });
                sheet.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                RenderTexture.active = prev;
            }
        }

        /// <summary>카메라 길에서 시각 t 의 값: 점 사이를 부드럽게 (천천히 출발해 천천히 멈춤).</summary>
        static Key At(Key[] path, float t)
        {
            if (t <= path[0].T) return path[0];
            for (int i = 1; i < path.Length; i++)
            {
                if (t > path[i].T) continue;
                var a = path[i - 1]; var b = path[i];
                float s = math.smoothstep(a.T, b.T, t);
                var o = math.lerp(a.Offset, b.Offset, s);
                return new Key(t, math.lerp(a.Zoom, b.Zoom, s), math.lerp(a.Yaw, b.Yaw, s), o.x, o.y);
            }
            return path[path.Length - 1];
        }

        /// <summary>모든 유닛의 자리·팀으로 만든 값. 같은 인자로 두 번 돌려 이 값이 같으면 싸움이 똑같이 흘렀다.</summary>
        static string Fingerprint(Battlefield field)
        {
            uint hash = 2166136261;
            foreach (var u in field.Units()) hash = (hash ^ math.hash(new float3(u.Position, u.Team))) * 16777619;
            return hash.ToString("x8");
        }

        // ── 장면 ─────────────────────────────────────────────

        static Scene Build(int number, PlayGame game, System.Action<float> advance)
        {
            var field = game.Battlefield;
            var map = field.Terrain;
            byte me = game.PlayerTeam, foe = (byte)(me == 0 ? 1 : 0);
            float2 north = new float2(0, 1), south = new float2(0, -1);

            float2 OpenField(int half)
            {
                int top = int.MinValue; int2 spot = default;
                int edge = math.max(60, half + 2);
                for (int y = edge; y < map.Height - edge; y += 3)
                    for (int x = edge; x < map.Width - edge; x += 3)
                    {
                        var p = map.CenterOf(x, y);
                        if (Enumerable.Range(0, 4).Any(t => math.distance(game.Session.StartOf(t), p) < 100f)) continue;
                        int n = 0;
                        for (int dy = -half; dy <= half; dy += 2)
                            for (int dx = -half; dx <= half; dx += 2)
                                if (map[x + dx, y + dy] == TerrainType.Field) n++;
                        if (n > top) { top = n; spot = new int2(x, y); }
                    }
                return map.CenterOf(spot.x, spot.y);
            }

            List<Entity> Block(UnitType type, byte team, float2 front, float2 facing, int count, int perRow, float gap = 1.2f)
            {
                var side = new float2(facing.y, -facing.x);
                var list = new List<Entity>();
                for (int i = 0; i < count; i++)
                    list.Add(field.Spawn(type, team, map.NearestPassable(front + side * ((i % perRow - (perRow - 1) * 0.5f) * gap) - facing * (i / perRow * gap), type.Stats.Mounted), facing));
                return list;
            }

            float2 Middle(IEnumerable<Entity> list, float2 fallback)
            {
                float2 sum = 0; int n = 0;
                foreach (var u in list) if (field.IsAlive(u)) { sum += field.PositionOf(u); n++; }
                return n > 0 ? sum / n : fallback;
            }

            // 무리를 부드럽게 따라가기 (프레임마다 조금씩 다가감, 아무도 없으면 그 자리에)
            System.Func<float, float2> Follow(System.Func<float2, float2> where, float2 start)
            {
                var at = start; float last = 0f;
                return t => { at = math.lerp(at, where(at), 1f - math.exp(-3f * (t - last))); last = t; return at; };
            }

            switch (number)
            {
                case 1:   // 여는 장면: 창기병 돌격
                {
                    var c = OpenField(16);
                    Block(UnitCatalog.Swordsman, foe, c, south, 90, 30);
                    Block(UnitCatalog.Archer, foe, c + north * 5f, south, 60, 30);
                    var riders = Block(UnitCatalog.Lancer, me, c + south * 22f, north, 72, 24, 1.8f);
                    var foot = Block(UnitCatalog.Swordsman, me, c + south * 30f, north, 120, 30);
                    var s = new Scene { Name = "01_charge", Length = 6f, Focus = _ => c + south * 2f, Path = new[] { new Key(0, 14), new Key(6, 30, 0, 0, 2) } };
                    s.Events.Add((0f, () => { field.IssueAttackMove(riders, c + north * 6f); field.IssueAttackMove(foot, c); }));
                    return s;
                }
                case 2:   // 팀마다 2,000기가 네 방향에서 가운데로
                {
                    var c = OpenField(40);
                    var kinds = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Hammerman, UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman };
                    var fronts = new[] { south, new float2(1, 0), north, new float2(-1, 0) };
                    var armies = new List<List<Entity>>();
                    for (int t = 0; t < 4; t++)
                    {
                        var army = new List<Entity>();
                        for (int k = 0; k < kinds.Length; k++) army.AddRange(Block(kinds[k], (byte)t, c + fronts[t] * (30f + k * 6.6f), -fronts[t], 264, 44, 1.1f));
                        army.AddRange(Block(UnitCatalog.HeavyCavalry, (byte)t, c + fronts[t] * 72f, -fronts[t], 416, 32, 1.8f));
                        armies.Add(army);
                    }
                    foreach (var army in armies) field.IssueAttackMove(army, c);
                    advance(7f);   // 부딪치기 직전부터 찍는다
                    return new Scene { Name = "02_eight_thousand", Length = 10f, Focus = _ => c, Path = new[] { new Key(0, 40, 0, -20, -8), new Key(7, 40, 0, 12, 4), new Key(10, 40, 30, 12, 4) } };
                }
                case 3:   // 부대를 고르고 진형을 바꾼 뒤 공격 (HUD)
                {
                    var c = OpenField(16);
                    var squad = Block(UnitCatalog.Swordsman, me, c, north, 60, 12);
                    squad.AddRange(Block(UnitCatalog.Archer, me, c + south * 7f, north, 60, 12));
                    var roster = field.SquadsOf(me);
                    foreach (var u in squad) roster.EnlistNew(u, _ => true, 0);
                    var enemy = Block(UnitCatalog.Spearman, foe, c + north * 45f, south, 60, 15);
                    advance(1f);
                    var s = new Scene { Name = "03_squad_formation", Length = 10f, Hud = true, Focus = _ => c + north * 3f, Path = new[] { new Key(0, 26) } };
                    s.Events.Add((0.7f, () => game.Selection.SetSelection(squad)));
                    s.Events.Add((1.5f, () => field.ApplyFormation(me, squad, FormationKind.Wedge)));
                    s.Events.Add((4.5f, () => field.ApplyFormation(me, squad, FormationKind.Crane)));
                    s.Events.Add((7.5f, () => { field.IssueAttackMove(squad, c + north * 40f); field.IssueAttackMove(enemy, c); }));
                    return s;
                }
                case 4:   // 언덕을 지키는 부대
                {
                    var start = game.Session.StartOf(me);
                    var high = field.Strategic.Points.Where(p => p.Kind == StrategicKind.HighGround).OrderBy(p => math.distance(p.Position, start)).First().Position;
                    // 올라오는 쪽: 30m 밖이 평평하고 걸을 수 있는 방향 가운데 카메라에 잘 보이는(남쪽에 가까운) 곳
                    float2 down = south; float best = float.MinValue;
                    for (int k = 0; k < 16; k++)
                    {
                        var d = new float2(math.cos(k * math.PI / 8f), math.sin(k * math.PI / 8f));
                        float score = math.dot(d, south);
                        for (float r = 6f; r <= 40f; r += 2f) { var i = map.InfoAt(high + d * r); if (!i.Passable) score -= 3f; else if (r > 26f) score -= i.Elevation; }
                        if (score > best) { best = score; down = d; }
                    }
                    Block(UnitCatalog.Swordsman, me, high + down * 5f, down, 60, 20);
                    Block(UnitCatalog.Longbowman, me, high, down, 60, 20);
                    advance(4f);   // 자리를 잡고 언덕 지킴이 켜질 시간
                    var enemy = new List<Entity>();
                    var s = new Scene { Name = "04_high_ground", Length = 9f, Focus = _ => high + down * 7f, Path = new[] { new Key(0, 26, -20), new Key(9, 22, 25) } };
                    s.Events.Add((0f, () =>
                    {
                        enemy.AddRange(Block(UnitCatalog.Swordsman, foe, high + down * 24f, -down, 90, 18));
                        field.IssueAttackMove(enemy, high);
                    }));
                    return s;
                }
                case 5:   // 보급 수레와 습격
                {
                    var hq = field.PositionOf(field.BuildingsOf(me)[0]);
                    var go = math.normalize(-game.Session.StartOf(me));   // 맵 가운데 쪽
                    var depot = map.NearestPassable(hq + go * 45f);
                    field.SpawnBuilding(BuildingKind.Storehouse, me, depot);
                    var camp = map.NearestPassable(hq + go * 130f);
                    for (float d = 12f; d < 126f; d += 1f)   // 흙길 (3m 너비)
                        for (float side = -1.5f; side <= 1.5f; side += 1f)
                        {
                            var cell = map.CellOf(hq + go * d + new float2(-go.y, go.x) * side);
                            if (map.InBounds(cell.x, cell.y) && map[cell.x, cell.y] == TerrainType.Field) map[cell.x, cell.y] = TerrainType.DirtRoad;
                        }
                    field.RefreshTerrain();
                    var squad = Block(UnitCatalog.Spearman, me, camp, go, 100, 20);
                    var roster = field.SquadsOf(me);
                    foreach (var u in squad) roster.EnlistNew(u, _ => true, 0);
                    float waited = 0f;
                    Entity cart = Entity.Null;
                    bool OnTheWay()
                    {
                        cart = field.SupplyCartsOf(me).FirstOrDefault();
                        return field.IsAlive(cart) && field.CartLoad(cart) > 1f && math.distance(field.PositionOf(cart), depot) > 15f && math.distance(field.PositionOf(cart), hq) > 20f;
                    }
                    for (; waited < 60f && !OnTheWay(); waited += 0.25f) advance(0.25f);
                    if (!OnTheWay()) throw new System.Exception("[Trailer] 60초 동안 길을 떠난 보급 수레가 없음");
                    Debug.Log($"[Trailer] 수레가 길을 떠나기까지 {waited:F1}초");
                    var s = new Scene
                    {
                        Name = "05_supply", Length = 9f, Overlay = true, Path = new[] { new Key(0, 30), new Key(9, 24, 15) },
                        Focus = Follow(at => field.IsAlive(cart) ? field.PositionOf(cart) : at, field.PositionOf(cart)),
                    };
                    s.Events.Add((2.5f, () =>
                    {
                        var at = field.PositionOf(cart);
                        var side = new float2(-go.y, go.x);
                        field.IssueAttack(Block(UnitCatalog.SwordCavalry, foe, map.NearestPassable(at + side * 32f + go * 12f, true), -side, 16, 8, 1.8f), cart);
                    }));
                    return s;
                }
                case 6:   // 산성 공성 (StoreShots battle_1_siege 와 같은 배치)
                {
                    var fort = OpenField(16);
                    field.SpawnBuilding(BuildingKind.Fortress, foe, fort);
                    float r0 = BuildingCatalog.Of(BuildingKind.Fortress).Radius;
                    Block(UnitCatalog.Archer, foe, fort + south * (r0 - 4f), south, 36, 12);
                    Block(UnitCatalog.Swordsman, foe, fort + south * (r0 + 3f), south, 36, 12);
                    var rams = new[] { -4f, 4f }.Select(x => field.SpawnSiege(SiegeKind.Ram, me, fort + new float2(x, -r0 - 14f), north)).ToList();
                    var stones = new[] { -15f, -5f, 5f, 15f }.Select(x => field.SpawnSiege(SiegeKind.Catapult, me, fort + new float2(x, -r0 - 26f), north)).ToList();
                    var assault = Block(UnitCatalog.Swordsman, me, fort + new float2(-9f, -r0 - 17f), north, 60, 12);
                    assault.AddRange(Block(UnitCatalog.Spearman, me, fort + new float2(9f, -r0 - 17f), north, 60, 12));
                    var bows = Block(UnitCatalog.Longbowman, me, fort + new float2(0, -r0 - 23f), north, 40, 20);
                    field.IssueAttackMove(assault, fort + south * r0);
                    field.IssueAttackMove(rams, fort + south * r0);
                    field.IssueAttackMove(bows, fort + south * r0);
                    field.IssueAttackMove(stones, fort);
                    float waited = 0f;   // 첫 돌이 날아가는 순간부터
                    for (; waited < 25f && !stones.Any(x => field.IsAlive(x) && field.CombatOf(x).TimeSinceAttack < 0.1f && field.CombatOf(x).Setup >= SiegeRules.SetupSeconds); waited += SimTime.TickSeconds) advance(SimTime.TickSeconds * 0.5f);
                    Debug.Log($"[Trailer] 투석기 발사까지 {waited:F1}초");
                    return new Scene { Name = "06_siege", Length = 13f, Focus = _ => fort + south * (r0 * 0.6f), Path = new[] { new Key(0, 32), new Key(5, 28), new Key(13, 20, 0, 0, 3) } };
                }
                case 7:   // 정찰대가 안개를 걷고 적을 찾는다
                {
                    var c = OpenField(24);
                    var from = map.NearestPassable(c + new float2(-45f, -20f), true);
                    var to = map.NearestPassable(c + new float2(25f, 10f), true);
                    var scouts = Block(UnitCatalog.ScoutCavalry, me, from, math.normalize(to - from), 5, 5, 2f);
                    Block(UnitCatalog.Spearman, foe, map.NearestPassable(c + new float2(48f, 20f)), math.normalize(from - to), 90, 18);
                    advance(0.5f);
                    var s = new Scene
                    {
                        Name = "07_scouts", Length = 6f, Fog = true, Path = new[] { new Key(0, 34) },
                        Focus = Follow(at => Middle(scouts, at), from),
                    };
                    s.Events.Add((0f, () => field.IssueMove(scouts, to)));
                    return s;
                }
                case 8:   // 병종 상성 셋: 창병-기병, 기병-궁병, 망치병-중갑기병
                {
                    var c = OpenField(30);
                    var spots = new[] { c + new float2(-45f, 0), c, c + new float2(45f, 0) };
                    var s = new Scene { Name = "08_counters", Length = 7f, Focus = t => spots[math.min(2, (int)(t * 3f / 7f))], Path = new[] { new Key(0, 14) } };
                    void Clash(int i, UnitType mine, UnitType theirs, bool iAttack)
                    {
                        var a = Block(mine, me, spots[i] + south * (iAttack ? 13f : 0f), north, 36, 12, mine.Stats.Mounted ? 1.8f : 1.2f);
                        var b = Block(theirs, foe, spots[i] + north * (iAttack ? 0f : 13f), south, 36, 12, theirs.Stats.Mounted ? 1.8f : 1.2f);
                        field.IssueAttackMove(iAttack ? a : b, spots[i] + (iAttack ? north : south) * 4f);
                    }
                    s.Events.Add((0f, () => Clash(0, UnitCatalog.Spearman, UnitCatalog.Lancer, false)));
                    s.Events.Add((7f / 3f, () => Clash(1, UnitCatalog.SwordCavalry, UnitCatalog.Archer, true)));
                    s.Events.Add((14f / 3f, () => Clash(2, UnitCatalog.Hammerman, UnitCatalog.HeavyCavalry, false)));
                    return s;
                }
                case 9:   // 닫는 장면: 행군
                {
                    var c = OpenField(20);
                    var march = new[]
                    {
                        (Units: Block(UnitCatalog.Lancer, me, c + new float2(0, 9f), north, 36, 12, 2.4f), X: 0f),
                        (Units: Block(UnitCatalog.Swordsman, me, c + new float2(-15f, 0), north, 80, 10), X: -15f),
                        (Units: Block(UnitCatalog.Spearman, me, c, north, 80, 10), X: 0f),
                        (Units: Block(UnitCatalog.Longbowman, me, c + new float2(15f, 0), north, 80, 10), X: 15f),
                    };
                    foreach (var (list, x) in march) field.IssueMove(list, c + new float2(x, 70f));
                    advance(1.2f);
                    var foot = march.Skip(1).SelectMany(m => m.Units).ToList();
                    return new Scene { Name = "09_march", Length = 8f, Focus = Follow(at => Middle(foot, at), Middle(foot, c)), Path = new[] { new Key(0, 24), new Key(8, 40, 0, 0, 6) } };
                }
                default: throw new System.ArgumentException($"-scene 은 1~9 (받은 값 {number})");
            }
        }
    }
}
