using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 화면 칠하기 줄이기 견주기: 화면 그늘(SSAO) 끄기와 땅을 유닛 뒤에 그리기를 따로 켜고 꺼, 같은 순간의 그림과 시간을 잰다 (게임 창 없음, -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.PaintCostShots.Run -logFile 로그 -- -out 폴더 [-pairs 150] [-shots 0]
    /// 결과: 자리_줌_off·ssao·ground·off2.png (off 와 off2 의 차이 = 저절로 생기는 차이), 로그 "[PaintCost]" 줄.
    /// off = 화면 그늘 켬 + 땅 먼저 (예전), ssao = 화면 그늘만 끔, ground = 땅만 나중에.
    /// </summary>
    public static class PaintCostShots
    {
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const int EarlyQueue = 2000, LateQueue = 2005;
        public static void Run() => StoreShots.Play(Render());

        static string Arg(string name, string fallback)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        static IEnumerator Render()
        {
            AccessibilityOptions.UseForNow(false, 0);
            GraphicsOptions.UseForNow(2);
            var rig = new StoreShots.Rig(new PlaySession.Options { Seed = 31, Teams = 4, UnitsPerTeam = 0 });
            var field = rig.Field;
            var map = field.Terrain;
            var game = rig.Game;
            var units = Object.FindAnyObjectByType<UnitRenderer>();
            var terrain = Object.FindAnyObjectByType<TerrainRenderer>();
            var cam = Camera.main;
            var ground = (Material)typeof(TerrainRenderer).GetField("_material", I).GetValue(terrain);
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var occlusion = pipeline.rendererDataList[0].rendererFeatures.Single(f => f.name == "ScreenSpaceAmbientOcclusion");
            var chunks = terrain.GetComponentsInChildren<MeshRenderer>();
            Debug.Log($"[PaintCost] 설정 {pipeline.name}, 처음 값: 화면 그늘 {occlusion.isActive}, 땅 순서 {ground.renderQueue}, 땅 조각 {chunks.Length}개");
            if (chunks.Length == 0) throw new System.Exception("[PaintCost] 땅 조각을 찾지 못했습니다");
            bool occlusionBefore = occlusion.isActive;
            void Use(string mode)
            {
                occlusion.SetActive(mode != "ssao");
                ground.renderQueue = mode == "ground" ? LateQueue : EarlyQueue;
            }

            var rings = new GameObject("Selection").AddComponent<SelectionRenderer>();
            rings.Init(game, terrain);
            rig.Late.Add(rings);

            var center = new float2(241f, -351f);   // 가독성 점검과 같은 들판 (시드 31)
            var kinds = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Hammerman, UnitCatalog.Longbowman, UnitCatalog.Lancer, UnitCatalog.HeavyCavalry };
            var fronts = new[] { new float2(0, -1), new float2(0, 1), new float2(1, 0), new float2(-1, 0) };
            var mine = new List<Unity.Entities.Entity>();
            for (int t = 0; t < 4; t++)
            {
                var side = new float2(-fronts[t].y, fronts[t].x);
                var army = Enumerable.Range(0, 1900).Select(i => field.Spawn(kinds[i / 60 % kinds.Length], (byte)t,
                    map.NearestPassable(center + fronts[t] * (34f + i / 60 * 1.3f) + side * ((i % 60 - 29.5f) * 1.1f), true), -fronts[t])).ToList();
                if (t == rig.Me) mine = army;
                field.IssueAttackMove(army, center);
            }
            for (int i = 0; i < 24; i++) { rig.Advance(0.5f); yield return null; }

            // 언덕에 가려진 유닛 (실루엣이 살아 있는지): 카메라 쪽 땅이 시선을 가리는 칸이 가장 많은 곳
            cam.GetComponent<RtsCameraController>().CenterOn(center);
            float3 look = cam.transform.forward;
            var toCam = -math.normalize(look.xz);
            float rise = -look.y / math.length(look.xz);
            bool Covered(float2 p)
            {
                if (!map.InBounds(map.CellOf(p).x, map.CellOf(p).y)) return false;
                float h = terrain.HeightAt(p) + 1.2f;
                for (float d = 1f; d < 24f; d += 1f)
                {
                    var q = p + toCam * d;
                    var cell = map.CellOf(q);
                    if (!map.InBounds(cell.x, cell.y)) return false;
                    if (terrain.HeightAt(q) > h + d * rise) return true;
                }
                return false;
            }
            var hidden = new List<float2>();
            for (int y = 8; y < map.Height - 8; y++)
                for (int x = 8; x < map.Width - 8; x++)
                    if (map.IsPassable(x, y) && Covered(map.CenterOf(x, y))) hidden.Add(map.CenterOf(x, y));
            if (hidden.Count == 0) throw new System.Exception("[PaintCost] 언덕에 가려진 칸이 없습니다");
            float2 Bin(float2 p) => math.floor(p / 24f);
            var best = hidden.Where(p => math.distance(p, center) > 120f).GroupBy(Bin).OrderByDescending(g => g.Count()).First().ToList();
            var hill = best.Aggregate(float2.zero, (a, b) => a + b) / best.Count;
            for (int i = 0; i < 150; i++) field.Spawn(kinds[i % kinds.Length], (byte)(i % 4), best[i * best.Count / 150], new float2(0, 1));
            rig.Advance(0.05f);
            Debug.Log($"[PaintCost] 언덕에 가려진 칸 {hidden.Count}개, 고른 자리 {hill} (칸 {best.Count}개)");
            game.Selection.SetSelection(mine.Where(field.IsAlive).Take(300).ToList());   // 땅 위 선택 고리도 견준다

            bool shots = Arg("-shots", "1") == "1";
            foreach (var (name, at) in shots ? new[] { ("battle", center), ("edge", center + new float2(28f, 10f)), ("hill", hill) } : new (string, float2)[0])
                foreach (float zoom in new[] { 40f, 20f, 12f })
                {
                    foreach (string mode in new[] { "off", "ssao", "ground", "off2" })
                    {
                        Use(mode);
                        rig.Shot($"{name}_z{zoom:0}_{mode}", at, zoom);
                        yield return null;
                    }
                    Debug.Log($"[PaintCost] {name} 줌 {zoom:0}: 그린 유닛 {units.DrawnCount}, 실루엣 {units.SilhouetteCount}, LOD{units.Lod}");
                }
            game.Selection.ClearSelection();

            // 시간: 한 번에 둘만 견준다 (off, X, X, off …). 세 가지 넘게 섞으면 바로 앞 장이 가벼웠는지에 따라 값이 밀린다 (2026-12-29 첫 측정).
            // same = off 끼리 견준 확인용: 0 에서 멀면 이 측정은 믿지 않는다. nounits·noground 는 몫을 보는 참고값
            var drawers = (MonoBehaviour[])typeof(StoreShots.Rig).GetField("_drawers", I).GetValue(rig);
            var lates = drawers.Select(d => (Of: d, Call: d.GetType().GetMethod("LateUpdate", I))).ToArray();
            int pairs = int.Parse(Arg("-pairs", "150"));
            const int Warmup = 8;
            cam.GetComponent<RtsCameraController>().CenterOn(center);
            cam.orthographicSize = 40f;
            double At(IEnumerable<double> v, double q) { var l = v.OrderBy(x => x).ToList(); return l[(int)((l.Count - 1) * q)]; }
            foreach (string mode in new[] { "same", "ssao", "ground", "same", "nounits", "noground" })
            {
                var ms = new[] { new List<double>(), new List<double>() };
                for (int i = 0; i < pairs * 2 + Warmup; i++)
                {
                    int on = i % 4 is 1 or 2 ? 1 : 0;
                    string now = on == 1 ? mode : "off";
                    Use(now);
                    foreach (var c in chunks) c.enabled = now != "noground";
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var (of, call) in lates) if (now != "nounits" || of != units) call.Invoke(of, null);
                    cam.Render();
                    AsyncGPUReadback.Request(cam.targetTexture, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
                    if (i >= Warmup) ms[on].Add(sw.Elapsed.TotalMilliseconds);
                    yield return null;
                }
                foreach (var c in chunks) c.enabled = true;
                var gap = ms[1].Zip(ms[0], (a, b) => a - b).ToList();
                Debug.Log($"[PaintCost] 시간 줌 40 {mode}: off 중앙 {At(ms[0], 0.5):F1}ms, {mode} {At(ms[1], 0.5):F1}ms, 짝 차이 중앙 {At(gap, 0.5):F2}ms (사분위 {At(gap, 0.25):F2} ~ {At(gap, 0.75):F2}), {pairs}쌍");
            }
            occlusion.SetActive(occlusionBefore);
        }
    }
}
