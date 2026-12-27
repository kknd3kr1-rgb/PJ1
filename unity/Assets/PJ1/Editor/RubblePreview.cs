using System.Diagnostics;
using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 건물 피해 상태·잔해 미리보기 (기획 할당 "건물 피해 상태", 2026-12-18): 사령부·병영·저장소를 체력 100·50·20% 로 세 줄 세우고,
    /// 옆에 실제로 부순 건물(체력 0 → 틱 → 부서진 건물 목록)의 잔해를 1초(연기)·15초·27초(가라앉는 중) 모습으로 찍는다.
    /// 건물 30채(피해 섞음)·잔해 30개 그리기 시간도 잰다. 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.RubblePreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class RubblePreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/RubblePreview";
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rubble = new GameObject("Rubble").AddComponent<BuildingRubble>();
            rubble.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var em = field.EntityManager;
            var start = game.Session.StartOf(game.PlayerTeam);
            var forward = math.normalizesafe(-start, new float2(0, 1));
            var side = new float2(-forward.y, forward.x);
            var origin = start + forward * 45f;

            // 피해 3단계: 열(체력) × 줄(종류)
            var kinds = new[] { BuildingKind.CommandCenter, BuildingKind.Barracks, BuildingKind.Storehouse };
            float[] hps = { 1f, 0.5f, 0.2f };
            for (int r = 0; r < kinds.Length; r++)
                for (int c = 0; c < hps.Length; c++)
                {
                    var e = field.SpawnBuilding(kinds[r], game.PlayerTeam, origin + side * ((c - 1) * 17f) - forward * (r * 15f));
                    em.SetComponentData(e, new Health { Value = BuildingCatalog.Of(kinds[r]).MaxHp * hps[c] });
                }
            // 부술 건물: 오른쪽 옆 줄 (실제 부서진 건물 목록으로 잔해가 생기는지)
            var doomed = new[] { (BuildingKind.CommandCenter, 0f), (BuildingKind.Barracks, 15f), (BuildingKind.Storehouse, 30f) };
            foreach (var (kind, d) in doomed)
            {
                var e = field.SpawnBuilding(kind, game.PlayerTeam, origin + side * 40f - forward * d);
                em.SetComponentData(e, new Health { Value = 0f });
            }
            field.Tick();
            Debug.Log($"[RubblePreview] 부순 건물 3채 → 부서진 건물 목록으로 잔해 {rubble.Count}개");

            cam.orthographicSize = 22f;
            rts.CenterOn(origin - forward * 15f);
            Shot(cam, target, root, buildings, rubble, Path.Combine(dir, "damage_states_22.png"));
            rts.CenterOn(origin + side * 40f - forward * 15f);
            foreach (float age in new[] { 1f, 14f, 12f })   // 누적: 1초, 15초, 27초
            {
                rubble.Advance(age);
                Shot(cam, target, root, buildings, rubble, Path.Combine(dir, $"rubble_{Mathf.RoundToInt(age == 1f ? 1 : age == 14f ? 15 : 27)}s.png"));
            }
            cam.orthographicSize = 60f;
            rts.CenterOn(origin + side * 15f - forward * 15f);
            Shot(cam, target, root, buildings, rubble, Path.Combine(dir, "damage_rubble_60.png"));
            rubble.Advance(4f);
            Debug.Log($"[RubblePreview] 31초 뒤 잔해 {rubble.Count}개 (0 이어야 함)");

            // 성능: 건물 30채 (체력 섞음) + 잔해 30개
            for (int i = 0; i < 21; i++)
            {
                var kind = kinds[i % 3];
                var e = field.SpawnBuilding(kind, game.PlayerTeam, origin + side * (-60f + (i % 7) * 15f) + forward * (20f + (i / 7) * 15f));
                em.SetComponentData(e, new Health { Value = BuildingCatalog.Of(kind).MaxHp * (0.15f + 0.4f * (i % 3)) });
            }
            for (int i = 0; i < 30; i++) rubble.Add(origin + side * (i * 6f - 90f) + forward * 70f, 5f, game.PlayerTeam, i);
            rubble.Advance(2f);   // 연기 나는 중
            cam.orthographicSize = 60f;
            rts.CenterOn(origin + forward * 30f);
            const int Runs = 200;
            buildings.SendMessage("LateUpdate"); rubble.Draw();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < Runs; i++) buildings.SendMessage("LateUpdate");
            double b = sw.Elapsed.TotalMilliseconds / Runs;
            sw.Restart();
            for (int i = 0; i < Runs; i++) rubble.Draw();
            double rb = sw.Elapsed.TotalMilliseconds / Runs;
            Debug.Log($"[RubblePreview] 건물 {CountBuildings(field)}채 그리기 {b:F3}ms (피해 상태 포함), 잔해 {rubble.DrawnPiles}개·연기 {rubble.DrawnSmoke}덩이 {rb:F3}ms");
            Shot(cam, target, root, buildings, rubble, Path.Combine(dir, "perf_30.png"));

            States(field, game, em, origin + forward * 100f, side, forward, cam, rts, target, root, buildings, rubble, dir);

            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }

        /// <summary>짓는 중(진행 25·55·95%)과 완성·손상 두 단계를 한 줄에: 건물 아홉 종류를 세 줄씩, 산성·평야 성채는 따로. 기본 줌(40)과 가까이(24).</summary>
        static void States(Battlefield field, PlayGame game, EntityManager em, float2 at, float2 side, float2 forward, Camera cam, RtsCameraController rts, RenderTexture target, GameObject root, BuildingRenderer buildings, BuildingRubble rubble, string dir)
        {
            void Put(BuildingKind kind, float2 p, float progress, float health)
            {
                var e = field.SpawnBuilding(kind, game.PlayerTeam, p, progress >= 1f);
                var b = em.GetComponentData<Building>(e); b.Progress = progress; em.SetComponentData(e, b);
                em.SetComponentData(e, new Health { Value = BuildingCatalog.Of(kind).MaxHp * health });
            }
            (float progress, float health)[] steps = { (0.25f, 1f), (0.55f, 1f), (0.95f, 1f), (1f, 1f), (1f, 0.5f), (1f, 0.2f) };
            BuildingKind[] kinds = { BuildingKind.CommandCenter, BuildingKind.Barracks, BuildingKind.Storehouse, BuildingKind.Stable, BuildingKind.Lodge, BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Quarry };
            for (int r = 0; r < kinds.Length; r++)
                for (int c = 0; c < steps.Length; c++) Put(kinds[r], at + side * ((c - 2.5f) * 14f) - forward * (r * 14f), steps[c].progress, steps[c].health);
            for (int page = 0; page < 3; page++)
                foreach (float zoom in new[] { 24f, 40f })
                {
                    cam.orthographicSize = zoom;
                    rts.CenterOn(at - forward * (14f + page * 35f));
                    Shot(cam, target, root, buildings, rubble, Path.Combine(dir, $"building_states_{page + 1}_{zoom:0}.png"));
                }
            var forts = at + side * 110f;
            (BuildingKind kind, float progress, float health)[] four = { (BuildingKind.Fortress, 0.5f, 1f), (BuildingKind.Fortress, 1f, 0.5f), (BuildingKind.Fortress, 1f, 0.2f), (BuildingKind.PlainFort, 0.5f, 1f), (BuildingKind.PlainFort, 1f, 0.5f), (BuildingKind.PlainFort, 1f, 0.2f) };
            for (int i = 0; i < four.Length; i++) Put(four[i].kind, forts + side * ((i % 3 - 1) * 32f) - forward * (i / 3 * 34f), four[i].progress, four[i].health);
            foreach (float zoom in new[] { 24f, 40f })
            {
                cam.orthographicSize = zoom;
                rts.CenterOn(forts - forward * 17f);
                Shot(cam, target, root, buildings, rubble, Path.Combine(dir, $"fort_states_{zoom:0}.png"));
            }
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) buildings.SendMessage("LateUpdate");
            Debug.Log($"[RubblePreview] 짓는 중·손상 섞은 건물 {CountBuildings(field)}채 그리기 {sw.Elapsed.TotalMilliseconds / 200:F3}ms");
        }

        static int CountBuildings(Battlefield field)
        {
            var q = field.EntityManager.CreateEntityQuery(typeof(Building));
            int n = q.CalculateEntityCount();
            q.Dispose();
            return n;
        }

        static void Shot(Camera cam, RenderTexture target, GameObject root, BuildingRenderer buildings, BuildingRubble rubble, string file)
        {
            root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
            buildings.SendMessage("LateUpdate");
            rubble.Draw();
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log($"[RubblePreview] → {file} (잔해 {rubble.DrawnPiles}, 연기 {rubble.DrawnSmoke})");
        }
    }
}
