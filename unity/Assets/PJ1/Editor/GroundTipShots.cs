using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 땅의 칸 정보(<see cref="GameHud.GroundTip"/>)를 지형마다 찍는다. 게임 창 없음, -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.GroundTipShots.Run -logFile 로그 -- -out 폴더 [-sizes 1280x720,1920x1080]
    /// 결과: 크기_지형_ko|en.png, 화면 구석(corner_위왼쪽·위오른쪽·아래)에서 상자가 잘리지 않는지도 찍는다. 로그 "[GroundTip]" 줄에 글.
    /// </summary>
    public static class GroundTipShots
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        public static void Run() => StoreShots.Play(Render());

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static IEnumerator Render()
        {
            AccessibilityOptions.UseForNow(false, 0);
            string dir = Arg("-out", "Logs/GroundTip");
            Directory.CreateDirectory(dir);
            var sizes = PreviewSizes.Of(new Vector2Int(1280, 720), new Vector2Int(1920, 1080));
            GameHud.ScreenOverride = sizes[0];
            var cam = new GameObject("미리보기 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = new RenderTexture(sizes[0].x, sizes[0].y, 24);
            var rts = cam.gameObject.AddComponent<RtsCameraController>();
            rts.SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 31, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            field.VisionOf(game.PlayerTeam).RevealAll = true;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            var drawers = new MonoBehaviour[] { root.GetComponentInChildren<ForestRenderer>(), root.GetComponentInChildren<PropRenderer>(), units };
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var onGui = typeof(GameHud).GetMethod("OnGUI", I);
            var redraw = typeof(GameHud).GetMethod("RedrawMinimap", I);
            for (int i = 0; i < 6; i++) game.Session.Tick();
            var map = field.Terrain;

            // 지형마다 같은 지형이 가장 넓게 둘러싼 칸 (가장자리에서 떨어진 곳)
            int2? Find(System.Func<int, int, bool> match)
            {
                int top = 0; int2? best = null;
                for (int y = 30; y < map.Height - 30; y++)
                    for (int x = 30; x < map.Width - 30; x++)
                    {
                        if (!match(x, y) || map.IsBlocked(x, y)) continue;
                        int n = 0;
                        for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++) if (match(x + dx, y + dy)) n++;
                        if (n > top) { top = n; best = new int2(x, y); }
                    }
                return best;
            }
            bool Is(int x, int y, TerrainType t) => map[x, y] == t;
            bool Water(int x, int y, WaterKind w) => map[x, y] == TerrainType.Valley && map.WaterAt(x, y) == w;
            var spots = new List<(string Name, int2? Cell)>
            {
                ("field", Find((x, y) => Is(x, y, TerrainType.Field))), ("dirtroad", Find((x, y) => Is(x, y, TerrainType.DirtRoad))),
                ("forest", Find((x, y) => Is(x, y, TerrainType.Forest))), ("mountain1", Find((x, y) => Is(x, y, TerrainType.Mountain) && map.MountainLevelAt(x, y) == 1)),
                ("mountain3", Find((x, y) => Is(x, y, TerrainType.Mountain) && map.MountainLevelAt(x, y) == 3)),
                ("mountain5", Find((x, y) => Is(x, y, TerrainType.Mountain) && map.MountainLevelAt(x, y) == 5)),
                ("cliff", Find((x, y) => Is(x, y, TerrainType.Cliff))), ("stream", Find((x, y) => Water(x, y, WaterKind.Stream))),
                ("ford", Find((x, y) => Water(x, y, WaterKind.Ford))), ("canyon", Find((x, y) => Is(x, y, TerrainType.Canyon))),
            };
            foreach (var s in spots) if (s.Cell == null) Debug.Log($"[GroundTip] {s.Name}: 이 지도(시드 31)에 없음");

            void Shot(string name, Vector2Int size, int2 cell, Vector2 mouse, Language language)
            {
                foreach (var d in drawers) d.SendMessage("LateUpdate");
                cam.Render();
                Lang.Use(language);
                hud.ShowGroundTip(cell, mouse);
                redraw.Invoke(hud, null);
                RenderTexture.active = cam.targetTexture;
                foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                    withGui.Invoke(null, new object[] { hud, new Vector2(-100, -100), type, (System.Action)(() => onGui.Invoke(hud, null)) });
                var tex = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"{size.y}_{name}_{(language == Language.English ? "en" : "ko")}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[GroundTip] {size.x}x{size.y} {name}: {GameHud.GroundTip(map, field.VisionOf(game.PlayerTeam), cell)}");
                hud.ShowGroundTip(null, default);
                Lang.Use(Language.Korean);
            }

            foreach (var size in sizes)
            {
                GameHud.ScreenOverride = size;
                cam.targetTexture = new RenderTexture(size.x, size.y, 24);
                foreach (var (name, found) in spots)
                {
                    if (found is not { } cell) continue;
                    var at = map.CenterOf(cell.x, cell.y);
                    cam.orthographicSize = rts.DefaultSize;
                    rts.CenterOn(at);
                    var p = cam.WorldToScreenPoint(new Vector3(at.x, terrain.HeightAt(at), at.y));
                    foreach (var language in new[] { Language.Korean, Language.English })
                    {
                        Shot(name, size, cell, new Vector2(p.x, size.y - p.y), language);
                        yield return null;
                    }
                }
                // 줄이 가장 많은 산 정보를 화면 구석에서: 상자가 화면 밖으로 나가거나 마우스를 덮지 않는지
                var long1 = spots.First(s => s.Name == "mountain3").Cell ?? spots.First(s => s.Cell != null).Cell.Value;
                foreach (var (name, mouse) in new[] { ("corner_topleft", new Vector2(12f, 48f)), ("corner_topright", new Vector2(size.x - 12f, 48f)), ("corner_right", new Vector2(size.x - 12f, size.y * 0.5f)) })
                {
                    Shot(name, size, long1, mouse, Language.English);
                    yield return null;
                }
            }
        }
    }
}
