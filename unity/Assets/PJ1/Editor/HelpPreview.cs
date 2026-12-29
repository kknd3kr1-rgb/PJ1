using System.IO;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 도움말 화면 미리보기: 실제 HelpOverlay.OnGUI 를 렌더 텍스처에 그려 PNG 로 저장한다 (게임 창 없음, -nographics 빼고 실행). 1920×1080·1280×720 × 한국어·영어.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.HelpPreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class HelpPreview
    {
        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            finally { GameHud.ScreenOverride = null; Lang.Use(Language.Korean); }
            EditorApplication.Exit(code);
        }

        static void Render()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/HelpPreview";
            Directory.CreateDirectory(dir);
            AccessibilityArgs.Apply();
            var backdrop = MenuBackdrop.Make(960, 540, 20241217);
            HelpOverlay.Open();
            var help = Object.FindFirstObjectByType<HelpOverlay>();
            var onGui = typeof(HelpOverlay).GetMethod("OnGUI", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (var language in new[] { Language.Korean, Language.English })
                foreach (var size in PreviewSizes.Of(new Vector2Int(1920, 1080), new Vector2Int(1280, 720)))
                    for (int page = 0; page < 2; page++)   // 조작·병종, 지형
                    {
                        Lang.Use(language);
                        HelpOverlay.ShowPage(page);
                        OptionsPreview.Shot(dir, size, $"help_{(page == 1 ? "terrain_" : "")}{(language == Language.English ? "en" : "ko")}_{size.x}x{size.y}.png", backdrop, () => onGui.Invoke(help, null), help);
                    }
            Object.DestroyImmediate(help.gameObject);
            Object.DestroyImmediate(backdrop);
        }
    }
}
