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

namespace PJ1.EditorTools
{
    /// <summary>
    /// 스팀 스토어 스크린샷 (docs/steam-requirements.md 4장: 1920×1080, 실제 게임 화면만). 그래픽이 바뀌면 다시 돌려 새로 찍는다.
    /// 전투 없는 장면(모든 연령용) 6장과 전투 장면 3장, 그리고 연습 미션 1장(<c>StoreShotsMission</c>, 따로 실행). HUD 가 나오는 장면은 한국어(_ko)·영어(_en) 두 장씩.
    /// 장면마다 무엇을 보여 주는지는 docs/store-shots.md. 게임이 실제로 허락하는 줌(기본 크기 이하)만 쓴다. 게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.StoreShots.Run -logFile 로그 -- -out Logs/StoreShots [-seed 31]
    /// 결과: all_1_base·all_2_base_hud·all_3_march·all_4_bridge·all_5_supply·all_6_land / battle_1_siege·battle_2_big_hud·battle_3_close.png
    /// </summary>
    public static class StoreShots
    {
        const int W = 1920, H = 1080;
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Run() => Play(Render());

        /// <summary>장면을 하나씩 찍고 에디터를 끈다: 에디터 업데이트 한 번에 한 장씩 (한 프레임에 여러 장을 찍으면 그리기가 겹친다).</summary>
        internal static void Play(IEnumerator steps)
        {
            int drawn = -1; double since = 0;
            void Step()
            {
                if (!NextFrame(drawn, since)) return;
                drawn = Time.frameCount; since = EditorApplication.timeSinceStartup;
                int code = 0;
                try { if (steps.MoveNext()) return; }
                catch (System.Exception e) { Debug.LogException(e); code = 1; }
                GameHud.ScreenOverride = null;
                Lang.Use(Language.Korean);
                EditorApplication.update -= Step;
                EditorApplication.Exit(code);
            }
            EditorApplication.update += Step;
        }

        /// <summary>
        /// 앞 장을 그린 프레임이 끝났는지. batchmode 에디터는 update 가 여러 번 돌아도 프레임이 그대로일 때가 있고, 그 사이 또 그리면 앞 장의 유닛·그림자가 겹친다.
        /// 5초 안에 넘어가지 않으면 경고를 남기고 계속한다.
        /// </summary>
        internal static bool NextFrame(int drawn, double since)
        {
            if (drawn < 0 || Time.frameCount != drawn) return true;
            if (EditorApplication.timeSinceStartup - since > 5) { Debug.LogWarning("[촬영] 프레임이 넘어가지 않음: 앞 장과 겹칠 수 있음"); return true; }
            EditorApplication.QueuePlayerLoopUpdate();
            return false;
        }

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        /// <summary>촬영 틀: 판 하나를 실제 화면 코드로 차리고, 시간을 돌리고, 한 장을 찍는다.</summary>
        internal sealed class Rig
        {
            public readonly PlayGame Game;
            public readonly GameHud Hud;
            /// <summary>HUD 와 함께 그릴 다른 화면 (미션 안내 창 등), 찍기 전에 LateUpdate 를 불러 줄 것 (미션 표시 등).</summary>
            public readonly List<MonoBehaviour> Guis = new(), Late = new();
            public Battlefield Field => Game.Battlefield;
            public byte Me => Game.PlayerTeam;

            readonly string _dir = Arg("-out", "Logs/StoreShots");
            readonly RenderTexture _target = new(W, H, 24) { antiAliasing = 4 };
            readonly RenderTexture _flat = new(W, H, 24);   // HUD 는 MSAA 를 푼 그림 위에 그린다
            readonly Camera _cam;
            readonly RtsCameraController _rts;
            readonly TerrainRenderer _terrain;
            readonly UnitRenderer _units;
            readonly ProjectileRenderer _shots;
            readonly MonoBehaviour[] _drawers;
            readonly FxEffects _fx;
            int _ticks;

