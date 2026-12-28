using System.Collections;
using System.IO;
using PJ1.Presentation;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 첫 화면 뒤 장면을 때마다 찍는다 (게임 창 없음). 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.MenuSceneShot.Run -logFile 로그 -- -out 폴더
    /// 결과: scene_{초}.png (장면만), menu_{초}.png (왼쪽 그늘까지, 단추 글자는 없음). 로그에 준비 시간과 병사 수.
    /// </summary>
    public static class MenuSceneShot
    {
        const int W = 1920, H = 1080;
        static readonly float[] Times = { 4f, 28f, 52f, 76f };

        public static void Run()
        {
            var steps = Shots();   // 한 장마다 에디터 프레임을 넘겨 그리기 요청이 겹치지 않게
            void Step()
            {
                int code = 0;
                try { if (steps.MoveNext()) return; }
                catch (System.Exception e) { Debug.LogException(e); code = 1; }
                EditorApplication.update -= Step;
                EditorApplication.Exit(code);
            }
            EditorApplication.update += Step;
        }

        static IEnumerator Shots()
        {
            string dir = "Logs/MenuSceneShot";
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "-out") dir = args[i + 1];
            Directory.CreateDirectory(dir);
            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var cam = new GameObject("미리보기 카메라").AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            var scene = MenuScene.BuildNow(cam);
            foreach (float t in Times)
            {
                scene.Pose(t);
                foreach (var terrain in scene.GetComponentsInChildren<TerrainRenderer>()) terrain.CheckBuildingsNow();
                foreach (var r in scene.GetComponentsInChildren<MonoBehaviour>())
                    if (r is ForestRenderer or PropRenderer or UnitRenderer or BuildingRenderer) r.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, $"scene_{t:00}.png"), tex.EncodeToPNG());
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    float keep = 1f - MenuScene.ShadeAt((i % W + 0.5f) / W);
                    px[i] = new Color32((byte)(px[i].r * keep), (byte)(px[i].g * keep), (byte)(px[i].b * keep), 255);
                }
                tex.SetPixels32(px);
                File.WriteAllBytes(Path.Combine(dir, $"menu_{t:00}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[MenuSceneShot] {t}초 저장");
                yield return null;
            }
        }
    }
}
