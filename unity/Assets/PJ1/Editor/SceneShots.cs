using System.Collections;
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
    /// 그래픽 기준 장면 7장 (docs/graphics-redesign.md 1단계 5장 + docs/graphics-rebuild.md R1 2장): ① 들판 교전 기본 줌 ② 같은 교전 줌인 ③ 숲 가장자리 ④ 본진 건물 ⑤ 산·협곡 ⑥ 물가 ⑦ 절벽.
    /// 장면마다 흑백판(gray_)과 흑백을 8px 흐린 판(blur_, 흐림 시험)도 저장한다. -before 폴더를 주면 그 폴더의 같은 이름 그림과 전/후 나란히(compare_) 만든다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.SceneShots.Run -logFile 로그 -- -out 폴더 [-before 이전폴더]
    /// (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행)
    /// </summary>
    public static class SceneShots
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

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        /// <summary>맵 밖이 화면에 안 들게 가장자리 60칸 떼고 2칸 간격으로 훑어 점수가 가장 높은 칸.</summary>
        static int2 BestSpot(TerrainMap map, System.Func<int, int, int> score)
        {
            int top = int.MinValue; int2 spot = default;
            for (int y = 60; y < map.Height - 60; y += 2)
                for (int x = 60; x < map.Width - 60; x += 2)
                {
                    int s = score(x, y);
                    if (s > top) { top = s; spot = new int2(x, y); }
                }
            return spot;
        }

        /// <summary>상자 흐림을 가로·세로로 passes 번 (3번이면 가우스에 가깝다, 반경 8 → 표준편차 약 8.5px). 가장자리는 끝 값을 늘려 쓴다.</summary>
        static void Blur(float[] v, int w, int h, int r, int passes)
        {
            var tmp = new float[v.Length];
            for (int p = 0; p < passes; p++)
            {
                BoxLines(v, tmp, h, w, w, 1, r);   // 가로줄 h 개, 길이 w
                BoxLines(tmp, v, w, h, 1, w, r);   // 세로줄 w 개, 길이 h
            }
        }

        static void BoxLines(float[] src, float[] dst, int lines, int len, int lineStep, int step, int r)
        {
            float k = 1f / (2 * r + 1);
            for (int l = 0; l < lines; l++)
            {
                int o = l * lineStep;
                float sum = 0f;
                for (int j = -r; j <= r; j++) sum += src[o + math.clamp(j, 0, len - 1) * step];
                for (int i = 0; i < len; i++)
                {
                    dst[o + i * step] = sum * k;
                    sum += src[o + math.min(i + r + 1, len - 1) * step] - src[o + math.max(i - r, 0) * step];
                }
            }
        }

        static IEnumerator Render()
        {
            string dir = Arg("-out", "Temp/SceneShots");
            string before = Arg("-before", null);
            // 상대 경로는 유니티 프로젝트 폴더(unity/) 기준이라 "unity/Logs/..." 를 주면 unity/unity 로 잡혀 못 찾았다 (R6f).
            // 못 찾으면 -out 폴더 옆(같은 부모)의 이름, 앞의 "unity/" 를 뗀 경로 순서로 찾는다
            if (before != null && !Directory.Exists(before))
            {
                string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dir).TrimEnd('/', '\\')) ?? ".", before);
                string trimmed = before.Replace('\\', '/').StartsWith("unity/") ? before.Substring(6) : before;
                before = Directory.Exists(sibling) ? sibling : Directory.Exists(trimmed) ? trimmed : before;
                if (!Directory.Exists(before)) Debug.LogWarning($"[장면] 이전 폴더를 못 찾음: {before} (전/후 비교 그림 건너뜀)");
            }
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
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;
            units.ViewerTeam = -1;   // 안개 없이 모두
            UnitPortrait.ClearFog();
            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;
            var start = game.Session.StartOf(game.PlayerTeam);
            var shots = new List<string>();

            void Shot(string name)
            {
                root.GetComponentInChildren<TerrainRenderer>().CheckChangesNow();   // 길 다시 그리기 (Update 는 0.5초 타이머라 바로 안 돎)
                root.GetComponentInChildren<TerrainRenderer>().CheckBuildingsNow();   // 건물 그림자 굽기 (batchmode 에선 Update 가 안 돎, 로그 "[그림자] 칸 … 둘레 다시 굽기")
                root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
                root.GetComponentInChildren<PropRenderer>()?.SendMessage("LateUpdate");   // 지형 소품 (R8)
                units.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToPNG());
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++) { byte g = (byte)(0.299f * px[i].r + 0.587f * px[i].g + 0.114f * px[i].b); px[i] = new Color32(g, g, g, 255); }
                tex.SetPixels32(px);
                File.WriteAllBytes(Path.Combine(dir, "gray_" + name), tex.EncodeToPNG());
                // 흐림 시험 (graphics-rebuild.md 8장): 흑백을 8px 흐려도 숲·물·길·절벽 경계가 명암 덩어리로 남는지
                var lum = new float[px.Length];
                for (int i = 0; i < px.Length; i++) lum[i] = px[i].r;
                Blur(lum, W, H, 8, 3);
                for (int i = 0; i < px.Length; i++) { byte g = (byte)math.clamp(lum[i] + 0.5f, 0f, 255f); px[i] = new Color32(g, g, g, 255); }
                tex.SetPixels32(px);
                File.WriteAllBytes(Path.Combine(dir, "blur_" + name), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                shots.Add(name);
                Debug.Log($"[SceneShots] {name} (유닛 {units.DrawnCount})");
            }

            // ①② 들판 교전: 모든 본진에서 45칸 넘게 떨어진 들판(25×25 안 들판 칸이 가장 많은 자리)에서 4병종 96기씩 마주 보고 5초 싸움
            //     (예전 start+(0,-12) 는 사령부 바로 옆이라 교전이 성에 붙어 보였다 — 기획·밸런스 세션 지적 2026-12-21)
            var starts = new List<int2>();
            for (int t = 0; t < game.Session.Teams; t++) starts.Add(map.CellOf(game.Session.StartOf(t)));
            var fieldSpot = BestSpot(map, (x, y) =>
            {
                foreach (var s in starts) if (math.max(math.abs(s.x - x), math.abs(s.y - y)) < 45) return int.MinValue + 1;
                int n = 0;
                for (int dy = -12; dy <= 12; dy += 2)
                    for (int dx = -12; dx <= 12; dx += 2)
                        if (map[x + dx, y + dy] == TerrainType.Field) n++;
                // 들판 칸 수가 같으면 본진들 가운데에 가까운 자리 (R5b: 동점이라 훑기 시작 모서리 (60,60) 이 뽑혔다)
                var mid = new int2(0, 0);
                foreach (var s in starts) mid += s;
                mid /= math.max(1, starts.Count);
                return n * 1000 - (math.abs(mid.x - x) + math.abs(mid.y - y));
            });
            var c = map.CenterOf(fieldSpot.x, fieldSpot.y) - new float2(0, 8f);
            Debug.Log($"[SceneShots] 교전 자리 칸 {fieldSpot} (본진 {string.Join(", ", starts)})");
            var a = new List<Entity>();
            var b = new List<Entity>();
            var types = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Crossbowman };
            for (int i = 0; i < 96; i++)
            {
                var off = new float2((i % 16 - 7.5f) * 1.2f, (i / 16) * 1.2f);
                a.Add(field.Spawn(types[i / 24], 0, c - off, new float2(0, 1)));
                b.Add(field.Spawn(types[i / 24], 1, c + new float2(0, 16f) + off, new float2(0, -1)));
            }
            field.IssueAttackMove(a, c + new float2(0, 16f));
            field.IssueAttackMove(b, c);
            while (ticks * SimTime.TickSeconds < 5f) { game.Session.Tick(); ticks++; units.SendMessage("LateUpdate"); }
            yield return null;   // 위에서 틱마다 쌓인 그리기 요청을 비운다
            rts.CenterOn(c + new float2(0, 8f));
            cam.orthographicSize = rts.DefaultSize;
            Shot("scene1_battle_default.png");
            yield return null;
            cam.orthographicSize = 13f;
            Shot("scene2_battle_zoom.png");
            yield return null;

            // ③ 숲 가장자리: 시작 지점에서 25칸 넘게 떨어진(④ 본진과 안 겹치게) 가장 가까운, 옆 칸이 숲이 아닌 숲 칸.
            // R6f: 해는 -x·+z 쪽(화면 왼쪽, PJ1_SUN_DIR)이라 나무 그림자는 +x·-z 로 떨어진다 → +x·-z 옆 칸이 둘 다 숲이 아닌 칸(풀밭 위 나무 그림자가 보이는 쪽)을 먼저 찾고, 없으면 옛 규칙(좌우 한쪽이 열림)
            var sc = map.CellOf(start);
            int2? edge = null;
            for (int pass = 0; pass < 2 && edge == null; pass++)
                for (int r = 25; r < 120 && edge == null; r++)
                    for (int dy = -r; dy <= r && edge == null; dy++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            int x = sc.x + dx, y = sc.y + dy;
                            if (math.max(math.abs(dx), math.abs(dy)) != r || !map.InBounds(x - 1, y) || !map.InBounds(x + 1, y) || !map.InBounds(x, y - 1)) continue;
                            if (map[x, y] != TerrainType.Forest) continue;
                            bool open = pass == 0
                                ? map[x + 1, y] != TerrainType.Forest && map[x, y - 1] != TerrainType.Forest
                                : map[x - 1, y] != TerrainType.Forest || map[x + 1, y] != TerrainType.Forest;
                            if (open) { edge = new int2(x, y); break; }
                        }
            if (edge is int2 e) { rts.CenterOn(map.CenterOf(e.x, e.y)); cam.orthographicSize = 20f; Shot("scene3_forest_edge.png"); yield return null; }
            else Debug.LogError("[SceneShots] 숲 가장자리 없음");

            // ④ 본진: 시작 사령부 옆에 병영·저장소·밭, 앞에 흙길
            var hq = field.PositionOf(field.BuildingsOf(game.PlayerTeam)[0]);
            field.SpawnBuilding(BuildingKind.Barracks, game.PlayerTeam, hq + new float2(-16f, 4f));
            field.SpawnBuilding(BuildingKind.Storehouse, game.PlayerTeam, hq + new float2(14f, 4f));
            field.SpawnBuilding(BuildingKind.Farm, game.PlayerTeam, hq + new float2(14f, -10f));
            // 길 자리는 아직 안 가 본 칸이면 Unexplored 로 거절되므로 촬영용으로 시야를 모두 연다 (④ 흙길이 안 그려지던 원인 후보)
            field.VisionOf(game.PlayerTeam).RevealAll = true;
            var roadResult = field.PlaceRoad(game.PlayerTeam, TerrainType.DirtRoad, hq + new float2(-20f, -9f), hq + new float2(6f, -9f), out var site);
            Debug.Log($"[SceneShots] 흙길 놓기 {roadResult}, 칸 {(site == null ? "없음(null)" : site.Cells.Count.ToString())}");
            if (site == null) Debug.LogError($"[SceneShots] 흙길을 못 놓음: {roadResult}");
            // Progress=1 만 채우면 길 짓기 처리가 "다 지은 칸"으로 보고 건너뛰어 땅이 안 바뀐다 → 촬영용으로 칸을 바로 흙길로 바꾼다
            if (site != null)
            {
                for (int i = 0; i < site.Cells.Count; i++) { var cell = site.Cells[i]; map[cell.x, cell.y] = TerrainType.DirtRoad; }
                field.RefreshTerrain();
            }
            for (int t = 0; t < 30; t++) { game.Session.Tick(); ticks++; }
            root.GetComponentInChildren<TerrainRenderer>().CheckChangesNow();
            rts.CenterOn(hq);
            cam.orthographicSize = 22f;
            Shot("scene4_base.png");
            yield return null;

            // ⑤ 산·협곡: 협곡+산 칸이 5×5 안에 가장 많이 모인 자리 (맵 밖이 화면에 안 들게 가장자리 60칸 떼기)
            int best = -1; int2 at = default;
            for (int y = 60; y < map.Height - 60; y += 2)
                for (int x = 60; x < map.Width - 60; x += 2)
                {
                    int n = 0;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (map[x + dx, y + dy] == TerrainType.Canyon) n += 2;
                            else if (map[x + dx, y + dy] == TerrainType.Mountain) n++;
                    if (n > best) { best = n; at = new int2(x, y); }
                }
            rts.CenterOn(map.CenterOf(at.x, at.y));
            cam.orthographicSize = 30f;
            Shot("scene5_mountain_canyon.png");
            yield return null;

            // ⑥ 물가 ⑦ 절벽 (graphics-rebuild.md R1): 물 = 셰이더 문턱대로 3×3 이 거의 다 계곡인 칸, 절벽 가장자리 = 옆에 절벽 아닌 칸이 있는 절벽 칸
            int mw = map.Width;
            var water = new bool[mw * map.Height];
            var cliffEdge = new bool[mw * map.Height];
            for (int y = 1; y < map.Height - 1; y++)
                for (int x = 1; x < mw - 1; x++)
                {
                    int v = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (map[x + dx, y + dy] == TerrainType.Valley) v++;
                    water[y * mw + x] = v >= 8;
                    cliffEdge[y * mw + x] = map[x, y] == TerrainType.Cliff
                        && (map[x - 1, y] != TerrainType.Cliff || map[x + 1, y] != TerrainType.Cliff || map[x, y - 1] != TerrainType.Cliff || map[x, y + 1] != TerrainType.Cliff);
                }
            var shore = BestSpot(map, (x, y) =>
            {
                int wet = 0, land = 0;
                for (int dy = -5; dy <= 5; dy++)
                    for (int dx = -5; dx <= 5; dx++)
                        if (water[(y + dy) * mw + x + dx]) wet++;
                        else if (map[x + dx, y + dy] != TerrainType.Valley) land++;
                return math.min(wet, land);   // 물과 마른 땅이 반씩일수록 높음 (모래 띠가 가운데 오게)
            });
            rts.CenterOn(map.CenterOf(shore.x, shore.y));
            cam.orthographicSize = 20f;
            Shot("scene6_shore.png");
            yield return null;

            var cliff = BestSpot(map, (x, y) =>
            {
                int n = 0;   // 21×21 안 절벽 가장자리 칸 수: 작은 바위 덩어리보다 길게 이어진 절벽을 고른다
                for (int dy = -10; dy <= 10; dy++)
                    for (int dx = -10; dx <= 10; dx++)
                        if (cliffEdge[(y + dy) * mw + x + dx]) n++;
                return n;
            });
            rts.CenterOn(map.CenterOf(cliff.x, cliff.y));
            cam.orthographicSize = 25f;
            Shot("scene7_cliff.png");
            yield return null;

            if (before != null)
                foreach (var name in shots)
                {
                    string old = Path.Combine(before, name);
                    if (!File.Exists(old)) continue;
                    var l = new Texture2D(2, 2); l.LoadImage(File.ReadAllBytes(old));
                    var r = new Texture2D(2, 2); r.LoadImage(File.ReadAllBytes(Path.Combine(dir, name)));
                    var both = new Texture2D(W * 2 + 8, H, TextureFormat.RGBA32, false);
                    both.SetPixels32(new Color32[both.width * H]);   // 가운데 8픽셀 검은 띠
                    both.SetPixels(0, 0, W, H, l.GetPixels());
                    both.SetPixels(W + 8, 0, W, H, r.GetPixels());
                    File.WriteAllBytes(Path.Combine(dir, "compare_" + name), both.EncodeToPNG());
                    Object.DestroyImmediate(l); Object.DestroyImmediate(r); Object.DestroyImmediate(both);
                }

            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
