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
using Stopwatch = System.Diagnostics.Stopwatch;

namespace PJ1.EditorTools
{
    /// <summary>
    /// HUD 미리보기: 실제 GameHud.OnGUI 를 렌더 텍스처에 그려 PNG 로 저장한다 (게임 창 없음, -nographics 빼고 실행).
    /// 마우스를 버튼 위에 둔 것처럼 해서 설명 상자(이름·자원 소모량·설명)를 함께 찍는다.
    /// batchmode 에서는 OnGUI 가 돌지 않으므로 GUIUtility 의 내부 BeginGUI/EndGUI 를 리플렉션으로 불러 직접 그린다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.HudPreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class HudPreview
    {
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/HudPreview";
            Directory.CreateDirectory(dir);
            AccessibilityArgs.Apply();
            int W = 1600, H = 900;
            for (int a2 = 0; a2 + 1 < args.Length; a2++) if (args[a2] == "-size") { var wh = args[a2 + 1].Split('x'); W = int.Parse(wh[0]); H = int.Parse(wh[1]); }
            GameHud.ScreenOverride = new Vector2Int(W, H);
            Debug.Log($"[HudPreview] 화면 {W}×{H}");

            var target = new RenderTexture(W, H, 24) { antiAliasing = 1 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            bool cards = System.Array.IndexOf(args, "-cards") >= 0;   // 부대 카드 9 상태 (graphics-plan 7단계 17번)
            bool banners = System.Array.IndexOf(args, "-banners") >= 0;   // 전장 부대 깃발 (graphics-plan 7단계 18번)
            bool outlines = System.Array.IndexOf(args, "-outlines") >= 0;   // 진형 덩어리 테두리 (graphics-plan 7단계 19번)
            bool rear = System.Array.IndexOf(args, "-rear") >= 0;   // 후방 피격 표시 (기획 할당 ④)
            bool presets = System.Array.IndexOf(args, "-presets") >= 0;   // 부대 프리셋 창 두 개 (게임 중 P, 게임 시작 전 설정)
            bool result = System.Array.IndexOf(args, "-result") >= 0;   // 게임 끝 결과 화면 (13-19): 결과 창·계속 보기
            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = cards ? 2000 : banners || outlines || rear ? 0 : 200 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            var rts = cam.GetComponent<RtsCameraController>();
            var start = game.Session.StartOf(game.PlayerTeam);
            rts.CenterOn(start);
            cam.orthographicSize = 30f;
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, game.PlayerTeam, start + new float2(-30f, 20f));

            var buildingField = typeof(GameHud).GetField("_building", BindingFlags.NonPublic | BindingFlags.Instance);
            var onGui = typeof(GameHud).GetMethod("OnGUI", BindingFlags.NonPublic | BindingFlags.Instance);
            var mine = field.UnitsOf(game.PlayerTeam);

            float scale = Mathf.Clamp(H / 1080f, 0.75f, 1.6f);
            Vector2 Cell(int i) => hud.PanelCell(i).center;

            void Shot(string name, Vector2 mouse)
            {
                units.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                DrawGui(hud, onGui, mouse);
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, $"hud_{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                var tip = typeof(GameHud).GetField("_tip", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(hud);
                Debug.Log($"[HudPreview] {name} → 마우스 {mouse}, 설명 상자: {tip}");
            }

            if (cards || banners || outlines || rear || presets || result)
            {
                if (result) Result(game, hud, Shot);
                else if (presets) Presets(game, hud, target, dir, Shot);
                else if (cards) Cards(game, hud, onGui, scale, W, H, Shot);
                else if (rear) Rear(game, cam, Shot);
                else if (outlines) Outlines(game, root.GetComponentInChildren<TerrainRenderer>(), cam, Shot);
                else Banners(game, hud, root.GetComponentInChildren<TerrainRenderer>(), cam, Shot);
                GameHud.ScreenOverride = null;
                Object.DestroyImmediate(hud.gameObject);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(game.gameObject);
                Object.DestroyImmediate(camObject);
                target.Release();
                return;
            }

            // ① 건설 판(아무것도 고르지 않음): 병영 단추 ② 돌길 단추
            game.Selection.ClearSelection();
            Shot("1_build_barracks", Cell(4));
            Shot("2_build_road", Cell(11));
            // ③ 병영 고름: 궁병 훈련 단추
            game.Selection.ClearSelection();
            buildingField.SetValue(hud, barracks);
            Shot("3_barracks_unit", Cell(1));
            // ④ 군대 고름: 진형 단추 (진형 줄 첫 칸)
            buildingField.SetValue(hud, Entity.Null);
            game.Selection.SelectArmy();
            Shot("4_army_attack", Cell(0));
            // ⑤ 진형 줄 (패널 위 스킬 줄 위) 학익진 칸: GameHud.FormationBarRect 와 같은 계산
            Shot("5_army_formation", hud.FormationCell(4).center);

            GameHud.ScreenOverride = null;
            Object.DestroyImmediate(hud.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }

        /// <summary>
        /// 게임 끝 결과 화면 (13-19): 30초 기록을 미리 채운 뒤 팀 1 사령부·건물을 무너뜨려 판을 끝내고
        /// ① 결과 창(표·꺾은선) ② "계속 보기" 뒤 위쪽 "결과 보기" 단추를 찍는다.
        /// </summary>
        static void Result(PlayGame game, GameHud hud, System.Action<string, Vector2> shot)
        {
            var field = game.Battlefield;
            for (int i = 0; i < 40; i++)   // 20분 판처럼 보이게: 팀 0 은 꾸준히 늘고 팀 1 은 중간에 무너짐
            {
                field.StatsOf(0)?.AddSample(20 + i * 6);
                field.StatsOf(1)?.AddSample(i < 28 ? 25 + i * 5 : math.max(0, 160 - (i - 28) * 14));
            }
            foreach (var b in field.BuildingsOf(1)) field.EntityManager.SetComponentData(b, new Health { Value = 0f });
            int limit = (int)((VictoryRules.CommandGraceSeconds + 5f) / SimTime.TickSeconds);
            for (int i = 0; i < limit && !field.GameOver; i++) game.Session.Tick();
            Debug.Log($"[HudPreview] 결과 화면: 판 끝 {field.GameOver}, 이긴 팀 {field.Winner}");
            shot("result_open", new Vector2(-100, -100));
            hud.Result.Dismiss();
            shot("result_watching", new Vector2(-100, -100));
        }

        /// <summary>
        /// 부대 프리셋 창: ① 게임 중 창(P) ② 게임 시작 전 설정 화면. 둘 다 빈 것·200기 가득·조금 찬 것을 섞어 찍는다.
        /// 플레이어가 저장한 프리셋 파일은 읽지도 쓰지도 않는다 (미리보기용 값을 잠깐 끼운다).
        /// </summary>
        static void Presets(PlayGame game, GameHud hud, RenderTexture target, string dir, System.Action<string, Vector2> shot)
        {
            const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;
            var quick = SquadPresetLibrary.CreateDefault().Presets;
            var draft = SquadPresetPlan.Empty();
            for (int i = 0; i < quick.Count && i < draft.Length; i++) draft[i] = quick[i];
            // 이름이 가장 긴 경우: 병종 여섯 가지를 조금씩
            foreach (var type in SquadPresetPlan.Types.Take(6)) draft[5] = SquadPresetPlan.Change(draft[5], type.Key, 10);

            hud.TogglePresets();
            var live = (SquadPreset[])typeof(GameHud).GetField("_presetDraft", I).GetValue(hud);
            for (int i = 0; i < live.Length && i < draft.Length; i++) live[i] = draft[i];
            ((bool[])typeof(GameHud).GetField("_presetChanged", I).GetValue(hud))[0] = true;   // "적용" 이 켜진 모습
            var panel = (SquadPresetPanel)typeof(GameHud).GetField("_presetPanel", I).GetValue(hud);
            shot("presets_game_full", new Vector2(-100, -100));
            panel.Selected = 5;
            shot("presets_game_mixed", new Vector2(-100, -100));
            panel.Selected = 8;
            shot("presets_game_empty", new Vector2(-100, -100));

            var saved = typeof(SquadPresetSettings).GetField("_player", BindingFlags.NonPublic | BindingFlags.Static);
            var before = saved.GetValue(null);
            var menu = new GameObject("미리보기 메뉴").AddComponent<MainMenu>();
            var backdrop = typeof(MainMenu).GetField("_backdrop", I);
            var picture = MenuBackdrop.Make(960, 540, 20241217);
            try
            {
                saved.SetValue(null, draft);
                backdrop.SetValue(menu, picture);
                typeof(MainMenu).GetField("_white", I).SetValue(menu, Texture2D.whiteTexture);
                var page = typeof(MainMenu).GetField("_page", I);
                var onGui = typeof(MainMenu).GetMethod("OnGUI", I);
                void MenuShot(string pageName, string file, System.Action over = null)
                {
                    page.SetValue(menu, System.Enum.Parse(page.FieldType, pageName));
                    RenderTexture.active = target;
                    GL.Clear(true, true, Color.black);
                    foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                        WithGui(hud, new Vector2(-100, -100), type, () => { onGui.Invoke(menu, null); over?.Invoke(); });
                    var tex = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
                MenuShot("Presets", "hud_presets_menu.png");
                MenuShot("Title", "menu_title.png");
                MenuShot("Credits", "menu_credits.png");
                var options = new GameObject("미리보기 옵션").AddComponent<OptionsMenu>();   // 게임 중 그래픽 탭 (화면·해상도 줄)
                typeof(OptionsMenu).GetField("_open", I).SetValue(options, true);
                typeof(OptionsMenu).GetField("_tab", I).SetValue(options, 1);
                var optionsGui = typeof(OptionsMenu).GetMethod("OnGUI", I);
                MenuShot("Title", "menu_options.png", () => optionsGui.Invoke(options, null));
                typeof(OptionsMenu).GetField("_tab", I).SetValue(options, 3);   // 조작 탭 (13-21)
                MenuShot("Title", "menu_options_keys.png", () => optionsGui.Invoke(options, null));
                Object.DestroyImmediate(options.gameObject);
            }
            finally
            {
                saved.SetValue(null, before);
                backdrop.SetValue(menu, null);
                Object.DestroyImmediate(picture);
                Object.DestroyImmediate(menu.gameObject);
            }
        }

        /// <summary>
        /// 진형 덩어리 테두리: F1 방진 · F2 횡진 · F3 학익진 (부대마다 따로), F4~F6 전군 횡진 — 모두 골라 테두리를 그린다.
        /// 병사는 진형 자리로 바로 옮겨 놓는다. 줌 22(부대별 확대)·60(전체) 그림과 다시 세기 시간.
        /// </summary>
        static void Outlines(PlayGame game, TerrainRenderer terrain, Camera cam, System.Action<string, Vector2> shot)
        {
            var field = game.Battlefield;
            var em = field.EntityManager;
            byte me = game.PlayerTeam;
            var start = game.Session.StartOf(me);
            var forward = math.normalizesafe(-start, new float2(0, 1));
            var side = new float2(-forward.y, forward.x);
            var roster = field.SquadsOf(me);
            void Put(int index, Entity unit)
            {
                if (roster.Squads[index].Preset != null) roster.SetPreset(index, null);
                roster.EnlistNew(unit, q => q == roster.Squads[index], index);
            }
            // 부대마다 창병 120 + 궁병 80 (혼성)
            var centers = new float2[6];
            for (int s = 0; s < 6; s++)
            {
                centers[s] = s < 3 ? start + forward * 30f + side * ((s - 1) * 45f) : start + forward * 85f + side * ((s - 4) * 30f);
                for (int k = 0; k < 200; k++)
                {
                    var type = k < 120 ? UnitCatalog.Spearman : UnitCatalog.Archer;
                    Put(s, field.Spawn(type, me, centers[s] + side * ((k % 20 - 9.5f) * 1.1f) - forward * ((k / 20) * 1.1f), forward));
                }
            }
            field.ApplyFormation(me, roster.Squads[0].Units, FormationKind.Box);
            field.ApplyFormation(me, roster.Squads[1].Units, FormationKind.Line);
            field.ApplyFormation(me, roster.Squads[2].Units, FormationKind.Crane);
            field.ApplyFormation(me, roster.Squads[3].Units.Concat(roster.Squads[4].Units).Concat(roster.Squads[5].Units), FormationKind.Line);
            // 진형 자리로 바로 옮기기
            for (int s = 0; s < 6; s++)
                foreach (var u in roster.Squads[s].Units)
                {
                    var slot = em.GetComponentData<UnitOrder>(u).Slot;
                    em.SetComponentData(u, new Position { Value = slot });
                    em.SetComponentData(u, new TickStart { Value = slot });
                    em.SetComponentData(u, new Facing { Value = forward });
                }
            game.Selection.SetSelection(roster.Squads.Take(6).SelectMany(q => q.Units).ToList());

            var outline = new GameObject("Formation Outline").AddComponent<FormationOutline>();
            outline.Init(game, terrain);
            var rts = cam.GetComponent<RtsCameraController>();
            string[] names = { "box", "line", "crane" };
            // 가는 선부터 (batchmode 는 앞 그리기가 남으므로 굵은 선이 나중에 덮게)
            cam.orthographicSize = 22f;
            outline.Refresh();
            outline.Draw();
            for (int s = 0; s < 3; s++)
            {
                rts.CenterOn(field.SquadCenter(roster.Squads[s]).Value);
                shot($"outline_{s + 1}_{names[s]}", new Vector2(-100, -100));
            }
            rts.CenterOn(field.SquadCenter(roster.Squads[4]).Value);
            shot("outline_4_army_line", new Vector2(-100, -100));
            cam.orthographicSize = 60f;
            outline.Draw();
            rts.CenterOn(start + forward * 58f);
            shot("outline_5_all_zoom60", new Vector2(-100, -100));
            Debug.Log($"[HudPreview] 테두리: 덩어리 {outline.Blobs}개, 선 조각 {outline.Segments}개");

            const int Runs = 100;
            double total = 0, worst = 0;
            for (int i = 0; i < Runs; i++)
            {
                outline.Refresh();
                total += outline.LastRefreshMs; worst = System.Math.Max(worst, outline.LastRefreshMs);
            }
            double one = 0, draw = 0;
            for (int i = 0; i < Runs; i++)
            {
                var sw = Stopwatch.StartNew();
                outline.RefreshSquad(i % 6);
                one += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                outline.Draw();
                draw += sw.Elapsed.TotalMilliseconds;
            }
            Debug.Log($"[HudPreview] 테두리 (고른 부대 6개 × 200기): 고른 유닛이 바뀔 때 전부 {total / Runs:F3}ms (가장 느림 {worst:F3}ms), 평소 프레임당 = 한 부대 {one / Runs:F3}ms + 그리기 {draw / Runs:F3}ms");
            Object.DestroyImmediate(outline.gameObject);
        }

        /// <summary>
        /// 후방 피격 표시: 우리 창병 5부대(1,000기)가 앞을 보고 선 뒤로 적 검병 1,000기가 붙어 등을 친다.
        /// 뒤에서 맞은 유닛 머리 위 주황 불꽃과 부대 카드 주황 테두리를 찍고, 불꽃 그리기 시간을 잰다 (한도: 2,000기 교전에서 추가 0.2ms).
        /// </summary>
        static void Rear(PlayGame game, Camera cam, System.Action<string, Vector2> shot)
        {
            var field = game.Battlefield;
            byte me = game.PlayerTeam, foe = (byte)(1 - me);
            var start = game.Session.StartOf(me);
            var forward = math.normalizesafe(-start, new float2(0, 1));
            var side = new float2(-forward.y, forward.x);
            var roster = field.SquadsOf(me);
            for (int s = 0; s < 5; s++)
            {
                if (roster.Squads[s].Preset != null) roster.SetPreset(s, null);
                var c = start + forward * 30f + side * ((s - 2) * 12f);
                for (int k = 0; k < 200; k++)
                {
                    var u = field.Spawn(UnitCatalog.Spearman, me, c + side * ((k % 10 - 4.5f) * 1.1f) - forward * ((k / 10) * 1.1f), forward);
                    int idx = s;
                    roster.EnlistNew(u, q => q == roster.Squads[idx], idx);
                }
            }
            field.SetSquadFront(roster.Squads.Take(5).SelectMany(q => q.Units).ToList(), forward);   // 부대 앞 = 앞쪽 (이동 명령이 없으니 직접)
            // 적: 우리 맨 뒷줄(30 - 19×1.1m) 바로 뒤에서 같은 쪽을 보고 선다 = 우리 등을 친다
            for (int k = 0; k < 1000; k++)
                field.Spawn(UnitCatalog.Swordsman, foe, start + forward * (30f - 22.5f) + side * ((k % 50 - 24.5f) * 1.15f) - forward * ((k / 50) * 1.1f), forward);
            var marks = new GameObject("Rear Hit Marks").AddComponent<RearHitMarks>();
            marks.Init(game);
            int rearHits = 0, ticks = 0;
            while (ticks < 200 && marks.Active < 150) { field.Tick(); rearHits += field.RearHitThisTick.Length; ticks++; }
            Debug.Log($"[HudPreview] 후방 피격: {ticks}틱 동안 {rearHits}번, 지금 불꽃 {marks.Active}개, F1~F5 카드 주황 {string.Join(",", Enumerable.Range(0, 5).Select(i => marks.SquadFlash(i).ToString("F1")))}");
            marks.Advance(0.08f);
            const int Runs = 200;
            marks.Draw();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < Runs; i++) marks.Draw();
            Debug.Log($"[HudPreview] 후방 불꽃 그리기 ({marks.Drawn}개, 유닛 2,000기 교전): 평균 {sw.Elapsed.TotalMilliseconds / Runs:F3}ms (한도 0.2ms)");
            var rts = cam.GetComponent<RtsCameraController>();
            cam.orthographicSize = 16f;
            rts.CenterOn(start + forward * 12f);
            shot("rear_zoom16", new Vector2(-100, -100));
            cam.orthographicSize = 40f;
            marks.Draw();
            shot("rear_zoom40", new Vector2(-100, -100));
        }

        /// <summary>
        /// 전장 부대 깃발: 우리 부대 5(F2 고름, F4 굶주림)·적 부대 3(보이는 곳)·우리 정찰대 2, 줌 60·22 그림과 그리기 시간.
        /// </summary>
        static void Banners(PlayGame game, GameHud hud, TerrainRenderer terrain, Camera cam, System.Action<string, Vector2> shot)
        {
            var field = game.Battlefield;
            byte me = game.PlayerTeam, foe = (byte)(1 - me);
            var start = game.Session.StartOf(me);
            var forward = math.normalizesafe(-start, new float2(0, 1));
            var side = new float2(-forward.y, forward.x);
            var roster = field.SquadsOf(me);
            var enemyRoster = field.SquadsOf(foe);
            var types = new[] { UnitCatalog.Spearman, UnitCatalog.Archer, UnitCatalog.Swordsman, UnitCatalog.Crossbowman, UnitCatalog.All.First(t => t.Stats.Mounted && t.Id != UnitCatalog.ScoutCavalry.Id) };
            // 부대 번호를 정해 넣는다 (프리셋을 비워 아무 병종이나)
            void Put(SquadRoster r, int index, Entity unit)
            {
                if (r.Squads[index].Preset != null) r.SetPreset(index, null);
                r.EnlistNew(unit, q => q == r.Squads[index], index);
            }
            // 우리 부대 5: 옆으로 나란히 (부대마다 10×20 = 200기)
            for (int s = 0; s < 5; s++)
            {
                var c = start + forward * 22f + side * ((s - 2) * 14f);
                for (int k = 0; k < 200; k++)
                    Put(roster, s, field.Spawn(types[s], me, c + side * ((k % 10 - 4.5f) * 1.1f) - forward * ((k / 10) * 1.1f), forward));
            }
            // 적 부대 3: 앞쪽 45m (보이는 곳)
            for (int s = 0; s < 3; s++)
            {
                var c = start + forward * 36f + side * ((s - 1) * 16f);
                for (int k = 0; k < 200; k++)
                    Put(enemyRoster, s, field.Spawn(types[s], foe, c + side * ((k % 10 - 4.5f) * 1.1f) + forward * ((k / 10) * 1.1f), -forward));
            }
            for (int t = 0; t < 10; t++) field.Tick();   // 시야 갱신 (AI 는 돌리지 않음)
            var starving = typeof(Squad).GetProperty("Starving");
            var stageProp = typeof(Squad).GetProperty("StarvationStage");
            starving.SetValue(roster.Squads[3], true); stageProp.SetValue(roster.Squads[3], (byte)2);   // F4 심한 굶주림
            starving.SetValue(roster.Squads[4], true); stageProp.SetValue(roster.Squads[4], (byte)1);   // F5 굶주림
            GuardHill(field.EntityManager, roster.Squads[0], enemyRoster.Squads[0].Units[0], true);    // F1 언덕 지킴, 싸우는 중
            GuardHill(field.EntityManager, roster.Squads[2], enemyRoster.Squads[0].Units[0], false);   // F3 언덕 지킴, 준비 중
            game.Selection.SetSelection(roster.Squads[1].Units);

            var banners = new GameObject("Squad Banners").AddComponent<SquadBanners>();
            banners.Init(game, terrain);
            var rts = cam.GetComponent<RtsCameraController>();
            rts.CenterOn(start + forward * 32f);
            foreach (var zoom in new[] { 60f, 22f })
            {
                cam.orthographicSize = zoom;
                banners.Refresh();
                banners.Follow(10f);   // 바로 제자리로
                shot($"banners_zoom{zoom:0}", new Vector2(-100, -100));
                var bs = banners.Banners;
                Debug.Log($"[HudPreview] 줌 {zoom}: 깃발 {bs.Count}개 (우리 부대 {bs.Count(b => b.Mine && !b.Scout)}, 정찰대 {bs.Count(b => b.Scout)}, 적 {bs.Count(b => !b.Mine)}), 화면 안 {bs.Count(b => b.OnScreen)}, 고름 {string.Join(",", bs.Where(b => b.Selected).Select(b => $"F{b.Index + 1}"))}, 굶주림 {string.Join(",", bs.Where(b => b.Starving).Select(b => $"F{b.Index + 1}"))}");
            }

            // 시간: 그리기(Repaint), 다시 세기(Refresh, 4프레임마다)
            const int Runs = 200;
            double draw = 0, refresh = 0, worst = 0;
            WithGui(hud, Vector2.zero, EventType.Repaint, () =>
            {
                banners.Draw();
                for (int i = 0; i < Runs; i++)
                {
                    var sw = Stopwatch.StartNew();
                    banners.Draw();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    draw += ms; worst = System.Math.Max(worst, ms);
                }
            });
            for (int i = 0; i < Runs; i++)
            {
                var sw = Stopwatch.StartNew();
                banners.Refresh();
                banners.Follow(0.016f);
                refresh += sw.Elapsed.TotalMilliseconds;
            }
            Debug.Log($"[HudPreview] 깃발 그리기 {banners.Banners.Count}개: 평균 {draw / Runs:F3}ms (가장 느림 {worst:F3}ms), 다시 세기 {refresh / Runs:F3}ms (4프레임마다 → 프레임당 {refresh / Runs / 4:F3}ms), 한도 0.2ms");

            // 클릭: F3 깃발을 누르면 F3 고름
            var f3 = banners.Banners.First(b => b.Mine && !b.Scout && b.Index == 2);
            var center = f3.Screen.center;
            hud.SendMessage("Awake");   // batchmode 에서는 Awake 가 저절로 불리지 않아 GameHud.Instance 가 비어 있다
            bool took = SquadBanners.TryClick(new Vector2(center.x, cam.pixelHeight - center.y), false);
            Debug.Log($"[HudPreview] F3 깃발 클릭: {took}, 고른 {game.Selection.Selected.Count}기, F3 부대원만: {game.Selection.Selected.All(u => roster.SquadOf(u) == 2)} (F3 {roster.Squads[2].Count}기)");
            Object.DestroyImmediate(banners.gameObject);
        }

        /// <summary>언덕 지킴 표시를 켠다 (규칙이 켜는 값을 직접 넣음). fighting 이면 앞 20기를 교전 중으로.</summary>
        static void GuardHill(EntityManager em, Squad squad, Entity enemy, bool fighting)
        {
            int n = 0;
            foreach (var e in squad.Units)
            {
                var s = em.GetComponentData<UnitStrategy>(e);
                s.HillGuard = true;
                em.SetComponentData(e, s);
                if (!fighting || n++ >= 20) continue;
                var c = em.GetComponentData<UnitCombat>(e);
                c.Target = enemy; c.TimeSinceAttack = 0.5f;
                em.SetComponentData(e, c);
            }
        }

        /// <summary>
        /// 부대 카드 상태: F1 고름, F4 교전, F6 반쯤 죽음, F7 체력 40%, F8 굶주림, F9 비어 있음 (나머지 가득, 대표 병종은 구성마다 다름).
        /// 카드 줄만 크게 잘라 cards_*.png 로, 카드 줄 그리기 시간도 잰다.
        /// </summary>
        static void Cards(PlayGame game, GameHud hud, MethodInfo onGui, float scale, int W, int H, System.Action<string, Vector2> shot)
        {
            var field = game.Battlefield;
            var em = field.EntityManager;
            var roster = field.SquadsOf(game.PlayerTeam);
            var sq = roster.Squads;
            var killer = field.UnitsOf((byte)(1 - game.PlayerTeam)).First();
            void Kill(IEnumerable<Entity> list) { foreach (var e in list) field.AddDamage(killer, e, 1e6f); }
            Kill(roster.Unassigned.ToList());   // 대기 병사가 빈자리를 채우지 않게
            for (int t = 0; t < 100; t++) game.Session.Tick();
            Kill(sq[5].Units.Where((_, i) => i % 2 == 0).ToList());
            Kill(sq[8].Units.ToList());
            for (int t = 0; t < 100; t++) game.Session.Tick();   // 죽은 병사가 부대에서 빠질 때까지
            foreach (var e in sq[6].Units) em.SetComponentData(e, new Health { Value = field.TypeOf(e).Stats.MaxHp * 0.4f });
            typeof(Squad).GetProperty("Starving").SetValue(sq[7], true);
            typeof(Squad).GetProperty("StarvationStage").SetValue(sq[7], (byte)2);   // F8 심한 굶주림
            typeof(Squad).GetProperty("Starving").SetValue(sq[4], true);
            typeof(Squad).GetProperty("StarvationStage").SetValue(sq[4], (byte)1);   // F5 굶주림
            sq[7].SetFood(sq[7].FoodCapacity * 0.05f);
            var enemy = killer;
            foreach (var e in sq[3].Units.Take(20))
            {
                var c = em.GetComponentData<UnitCombat>(e);
                c.Target = enemy; c.TimeSinceAttack = 0.5f;
                em.SetComponentData(e, c);
            }
            GuardHill(em, sq[3], enemy, true);    // F4 언덕 지킴, 싸우는 중
            GuardHill(em, sq[1], enemy, false);   // F2 언덕 지킴, 준비 중
            game.Selection.SetSelection(sq[0].Units);
            for (int i = 0; i < sq.Count; i++)
                Debug.Log($"[HudPreview] F{i + 1}: {sq[i].Preset?.Name} {sq[i].Count}기, 대표 {SquadCardMath.Lead(sq[i].CountsByType)?.Name}, 체력 {SquadCardMath.HealthFraction(em, sq[i].Units):P0}");

            // 카드 줄 자리 (GameHud.SquadBarRect 와 같은 계산)
            Vector2 CardCenter(int cell) => hud.CardRect(cell).center;

            shot("cards_hover_f2", CardCenter(3));
            shot("cards_hover_f4", CardCenter(5));
            shot("cards_hover_f8", CardCenter(9));

            // 그리기 시간: 카드 줄만 200번 (체력 합은 10번에 한 번 다시 셈 — 실제와 같음)
            var drawBar = typeof(GameHud).GetMethod("DrawSquadBar", BindingFlags.NonPublic | BindingFlags.Instance);
            var styles = typeof(GameHud).GetMethod("Styles", BindingFlags.NonPublic | BindingFlags.Instance);
            double ms = 0, worst = 0;
            const int Runs = 200;
            WithGui(hud, Vector2.zero, EventType.Repaint, () =>
            {
                styles.Invoke(hud, null);
                drawBar.Invoke(hud, null);   // 첫 번은 병종 초상(3D 모델 그림) 만들기라 빼고 잰다
                for (int i = 0; i < Runs; i++)
                {
                    var sw = Stopwatch.StartNew();
                    drawBar.Invoke(hud, null);
                    double one = sw.Elapsed.TotalMilliseconds;
                    ms += one; worst = System.Math.Max(worst, one);
                }
            });
            // 나눠 재기: 카드 그림만 (9장), 정찰 칸만
            double cardsOnly = 0, scoutOnly = 0;
            var drawScout = typeof(GameHud).GetMethod("DrawScoutCell", BindingFlags.NonPublic | BindingFlags.Instance);
            var sample = new SquadCard { Title = "F1", Name = "보병대", Lead = UnitCatalog.Spearman, Count = 142, Capacity = 200, Health = 0.7f, Food = 0.5f, Formation = FormationKind.Box, InCombat = true };
            WithGui(hud, Vector2.zero, EventType.Repaint, () =>
            {
                for (int i = 0; i < Runs; i++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int k = 0; k < 9; k++) SquadCardView.Draw(new Rect(100 + k * 110, 500, 100, 90), sample, scale);
                    cardsOnly += sw.Elapsed.TotalMilliseconds;
                    sw.Restart();
                    if (drawScout != null) drawScout.Invoke(hud, new object[] { new Rect(10, 500, 100, 90), new HashSet<Entity>() });
                    scoutOnly += sw.Elapsed.TotalMilliseconds;
                }
            });
            Debug.Log($"[HudPreview]   카드 그림 9장만 {cardsOnly / Runs:F3}ms, 정찰 칸만 {scoutOnly / Runs:F3}ms");
            Debug.Log($"[HudPreview] 카드 줄 그리기 (부대 {sq.Count}개, 병사 {sq.Sum(q => q.Count)}기): 평균 {ms / Runs:F3}ms, 가장 느림 {worst:F3}ms (한도 1ms)");
        }

