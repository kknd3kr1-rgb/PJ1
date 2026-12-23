using System.IO;
using System.Linq;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 효과 미리보기 (사용자 요청 2026-12-19): 본진 앞 풀밭에 효과 9가지를 한 줄로 띄우고 0.1·0.25·0.5초 뒤를 찍는다 + 실제 싸움(검병·창병·망치병·궁병·기병 대 보병)에서 저절로 나는 효과.
    /// 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.FxShot.Run -logFile 로그 -- -out 폴더 [-soft]
    /// </summary>
    public static class FxShot
    {
        const int W = 1600, H = 900;

        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Render()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/FxShot";
            Directory.CreateDirectory(dir);
            FxEffects.SoftMode = System.Array.IndexOf(args, "-soft") >= 0;   // R11 부드러운 입자로 찍기
            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            UnitPortrait.ClearFog();
            var fx = new GameObject("Fx").AddComponent<FxEffects>();
            fx.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();
            byte me = game.PlayerTeam;
            var cc = field.BuildingsOf(me).First();
            var center = field.PositionOf(cc) + new float2(0f, -22f);

            // 1) 9가지를 한 줄로
            var kinds = (FxKind[])System.Enum.GetValues(typeof(FxKind));
            for (int i = 0; i < kinds.Length; i++)
                Debug.Log($"[FxShot] {kinds[i]}: 읽힘 {fx.Loaded(kinds[i])}, {fx.Seconds(kinds[i]):0.00}초");
            foreach (float at in new[] { 0.1f, 0.25f, 0.5f })
            {
                for (int i = 0; i < kinds.Length; i++) fx.Spawn(kinds[i], center + new float2((i - 4) * 4.5f, 0f));
                fx.Advance(at);
                Shot(cam, rts, root, fx, center, 14f, Path.Combine(dir, $"fx_row_{(int)(at * 100):000}.png"));
                fx.Advance(5f);   // 다 끝내 비운다
                fx.Draw();
            }

            // 2) 실제 싸움: 우리 병종 5가지 대 적 창병, 맞음에서 저절로 나는 효과
            var foe = (byte)(me == 0 ? 1 : 0);
            var types = new[] { UnitCatalog.Swordsman, UnitCatalog.Spearman, UnitCatalog.Hammerman, UnitCatalog.Archer, UnitCatalog.HeavyCavalry };
            for (int t = 0; t < types.Length; t++)
                for (int k = 0; k < 6; k++)
                {
                    var p = center + new float2((t - 2) * 7f + (k % 3) * 1.2f, -3f - (k / 3) * 1.2f - (types[t] == UnitCatalog.Archer ? 8f : 0f));
                    field.Spawn(types[t], me, p);
                    field.Spawn(UnitCatalog.Spearman, foe, p + new float2(0f, -3f));
                }
            for (int i = 0; i < 40; i++)
            {
                field.Tick();
                fx.Advance(SimTime.TickSeconds);
            }
            Debug.Log(FxEffects.SoftMode ? $"[FxShot] 싸움 효과: 살아 있는 알 {fx.Active}개" : $"[FxShot] 싸움 효과: 살아 있는 {fx.Active}개 (칼 {fx.CountOf(FxKind.Sword)}, 창 {fx.CountOf(FxKind.Spear)}, 맞음 {fx.CountOf(FxKind.Hit)}, 무거운 맞음 {fx.CountOf(FxKind.Heavy)}, 말 먼지 {fx.CountOf(FxKind.Hoof)})");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) fx.Draw();
            Debug.Log($"[FxShot] 그리기 {sw.Elapsed.TotalMilliseconds / 20:0.000}ms ({fx.Drawn}개)");
            units.SendMessage("LateUpdate");
            Shot(cam, rts, root, fx, center + new float2(0f, -4f), 16f, Path.Combine(dir, "fx_battle.png"));

            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }

        static void Shot(Camera cam, RtsCameraController rts, GameObject root, FxEffects fx, float2 at, float size, string path)
        {
            rts.CenterOn(at);
            cam.orthographicSize = size;
            root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
            fx.Draw();
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = cam.targetTexture;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
