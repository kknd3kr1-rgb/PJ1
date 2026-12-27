using System.Collections;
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
    /// 경제 화면 미리보기: 실제 화면 코드로 짓는 중인 건물(기초·뼈대·거의 완성)·짓는 중인 길·일꾼 숙소·벌목장·채석장을 그려 PNG 로 저장한다
    /// (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.EconomyPreview.Run -logFile 로그 -- -out 폴더
    /// 결과: economy_build.png (공사 중 건물·길), economy_income.png (인컴 건물), buildings_teams_*.png (두 팀 건물 여덟 종류).
    /// </summary>
    public static class EconomyPreview
    {
        const int W = 1600, H = 900;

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

        static IEnumerator Render()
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
            // 0-1) 두 팀의 건물 여덟 종류를 나란히 (다치지 않은 모습): 줌 22·40·60 에서 종류와 팀이 구분되는지
            field.VisionOf(game.PlayerTeam).RevealAll = true;
            var ground = OpenGround(field.Terrain, start, 32f, 30f);
            var show = new[] { BuildingKind.CommandCenter, BuildingKind.Barracks, BuildingKind.Stable, BuildingKind.Storehouse, BuildingKind.Farm, BuildingKind.Lodge, BuildingKind.LumberCamp, BuildingKind.Quarry };
            var shown = new List<Entity>();
            for (int team = 0; team < 2; team++)
                for (int i = 0; i < show.Length; i++)
                    shown.Add(field.SpawnBuilding(show[i], (byte)team, ground + new float2(-21f + i % 4 * 14f, 20f - i / 4 * 13f - team * 27f)));
            foreach (float zoom in new[] { 22f, 40f, 60f })
            {
                rts.CenterOn(ground);
                cam.orthographicSize = zoom;
                Shot(cam, target, root, units, buildings, Path.Combine(dir, $"buildings_teams_{zoom:0}.png"));
                yield return null;
            }
            foreach (var e in shown) em.DestroyEntity(e);

            // 0) 인컴 건물 (13-18): 일꾼 숙소·벌목장·채석장. 한 프레임에 여러 장을 찍으면 발밑 그림자가 겹쳐 점점 검어지므로 맨 먼저, 나무에 안 가리는 자리에서
            var camp = OpenGround(field.Terrain, start);
            var income = new[] { (BuildingKind.Lodge, -13f), (BuildingKind.LumberCamp, 0f), (BuildingKind.Quarry, 13f) }
                .Select(k => field.SpawnBuilding(k.Item1, game.PlayerTeam, camp + new float2(k.Item2, 0f))).ToList();
            rts.CenterOn(camp);
            cam.orthographicSize = 11f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_income.png"));
            yield return null;
            foreach (var e in income) em.DestroyEntity(e);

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
            yield return null;

            // 1-2) 평야 성채 (목책·성문·곡식 창고, 한가운데 밭)
            var fortAt = start + new float2(36f, 0f);
            field.SpawnBuilding(BuildingKind.PlainFort, game.PlayerTeam, fortAt);
            field.SpawnBuilding(BuildingKind.Farm, game.PlayerTeam, fortAt);
            rts.CenterOn(fortAt);
            cam.orthographicSize = 20f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_plainfort.png"));
            yield return null;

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
            yield return null;
            rts.CenterOn(row + new float2(40f, 0f));
            cam.orthographicSize = 40f;   // G4 합격 기준: 건물 종류와 팀이 구분되는지
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_lineup_40.png"));
            yield return null;

            cam.orthographicSize = 60f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_lineup_60.png"));
            yield return null;
            rts.CenterOn(row + new float2(56f, 0f));
            cam.orthographicSize = 12f;
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_fortress_12.png"));
            yield return null;
            rts.CenterOn(row);
            Shot(cam, target, root, units, buildings, Path.Combine(dir, "economy_hq_12.png"));
            yield return null;

            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }

        /// <summary>시작 자리 둘레에서 가로 2hx·세로 2hz (m) 안에 숲·산·물이 없는 가장 가까운 곳 (없으면 시작 자리).</summary>
        static float2 OpenGround(TerrainMap map, float2 start, float hx = 24f, float hz = 18f)
        {
            for (float r = 24f; r <= 160f; r += 8f)
                for (int i = 0; i < 24; i++)
                {
                    float a = i * math.PI * 2f / 24f;
                    var at = start + r * new float2(math.cos(a), math.sin(a));
                    int2 lo = map.CellOf(at - new float2(hx, hz)), hi = map.CellOf(at + new float2(hx, hz));
                    bool open = map.InBounds(lo.x, lo.y) && map.InBounds(hi.x, hi.y);
                    for (int y = lo.y; open && y <= hi.y; y++)
                        for (int x = lo.x; open && x <= hi.x; x++) open = EconomyRules.Buildable(map[x, y]);
                    if (open) return at;
                }
            return start;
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