            public Rig(PlaySession.Options options)
            {
                Directory.CreateDirectory(_dir);
                GameHud.ScreenOverride = new Vector2Int(W, H);
                _cam = new GameObject("촬영 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
                _cam.targetTexture = _target;
                _rts = _cam.gameObject.AddComponent<RtsCameraController>();
                _rts.SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
                _cam.orthographic = true;
                _cam.nearClipPlane = 1f;
                _cam.farClipPlane = 2000f;

                Game = PlayGame.Create(options, _cam);
                var root = PresentationBootstrap.Attach(_cam, Field, Me, out _units, SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, Me, (uint)Game.Session.Seed));
                _units.Game = Game;
                _terrain = root.GetComponentInChildren<TerrainRenderer>();
                _shots = root.GetComponentInChildren<ProjectileRenderer>();
                Game.HeightAt = _terrain.HeightAt;
                _units.ViewerTeam = -1;   // 안개 없이 모두
                UnitPortrait.ClearFog();
                Field.VisionOf(Me).RevealAll = true;
                _units.Clock = () => _ticks * SimTime.TickSeconds;
                var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
                buildings.Init(Game);
                _fx = new GameObject("Fx").AddComponent<FxEffects>();
                _fx.Init(Game);
                Hud = new GameObject("HUD").AddComponent<GameHud>();
                Hud.Attach(Game);
                _drawers = new MonoBehaviour[] { root.GetComponentInChildren<ForestRenderer>(), root.GetComponentInChildren<PropRenderer>(), _units, _shots, buildings };
            }

            public void Advance(float seconds)
            {
                int n = (int)math.ceil(seconds / SimTime.TickSeconds);
                for (int i = 0; i < n; i++) { Game.Session.Tick(); _ticks++; _fx.Advance(SimTime.TickSeconds); }
            }

            public bool EnemyNear(float2 at, float range) => Enumerable.Range(0, Game.Session.Teams).Where(t => t != Me)
                .Any(t => Field.UnitsOf((byte)t).Any(u => math.distance(Field.PositionOf(u), at) < range));

            /// <summary>HUD 없는 한 장.</summary>
            public void Shot(string name, float2 at, float zoom) => Shot(name, at, zoom, null);

            /// <summary>HUD 가 나오는 장면: 같은 순간을 한국어·영어로 한 장씩 (한 프레임에 한 장).</summary>
            public IEnumerator HudShots(string name, float2 at, float zoom)
            {
                foreach (var language in new[] { Language.Korean, Language.English })
                {
                    Shot($"{name}_{(language == Language.English ? "en" : "ko")}", at, zoom, language);
                    yield return null;
                }
            }

            /// <summary>대기 칸·특수 칸 글자는 몇 프레임마다, 또는 인원이 바뀔 때만 새로 만든다: 언어를 바꾼 바로 그 장에 앞 언어가 남지 않게 비운다.</summary>
            void ClearHudTexts()
            {
                typeof(GameHud).GetField("_cardSelected", I).SetValue(Hud, null);
                System.Array.Clear((System.Array)typeof(GameHud).GetField("_scoutTexts", I).GetValue(Hud), 0, ScoutRules.MaxTeams);
            }

            void Shot(string name, float2 at, float zoom, Language? hud)
            {
                _rts.CenterOn(at);
                _cam.orthographicSize = math.min(zoom, _rts.DefaultSize);   // 게임에서 못 보는 줌아웃은 쓰지 않는다
                _terrain.CheckChangesNow();
                _terrain.CheckBuildingsNow();
                _terrain.SendMessage("FillWalkHeights");   // 다리 위를 걷는 높이 (게임에선 Update 가 채우는데 batchmode 에선 돌지 않는다)
                foreach (var d in _drawers.Concat(Late)) d.SendMessage("LateUpdate");
                _fx.Draw();
                _cam.Render();
                Graphics.Blit(_target, _flat);
                var prev = RenderTexture.active;
                if (hud is { } language)
                {
                    Lang.Use(language);
                    ClearHudTexts();
                    typeof(GameHud).GetMethod("RedrawMinimap", I).Invoke(Hud, null);
                    RenderTexture.active = _flat;
                    var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
                    foreach (var gui in Guis.Prepend(Hud))
                    {
                        var onGui = gui.GetType().GetMethod("OnGUI", I);
                        foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                            withGui.Invoke(null, new object[] { Hud, new Vector2(-100, -100), type, (System.Action)(() => onGui.Invoke(gui, null)) });
                    }
                    Lang.Use(Language.Korean);
                    ClearHudTexts();
                }
                RenderTexture.active = _flat;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(_dir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[StoreShots] {name}: {_ticks * SimTime.TickSeconds:0}초, 자리 {at.x:0},{at.y:0}, 줌 {_cam.orthographicSize:0}, 유닛 {_units.DrawnCount}, 투사체 {_shots.DrawnCount}");
                if (name.StartsWith("all_") && (_shots.DrawnCount > 0 || EnemyNear(at, _cam.orthographicSize * 2f)))
                    Debug.LogError($"[StoreShots] {name}: 모든 연령용 장면에 적이나 투사체가 있음");
            }
        }

