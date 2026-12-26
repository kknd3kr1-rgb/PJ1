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
    /// 전투 없는 장면(모든 연령용) 5장과 전투 장면 3장. 게임이 실제로 허락하는 줌(기본 크기 이하)만 쓴다. 게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.StoreShots.Run -logFile 로그 -- -out Logs/StoreShots [-seed 12345]
    /// 결과: all_1_base·all_2_base_hud·all_3_march·all_4_bridge·all_5_highland / battle_1_siege·battle_2_four_teams_hud·battle_3_close.png
    /// </summary>
    public static class StoreShots
    {
        const int W = 1920, H = 1080;
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Run()
        {
            // 에디터 업데이트 한 번에 한 장씩 (한 프레임에 여러 장을 찍으면 그리기가 겹친다)
            var steps = Render();
            int drawn = -1; double since = 0;
            void Step()
            {
                if (!NextFrame(drawn, since)) return;
                drawn = Time.frameCount; since = EditorApplication.timeSinceStartup;
                int code = 0;
                try { if (steps.MoveNext()) return; }
                catch (System.Exception e) { Debug.LogException(e); code = 1; }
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

        static IEnumerator Render()
        {
            string dir = Arg("-out", "Logs/StoreShots");
            Directory.CreateDirectory(dir);
            GameHud.ScreenOverride = new Vector2Int(W, H);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var flat = new RenderTexture(W, H, 24);   // HUD 는 MSAA 를 푼 그림 위에 그린다
            var cam = new GameObject("촬영 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = int.Parse(Arg("-seed", "12345")), Teams = 4, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units, SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, me, (uint)game.Session.Seed));
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            var forest = root.GetComponentInChildren<ForestRenderer>();
            var props = root.GetComponentInChildren<PropRenderer>();
            var shots = root.GetComponentInChildren<ProjectileRenderer>();
            game.HeightAt = terrain.HeightAt;
            units.ViewerTeam = -1;   // 안개 없이 모두
            UnitPortrait.ClearFog();
            field.VisionOf(me).RevealAll = true;
            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var fx = new GameObject("Fx").AddComponent<FxEffects>();
            fx.Init(game);
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;

            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var redraw = typeof(GameHud).GetMethod("RedrawMinimap", I);
            var onGui = typeof(GameHud).GetMethod("OnGUI", I);

            void Advance(float seconds)
            {
                int n = (int)math.ceil(seconds / SimTime.TickSeconds);
                for (int i = 0; i < n; i++) { game.Session.Tick(); ticks++; fx.Advance(SimTime.TickSeconds); }
            }

            bool EnemyNear(float2 at, float range) => Enumerable.Range(0, game.Session.Teams).Where(t => t != me)
                .Any(t => field.UnitsOf((byte)t).Any(u => math.distance(field.PositionOf(u), at) < range));

            void Shot(string name, float2 at, float zoom, bool withHud = false)
            {
                rts.CenterOn(at);
                cam.orthographicSize = math.min(zoom, rts.DefaultSize);   // 게임에서 못 보는 줌아웃은 쓰지 않는다
                terrain.CheckChangesNow();
                terrain.CheckBuildingsNow();
                terrain.SendMessage("FillWalkHeights");   // 다리 위를 걷는 높이 (게임에선 Update 가 채우는데 batchmode 에선 돌지 않는다)
                forest.SendMessage("LateUpdate");
                props.SendMessage("LateUpdate");
                units.SendMessage("LateUpdate");
                shots.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                fx.Draw();
                cam.Render();
                Graphics.Blit(target, flat);
                var prev = RenderTexture.active;
                if (withHud) redraw.Invoke(hud, null);
                RenderTexture.active = flat;
                if (withHud)
                    foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                        withGui.Invoke(null, new object[] { hud, new Vector2(-100, -100), type, (System.Action)(() => onGui.Invoke(hud, null)) });
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[StoreShots] {name}: {ticks * SimTime.TickSeconds:0}초, 유닛 {units.DrawnCount}, 투사체 {shots.DrawnCount}");
                if (name.StartsWith("all_") && (shots.DrawnCount > 0 || EnemyNear(at, cam.orthographicSize * 2f)))
                    Debug.LogError($"[StoreShots] {name}: 모든 연령용 장면에 적이나 투사체가 있음");
            }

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

            // want 에 가장 가까운, 숲·산·물·다른 건물과 겹치지 않는 자리에 건물을 세운다
            void Place(BuildingKind kind, float2 want)
            {
                float r = BuildingCatalog.Of(kind).Radius + 1f;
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
                        if (ok) { field.SpawnBuilding(kind, me, at); return; }
                    }
                Debug.LogWarning($"[StoreShots] {kind} 놓을 자리 없음");
            }

            List<Entity> Block(UnitType type, byte team, float2 front, float2 facing, int count, int perRow, float gap = 1.2f)
            {
                var side = new float2(facing.y, -facing.x);
                var list = new List<Entity>();
                for (int i = 0; i < count; i++)
                    list.Add(field.Spawn(type, team, front + side * ((i % perRow - (perRow - 1) * 0.5f) * gap) - facing * (i / perRow * gap), facing));
                return list;
            }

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
            for (int i = 0; i < 14; i++) field.Spawn(UnitCatalog.Worker, me, hq + new float2(-10f + i % 7 * 4f, -11f - i / 7 * 2f));
            Block(UnitCatalog.Spearman, me, hq + new float2(-6f, -27f), new float2(0, -1), 24, 8);
            Block(UnitCatalog.Archer, me, hq + new float2(6f, -27f), new float2(0, -1), 24, 8);
            Advance(12f);
            Shot("all_1_base", hq + new float2(2f, -4f), 21f);
            yield return null;
            Shot("all_2_base_hud", hq + new float2(2f, -4f), 32f, withHud: true);
            yield return null;

            // 5 고지를 지키는 부대: 적 정찰병이 오기 전에, 둘레에 적이 없는 고지에서 먼저 찍는다
            var start = game.Session.StartOf(me);
            var points = field.Strategic.Points.Where(p => !EnemyNear(p.Position, 70f)).OrderBy(p => math.distance(p.Position, start)).ToList();
            var high = points.FirstOrDefault(p => p.Label.StartsWith("고지")) ?? points.First();
            Block(UnitCatalog.Swordsman, me, high.Position + new float2(0, -6f), south, 48, 16);
            Block(UnitCatalog.Spearman, me, high.Position + new float2(0, -1f), south, 48, 16);
            Block(UnitCatalog.Archer, me, high.Position + new float2(0, 4f), south, 48, 16);
            Advance(1f);
            Shot("all_5_highland", high.Position, 19f);
            yield return null;

            // 3 행군: 기병이 앞장서고 보병 세 덩어리가 나란히. 진형 이동은 자리를 다시 잡느라 엉켜 보이므로, 줄 맞춰 세워 곧게 걷기 시작할 때 찍는다
            var plain = OpenField(16);
            var march = new[]
            {
                (Units: Block(UnitCatalog.Lancer, me, plain + new float2(0, 9f), north, 36, 12, 2.4f), X: 0f),
                (Units: Block(UnitCatalog.Swordsman, me, plain + new float2(-15f, 0), north, 80, 10), X: -15f),
                (Units: Block(UnitCatalog.Spearman, me, plain, north, 80, 10), X: 0f),
                (Units: Block(UnitCatalog.Longbowman, me, plain + new float2(15f, 0), north, 80, 10), X: 15f),
            };
            foreach (var (list, x) in march) field.IssueMove(list, plain + new float2(x, 60f));
            Advance(1.2f);
            var walkers = march.SelectMany(m => m.Units).Select(u => field.PositionOf(u)).ToList();
            Shot("all_3_march", walkers.Aggregate((p, q) => p + q) / walkers.Count, 14f);
            yield return null;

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
                Shot("all_4_bridge", (a + b) * 0.5f, 17f);
                yield return null;
            }
            else Debug.LogError("[StoreShots] 다리 놓을 강을 못 찾음");

            // ── 전투 장면 ──
            // 산성 공성: 남쪽 성문으로 충차와 보병, 뒤에서 투석기
            var fort = OpenField(16);
            field.SpawnBuilding(BuildingKind.Fortress, 1, fort);
            float r0 = BuildingCatalog.Of(BuildingKind.Fortress).Radius;
            Block(UnitCatalog.Archer, 1, fort + south * (r0 - 4f), south, 36, 12);
            Block(UnitCatalog.Swordsman, 1, fort + south * (r0 + 3f), south, 36, 12);
            var rams = new[] { -4f, 4f }.Select(x => field.SpawnSiege(SiegeKind.Ram, 0, fort + new float2(x, -r0 - 14f), north)).ToList();
            var stones = new[] { -15f, -5f, 5f, 15f }.Select(x => field.SpawnSiege(SiegeKind.Catapult, 0, fort + new float2(x, -r0 - 26f), north)).ToList();
            var assault = Block(UnitCatalog.Swordsman, 0, fort + new float2(-9f, -r0 - 17f), north, 60, 12);
            assault.AddRange(Block(UnitCatalog.Spearman, 0, fort + new float2(9f, -r0 - 17f), north, 60, 12));
            var bows = Block(UnitCatalog.Longbowman, 0, fort + new float2(0, -r0 - 23f), north, 40, 20);
            field.IssueAttackMove(assault, fort + south * r0);
            field.IssueAttackMove(rams, fort + south * r0);
            field.IssueAttackMove(bows, fort + south * r0);
            field.IssueAttackMove(stones, fort);
            float waited = 0f;
            for (; waited < 25f && !stones.Any(s => field.IsAlive(s) && field.CombatOf(s).TimeSinceAttack < 0.1f && field.CombatOf(s).Setup >= SiegeRules.SetupSeconds); waited += SimTime.TickSeconds) Advance(SimTime.TickSeconds * 0.5f);
            Advance(0.35f);   // 돌이 날아가는 중
            Debug.Log($"[StoreShots] 투석기 발사까지 {waited:0.0}초");
            Shot("battle_1_siege", fort + south * (r0 * 0.6f), 24f);
            yield return null;

            // 네 팀 대전투: 팀마다 480기가 네 방향에서 가운데로
            var center = OpenField(24);
            var kinds = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Hammerman, UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman };
            var fronts = new[] { new float2(0, -1), new float2(1, 0), new float2(0, 1), new float2(-1, 0) };
            for (int t = 0; t < 4; t++)
            {
                var army = new List<Entity>();
                for (int k = 0; k < kinds.Length; k++) army.AddRange(Block(kinds[k], (byte)t, center + fronts[t] * (15f + k * 3f * 1.1f), -fronts[t], 66, 22, 1.1f));
                army.AddRange(Block(UnitCatalog.HeavyCavalry, (byte)t, center + fronts[t] * 40f, -fronts[t], 84, 12, 2f));
                field.IssueAttackMove(army, center);
            }
            Advance(8f);
            Shot("battle_2_four_teams_hud", center, 32f, withHud: true);
            yield return null;
            Advance(2f);
            Shot("battle_3_close", center, 17f);
            yield return null;

            GameHud.ScreenOverride = null;
            target.Release();
            flat.Release();
        }
    }
}
