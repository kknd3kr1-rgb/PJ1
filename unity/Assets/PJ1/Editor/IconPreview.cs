using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// HUD 아이콘 미리보기: HudIcons 를 PNG 로 저장 (확대 4배 + 어두운 바탕 판 하나).
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.IconPreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class IconPreview
    {
        public static void Run()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-out");
            string dir = i >= 0 && i + 1 < args.Length ? args[i + 1] : "Temp/IconPreview";
            Directory.CreateDirectory(dir);
            var icons = new[]
            {
                HudIcons.Food, HudIcons.Wood, HudIcons.Stone, HudIcons.Skill(SkillKind.Patrol), HudIcons.AutoMark,
                HudIcons.AttackMove, HudIcons.Stop, HudIcons.DirtRoad, HudIcons.PavedRoad, HudIcons.Upgrade, HudIcons.Rally,
                HudIcons.Building(BuildingKind.CommandCenter), HudIcons.Building(BuildingKind.Barracks), HudIcons.Building(BuildingKind.Stable), HudIcons.Building(BuildingKind.Farm),
                HudIcons.Building(BuildingKind.Storehouse), HudIcons.Building(BuildingKind.Fortress), HudIcons.Building(BuildingKind.PlainFort),
                HudIcons.Ram, HudIcons.Catapult,
            };
            const int scale = 2, pad = 16, s = HudIcons.Size;
            int w = icons.Length * (s * scale + pad) + pad, h = s * scale + pad * 2 + s + pad;
            var sheet = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var bg = new Color(0.16f, 0.16f, 0.17f, 1f);
            var px = new Color[w * h];
            for (int k = 0; k < px.Length; k++) px[k] = bg;
            for (int n = 0; n < icons.Length; n++)
            {
                var src = icons[n].GetPixels();
                int ox = pad + n * (s * scale + pad);
                for (int y = 0; y < s * scale; y++)
                    for (int x = 0; x < s * scale; x++)
                        Put(px, w, ox + x, pad + s + pad + y, src[(y / scale) * s + x / scale]);
                for (int y = 0; y < s / 2; y++)   // 실제 크기 근처 (32px) 도 아래에
                    for (int x = 0; x < s / 2; x++)
                        Put(px, w, ox + x, pad + y, src[(y * 2) * s + x * 2]);
            }
            sheet.SetPixels(px);
            sheet.Apply();
            File.WriteAllBytes(Path.Combine(dir, "icons.png"), sheet.EncodeToPNG());
            Debug.Log($"[아이콘] {icons.Length}개 → {dir}/icons.png");
            EditorApplication.Exit(0);
        }

        private static void Put(Color[] px, int w, int x, int y, Color c)
        {
            var d = px[y * w + x];
            px[y * w + x] = new Color(c.r * c.a + d.r * (1 - c.a), c.g * c.a + d.g * (1 - c.a), c.b * c.a + d.b * (1 - c.a), 1f);
        }
    }
}
