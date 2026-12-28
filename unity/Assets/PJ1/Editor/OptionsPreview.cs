using System.IO;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 옵션창 미리보기 (옵션창 다듬기, 사용자 결정 2026-12-26): 실제 OptionsMenu.OnGUI 를 렌더 텍스처에 그려 PNG 로 저장한다 (게임 창 없음, -nographics 빼고 실행).
    /// 화면 크기 1920×1080·1280×720·640×480 마다 첫 화면의 그래픽·소리·조작 탭, 게임 중의 게임 탭(탭 4개), 일시정지 글자를 찍는다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.OptionsPreview.Run -logFile 로그 -- -out 폴더
    /// 그림: options_{가로}x{세로}_{graphics|sound|keys|game|paused}.png
    /// </summary>
    public static class OptionsPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            finally { GameHud.ScreenOverride = null; Time.timeScale = 1f; }
            EditorApplication.Exit(code);
        }

        static void Render()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/OptionsPreview";
            Directory.CreateDirectory(dir);
            AccessibilityArgs.Apply();
            var backdrop = MenuBackdrop.Make(960, 540, 20241217);
            var options = new GameObject("미리보기 옵션").AddComponent<OptionsMenu>();
            var open = typeof(OptionsMenu).GetField("_open", I);
            var tab = typeof(OptionsMenu).GetField("_tab", I);
            var onGui = typeof(OptionsMenu).GetMethod("OnGUI", I);
            var sizes = PreviewSizes.Of(new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(640, 480));
            try
            {
                // 첫 화면 (게임 없음): 탭 3개
                foreach (var size in sizes)
                {
                    open.SetValue(options, true);
                    foreach (var (t, name) in new[] { (1, "graphics"), (2, "sound"), (3, "keys"), (4, "access"), (5, "mouse") })
                    {
                        tab.SetValue(options, t);
                        Shot(dir, size, $"options_{size.x}x{size.y}_{name}.png", backdrop, () => onGui.Invoke(options, null), options);
                    }
                }
                // 게임 중: 게임 탭 (탭 4개)·일시정지 글자
                var camObject = new GameObject("미리보기 카메라");
                var cam = camObject.AddComponent<Camera>();
                var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0, MapCells = 200 }, cam);
                try
                {
                    foreach (var size in sizes)
                    {
                        open.SetValue(options, true);
                        tab.SetValue(options, 0);
                        Shot(dir, size, $"options_{size.x}x{size.y}_game.png", backdrop, () => onGui.Invoke(options, null), options);
                        var leave = typeof(OptionsMenu).GetField("_leave", I);
                        leave.SetValue(options, System.Enum.ToObject(leave.FieldType, 2));
                        Shot(dir, size, $"options_{size.x}x{size.y}_leave.png", backdrop, () => onGui.Invoke(options, null), options);
                        leave.SetValue(options, System.Enum.ToObject(leave.FieldType, 0));
                        // 저장 목록 (가짜 목록, 플레이어의 저장 파일은 읽지도 쓰지도 않는다)
                        var slots = new System.Collections.Generic.List<SaveEntry>();
                        foreach (string name in new[] { "산성에서 버티는 중", "언덕 싸움 전", "저장 1" })
                            slots.Add(new SaveEntry { Path = name, Info = SaveInfo.Of(game.Session, name, false) });
                        ((SaveListPanel)typeof(OptionsMenu).GetField("_saves", I).GetValue(options)).Show(slots, saving: true);
                        typeof(OptionsMenu).GetField("_saving", I).SetValue(options, true);
                        Shot(dir, size, $"options_{size.x}x{size.y}_saves.png", backdrop, () => onGui.Invoke(options, null), options);
                        typeof(OptionsMenu).GetField("_saving", I).SetValue(options, false);
                        open.SetValue(options, false);
                        OptionsMenu.SetPaused(true);
                        Shot(dir, size, $"options_{size.x}x{size.y}_paused.png", backdrop, () => onGui.Invoke(options, null), options);
                        OptionsMenu.SetPaused(false);
                    }
                }
                finally
                {
                    Object.DestroyImmediate(game.gameObject);
                    Object.DestroyImmediate(camObject);
                }
            }
            finally
            {
                Object.DestroyImmediate(options.gameObject);
                Object.DestroyImmediate(backdrop);
            }
        }

        internal static void Shot(string dir, Vector2Int size, string file, Texture backdrop, System.Action draw, Object owner)
        {
            GameHud.ScreenOverride = size;
            var target = new RenderTexture(size.x, size.y, 24) { antiAliasing = 1 };
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.black);
            foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                WithGui(owner, size, type, () =>
                {
                    if (type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, size.x, size.y), backdrop, ScaleMode.ScaleAndCrop);
                    draw();
                });
            var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            target.Release();
            Object.DestroyImmediate(target);
            Debug.Log($"[OptionsPreview] {file}");
        }

        /// <summary>batchmode 에서는 OnGUI 가 돌지 않으므로 GUIUtility 내부 BeginGUI/EndGUI 를 리플렉션으로 불러 직접 그린다 (HudPreview 와 같은 방법).</summary>
        static void WithGui(Object owner, Vector2Int size, EventType type, System.Action draw)
        {
            const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public;
            var stateType = typeof(GUIUtility).Assembly.GetType("UnityEngine.ObjectGUIState");
            var state = System.Activator.CreateInstance(stateType, true);
            var beginContainer = typeof(GUIUtility).GetMethod("BeginContainer", S, null, new[] { stateType }, null);
            var endContainer = typeof(GUIUtility).GetMethod("EndContainer", S);
            var begin = typeof(GUIUtility).GetMethod("BeginGUI", S);
            var end = typeof(GUIUtility).GetMethod("EndGUI", S);
            var clip = typeof(GUIUtility).Assembly.GetType("UnityEngine.GUIClip");
            var parent = clip.GetMethod("Internal_PushParentClip", S, null, new[] { typeof(Matrix4x4), typeof(Matrix4x4), typeof(Rect) }, null);
            var parentPop = clip.GetMethod("Internal_PopParentClip", S);
            var push = clip.GetMethod("Internal_Push", S);
            var pop = clip.GetMethod("Internal_Pop", S);
            var screen = new Rect(0, 0, size.x, size.y);
            var mouse = new Vector2(-100, -100);
            Event.current = new Event { type = type, mousePosition = mouse };
            GL.PushMatrix();
            beginContainer.Invoke(null, new[] { state });
            parent.Invoke(null, new object[] { Matrix4x4.identity, Matrix4x4.identity, screen });
            begin.Invoke(null, new object[] { 0, owner.GetInstanceID(), 1 });
            push.Invoke(null, new object[] { screen, Vector2.zero, Vector2.zero, false });
            Event.current = new Event { type = type, mousePosition = mouse };
            GL.LoadPixelMatrix(0, screen.width, screen.height, 0);
            // 실제 게임 창은 IMGUI 를 그릴 때 sRGB 쓰기를 끈다. 켠 채 찍으면 모든 색이 밝고 뿌옇게 나온다 (실제 창과 비교해 확인 2026-12-26)
            bool srgb = GL.sRGBWrite;
            GL.sRGBWrite = false;
            // 윈도 화면 배율(125% 등)이 켜져 있으면 스크롤 목록 안쪽만 그만큼 커진다. 게임 창에는 없는 배율이라 1 로 둔다
            var ppp = typeof(GUIUtility).GetProperty("pixelsPerPoint", S);
            float dpi = (float)ppp.GetValue(null);
            ppp.SetValue(null, 1f);
            GL.LoadPixelMatrix(0, screen.width, screen.height, 0);
            try { draw(); }
            finally
            {
                GL.sRGBWrite = srgb;
                ppp.SetValue(null, dpi);
                pop.Invoke(null, null);
                end.Invoke(null, new object[] { 1 });
                parentPop.Invoke(null, null);
                endContainer.Invoke(null, null);
                GL.PopMatrix();
            }
        }
    }
}
