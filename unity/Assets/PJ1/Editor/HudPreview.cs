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
            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = cards ? 2000 : 200 }, cam);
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
            var workers = mine.Where(e => field.TypeOf(e)?.Id == UnitCatalog.Worker.Id).ToList();

            // 패널 단추 자리 (GameHud.PanelRect 와 같은 계산)
            float scale = Mathf.Clamp(H / 1080f, 0.75f, 1.6f);
            float pw = 3 * 72f * scale + 16f * scale, ph = 4 * 56f * scale + 16f * scale, m = 10f * scale;
            var panel = new Rect(W - m - pw, H - m - ph, pw, ph);
            Vector2 Cell(int i) => new(panel.x + 8f * scale + (i % 3 + 0.5f) * 72f * scale, panel.y + 8f * scale + (i / 3 + 0.5f) * 56f * scale);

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

            if (cards)
            {
                Cards(game, hud, onGui, scale, W, H, Shot);
                GameHud.ScreenOverride = null;
                Object.DestroyImmediate(hud.gameObject);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(game.gameObject);
                Object.DestroyImmediate(camObject);
                target.Release();
                return;
            }

            // ① 일꾼 고름: 병영 단추(2번째 줄 가운데) ② 돌길 단추
            game.Selection.SetSelection(workers);
            Shot("1_workers_barracks", Cell(3));
            Shot("2_workers_road", Cell(9));
            // ③ 병영 고름: 궁병 훈련 단추
            game.Selection.ClearSelection();
            buildingField.SetValue(hud, barracks);
            Shot("3_barracks_unit", Cell(1));
            // ④ 군대 고름: 진형 단추 (진형 줄 첫 칸)
            buildingField.SetValue(hud, Entity.Null);
            game.Selection.SelectArmy();
            Shot("4_army_attack", Cell(0));
            // ⑤ 진형 줄 (패널 위 스킬 줄 위) 학익진 칸: GameHud.FormationBarRect 와 같은 계산
            float fy = panel.y - 52f * scale - 6f * scale - 106f * scale - 6f * scale;
            float fw = (pw - 5f * scale) / 3f, fh = (106f * scale - 22f * scale - 5f * scale) / 3f;
            Shot("5_army_formation", new Vector2(panel.x + 5f * scale + 1.5f * fw, fy + 21f * scale + 1.5f * fh));

            GameHud.ScreenOverride = null;
            Object.DestroyImmediate(hud.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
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
            Kill(roster.Unassigned.Where(e => field.TypeOf(e)?.Id != UnitCatalog.Worker.Id).ToList());   // 대기 병사가 빈자리를 채우지 않게
            for (int t = 0; t < 100; t++) game.Session.Tick();
            Kill(sq[5].Units.Where((_, i) => i % 2 == 0).ToList());
            Kill(sq[8].Units.ToList());
            for (int t = 0; t < 100; t++) game.Session.Tick();   // 죽은 병사가 부대에서 빠질 때까지
            foreach (var e in sq[6].Units) em.SetComponentData(e, new Health { Value = field.TypeOf(e).Stats.MaxHp * 0.4f });
            typeof(Squad).GetProperty("Starving").SetValue(sq[7], true);
            sq[7].SetFood(sq[7].FoodCapacity * 0.05f);
            var enemy = killer;
            foreach (var e in sq[3].Units.Take(20))
            {
                var c = em.GetComponentData<UnitCombat>(e);
                c.Target = enemy; c.TimeSinceAttack = 0.5f;
                em.SetComponentData(e, c);
            }
            game.Selection.SetSelection(sq[0].Units);
            for (int i = 0; i < sq.Count; i++)
                Debug.Log($"[HudPreview] F{i + 1}: {sq[i].Preset?.Name} {sq[i].Count}기, 대표 {SquadCardMath.Lead(sq[i].CountsByType)?.Name}, 체력 {SquadCardMath.HealthFraction(em, sq[i].Units):P0}");

            // 카드 줄 자리 (GameHud.SquadBarRect 와 같은 계산)
            float mmR = 10f * scale + 240f * scale;
            float pw = 3 * 72f * scale + 16f * scale, panelX = W - 10f * scale - pw;
            var info = new Rect(mmR + 10f * scale, H - 10f * scale - 110f * scale, panelX - mmR - 20f * scale, 110f * scale);
            float bh = 104f * scale;
            var bar = new Rect(info.x, info.y - bh - 6f * scale, info.width, bh);
            float cw = (bar.width - 4f * scale) / (sq.Count + 2);
            Vector2 CardCenter(int cell) => new(bar.x + 4f * scale + (cell + 0.5f) * cw, bar.center.y);

            shot("cards_hover_f2", CardCenter(3));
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
                WithGui(hud, mouse, type, () => onGui.Invoke(hud, null));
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
            try { draw(); }
            finally
            {
                pop.Invoke(null, null);
                end.Invoke(null, new object[] { 1 });
                parentPop.Invoke(null, null);
                endContainer.Invoke(null, null);
                GL.PopMatrix();
            }
        }
    }
}
