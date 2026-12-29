using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 화면 밖 유닛 거르기(<see cref="UnitRenderer.ExactCull"/>) 끔·켬 견주기: 같은 8,000기 순간의 그림, 그린 수, 시간 (게임 창 없음, -nographics 빼고 실행).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.ScreenCullShots.Run -logFile 로그 -- -out 폴더 [-pairs 40]
    /// 결과: 자리_줌_off·on·off2.png (off 와 off2 의 차이 = 바람·물결 같은 저절로 생기는 차이), 로그 "[ScreenCull]" 줄.
    /// </summary>
    public static class ScreenCullShots
    {
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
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
            var rig = new StoreShots.Rig(new PlaySession.Options { Seed = 31, Teams = 4, UnitsPerTeam = 0 });
            var field = rig.Field;
            var map = field.Terrain;
            var units = Object.FindAnyObjectByType<UnitRenderer>();
            var center = new float2(241f, -351f);   // 가독성 점검과 같은 들판 (시드 31)
            var kinds = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Hammerman, UnitCatalog.Longbowman, UnitCatalog.Lancer, UnitCatalog.HeavyCavalry };
            var fronts = new[] { new float2(0, -1), new float2(0, 1), new float2(1, 0), new float2(-1, 0) };
            for (int t = 0; t < 4; t++)
            {
                var side = new float2(-fronts[t].y, fronts[t].x);
                var army = Enumerable.Range(0, 1950).Select(i => field.Spawn(kinds[i / 60 % kinds.Length], (byte)t,
                    map.NearestPassable(center + fronts[t] * (34f + i / 60 * 1.3f) + side * ((i % 60 - 29.5f) * 1.1f), true), -fronts[t])).ToList();
                field.IssueAttackMove(army, center);
            }
            for (int i = 0; i < 24; i++) { rig.Advance(0.5f); yield return null; }
            // 큰 모형(투석기·충차)이 화면 가장자리에 걸치는 자리: 전투에서 떨어진 곳에 8m 간격으로
            var park = map.NearestPassable(center + new float2(-130f, 40f), true);
            for (int i = 0; i < 81; i++)
            {
                float a = i * 0.7f;
                field.SpawnSiege(i % 2 == 0 ? SiegeKind.Catapult : SiegeKind.Ram, rig.Me, map.NearestPassable(park + new float2(i % 9 - 4, i / 9 - 4) * 8f, true), new float2(math.cos(a), math.sin(a)));
            }
            rig.Advance(0.05f);

            foreach (var (name, at) in new[] { ("battle", center), ("edge", center + new float2(28f, 10f)), ("siege", park) })
                foreach (float zoom in new[] { 40f, 20f, 12f })
                {
                    if (name == "siege" && zoom > 30f) continue;
                    var line = new List<string>();
                    foreach (string mode in new[] { "off", "on", "off2" })
                    {
                        UnitRenderer.ExactCull = mode == "on";
                        rig.Shot($"{name}_z{zoom:0}_{mode}", at, zoom);
                        line.Add($"{mode} {units.DrawnCount}기 LOD{units.Lod}");
                        yield return null;
                    }
                    Debug.Log($"[ScreenCull] {name} 줌 {zoom:0}: {string.Join(", ", line)}");
                }

            // 시간: 한 장씩 번갈아 (유닛 그리기 준비 + 그리기 + 그래픽 카드 끝날 때까지)
            var drawers = (MonoBehaviour[])typeof(StoreShots.Rig).GetField("_drawers", I).GetValue(rig);
            var lates = drawers.Select(d => (Of: d, Call: d.GetType().GetMethod("LateUpdate", I))).ToArray();
            var cam = Camera.main;
            int pairs = int.Parse(Arg("-pairs", "40"));
            cam.GetComponent<RtsCameraController>().CenterOn(center);
            foreach (float zoom in new[] { 40f, 20f, 12f })
            {
                cam.orthographicSize = zoom;
                var ms = new[] { new List<double>(), new List<double>() };
                for (int i = 0; i < pairs * 2 + 8; i++)
                {
                    // 두 장마다 차례를 바꿔 (끔켬 켬끔) 앞뒤 차례의 영향을 고르게
                    int on = (i / 2 % 2 == 0) == (i % 2 == 0) ? 0 : 1;
                    UnitRenderer.ExactCull = on == 1;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var (of, call) in lates) call.Invoke(of, null);
                    cam.Render();
                    UnityEngine.Rendering.AsyncGPUReadback.Request(cam.targetTexture, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
                    if (i >= 8) ms[on].Add(sw.Elapsed.TotalMilliseconds);
                    yield return null;
                }
                var gap = ms[0].Zip(ms[1], (off, lit) => lit - off).OrderBy(v => v).ToList();
                foreach (var m in ms) m.Sort();
                Debug.Log($"[ScreenCull] 시간 줌 {zoom:0}: 끔 중앙 {ms[0][pairs / 2]:F1}ms, 켬 {ms[1][pairs / 2]:F1}ms, 짝 차이 중앙 {gap[pairs / 2]:F2}ms (사분위 {gap[pairs / 4]:F2} ~ {gap[pairs * 3 / 4]:F2})");
            }
            UnitRenderer.ExactCull = true;
        }
    }
}
