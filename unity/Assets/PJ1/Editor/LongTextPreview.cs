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
    /// 글이 칸을 넘치는지 보는 미리보기: 건설 판, 건물별 명령 판, 군대 명령 판마다 가장 긴 설명 상자를 띄우고, 위쪽 알림에 긴 글을 넣어 찍는다.
    /// GUI 는 <see cref="HudPreview"/> 의 그리기 방식(WithGui)을 빌려 쓴다. 게임 창 없음, -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.LongTextPreview.Run -logFile 로그 -- -out 폴더 [-size 1920x1080] [-pj1lang en] [-text 2]
    /// 결과: long_build·army·army_plain(설명 상자 없이)·건물 이름.png (알림 글은 장마다 다른 것을 넣는다)
    /// </summary>
    public static class LongTextPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            finally { GameHud.ScreenOverride = null; }
            EditorApplication.Exit(code);
        }

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static void Render()
        {
            string dir = Arg("-out", "Temp/LongText");
            Directory.CreateDirectory(dir);
            AccessibilityArgs.Apply();
            var size = Arg("-size", "1920x1080").Split('x').Select(int.Parse).ToArray();
            int W = size[0], H = size[1];
            GameHud.ScreenOverride = new Vector2Int(W, H);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 1 };
            var cam = new GameObject("미리보기 카메라").AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 200 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            var start = game.Session.StartOf(me);
            cam.GetComponent<RtsCameraController>().CenterOn(start);
            cam.orthographicSize = 30f;
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            units.SendMessage("LateUpdate");
            cam.Render();

            FieldInfo F(string name) => typeof(GameHud).GetField(name, I) ?? throw new System.MissingFieldException(nameof(GameHud), name);
            var building = F("_building");
            var count = F("_panelCount");
            var frame = F("_guiFrame");
            var notice = F("_notice");
            var noticeTimer = F("_noticeTimer");
            var tipField = F("_tip");
            var onGui = typeof(GameHud).GetMethod("OnGUI", I);
            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);

            // 위쪽 가운데 알림 칸(300px)에 가장 긴 글부터 차례로
            var notices = new Queue<string>(new[]
            {
                Lang.F($"화면이 느려 속도를 {GameSpeed.FactorText(0.5f)} 로 낮춤"),
                Lang.T("이 판에서는 속도를 바꿀 수 없음"),
                Lang.F($"공성 병기는 {SiegeRules.MaxPerTeam}대까지"),
                Lang.T("보급 경로: 자동 (길 우선)"),
                Lang.F($"{UnitSkills.Patrol.Name}: 쓸 수 있는 유닛이 없음"),
            });

            void Shot(string name, bool tip = true)
            {
                var tips = hud.PanelTips;
                count.SetValue(hud, tips.Count);   // 판의 칸 자리는 단추 수로 정해진다
                int longest = !tip || tips.Count == 0 ? -1 : Enumerable.Range(0, tips.Count).OrderByDescending(i => tips[i].Tip?.Lines.Sum(l => l.Length) ?? 0).First();
                var mouse = longest < 0 ? new Vector2(-100, -100) : hud.PanelCell(longest).center;
                if (notices.Count > 0) notice.SetValue(hud, notices.Dequeue());
                noticeTimer.SetValue(hud, 2f);
                frame.SetValue(hud, -1);   // 같은 프레임에 여러 장을 찍으므로 세어 둔 값을 버린다

                units.SendMessage("LateUpdate");
                cam.Render();
                RenderTexture.active = target;
                foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                    withGui.Invoke(null, new object[] { hud, mouse, type, (System.Action)(() => onGui.Invoke(hud, null)) });
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"long_{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[LongText] {name}: 단추 {tips.Count}개, 알림 \"{notice.GetValue(hud)}\", 설명 상자 {(tipField.GetValue(hud) == null ? "없음" : "있음")}");
            }

            game.Selection.ClearSelection();
            Shot("build");
            game.Selection.SelectArmy();
            Shot("army");
            Shot("army_plain", tip: false);   // 설명 상자가 가리는 진형 단추

            game.Selection.ClearSelection();
            var kinds = new[] { BuildingKind.CommandCenter, BuildingKind.Barracks, BuildingKind.Stable, BuildingKind.Fortress, BuildingKind.PlainFort, BuildingKind.Farm };
            for (int i = 0; i < kinds.Length; i++)
            {
                float a = i * math.PI * 2f / kinds.Length;
                building.SetValue(hud, field.SpawnBuilding(kinds[i], me, field.Terrain.NearestPassable(start + 45f * new float2(math.cos(a), math.sin(a)))));
                Shot(kinds[i].ToString());
            }
            building.SetValue(hud, Entity.Null);
            target.Release();
        }
    }
}
