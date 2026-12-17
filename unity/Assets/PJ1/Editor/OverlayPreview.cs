using System.Collections.Generic;
using System.IO;
using System.Linq;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 전략 정보 표시(<see cref="StrategicOverlay"/>, graphics-plan 2단계) 미리보기: 실제 화면 코드로 장면을 꾸며 PNG 로 저장한다 (게임 창 없음, -nographics 빼고).
    /// 1 내 산성(방어 병력 있음 → 성문 빗장) + 고지 깃발(우리 주둔)  2 적 산성에 내 병력이 들어가 점령 중(주황 고리)
    /// 3 적 무리를 보고 떠난 뒤 남은 적 목격 점선 원  4 내 유닛 머리 위 은신(초록)·굶주림(빨강) 표시.
    /// 글자(요충지 이름·"적 N · M초 전")는 OnGUI 라 이 그림에는 나오지 않는다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.OverlayPreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class OverlayPreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/OverlayPreview";
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var options = new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 1 };
            var game = PlayGame.Create(options, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;   // 건물을 실제 땅 높이에 (게임은 StartGame 에서 넣음)
            var overlay = new GameObject("Strategic Overlay").AddComponent<StrategicOverlay>();
            overlay.Init(game, terrain);
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();

            // 내 시작 지점에서 가까운 고지 둘(3단계 이상)과 협로·협곡 하나
            var start = game.Session.StartOf(me);
            var points = field.Strategic.Points;
            var highs = points.Where(p => p.Kind == StrategicKind.HighGround && p.Value >= 3).OrderBy(p => math.distance(p.Position, start)).Take(2).ToList();
            var pass = points.Where(p => p.Kind != StrategicKind.HighGround).OrderBy(p => math.distance(p.Position, start)).First();
            Debug.Log($"[OverlayPreview] 고지 {highs.Count}곳, 협로 {pass.Label} at {pass.Position}");

            List<Entity> Group(UnitType type, byte team, float2 at, int n)
            {
                var list = new List<Entity>();
                for (int i = 0; i < n; i++)
                    list.Add(field.Spawn(type, team, at + new float2((i % 4 - 1.5f) * 1.3f, (i / 4 - 1f) * 1.3f), new float2(0, 1)));
                return list;
            }

            // 1 내 산성 + 방어 병력
            field.SpawnBuilding(BuildingKind.Fortress, me, highs[0].Position);
            Group(UnitCatalog.Spearman, me, highs[0].Position + new float2(3, 3), 12);
            // 2 적 산성(방어 병력 없음) 안에 내 병력
            field.SpawnBuilding(BuildingKind.Fortress, 1, highs[1].Position);
            Group(UnitCatalog.Swordsman, me, highs[1].Position + new float2(-3, 2), 8);
            // 3 협로의 적 무리를 내 정찰병이 보고 떠난다
            var enemyAt = pass.Position;
            Group(UnitCatalog.Hammerman, 1, enemyAt, 10);
            var scouts = Group(UnitCatalog.Scout, me, enemyAt + new float2(0, -18f), 2);
            // 4 시작 지점 내 무리 (나중에 은신·굶주림 표시를 켠다)
            var camp = Group(UnitCatalog.Archer, me, start + new float2(0, -10f), 8);
            var camp2 = Group(UnitCatalog.Scout, me, start + new float2(6f, -10f), 4);

            int ticks = 0;
            void Advance(float seconds)
            {
                float end = ticks * SimTime.TickSeconds + seconds;
                while (ticks * SimTime.TickSeconds < end)
                {
                    game.Session.Tick();
                    if (++ticks % 10 == 0) overlay.SendMessage("LateUpdate");   // 게임처럼 계속 갱신 (적 목격 기록)
                }
            }
            Advance(2f);   // 시야·주둔 갱신, 정찰병이 적을 봄
            field.IssueMove(scouts, enemyAt + new float2(0, -80f));
            Advance(6f);   // 정찰병이 떠나 목격 기록만 남음, 적 산성 점령 진행

            // 은신·굶주림 표시 강제로 켜기 (화면 확인용)
            var em = field.EntityManager;
            foreach (var e in camp.Where(em.Exists))
            {
                var s = em.GetComponentData<UnitStrategy>(e); s.Starving = true; em.SetComponentData(e, s);
            }
            foreach (var e in camp2.Where(em.Exists))
            {
                var s = em.GetComponentData<UnitStealth>(e); s.Concealed = true; em.SetComponentData(e, s);
            }

            for (int i = 0; i < 16; i++) overlay.SendMessage("LateUpdate");   // 표시할 유닛 다시 찾기 (15 프레임마다)

            void Shot(string name, float2 at, float size)
            {
                rts.CenterOn(at);
                cam.orthographicSize = size;
                rts.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                cam.orthographicSize = size;
                units.SendMessage("LateUpdate");
                overlay.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                buildings.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                string file = Path.Combine(dir, name + ".png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[OverlayPreview] {name} → {file}");
            }

            Debug.Log($"[OverlayPreview] 주둔 팀: {string.Join(",", field.StrategicHolders)}, 적 산성 점령 진행 {field.CaptureProgress(field.BuildingsOf(1).First()):0.00}");
            Shot("1_my_fortress", highs[0].Position, 22f);
            Shot("2_capture", highs[1].Position, 22f);
            Shot("3_sighting", enemyAt + new float2(0, -10f), 26f);
            Shot("4_marks", start + new float2(3f, -10f), 9f);

            // 5 미니맵: 지형·안개 위에 요충지 ▲◆·적 목격 고리 (실제 HUD 와 같은 함수)
            const int mm = 256;
            var basePx = new Color32[mm * mm];
            var px = new Color32[mm * mm];
            MinimapImage.BuildBase(game.Map, mm, basePx);
            MinimapImage.ApplyFog(game.Map, mm, basePx, field.VisionOf(me), px);
            overlay.DrawMinimap(px, mm, game.Map);
            var mini = new Texture2D(mm, mm, TextureFormat.RGBA32, false);
            mini.SetPixels32(px);
            mini.Apply();
            File.WriteAllBytes(Path.Combine(dir, "5_minimap.png"), mini.EncodeToPNG());
            Object.DestroyImmediate(mini);

            // 6 진형 아이콘 7장을 한 줄로 (어두운 배경, 2배)
            var kinds = Formation.All;
            int cell = FormationIcons.Size * 2;
            var strip = new Texture2D(cell * kinds.Length, cell, TextureFormat.RGBA32, false);
            var bg = new Color(0.12f, 0.12f, 0.11f, 1f);
            for (int k = 0; k < kinds.Length; k++)
            {
                var icon = FormationIcons.Of(kinds[k]);
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++)
                    {
                        var c = icon.GetPixel(x / 2, y / 2);
                        strip.SetPixel(k * cell + x, y, Color.Lerp(bg, new Color(c.r, c.g, c.b, 1f), c.a));
                    }
            }
            strip.Apply();
            File.WriteAllBytes(Path.Combine(dir, "6_formation_icons.png"), strip.EncodeToPNG());
            Object.DestroyImmediate(strip);
            Debug.Log("[OverlayPreview] 진형 아이콘 순서: " + string.Join(", ", kinds.Select(Formation.Name)));

            // 7 병종 아이콘 14장 (실제 3D 모델, 내 스킨·팀 색)
            int us = UnitIcons.Size;
            var types = UnitCatalog.All;
            var units14 = new Texture2D(us * 7, us * 2, TextureFormat.RGBA32, false);
            for (int k = 0; k < types.Count; k++)
            {
                var icon = UnitIcons.For(types[k]);
                int ox = (k % 7) * us, oy = (1 - k / 7) * us;
                for (int y = 0; y < us; y++)
                    for (int x = 0; x < us; x++)
                    {
                        var c = icon.GetPixel(x, y);
                        units14.SetPixel(ox + x, oy + y, Color.Lerp(bg, new Color(c.r, c.g, c.b, 1f), c.a));
                    }
            }
            units14.Apply();
            File.WriteAllBytes(Path.Combine(dir, "7_unit_icons.png"), units14.EncodeToPNG());
            Object.DestroyImmediate(units14);

            Object.DestroyImmediate(overlay.gameObject);
            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
