using System.Collections;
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

namespace PJ1.EditorTools
{
    /// <summary>
    /// "창 확인" 목록 중 창 없이 볼 수 있는 것을 찍는다: 첫 게임 안내, 경고 글자·미니맵 깜빡임, 보급 수레와 단추, 요충지·적 목격 글자, 선택 고리.
    /// GUI 는 <see cref="HudPreview"/> 의 그리기 방식(WithGui)을 빌려 쓴다. 게임 창 없음, -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.HudTourPreview.Run -logFile 로그 -- -out 폴더 [-size 1920x1080]
    /// 결과: tour_1_guide·2_guide_done·3_alert·4_cart·5_points·6_sighting.png
    /// </summary>
    public static class HudTourPreview
    {
        const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;

        public static void Run()
        {
            // 그리기 요청은 프레임이 끝나야 비워진다: 한 프레임에 여러 장을 찍으면 그림자 판이 장수만큼 겹쳐 새까매지므로 한 장마다 에디터 프레임을 넘긴다
            var steps = Render();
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

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static IEnumerator Render()
        {
            string dir = Arg("-out", "Temp/HudTour");
            Directory.CreateDirectory(dir);
            var size = Arg("-size", "1920x1080").Split('x').Select(int.Parse).ToArray();
            int W = size[0], H = size[1];
            GameHud.ScreenOverride = new Vector2Int(W, H);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 1 };
            var cam = new GameObject("미리보기 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            var overlay = new GameObject("Strategic Overlay").AddComponent<StrategicOverlay>();
            overlay.Init(game, terrain);
            var rings = new GameObject("Selection").AddComponent<SelectionRenderer>();
            rings.Init(game, terrain);
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var hud = new GameObject("HUD").AddComponent<GameHud>();
            hud.Attach(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var start = game.Session.StartOf(me);

            var withGui = typeof(HudPreview).GetMethod("WithGui", BindingFlags.NonPublic | BindingFlags.Static);
            var redraw = typeof(GameHud).GetMethod("RedrawMinimap", I);
            var age = typeof(GameHud).GetField("_alertAge", I);
            var guis = new List<MonoBehaviour> { overlay, hud };

            void Shot(string name, float2 at, float zoom, Vector2? mouse = null)
            {
                cam.orthographicSize = zoom;
                rts.CenterOn(at);
                units.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                overlay.SendMessage("LateUpdate");
                rings.SendMessage("LateUpdate");
                cam.Render();
                redraw.Invoke(hud, null);
                RenderTexture.active = target;
                foreach (var gui in guis)
                    foreach (var type in new[] { EventType.Layout, EventType.Repaint })
                    {
                        var onGui = gui.GetType().GetMethod("OnGUI", I);
                        withGui.Invoke(null, new object[] { hud, mouse ?? new Vector2(-100, -100), type, (System.Action)(() => onGui.Invoke(gui, null)) });
                    }
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"tour_{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[HudTour] {name} 저장");
            }

            void Advance(float seconds)
            {
                int ticks = (int)math.ceil(seconds / SimTime.TickSeconds);
                for (int i = 1; i <= ticks; i++) { game.Session.Tick(); if (i % 10 == 0) overlay.SendMessage("LateUpdate"); }
            }

            List<Entity> Group(UnitType type, byte team, float2 at, int n) => Enumerable.Range(0, n)
                .Select(i => field.Spawn(type, team, at + new float2((i % 6 - 2.5f) * 1.3f, (i / 6 - 1f) * 1.3f), new float2(0, 1))).ToList();

            Advance(1f);

            // 1·2 첫 게임 안내: 첫 할 일, 방금 해낸 순간(다음 할 일)
            var guide = GuideOverlay.Attach(game);
            guis.Add(guide);
            Shot("1_guide", start, 40f);
            yield return null;
            ((FirstGameGuide)typeof(GuideOverlay).GetField("_guide", I).GetValue(guide)).Skip();
            typeof(GuideOverlay).GetField("_flash", I).SetValue(guide, 1f);
            Shot("2_guide_done", start, 40f);
            yield return null;
            guis.Remove(guide);
            Object.DestroyImmediate(guide.gameObject);

            // 3 경고: 본진 공격(위험) — 글자 줄과 미니맵 깜빡임
            hud.Alerts.Raise(AlertKind.BuildingDone, start + new float2(60f, 0f), "병영 완성");
            hud.Alerts.Raise(AlertKind.BaseAttacked, start, "본진이 공격받고 있습니다");
            age.SetValue(hud, 0.2f);   // 다 나타난 때
            Shot("3_alert", start, 40f);
            yield return null;
            age.SetValue(hud, 99f);

            // 4 보급 수레: 실은 것 두 대·빈 것 한 대
            var carts = new[] { 100f, 100f, 0f }.Select((load, i) => field.SpawnSupplyCart(me, start + new float2(-5f + i * 5f, -14f), load)).ToList();
            Group(UnitCatalog.Swordsman, me, start + new float2(0f, -22f), 12);
            game.Selection.SetSelection(carts);
            Shot("4_cart", start + new float2(0f, -17f), 12f);
            yield return null;
            game.Selection.ClearSelection();

            // 5 요충지 이름: 가장 가까운 고지에 우리 병력, 마우스를 깃발에 올림
            var point = field.Strategic.Points.OrderBy(p => math.distance(p.Position, start)).First();
            Group(UnitCatalog.Spearman, me, point.Position, 12);
            Advance(2f);
            cam.orthographicSize = 22f;
            rts.CenterOn(point.Position);
            var flag = cam.WorldToScreenPoint(new Vector3(point.Position.x, terrain.HeightAt(point.Position) + 4.5f, point.Position.y));
            Shot("5_points", point.Position, 22f, new Vector2(flag.x, H - flag.y));
            yield return null;

            // 6 적 목격: 정찰병이 적 무리를 보고 떠난 뒤
            var foeAt = field.Strategic.Points.Where(p => p.Index != point.Index).OrderBy(p => math.distance(p.Position, start)).First().Position;
            Group(UnitCatalog.Hammerman, (byte)(1 - me), foeAt, 10);
            var scouts = Group(UnitCatalog.Scout, me, foeAt + new float2(0f, -18f), 2);
            Advance(2f);
            field.IssueMove(scouts, foeAt + new float2(0f, -80f));
            // 화면에서 사라진 목격만 글자로 나온다: 정찰이 물러나 적이 안 보일 때까지 돌린 뒤 그 자리를 찍는다
            Sighting? Lost()
            {
                if (typeof(StrategicOverlay).GetField("_sightings", I).GetValue(overlay) is not EnemySightings seen) return null;
                foreach (var s in seen.All) if (seen.IsStale(s)) return s;
                return null;
            }
            float waited = 0f;
            for (; waited < 60f && Lost() == null; waited += 1f) Advance(1f);
            var lost = Lost();
            Debug.Log(lost is { } l ? $"[HudTour] 목격 기록: 적 {l.Count}기, {waited:0}초 기다림" : "[HudTour] 경고: 60초 동안 사라진 적 목격이 없음");
            Advance(5f);
            Shot("6_sighting", (Lost() ?? lost)?.Position ?? foeAt, 26f);
            yield return null;

            GameHud.ScreenOverride = null;
            target.Release();
        }
    }
}
