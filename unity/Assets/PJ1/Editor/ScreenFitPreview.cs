using System;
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
using Object = UnityEngine.Object;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 화면 크기별 점검 (docs/screen-sizes.md): 게임 중 화면에 뜰 수 있는 것을 한꺼번에 띄워 크기 × 글자 크기마다 찍는다.
    /// 첫 게임 안내(또는 미션 안내) + 요충지 승리 줄 + 사령부 없음 경고 + 공격 경고 + 도전과제 알림 + 명령판 설명 상자 + 고른 병사의 체력 막대.
    /// GUI 는 <see cref="HudPreview"/> 의 그리기 방식(WithGui)을 빌려 쓴다. 게임 창 없음, -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.ScreenFitPreview.Run -logFile 로그 -- -out 폴더 [-sizes 1280x720,3840x2160]
    /// 결과: fit_{guide|mission}_{ko|en}_{가로x세로}_{글자 %}.png
    /// </summary>
    public static class ScreenFitPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        public static void Run()
        {
            var steps = Render();   // 한 장마다 에디터 프레임을 넘긴다 (HudTourPreview 와 같은 까닭)
            void Step()
            {
                int code = 0;
                try { if (steps.MoveNext()) return; }
                catch (Exception e) { Debug.LogException(e); code = 1; }
                EditorApplication.update -= Step;
                EditorApplication.Exit(code);
            }
            EditorApplication.update += Step;
        }

        static IEnumerator Render()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-out");
            string dir = at >= 0 && at + 1 < args.Length ? args[at + 1] : "Logs/ScreenFit";
            Directory.CreateDirectory(dir);
            var language = Lang.Current;

            var all = PreviewSizes.Of(new(1280, 720), new(1280, 800), new(1920, 1080), new(2560, 1440), new(3840, 2160), new(2560, 1080), new(3440, 1440));
            var shots = new List<(Vector2Int Size, int Text, Language Language)>();
            foreach (var size in all) foreach (int text in new[] { 0, 2 }) shots.Add((size, text, Language.Korean));
            foreach (var size in all.Where(s => s.y <= 1080)) shots.Add((size, 2, Language.English));   // 글이 가장 긴 경우
            foreach (var step in Game("guide", dir, shots)) yield return step;

            var option = typeof(PlaySession.Options).GetField("Mission", I) as MemberInfo ?? typeof(PlaySession.Options).GetProperty("Mission", I);
            if (option != null && typeof(GameHud).Assembly.GetType("PJ1.Presentation.MissionOverlay") != null)
                foreach (var step in Game("mission", dir, shots.Where(s => s.Size.y <= 1080).ToList())) yield return step;
            else Debug.Log("[ScreenFit] 연습 미션이 아직 없어 미션 안내는 찍지 않음");

            GameHud.ScreenOverride = null;
            AccessibilityOptions.UseForNow(false, 0);
            Lang.Use(language);
        }

        static IEnumerable Game(string kind, string dir, List<(Vector2Int Size, int Text, Language Language)> shots)
        {
            bool mission = kind == "mission";
            var cam = new GameObject("미리보기 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;
            GameHud.ScreenOverride = shots[0].Size;

            object options = new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0, PointVictory = true };
            if (mission)
            {
                options = new PlaySession.Options();
                if (options.GetType().GetField("Mission", I) is { } f) f.SetValue(options, Convert.ChangeType(2, f.FieldType));
                else { var p = options.GetType().GetProperty("Mission", I); p.SetValue(options, Convert.ChangeType(2, p.PropertyType)); }
            }
            var game = PlayGame.Create((PlaySession.Options)options, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            var rings = new GameObject("Selection").AddComponent<SelectionRenderer>();
            rings.Init(game, terrain);
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var start = game.Session.StartOf(me);

            // 다친 병사 12기를 고른다 (체력 막대)
            var men = Enumerable.Range(0, 12).Select(i => field.Spawn(UnitCatalog.Swordsman, me, start + new float2(-6f + i % 6 * 2.4f, -16f - i / 6 * 2.4f), new float2(0, 1))).ToList();
            for (int i = 0; i < men.Count; i++) field.EntityManager.SetComponentData(men[i], new Health { Value = UnitCatalog.Swordsman.Stats.MaxHp * (1f - i * 0.07f) });
            for (int i = 0; i < 60; i++) game.Session.Tick();
            game.Selection.SetSelection(men);

            var guis = new List<MonoBehaviour> { hud };
            if (mission)
            {
                var overlay = typeof(GameHud).Assembly.GetType("PJ1.Presentation.MissionOverlay");
                guis.Add((MonoBehaviour)overlay.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { game }));
            }
            else
            {
                guis.Add(GuideOverlay.Attach(game));
                // 사령부를 잃고 적이 요충지를 절반 넘게 쥔 때: 경고 줄이 가장 많은 순간
                foreach (var b in field.BuildingsOf(me).ToList())
                    if (field.BuildingOf(b).Kind == BuildingKind.CommandCenter) field.EntityManager.SetComponentData(b, new Health { Value = 0f });
                for (int i = 0; i < 2 * Battlefield.VictoryIntervalTicks; i++) game.Session.Tick();
                typeof(Battlefield).GetProperty("PointLeader").SetValue(field, 1);
                typeof(Battlefield).GetProperty("PointHeldSeconds").SetValue(field, 60f);
                Debug.Log($"[ScreenFit] 패배까지 {field.DefeatCountdown(me)}초, 요충지 {field.StrategicHolders.Length}곳");
            }

            var toast = new GameObject("알림").AddComponent<AchievementToast>();
            guis.Add(toast);
            var queue = (AchievementQueue)typeof(AchievementToast).GetField("_queue", I).GetValue(toast);
            var medal = Achievements.All.OrderByDescending(a => AchievementRow.Of(a, true, a.Goal).Name.Length).First();
            queue.Add(AchievementRow.Of(medal, true, medal.Goal));
            queue.Advance(0.01f);
            queue.Advance(1f);   // 다 나타난 때

            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var redraw = typeof(GameHud).GetMethod("RedrawMinimap", I);
            var age = typeof(GameHud).GetField("_alertAge", I);
            foreach (var (size, text, language) in shots)
            {
                Lang.Use(language);
                GameHud.ScreenOverride = size;
                AccessibilityOptions.UseForNow(false, text);
                hud.Alerts.Raise(AlertKind.BaseAttacked, start, Lang.T("본진이 공격받고 있습니다"));
                age.SetValue(hud, 0.3f);
                var target = new RenderTexture(size.x, size.y, 24) { antiAliasing = 1 };
                cam.targetTexture = target;
                cam.orthographicSize = 26f;
                rts.CenterOn(start + new float2(0f, -10f));
                units.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                rings.SendMessage("LateUpdate");
                cam.Render();
                redraw.Invoke(hud, null);
                RenderTexture.active = target;
                var mouse = hud.PanelCell(1).center;   // 명령판 설명 상자
                foreach (var gui in guis)
                    foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                    {
                        var onGui = gui.GetType().GetMethod("OnGUI", I);
                        withGui.Invoke(null, new object[] { hud, mouse, type, (Action)(() => onGui.Invoke(gui, null)) });
                    }
                RenderTexture.active = target;
                var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                string name = $"fit_{kind}_{(language == Language.English ? "en" : "ko")}_{size.x}x{size.y}_{Mathf.RoundToInt(AccessibilityOptions.TextSizes[text] * 100f)}.png";
                File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                cam.targetTexture = null;
                target.Release();
                Object.DestroyImmediate(target);
                Debug.Log($"[ScreenFit] {name}");
                yield return null;
            }

            foreach (var gui in guis) if (gui != null) Object.DestroyImmediate(gui.gameObject);
            Object.DestroyImmediate(rings.gameObject);
            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(cam.gameObject);
            yield return null;
        }
    }
}
