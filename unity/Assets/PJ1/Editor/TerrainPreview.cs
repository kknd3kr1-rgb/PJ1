using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 지형 미리보기: 실제 지형·숲 그리기로 계곡(물줄기·물가)·협곡·절벽·산을 찾아 가까이·기본 줌으로 PNG 저장 (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.TerrainPreview.Run -logFile 로그 -- -out 폴더 [-seed 수]
    /// 결과: terrain_{종류}_{줌}.png.
    /// </summary>
    public static class TerrainPreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/TerrainPreview";
            int si = System.Array.IndexOf(args, "-seed");
            int seed = si >= 0 && si + 1 < args.Length ? int.Parse(args[si + 1]) : 12345;
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = seed, Teams = 2, UnitsPerTeam = 1 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, -1, out var units);
            UnitPortrait.ClearFog();
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;

            foreach (var type in new[] { TerrainType.Valley, TerrainType.Canyon, TerrainType.Cliff, TerrainType.Mountain })
            {
                // 그 종류가 가장 넓게 모인 자리 (5×5 안 개수가 가장 많은 칸)
                int best = -1; int2 at = default;
                for (int y = 20; y < map.Height - 20; y += 2)
                    for (int x = 20; x < map.Width - 20; x += 2)
                    {
                        int n = 0;
                        for (int dy = -2; dy <= 2; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                                if (map[x + dx, y + dy] == type) n++;
                        if (n > best) { best = n; at = new int2(x, y); }
                    }
                if (best <= 0) { Debug.Log($"[TerrainPreview] {type} 없음"); continue; }
                var p = map.CenterOf(at.x, at.y);
                Debug.Log($"[TerrainPreview] {type}: 칸 {at} ({best}/25), 위치 {p}");
                foreach (float size in new[] { 14f, 40f })
                {
                    rts.CenterOn(p);
                    cam.orthographicSize = size;
                    root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = target;
                    var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(dir, $"terrain_{type}_{size:F0}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
            }

            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