        static IEnumerator Render()
        {
            // 31: 숲·강·산이 한 화면에 모이는 곳이 있는 지도 (12345 에는 없다, 2026-12-27 지도에서 확인)
            var rig = new Rig(new PlaySession.Options { Seed = int.Parse(Arg("-seed", "31")), Teams = 4, UnitsPerTeam = 0 });
            var game = rig.Game;
            var field = rig.Field;
            byte me = rig.Me;
            var map = field.Terrain;
            void Advance(float seconds) => rig.Advance(seconds);

            // 넓은 들판: 본진·이미 쓴 자리에서 떨어지고 half 칸 안에 들판이 가장 많은 곳
            var used = new List<int2>();
            for (int t = 0; t < game.Session.Teams; t++) used.Add(map.CellOf(game.Session.StartOf(t)));
            float2 OpenField(int half)
            {
                int top = int.MinValue; int2 spot = default;
                for (int y = 60; y < map.Height - 60; y += 3)
                    for (int x = 60; x < map.Width - 60; x += 3)
                    {
                        if (used.Any(s => math.max(math.abs(s.x - x), math.abs(s.y - y)) < 50)) continue;
                        int n = 0;
                        for (int dy = -half; dy <= half; dy += 2)
                            for (int dx = -half; dx <= half; dx += 2)
                                if (map[x + dx, y + dy] == TerrainType.Field) n++;
                        if (n > top) { top = n; spot = new int2(x, y); }
                    }
                used.Add(spot);
                return map.CenterOf(spot.x, spot.y);
            }

            // want 에 가장 가까운, 게임에서도 지을 수 있는 자리에 건물을 세운다: 숲·산·물·다른 건물과 겹치지 않고, 벌목장은 숲·채석장은 산 가까이
            void Place(BuildingKind kind, float2 want)
            {
                var type = BuildingCatalog.Of(kind);
                float r = type.Radius + 1f;
                for (float d = 0f; d <= 40f; d += 2f)
                    for (int k = 0; k < (d == 0f ? 1 : 16); k++)
                    {
                        float a = k * math.PI / 8f;
                        var at = want + d * new float2(math.cos(a), math.sin(a));
                        int2 lo = map.CellOf(at - r), hi = map.CellOf(at + r);
                        bool ok = map.InBounds(lo.x, lo.y) && map.InBounds(hi.x, hi.y)
                            && field.BuildingsOf(me).All(b => math.distance(field.PositionOf(b), at) > field.BuildingOf(b).Radius + r + 1f);
                        for (int y = lo.y; ok && y <= hi.y; y++)
                            for (int x = lo.x; ok && x <= hi.x; x++) ok = EconomyRules.Buildable(map[x, y]);
                        ok = ok && (type.Needs is not ResourceKind need || field.ResourceNear(need, at, type.Radius + EconomyRules.ResourceReach));
                        if (ok) { field.SpawnBuilding(kind, me, at); return; }
                    }
                Debug.LogWarning($"[StoreShots] {kind} 놓을 자리 없음");
            }

            var cast = new List<Entity>();
            List<Entity> Block(UnitType type, byte team, float2 front, float2 facing, int count, int perRow, float gap = 1.2f)
            {
                var side = new float2(facing.y, -facing.x);
                var list = new List<Entity>();
                for (int i = 0; i < count; i++)
                    list.Add(field.Spawn(type, team, front + side * ((i % perRow - (perRow - 1) * 0.5f) * gap) - facing * (i / perRow * gap), facing));
                cast.AddRange(list);
                return list;
            }

            // 찍고 난 장면의 병력을 치운다. 남기면 저절로 앞 부대에 들어가 다음 장면의 부대 카드가 뒤섞이고, 팀 상한 2,000기도 넘는다
            void ClearCast()
            {
                // 공성 병기와 수레(직접 세운 것·저절로 나온 것)는 cast 에 없다: 남으면 다음 장면에서도 쏘고, 번호가 같은 부대를 따라간다
                var machines = Enumerable.Range(0, game.Session.Teams).SelectMany(t => field.UnitsOf((byte)t)).Where(u => field.IsSiege(u) || field.IsSupplyCart(u));
                foreach (var u in cast.Concat(machines).Where(field.IsAlive).ToList()) field.EntityManager.SetComponentData(u, new Health { Value = 0f });
                cast.Clear();
                Advance((EconomyRules.SupplyIntervalTicks + 1) * SimTime.TickSeconds);   // 부대가 죽은 부대원을 빼는 주기 한 번
            }

            // 병종마다 한 부대로 (0 = F1)
            void Enlist(List<Entity> units, int squad) { foreach (var u in units) field.SquadsOf(me).EnlistNew(u, _ => true, squad); }

            var north = new float2(0, 1);
            var south = new float2(0, -1);

            // ── 전투 없는 장면 (모든 연령) ──
            // 1·2 본진 경제
            var hq = field.PositionOf(field.BuildingsOf(me)[0]);
            Place(BuildingKind.Barracks, hq + new float2(-18f, 3f));
            Place(BuildingKind.Stable, hq + new float2(-14f, -16f));
            Place(BuildingKind.Storehouse, hq + new float2(16f, 6f));
            Place(BuildingKind.Farm, hq + new float2(16f, -9f));
            Place(BuildingKind.Farm, hq + new float2(28f, -9f));
            Place(BuildingKind.Lodge, hq + new float2(2f, -20f));
            Place(BuildingKind.LumberCamp, hq + new float2(-4f, 20f));
            Place(BuildingKind.Quarry, hq + new float2(12f, 20f));
            Enlist(Block(UnitCatalog.Spearman, me, hq + new float2(-6f, -27f), south, 24, 8), 0);
            Enlist(Block(UnitCatalog.Swordsman, me, hq + new float2(2f, -12f), south, 24, 8), 1);
            Enlist(Block(UnitCatalog.Archer, me, hq + new float2(6f, -27f), south, 24, 8), 2);
            Enlist(Block(UnitCatalog.SwordCavalry, me, hq + new float2(26f, -20f), south, 12, 6, 2.4f), 3);
            Advance(12f);
            rig.Shot("all_1_base", hq + new float2(2f, -4f), 21f);
            yield return null;
            game.Selection.SetSelection(field.UnitsOf(me).Where(u => field.TypeOf(u) == UnitCatalog.Spearman).ToList());
            for (var two = rig.HudShots("all_2_base_hud", hq + new float2(2f, -4f), 32f); two.MoveNext();) yield return null;
            game.Selection.ClearSelection();
            ClearCast();

            // 6 넓은 땅: 들판·숲·물·산이 한 화면에 고르게 들어오는 곳을 기본 줌으로. 기병 한 무리가 지나간다
            var view = StoreShotSpots.Landscape(map, used);
            var ride = map.NearestPassable(view, true);
            field.IssueMove(Block(UnitCatalog.Lancer, me, ride, north, 48, 8, 2.4f), map.NearestPassable(ride + north * 40f, true));
            Advance(1.2f);
            rig.Shot("all_6_land", view, 40f);
            yield return null;
            ClearCast();

            // 3 행군: 기병이 앞장서고 보병 세 덩어리가 나란히. 처음부터 이동 진형의 자리에 세운다 (다른 줄로 세우면 자리를 다시 잡느라 엉킨다)
            var plain = OpenField(16);
            List<Entity> Column(UnitType type, float2 middle, int count)
            {
                var list = Formation.Grid(count, type.Stats.Radius * 2.4f, north).Select(p => field.Spawn(type, me, middle + p, north)).ToList();
                cast.AddRange(list);
                field.IssueMove(list, list.Select(field.PositionOf).Aggregate((p, q) => p + q) / count + north * 60f);
                return list;
            }
            var march = new[]
            {
                Column(UnitCatalog.Lancer, plain + new float2(0, 7f), 36),
                Column(UnitCatalog.Swordsman, plain + new float2(-8f, -4f), 80),
                Column(UnitCatalog.Spearman, plain + new float2(0, -4f), 80),
                Column(UnitCatalog.Longbowman, plain + new float2(8f, -4f), 80),
            };
            Advance(1.2f);
            var walkers = march.SelectMany(m => m).Select(u => field.PositionOf(u)).ToList();
            rig.Shot("all_3_march", walkers.Aggregate((p, q) => p + q) / walkers.Count, 12f);
            yield return null;
            ClearCast();

            // 4 다리를 건너는 기병: 물이 3~9칸으로 끊기고 양쪽이 들판인 곳
            int bestOpen = -1; int2 near = default, step = default; int width = 0;
            foreach (var d in new[] { new int2(1, 0), new int2(0, 1) })
                for (int y = 60; y < map.Height - 60; y += 2)
                    for (int x = 60; x < map.Width - 60; x += 2)
                    {
                        var p = new int2(x, y);
                        if (map[x, y] == TerrainType.Valley || map[x + d.x, y + d.y] != TerrainType.Valley) continue;
                        int w = 0;
                        while (w <= 10 && map[x + d.x * (w + 1), y + d.y * (w + 1)] == TerrainType.Valley) w++;
                        if (w < 3 || w > 9) continue;
                        var c = p + d * (w / 2);
                        int open = 0;
                        for (int dy = -12; dy <= 12; dy += 2)
                            for (int dx = -12; dx <= 12; dx += 2)
                                if (map[c.x + dx, c.y + dy] == TerrainType.Field) open++;
                                else if (map[c.x + dx, c.y + dy] == TerrainType.Valley) open++;
                                else if (map[c.x + dx, c.y + dy] == TerrainType.Forest) open -= dx - dy > 0 ? 0 : 1;
                        if (open > bestOpen) { bestOpen = open; near = p; step = d; width = w; }
                    }
            if (bestOpen >= 0)
            {
                for (int k = -1; k <= width + 3; k++)
                {
                    var q = near + step * k;
                    if (map[q.x, q.y] == TerrainType.Valley) field.SpawnBuilding(BuildingKind.Bridge, me, map.CenterOf(q.x, q.y));
                }
                float2 a = map.CenterOf(near.x, near.y), b = map.CenterOf(near.x + step.x * (width + 1), near.y + step.y * (width + 1)), go = math.normalize(b - a);
                var riders = Block(UnitCatalog.SwordCavalry, me, a - go * 2f, go, 36, 3, 1.8f);
                riders.AddRange(Block(UnitCatalog.HorseArcher, me, a - go * 26f, go, 24, 3, 1.8f));
                field.IssueMove(riders, b + go * 26f);
                Advance(6f);
                rig.Shot("all_4_bridge", (a + b) * 0.5f, 17f);
                yield return null;
                ClearCast();
            }
            else Debug.LogError("[StoreShots] 다리 놓을 강을 못 찾음");

            // 5 보급: 본진에서 저장소를 지나 앞쪽 부대까지 흙길을 내고, 길을 떠난 수레 행렬
            {
                var go = StoreShotSpots.OpenRoad(map, hq, 135f);
                var side = new float2(-go.y, go.x);
                var depot = map.NearestPassable(hq + go * 45f);
                for (float d = 14f; d < 126f; d += 0.5f)
                    for (float w = -1.5f; w <= 1.5f; w += 0.5f)
                    {
                        var at = hq + go * d + side * (w + 5f * math.smoothstep(38f, 52f, d) * (1f - math.smoothstep(52f, 70f, d)));   // 저장소를 비켜 돌아간다
                        var cell = map.CellOf(at);
                        if (map.InBounds(cell.x, cell.y) && map[cell.x, cell.y] == TerrainType.Field) map[cell.x, cell.y] = TerrainType.DirtRoad;
                    }
                field.RefreshTerrain();
                Place(BuildingKind.Storehouse, depot - side * 5f);
                // 부대 하나에 수레는 두 대까지 (100기마다 한 대) → 네 대가 가려면 200기 부대가 둘
                for (int k = 0; k < 2; k++)
                    Enlist(Block(k == 0 ? UnitCatalog.Spearman : UnitCatalog.Swordsman, me, map.NearestPassable(hq + go * 130f + side * (k * 26f - 13f)), go, 200, 20), 1 + k);
                bool Going(Entity c) => field.IsAlive(c) && field.CartLoad(c) > 1f && math.dot(field.PositionOf(c) - hq, go) > 84f;   // 저장소를 비켜 도는 굽이(38~70m)를 지나 곧은 길
                float slept = 0f;
                for (; slept < 90f && !field.SupplyCartsOf(me).Any(Going); slept += 0.25f) Advance(0.25f);
                Debug.Log($"[StoreShots] 수레가 길을 떠나기까지 {slept:0.0}초, 저절로 떠난 수레 {field.SupplyCartsOf(me).Count(Going)}대");
                var lead = field.SupplyCartsOf(me).Where(Going).Select(c => field.PositionOf(c)).DefaultIfEmpty(hq + go * 86f).First();
                int CartsOfSquad(int squad) => field.SupplyCartsOf(me).Count(c => field.CartSquad(c) == squad);
                for (int squad = 1, k = 1; squad <= 2; squad++)   // 아직 나오지 않은 수레를 길 떠난 수레 뒤에 이어 세운다
                    for (int n = CartsOfSquad(squad); n < SupplyCartRules.MaxPerSquad; n++, k++) field.SpawnSupplyCart(me, hq + go * (math.dot(lead - hq, go) - 5f * k), 100f, squad);
                var escort = Block(UnitCatalog.SwordCavalry, me, lead + side * 6f, go, 12, 2, 2.4f);
                escort.AddRange(Block(UnitCatalog.Spearman, me, lead - side * 5f, go, 24, 2));
                field.IssueMove(escort, hq + go * 120f);
                Advance(1f);
                rig.Shot("all_5_supply", lead - go * 7f, 20f);
                yield return null;
                ClearCast();
            }

            // ── 전투 장면 ──
            // 산성 공격: 능선 위 산성의 서쪽 성문으로 충차와 보병이 비탈을 오르고, 뒤 들판에서 투석기
            var west = new float2(-1, 0);
            if (!(StoreShotSpots.HillFort(map, used) is float2 fort)) throw new System.Exception("[StoreShots] 충차가 성문에 닿는 산성 자리가 없음");
            used.Add(map.CellOf(fort));
            field.SpawnBuilding(BuildingKind.Fortress, 1, fort);
            float r0 = BuildingCatalog.Of(BuildingKind.Fortress).Radius;
            Block(UnitCatalog.Archer, 1, fort + west * (r0 - 4f), west, 36, 9);
            Block(UnitCatalog.Swordsman, 1, fort + new float2(-r0 - 4f, 12f), west, 40, 10);   // 성문 앞은 충차에게 비워 둔다
            Block(UnitCatalog.Swordsman, 1, fort + new float2(-r0 - 4f, -12f), west, 40, 10);
            var rams = new[] { -3f, 3f }.Select(w => field.SpawnSiege(SiegeKind.Ram, 0, fort + new float2(-r0 - 4f, w), -west)).ToList();
            var stones = new[] { -15f, -5f, 5f, 15f }.Select(w => field.SpawnSiege(SiegeKind.Catapult, 0, fort + new float2(-r0 - 29f, w), -west)).ToList();
            var assault = Block(UnitCatalog.Swordsman, 0, fort + new float2(-r0 - 15f, 12f), -west, 120, 18);
            assault.AddRange(Block(UnitCatalog.Spearman, 0, fort + new float2(-r0 - 15f, -12f), -west, 120, 18));
            var bows = Block(UnitCatalog.Longbowman, 0, fort + new float2(-r0 - 23f, 0), -west, 90, 30);
            field.IssueAttackMove(assault, fort + west * r0);
            field.IssueAttackMove(rams, fort + west * r0);
            field.IssueAttackMove(bows, fort + west * r0);
            field.IssueAttackMove(stones, fort);
            bool Fired(Entity e, float ago) => field.IsAlive(e) && field.CombatOf(e).TimeSinceAttack < ago;
            var keep = field.BuildingsOf(1).OrderBy(b => math.distance(field.PositionOf(b), fort)).First();
            float waited = 0f; bool rammed = false;   // 보병이 맞붙은 뒤(3초) 돌이 막 날아갈 때. 충차를 기다리지 않는다: 오래 끌면 산성이 무너지고 지키는 병력도 없다
            for (; waited < 15f; waited += SimTime.TickSeconds)
            {
                rammed |= rams.Any(x => Fired(x, 0.1f));
                if (waited >= 3f && stones.Any(x => Fired(x, 0.1f) && field.CombatOf(x).Setup >= SiegeRules.SetupSeconds)) break;
                Advance(SimTime.TickSeconds * 0.5f);
            }
            Advance(0.35f);   // 돌이 날아가는 중
            bool stands = field.IsBuilding(keep) && field.HealthOf(keep) > 0f;
            Debug.Log($"[StoreShots] 투석기 발사까지 {waited:0.0}초, 충차 닿음 {rammed}, 산성 체력 {(stands ? field.HealthOf(keep) : 0f):0}, 지키는 병력 {field.UnitsOf(1).Count(u => math.distance(field.PositionOf(u), fort) < 40f)}기");
            if (!stands) Debug.LogError("[StoreShots] battle_1_siege: 산성이 이미 무너짐");
            rig.Shot("battle_1_siege", fort + west * (r0 + 2f), 24f);
            yield return null;
            ClearCast();

            // 큰 전투: 우리와 빨강이 넓게 맞붙고 나머지 두 팀이 양옆에서 들이친다 (약 4,000기). 앞 장면의 병력이 섞이지 않게 떨어진 들판에서
            var center = OpenField(40);
            var kinds = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Hammerman, UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman };
            var fronts = new[] { south, north, new float2(1, 0), new float2(-1, 0) };
            var mine = new List<Entity>();
            for (int t = 0; t < 4; t++)
            {
                bool main = t < 2;
                int perRow = main ? 64 : 30;
                float near0 = main ? 7f : 46f;   // 옆에서 오는 두 팀은 전선 끝에서 만난다
                var side = new float2(-fronts[t].y, fronts[t].x);
                var army = new List<Entity>();
                for (int k = 0; k < kinds.Length; k++)
                {
                    var row = Block(kinds[k], (byte)t, center + fronts[t] * (near0 + k * 3f * 1.1f), -fronts[t], perRow * 3, perRow, 1.1f);
                    if (t == me) Enlist(row, k);
                    army.AddRange(row);
                }
                foreach (float wing in main ? new[] { -44f, 44f } : new[] { 0f })
                    army.AddRange(Block(UnitCatalog.HeavyCavalry, (byte)t, center + fronts[t] * (main ? 12f : near0 + 24f) + side * wing, -fronts[t], 60, 10, 2f));
                field.IssueAttackMove(army, center);
                if (t == me) mine = army;
            }
            Advance(6f);
            game.Selection.SetSelection(mine.Take(192).Where(field.IsAlive).ToList());
            for (var two = rig.HudShots("battle_2_big_hud", center, 40f); two.MoveNext();) yield return null;
            game.Selection.ClearSelection();
            Advance(2f);
            // 가장 치열한 곳: 방금 때린 유닛이 둘레 10m 에 가장 많은 자리
            var busy = Enumerable.Range(0, 4).SelectMany(t => field.UnitsOf((byte)t)).Where(u => Fired(u, 0.6f)).Select(u => field.PositionOf(u))
                .Where(p => math.distance(p, center) < 70f).ToList();
            var hot = busy.Where((_, i) => i % 5 == 0).OrderByDescending(p => busy.Count(q => math.distancesq(p, q) < 100f)).DefaultIfEmpty(center).First();
            Debug.Log($"[StoreShots] 싸우는 중 {busy.Count}기");
            rig.Shot("battle_3_close", hot, 14f);
            yield return null;
        }
    }