        /// <summary>
        /// Layout·Repaint 사건으로 hud.OnGUI 를 지금 렌더 대상(왼쪽 위 원점 화면 좌표)에 그린다.
        /// UI Toolkit 의 IMGUIContainer 와 같은 방식: BeginContainer(OnGUI 깊이 올림) → BeginGUI → OnGUI → EndGUI → EndContainer.
        /// </summary>
        static void DrawGui(GameHud hud, MethodInfo onGui, Vector2 mouse)
        {
            foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                WithGui(hud, mouse, type, () =>
                {
                    if (type == EventType.Repaint && SquadBanners.Current != null) SquadBanners.Current.Draw();   // 전장 깃발은 HUD 아래
                    onGui.Invoke(hud, null);
                });
        }

        static void WithGui(GameHud hud, Vector2 mouse, EventType type, System.Action draw)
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
            var screen = new Rect(0, 0, GameHud.ScreenWidth, GameHud.ScreenHeight);
            Event.current = new Event { type = type, mousePosition = mouse };
            GL.PushMatrix();
            beginContainer.Invoke(null, new[] { state });
            // 실제 화면(batchmode 800×600) 대신 원하는 크기로 그리게 클립을 넓힌다
            parent.Invoke(null, new object[] { Matrix4x4.identity, Matrix4x4.identity, screen });
            begin.Invoke(null, new object[] { 0, hud.GetInstanceID(), 1 });
            push.Invoke(null, new object[] { screen, Vector2.zero, Vector2.zero, false });
            Event.current = new Event { type = type, mousePosition = mouse };   // BeginGUI·클립이 사건을 바꾸므로 다시
            GL.LoadPixelMatrix(0, screen.width, screen.height, 0);   // 클립을 쌓으면 실제 화면 기준 행렬로 돌아가므로 다시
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
