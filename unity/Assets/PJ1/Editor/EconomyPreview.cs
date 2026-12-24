using System.Collections.Generic;
using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 경제 화면 미리보기: 실제 화면 코드로 짓는 중인 건물(기초·뼈대·거의 완성)·짓는 중인 길·나무를 캐고 나르는 일꾼을 그려 PNG 로 저장한다
    /// (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.EconomyPreview.Run -logFile 로그 -- -out 폴더
    /// 결과: economy_build.png (공사 중 건물·길), economy_work_{초}.png (일꾼).
    /// </summary>
    public static class EconomyPreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/EconomyPreview";
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 1 }, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;   // 건물·선택 표시가 땅 높이를 쓴다 (게임은 시작할 때 넣는다)
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            float time = 0f;
            units.Clock = () => time;
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var em = field.EntityManager;
            var start = game.Session.StartOf(game.PlayerTeam);

            for (int t = 0; t < 60; t++) game.Session.Tick();   // 시야(탐색한 칸)가 채워지도록 1초
            // 1) 짓는 중인 건물 셋 (기초 20%·뼈대 55%·거의 완성 85%) + 완성 하나, 그 앞에 짓는 중인 흙길
            var spot = start + new float2(-26f, -14f);
            var progress = new[] { 0.2f, 0.55f, 0.85f, 1f };
            for (int i = 0; i < progress.Length; i++)
            {
                var e = field.SpawnBuilding(BuildingKind.Barracks, game.PlayerTeam, spot + new float2(i * 13f, 0f), progress[i] >= 1f);
                var b = em.GetComponentData<Building>(e);
                if (!b.Complete) { b.Progress = progress[i]; em.SetComponentData(e, b); }
            }
            var road = field.PlaceRoad(game.PlayerTeam, TerrainType.DirtRoad, start + new float2(-14f, -9f), start + new float2(14f, -9f), out var site);   // 사령부 앞 (탐색한 칸)
            if (site != null)
                for (int i = 0; i < site.Cells.Count; i++) site.Progress[i] = i < site.Cells.Count / 3 ? 0.6f : i < site.Cells.Count * 2 / 3 ? 0.15f : 0f;
            Debug.Log($"[EconomyPreview] 길 놓기 {road}, 칸 {site?.Cells.Count ?? 0}");
            rts.CenterOn(spot + new float2(19f, -3f));
            cam.orthographicSize = 16f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_build.png"));

            // 1-2) 평야 성채 (목책·성문·곡식 창고, 한가운데 밭)
            var fortAt = start + new float2(36f, 0f);
            field.SpawnBuilding(BuildingKind.PlainFort, game.PlayerTeam, fortAt);
            field.SpawnBuilding(BuildingKind.Farm, game.PlayerTeam, fortAt);
            rts.CenterOn(fortAt);
            cam.orthographicSize = 20f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_plainfort.png"));

            // 1-3) 건물 7종 나란히 (docs/building-design.md 5장: 줌 22·60 에서 윤곽만으로 구분되는지)
            var row = start + new float2(-20f, 40f);
            var kinds = new[] { (BuildingKind.Stable, -13f), (BuildingKind.CommandCenter, 0f), (BuildingKind.Barracks, 14f), (BuildingKind.Storehouse, 26f), (BuildingKind.Farm, 36f), (BuildingKind.Fortress, 56f), (BuildingKind.PlainFort, 86f) };
            foreach (var (kind, x) in kinds)
            {
                var be = field.SpawnBuilding(kind, game.PlayerTeam, row + new float2(x, 0f));
                // 피해 표시 확인: 사령부 50%(그을림), 병영·산성 20%(그을림 + 연기), 저장소 40%
                float hp = kind switch { BuildingKind.CommandCenter => 0.5f, BuildingKind.Barracks => 0.2f, BuildingKind.Fortress => 0.2f, BuildingKind.Storehouse => 0.4f, _ => 1f };
                em.SetComponentData(be, new Health { Value = BuildingCatalog.Of(kind).MaxHp * hp });
            }
            rts.CenterOn(row + new float2(20f, 0f));
            cam.orthographicSize = 22f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_lineup_22.png"));
            rts.CenterOn(row + new float2(40f, 0f));
            cam.orthographicSize = 60f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_lineup_60.png"));
            rts.CenterOn(row + new float2(56f, 0f));
            cam.orthographicSize = 12f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_fortress_12.png"));
            rts.CenterOn(row);
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_hq_12.png"));

            // 2) 가장 가까운 숲으로 일꾼 8명이 나무를 캐러 간다
            int2? forest = null;
            var map = field.Terrain;
            var sc = map.CellOf(start);
            for (int r = 3; r < 40 && forest == null; r++)
                for (int dy = -r; dy <= r && forest == null; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int x = sc.x + dx, y = sc.y + dy;
                        if (math.max(math.abs(dx), math.abs(dy)) != r || !map.InBounds(x, y) || map[x, y] != TerrainType.Forest) continue;
                        forest = new int2(x, y);
                        break;
                    }
            if (forest is not int2 fc) { Debug.LogError("[EconomyPreview] 가까운 숲 없음"); return; }
            var fp = map.CenterOf(fc.x, fc.y);
            var dirToStart = math.normalizesafe(start - fp);
            var workers = new List<Entity>();
            for (int i = 0; i < 8; i++)
                workers.Add(field.Spawn(UnitCatalog.Worker, game.PlayerTeam, fp + dirToStart * (6f + i % 4) + new float2(i / 4 * 1.5f, 0)));
            field.Gather(workers, fp);
            rts.CenterOn(fp + dirToStart * 6f);
            cam.orthographicSize = 12f;
            int ticks = 0;
            foreach (float at in new[] { 8f, 18f, 26f })
            {
                while (ticks * SimTime.TickSeconds < at) { game.Session.Tick(); ticks++; }
                time = ticks * SimTime.TickSeconds;
                int carrying = 0, working = 0;
                foreach (var w in workers) { if (field.CarryOf(w) > 0.01f) carrying++; if (field.GatheringOf(w).HasValue) working++; }
                Debug.Log($"[EconomyPreview] {at}초: 캐는 일꾼 {working}, 짐 진 일꾼 {carrying}");
                Shot(cam, target, root, units, buildings, Path.Combine(dir, $"economy_work_{at:F0}.png"));
                if (at >= 18f) { cam.orthographicSize = 5f; rts.CenterOn(field.PositionOf(workers[0])); Shot(cam, target, root, units, buildings, Path.Combine(dir, $"economy_work_{at:F0}_zoom.png")); cam.orthographicSize = 12f; rts.CenterOn(fp + dirToStart * 6f); }
            }

            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }

        static void Shot(Camera cam, RenderTexture target, GameObject root, UnitRenderer units, BuildingRenderer buildings, string file)
        {
            root.GetComponentInChildren<TerrainRenderer>().SendMessage("Update");   // 길·벤 숲 다시 그리기
            root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
            units.SendMessage("LateUpdate");
            buildings.SendMessage("LateUpdate");
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = target;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log($"[EconomyPreview] → {file} (유닛 {units.DrawnCount}, 짐 {units.LoadsDrawn})");
        }
    }
}
