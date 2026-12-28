using System;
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
    /// 연습 미션 화면 미리보기 (게임 창 없음, -nographics 빼고 실행): 표시한 곳의 고리·화살표·미니맵 점, 안개를 걷기 전과 뒤, 미션 끝 화면(한·영 × 두 크기).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.MissionPreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class MissionPreview
    {
        const int W = 1600, H = 900;

        public static void Run()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int ai = Array.IndexOf(args, "-out");
                string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/MissionPreview";
                Directory.CreateDirectory(dir);
                AccessibilityArgs.Apply();
                Screens(dir);
                Ground(dir);
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            finally { GameHud.ScreenOverride = null; Lang.Use(Language.Korean); }
            EditorApplication.Exit(code);
        }

        static void Screens(string dir)
        {
            var backdrop = MenuBackdrop.Make(960, 540, 20241217);
            var owner = new GameObject("미리보기 HUD").AddComponent<GameHud>();   // 그리기 틀에 번호만 빌려준다
            foreach (var language in new[] { Language.Korean, Language.English })
                foreach (var size in PreviewSizes.Of(new Vector2Int(1920, 1080), new Vector2Int(1280, 720)))
                {
                    Lang.Use(language);
                    var missions = MissionInfo.All();
                    string tag = $"{(language == Language.English ? "en" : "ko")}_{PreviewSizes.Tag(size)}";
                    void End(string name, int number, bool won, string why)
                    {
                        var screen = new MissionEndScreen();
                        OptionsPreview.Shot(dir, size, $"end_{name}_{tag}.png", backdrop,
                            () => screen.Draw(missions[number - 1], won, why, AccessibilityOptions.HudScale(size.x, size.y), size.x, size.y), owner);
                    }
                    End("won1", 1, true, null);
                    End("won3", 3, true, null);
                    End("won4", 4, true, null);
                    End("lost", 4, false, language == Language.English ? "All your Catapults were destroyed." : "투석기를 모두 잃었습니다.");
                    foreach (int done in new[] { 0b0001, 0b1111 })   // 하나 마침 / 모두 마침
                    {
                        var panel = new MissionPanel();
                        float s = AccessibilityOptions.MenuScale(size.x, size.y, 860f);
                        var r = new Rect(90 * s, 60 * s, Mathf.Min(1100 * s, size.x - 180 * s), size.y - 120 * s);
                        OptionsPreview.Shot(dir, size, $"pick_{done}_{tag}.png", backdrop, () =>
                        {
                            HudArt.Panel(r, s);
                            panel.Draw(new Rect(r.x + 30 * s, r.y + 76 * s, r.width - 60 * s, r.height - 176 * s), missions, done, s);
                        }, owner);
                    }
                }
            Object.DestroyImmediate(owner.gameObject);
            Object.DestroyImmediate(backdrop);
            Lang.Use(Language.Korean);
            GameHud.ScreenOverride = null;
        }

        static void Ground(string dir)
        {
            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var cameraObject = new GameObject("미리보기 카메라");
            var cam = cameraObject.AddComponent<Camera>();
            cam.targetTexture = target;
            cameraObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 2, Teams = 2, UnitsPerTeam = 1 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            var rts = cam.GetComponent<RtsCameraController>();

            // 우리 창병 20기, 60m 앞에 적 단검병 8기 (우리 시야 밖)
            var map = field.Terrain;
            var at = field.Units().First(u => u.Team == me).Position;
            var ahead = math.normalizesafe(-at, new float2(0f, 1f));
            var left = new float2(-ahead.y, ahead.x);
            void Squad(UnitType type, byte team, float2 center, int count)
            {
                foreach (var o in Formation.Grid(count, 1.1f, ahead)) field.Spawn(type, team, center + o, team == me ? ahead : -ahead);
            }
            Squad(UnitCatalog.All.First(u => u.Key == "spearman"), me, at + ahead * 10f, 20);
            Squad(UnitCatalog.All.First(u => u.Key == "dagger"), (byte)(1 - me), at + ahead * 75f, 8);
            for (int i = 0; i < 2 * Battlefield.VisionIntervalTicks; i++) game.Session.Tick();

            float clock = 0.4f;
            var one = new List<MissionMark> { new(at + ahead * 40f, 10f) };
            var three = new List<MissionMark> { new(at + ahead * 30f + left * 30f, 10f, reached: true), new(at + ahead * 55f, 10f), new(at + ahead * 30f - left * 30f, 10f) };
            var shown = one;
            var marks = MissionMarkers.Attach(game, () => shown, root.transform);
            marks.Clock = () => clock;

            void Shot(string name, float2 focus, float size)
            {
                rts.CenterOn(focus);
                cam.orthographicSize = size;
                units.SendMessage("LateUpdate");
                marks.SendMessage("LateUpdate");
                cam.Render();
                Write(dir, name, target);
                Debug.Log($"[MissionPreview] {name}: 유닛 {units.DrawnCount}, 고리 조각 {marks.DashCount}, 화살표 {marks.ArrowCount}");
            }
            void Minimap(string name)
            {
                const int size = 256;
                var ground = new Color32[size * size];
                var px = new Color32[size * size];
                MinimapImage.BuildBase(map, size, ground);
                MinimapImage.ApplyFog(map, size, ground, field.VisionOf(me), px);
                marks.DrawMinimap(px, size, map);
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.SetPixels32(px);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }

            Shot("ground_1_fog.png", at + ahead * 45f, 45f);
            Minimap("ground_1_fog_minimap.png");
            field.VisionOf(me).RevealAll = true;
            Shot("ground_2_revealed.png", at + ahead * 45f, 45f);
            // batchmode 에서는 프레임이 넘어가지 않아 앞 장면의 그리기가 남을 수 있다 → 세 곳 장면은 앞 장면과 겹치지 않는 자리에서도 본다
            shown = three;
            Shot("ground_3_three.png", at + ahead * 40f, 60f);
            Minimap("ground_3_three_minimap.png");
            Shot("ground_4_close.png", at + ahead * 30f - left * 30f, 16f);
            field.VisionOf(me).RevealAll = false;
            Shot("ground_5_fog_again.png", at + ahead * 45f, 45f);
            cam.targetTexture = null;
            target.Release();
        }

        static void Write(string dir, string name, RenderTexture target)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            var tex = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