    /// <summary>스크린샷 자리 고르기 (지형만 보는 계산).</summary>
    public static class StoreShotSpots
    {
        /// <summary>들판·숲·물·산이 모두 넉넉히 들어오는 자리: 반지름 32칸(64m, 기본 줌 화면 폭의 절반쯤) 안의 넓이 비율이 목표에 가장 고르게 찬 곳. 가장 모자란 것을 두 배로 친다.</summary>
        public static float2 Landscape(TerrainMap map, IReadOnlyList<int2> avoid)
        {
            const int half = 32;
            float best = -1f; int2 spot = new int2(map.Width / 2, map.Height / 2);
            for (int y = 80; y < map.Height - 80; y += 4)
                for (int x = 80; x < map.Width - 80; x += 4)
                {
                    if (avoid.Any(a => math.max(math.abs(a.x - x), math.abs(a.y - y)) < 90)) continue;
                    int field = 0, forest = 0, water = 0, hill = 0, all = 0;
                    for (int dy = -half; dy <= half; dy += 3)
                        for (int dx = -half; dx <= half; dx += 3)
                        {
                            if (dx * dx + dy * dy > half * half) continue;
                            all++;
                            switch (map[x + dx, y + dy])
                            {
                                case TerrainType.Field: field++; break;
                                case TerrainType.Forest: forest++; break;
                                case TerrainType.Valley: water++; break;
                                case TerrainType.Mountain: case TerrainType.Cliff: hill++; break;
                            }
                        }
                    float f = math.min(1f, field / (all * 0.35f)), w = math.min(1f, water / (all * 0.10f)), t = math.min(1f, forest / (all * 0.20f)), h = math.min(1f, hill / (all * 0.15f));
                    float score = f + w + t + h + 2f * math.min(math.min(f, w), math.min(t, h));
                    if (score > best) { best = score; spot = new int2(x, y); }
                }
            return map.CenterOf(spot.x, spot.y);
        }

