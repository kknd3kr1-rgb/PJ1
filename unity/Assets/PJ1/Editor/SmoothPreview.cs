using System;
using System.IO;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 화면 넘김·알림·부대 카드의 바뀌는 모습을 몇 단계로 나누어 창 없이 찍는다 (2026-12-27, 1280×720).
    /// Unity -batchmode -executeMethod PJ1.EditorTools.SmoothPreview.Run -out 폴더 (-nographics 없이). 플레이어 파일은 읽지도 쓰지도 않는다.
    /// </summary>
    public static class SmoothPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Run()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "-out");
                string dir = at >= 0 && at + 1 < args.Length ? args[at + 1] : "Logs/SmoothPreview";
                Directory.CreateDirectory(dir);
                Shots(dir, new Vector2Int(1280, 720));
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Shots(string dir, Vector2Int size)
        {
            GameHud.ScreenOverride = size;
            var target = new RenderTexture(size.x, size.y, 24);
            var hud = new GameObject("미리보기 HUD").AddComponent<GameHud>();   // 그리기 틀에 번호만 빌려준다
            var menu = new GameObject("미리보기 메뉴").AddComponent<MainMenu>();
            var type = typeof(MainMenu);
            var gui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var onGui = type.GetMethod("OnGUI", I);
            var lineup = new UnitPortrait(1920, 600);
            int count = 0;
            void Set(string field, object value) => type.GetField(field, I).SetValue(menu, value);
            object PageOf(string name) => Enum.Parse(type.GetField("_page", I).FieldType, name);

            void Shot(string name, Action draw)
            {
                RenderTexture.active = target;
                GL.Clear(true, true, new Color(0.2f, 0.27f, 0.16f));   // 풀밭 비슷한 바탕
                foreach (var e in new[] { EventType.Layout, EventType.Repaint }) gui.Invoke(null, new object[] { hud, new Vector2(-100, -100), e, draw });
                RenderTexture.active = target;
                var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                count++;
            }

            /// 화면이 바뀐 뒤 나타난 정도(show)마다 한 장
            void Turn(string from, string to, string name)
            {
                foreach (float show in new[] { 0f, 0.5f, 1f })
                {
                    Set("_page", PageOf(from));
                    Set("_show", 1f);
                    var dim = type.GetProperty("Dim", I).GetValue(menu);
                    Set("_dimFrom", dim);
                    Set("_titleStays", from is "Title" or "Setup" && to is "Title" or "Setup");
                    Set("_page", PageOf(to));
                    Set("_show", show);
                    if (to is "Title" or "Setup") type.GetMethod("RenderLineup", I).Invoke(menu, null);
                    Shot($"{name}_{show * 100f:000}", () => onGui.Invoke(menu, null));
                }
            }

            try
            {
                UnitPortrait.ClearFog();
                type.GetMethod("LoadBackdrop", I).Invoke(menu, null);
                Set("_white", Texture2D.whiteTexture);
                Set("_lineup", lineup);
                Set("_tip", "고지대를 먼저 차지하면 궁병의 사거리가 늘어납니다.");
                Turn("Boot", "Title", "1_boot_title");
                Turn("Title", "Setup", "2_title_setup");
                Turn("Title", "Credits", "3_title_credits");
                Set("_loadText", "전장 만들기");
                Set("_loadProgress", 0.03f);
                Turn("Setup", "Loading", "4_setup_loading");
                Set("_loadText", "숲 심기");
                Set("_loadProgress", 0.8f);
                Shot("5_loading_80", () => onGui.Invoke(menu, null));

                // 알림: 진하기 넷, 부대 카드: 고르기·풀기의 네 단계 (위 = 고름, 아래 = 풂)
                Shot("6_notice_cards", () =>
                {
                    var style = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter, richText = true };
                    for (int k = 0; k < 4; k++)
                    {
                        float alpha = (k + 1) / 4f, left = 1f - k / 3f;
                        GUI.color = new Color(1f, 1f, 1f, alpha);
                        HudArt.FloatingLabel(new Rect(340f, 60f + k * 50f, 600f, 34f),
                            $"<color={HudMotion.Tint("#ff9060", alpha)}>본진이 공격받고 있습니다</color>  <color={HudMotion.Tint("#b0b0b0", alpha)}>(Space: 그 자리로)</color>", style);
                        GUI.color = Color.white;
                        for (int on = 0; on < 2; on++)
                            SquadCardView.Draw(new Rect(300f + k * 180f, on == 0 ? 500f : 300f, 116f, 170f), new SquadCard
                            {
                                Title = $"F{k + 1}", Lead = UnitCatalog.Spearman, Count = 142, Capacity = 200, Health = 0.7f, Food = 0.5f,
                                Formation = FormationKind.Box, Selected = on == 1, Changing = left,
                            }, 1.2f);
                    }
                });
                Debug.Log($"[SmoothPreview] {count}장 → {dir}");
            }
            finally
            {
                GameHud.ScreenOverride = null;
                Set("_lineup", null);
                if ((bool)type.GetField("_ownBackdrop", I).GetValue(menu)) Object.DestroyImmediate((Texture2D)type.GetField("_backdrop", I).GetValue(menu));
                Set("_ownBackdrop", false);
                Object.DestroyImmediate(menu.gameObject);
                Object.DestroyImmediate(hud.gameObject);
                lineup.Dispose();
                target.Release();
            }
        }
    }
}
