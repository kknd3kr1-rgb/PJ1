using System;
using System.Collections.Generic;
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
    /// 게임 앞 메뉴 화면을 창 없이 1920×1080·1280×720 으로 모두 찍는다 (첫 화면·이어하기·설정·프리셋·스킨·만든 이·로딩).
    /// Unity -batchmode -executeMethod PJ1.EditorTools.MenuPreview.Run -out 폴더. 플레이어의 저장·프리셋·스킨 파일은 쓰지 않는다.
    /// </summary>
    public static class MenuPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Run()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "-out");
                string dir = at >= 0 && at + 1 < args.Length ? args[at + 1] : "Logs/MenuPreview";
                Directory.CreateDirectory(dir);
                AccessibilityArgs.Apply();
                foreach (var size in PreviewSizes.Of(new Vector2Int(1920, 1080), new Vector2Int(1280, 720))) Shots(dir, size);
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Set(object o, string field, object value) => o.GetType().GetField(field, I).SetValue(o, value);

        static void Shots(string dir, Vector2Int size)
        {
            GameHud.ScreenOverride = size;
            var target = new RenderTexture(size.x, size.y, 24);
            var hud = new GameObject("미리보기 HUD").AddComponent<GameHud>();   // 그리기 틀에 번호만 빌려준다
            var menu = new GameObject("미리보기 메뉴").AddComponent<MainMenu>();
            var type = typeof(MainMenu);
            var gui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var onGui = type.GetMethod("OnGUI", I);
            var presets = typeof(SquadPresetSettings).GetField("_player", BindingFlags.NonPublic | BindingFlags.Static);
            var before = presets.GetValue(null);
            var pictures = new[] { new UnitPortrait(1920, 600), new UnitPortrait(768, 768) };
            try
            {
                UnitPortrait.ClearFog();
                var draft = SquadPresetPlan.Empty();
                var quick = SquadPresetLibrary.CreateDefault().Presets;
                for (int i = 0; i < quick.Count && i < draft.Length; i++) draft[i] = quick[i];
                for (int i = 0; i < 6; i++) draft[5] = SquadPresetPlan.Change(draft[5], SquadPresetPlan.Types[i].Key, 10);   // 이름이 가장 긴 경우
                presets.SetValue(null, draft);
                type.GetMethod("LoadBackdrop", I).Invoke(menu, null);
                Set(menu, "_white", Texture2D.whiteTexture);
                Set(menu, "_lineup", pictures[0]);
                Set(menu, "_portrait", pictures[1]);
                Set(menu, "_tip", "보급 범위를 벗어난 부대는 식량을 먹고, 굶으면 약해집니다.");
                Set(menu, "_bootProgress", 0.55f);

                void Shot(string page, string name, Action over = null)
                {
                    Set(menu, "_page", Enum.Parse(type.GetField("_page", I).FieldType, page));
                    if (page is "Title" or "Setup") type.GetMethod("RenderLineup", I).Invoke(menu, null);
                    if (page == "Skins") type.GetMethod("RenderPortrait", I).Invoke(menu, null);
                    RenderTexture.active = target;
                    GL.Clear(true, true, Color.black);
                    foreach (var e in new[] { EventType.Layout, EventType.Repaint })
                        gui.Invoke(null, new object[] { hud, new Vector2(-100, -100), e, (Action)(() => { onGui.Invoke(menu, null); over?.Invoke(); }) });
                    RenderTexture.active = target;
                    var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    File.WriteAllBytes(Path.Combine(dir, $"{PreviewSizes.Tag(size)}_{name}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }

                Shot("Boot", "0_boot");
                Shot("Title", "1_title");
                Set(menu, "_saveInfo", "자동 저장 12월 26일 21:45");
                Shot("Title", "2_title_continue");
                Set(menu, "_loadError", "저장한 게임을 열 수 없습니다: 이 저장 파일은 다른 버전에서 만든 것이라 지금 게임에서는 열 수 없습니다. 새 게임을 시작해 주세요.");
                Shot("Title", "3_title_error");
                Set(menu, "_teams", 4);
                Set(menu, "_pointVictory", true);
                Shot("Setup", "4_setup");
                Set(menu, "_practice", true);   // 줄이 가장 많은 경우
                Shot("Setup", "5_setup_practice");
                Shot("Presets", "6_presets");
                Set(menu, "_type", UnitCatalog.HeavyCavalry.Id);   // 고를 부위가 가장 많은 병종 쪽
                Shot("Skins", "7_skins");
                Shot("Credits", "8_credits");
                Shot("Loading", "9_loading");

                // 저장 목록 (가짜 목록: 플레이어의 저장 파일은 읽지도 쓰지도 않는다)
                var items = new List<SaveEntry>();
                void Add(string name, int hoursAgo, int format, bool auto = false, bool details = true) => items.Add(new SaveEntry
                {
                    Path = $"{items.Count}.pj1", Auto = auto,
                    Info = new SaveInfo
                    {
                        Name = name, SavedAtUtc = DateTime.UtcNow.AddHours(-hoursAgo), Format = format, MapCells = details ? 512 : 0, Seed = 98765, Teams = 4, Terrain = TerrainStyle.Mountains,
                        Seconds = 700f * (hoursAgo + 1), Difficulties = new[] { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard },
                    },
                });
                Add("", 0, SaveGame.Version, auto: true);
                Add("산성에서 버티는 중", 2, SaveGame.Version);
                Add(new string('가', SaveList.MaxName), 5, SaveGame.Version);   // 가장 긴 이름
                Add("언덕 싸움 전", 30, SaveGame.Version - 1);
                Add("", 60, 0, details: false);
                for (int i = 1; i <= 9; i++) Add($"저장 {i}", 70 + i, SaveGame.Version);   // 넘쳐서 굴려야 하는 길이
                Set(menu, "_saveInfo", "산성에서 버티는 중 · 12월 26일 21:45");
                Set(menu, "_loadError", null);
                Set(menu, "_hasSaves", true);
                Shot("Title", "10_title_load");
                var saves = (SaveListPanel)type.GetField("_saves", I).GetValue(menu);
                void Asking(SaveListPanel panel, string ask) => Set(panel, "_ask", Enum.Parse(typeof(SaveListPanel).GetField("_ask", I).FieldType, ask));
                saves.Show(items, saving: false);
                Shot("Load", "11_load");
                Set(saves, "_picked", items[1].Path);
                Asking(saves, "Delete");
                Shot("Load", "12_load_delete");
                Asking(saves, "Rename");
                ((NameField)typeof(SaveListPanel).GetField("_field", I).GetValue(saves)).Begin("산성에서 버티는 중");
                Shot("Load", "14_load_rename");
                saves.Show(new List<SaveEntry>(), saving: false);
                Shot("Load", "13_load_empty");

                // 도전과제: 셋에 하나는 달성, 진행 막대는 1/4 (플레이어의 기록은 읽지 않는다)
                var rows = new List<AchievementRow>();
                foreach (var a in Achievements.All) rows.Add(AchievementRow.Of(a, rows.Count % 3 == 0 && a.Goal == 0 && !a.Hidden, a.Goal / 4));
                Set(menu, "_achievementRows", rows);
                Shot("Achievements", "15_achievements");
                var toast = new GameObject("미리보기 알림").AddComponent<AchievementToast>();
                var queue = (AchievementQueue)typeof(AchievementToast).GetField("_queue", I).GetValue(toast);
                queue.Add(rows[0]);
                queue.Advance(0f);
                queue.Advance(1f);
                Shot("Title", "16_toast", () => typeof(AchievementToast).GetMethod("OnGUI", I).Invoke(toast, null));
                Object.DestroyImmediate(toast.gameObject);
                Debug.Log($"[MenuPreview] {size.x}×{size.y} 17장 → {dir}");
            }
            finally
            {
                presets.SetValue(null, before);
                GameHud.ScreenOverride = null;
                Set(menu, "_lineup", null);
                Set(menu, "_portrait", null);
                if ((bool)type.GetField("_ownBackdrop", I).GetValue(menu)) Object.DestroyImmediate((Texture2D)type.GetField("_backdrop", I).GetValue(menu));
                Set(menu, "_ownBackdrop", false);
                Object.DestroyImmediate(menu.gameObject);
                Object.DestroyImmediate(hud.gameObject);
                foreach (var p in pictures) p.Dispose();
                target.Release();
            }
        }
    }
}