        /// <summary>
        /// 산성 자리: 게임의 짓기 규칙(한가운데 산 3단계, 둘레 2단계부터)에 맞고, 산 1단계까지만 오르는 충차가 서쪽 성문에 닿으며,
        /// 그 앞이 들판으로 트인 곳. 화면 뒤쪽이 되는 동쪽에 물이 보이면 더 좋다. 없으면 null.
        /// </summary>
        public static float2? HillFort(TerrainMap map, IReadOnlyList<int2> avoid)
        {
            var type = BuildingCatalog.Fortress;
            int reach = (int)math.ceil(type.Radius / map.CellSize);
            bool Low(int x, int y) => map.IsPassable(x, y) && map[x, y] != TerrainType.Forest && map.MountainLevelAt(x, y) <= SiegeRules.RamMaxClimb;
            bool Fits(int cx, int cy)
            {
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        var gap = math.max(new float2(math.abs(dx), math.abs(dy)) - 0.5f, 0f) * map.CellSize;
                        if (math.length(gap) <= type.Radius && !EconomyRules.MountainBuildable(map.MountainLevelAt(cx + dx, cy + dy), type.MinMountainLevel, dx == 0 && dy == 0)) return false;
                    }
                return true;
            }
            float best = 0f; float2? spot = null;
            for (int y = 40; y < map.Height - 40; y++)
                for (int x = 40; x < map.Width - 40; x++)
                {
                    if (map.MountainLevelAt(x, y) < type.MinMountainLevel || !Low(x - 6, y - 2) || !Low(x - 6, y + 2)) continue;   // 충차 두 대가 설 자리
                    if (avoid.Any(a => math.max(math.abs(a.x - x), math.abs(a.y - y)) < 45) || !Fits(x, y)) continue;
                    int open = 0, all = 0, water = 0;
                    for (int f = 6; f < 22; f++)
                        for (int w = -11; w <= 11; w++) { all++; if (Low(x - f, y + w)) open++; }
                    for (int f = 8; f < 22; f++)
                        for (int w = -11; w <= 11; w++) if (map[x + f, y + w] == TerrainType.Valley) water++;
                    if (open < all * 0.9f) continue;
                    float score = open / (float)all + math.min(0.25f, water / (float)all);
                    if (score > best) { best = score; spot = map.CenterOf(x, y); }
                }
            return spot;
        }

        /// <summary>from 에서 length 까지 들판이 가장 많이 이어지는 방향 (16방향, 길 양옆 12m 까지 본다).</summary>
        public static float2 OpenRoad(TerrainMap map, float2 from, float length)
        {
            float2 best = new float2(0, 1); int most = int.MinValue;
            for (int k = 0; k < 16; k++)
            {
                var go = new float2(math.cos(k * math.PI / 8f), math.sin(k * math.PI / 8f));
                int score = 0;
                for (float d = 25f; d <= length; d += 3f)
                    for (float w = -12f; w <= 12f; w += 4f)
                    {
                        var c = map.CellOf(from + go * d + new float2(-go.y, go.x) * w);
                        if (!map.InBounds(c.x, c.y)) { score -= 5; continue; }
                        score += map[c.x, c.y] == TerrainType.Field ? 1 : math.abs(w) < 5f ? -4 : 0;
                    }
                if (score > most) { most = score; best = go; }
            }
            return best;
        }
    }
}
