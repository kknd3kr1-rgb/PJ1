using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 큰 전투 화면 가독성 그림 (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 4팀이 네 방향에서 가운데로 돌격한 난전을 멈춰 두고, 같은 순간을 여러 설정으로 찍는다 (판 하나, 순간 하나).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.ReadabilityShots.Run -logFile 로그 -- -out Logs/readability [-units 1950] [-seconds 14] [-seed 31]
    /// 결과 (NN = 줌 40·20, _safe = 색약용 색): zNN_hud (실제 화면: HUD·깃발·고른 부대), zNN_plain (선택 없음, HUD 없음), zNN_sel (선택 고리·체력 막대·진형 테두리),
    /// zNN_mask (팀 색을 빨강·초록·파랑·자홍 원색으로 바꾼 견줌용: 어느 픽셀이 어느 팀인지 셈), units.tsv (고른 유닛의 화면 자리).
    /// </summary>
    public static class ReadabilityShots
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
            AccessibilityOptions.UseForNow(false, 0);   // 이 컴퓨터의 옵션에 흔들리지 않게
            int perTeam = int.Parse(Arg("-units", "1950"));   // 시작 일꾼·정찰대를 더해도 팀 상한 2,000 을 넘지 않게
            var rig = new StoreShots.Rig(new PlaySession.Options { Seed = int.Parse(Arg("-seed", "31")), Teams = 4, UnitsPerTeam = 0 });
            var game = rig.Game;
            var field = rig.Field;
            byte me = rig.Me;
            var map = field.Terrain;
            var terrain = Object.FindAnyObjectByType<TerrainRenderer>();

            var rings = new GameObject("Selection").AddComponent<SelectionRenderer>();
            rings.Init(game, terrain);
            var outline = new GameObject("Formation Outline").AddComponent<FormationOutline>();
            outline.Init(game, terrain);
            var banners = new GameObject("Squad Banners").AddComponent<SquadBanners>();
            banners.Init(game, terrain);
            rig.Late.Add(rings); rig.Late.Add(outline); rig.Late.Add(banners);
            rig.Guis.Add(banners);

            // 넓은 들판: 본진에서 떨어지고 둘레 50칸에 들판이 가장 많은 곳
            int top = int.MinValue; int2 spot = default;
            for (int y = 80; y < map.Height - 80; y += 4)
                for (int x = 80; x < map.Width - 80; x += 4)
                {
                    bool home = false;
                    for (int t = 0; t < game.Session.Teams; t++) home |= math.cmax(math.abs(map.CellOf(game.Session.StartOf(t)) - new int2(x, y))) < 70;
                    if (home) continue;
                    int n = 0;
                    for (int dy = -50; dy <= 50; dy += 4)
                        for (int dx = -50; dx <= 50; dx += 4)
                            if (map[x + dx, y + dy] == TerrainType.Field) n++;
                    if (n > top) { top = n; spot = new int2(x, y); }
                }
            var center = map.CenterOf(spot.x, spot.y);

            // 팀마다 병종 10가지를 앞에서부터 줄줄이: 창·검·단검·망치 → 활 셋 → 양옆 기병
            var foot = new[] { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Dagger, UnitCatalog.Hammerman, UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman };
            var horse = new[] { UnitCatalog.SwordCavalry, UnitCatalog.Lancer, UnitCatalog.HorseArcher, UnitCatalog.HeavyCavalry };
            var fronts = new[] { new float2(0, -1), new float2(0, 1), new float2(1, 0), new float2(-1, 0) };
            const int PerRow = 60;
            for (int t = 0; t < 4; t++)
            {
                var front = fronts[t];
                var side = new float2(-front.y, front.x);
                var army = new List<Entity>();
                int riders = perTeam / 8, walkers = perTeam - riders, each = walkers / foot.Length, row = 0;
                for (int k = 0; k < foot.Length; k++)
                {
                    int count = k == foot.Length - 1 ? walkers - each * (foot.Length - 1) : each;
                    for (int i = 0; i < count; i++)
                    {
                        var p = center + front * (34f + (row + i / PerRow) * 1.1f) + side * ((i % PerRow - (PerRow - 1) * 0.5f) * 1.1f);
                        var e = field.Spawn(foot[k], (byte)t, map.NearestPassable(p, true), -front);
                        army.Add(e);
                        field.SquadsOf((byte)t).EnlistNew(e, _ => true, k);
                    }
                    row += (count + PerRow - 1) / PerRow;
                }
                for (int i = 0; i < riders; i++)
                {
                    int k = i * horse.Length / riders;
                    var p = center + front * (36f + row * 1.1f + i / 25 * 2.2f) + side * ((i % 25 - 12) * 2.2f);
                    var e = field.Spawn(horse[k], (byte)t, map.NearestPassable(p, true), -front);
                    army.Add(e);
                    field.SquadsOf((byte)t).EnlistNew(e, _ => true, foot.Length + (k > 1 ? 1 : 0));
                }
                field.IssueAttackMove(army, center);
            }
            Debug.Log($"[Readability] 자리 {center} (들판 {top}/676칸), 팀마다 {perTeam}기");
            float seconds = float.Parse(Arg("-seconds", "14"), System.Globalization.CultureInfo.InvariantCulture);
            for (float s = 0f; s < seconds; s += 0.5f) { rig.Advance(0.5f); yield return null; }

            // 가장 치열한 곳: 둘레 12m 에 세 팀 이상이 고르게 많은 자리
            var all = Enumerable.Range(0, 4).SelectMany(t => field.UnitsOf((byte)t).Select(u => (Team: t, At: field.PositionOf(u)))).ToList();
            float Mix(float2 p)
            {
                var n = new int[4];
                foreach (var u in all) if (math.distancesq(u.At, p) < 144f) n[u.Team]++;
                System.Array.Sort(n);
                return n[3] * 0.2f + n[2] + n[1] * 2f;
            }
            var hot = all.Where((u, i) => i % 40 == 0 && math.distance(u.At, center) < 60f).Select(u => u.At).OrderByDescending(Mix).DefaultIfEmpty(center).First();
            // 고르는 부대: 그 자리 가까이에서 싸우는 우리 보병 부대 하나 (실제로 F 번호를 누른 것처럼 전원)
            var squad = field.SquadsOf(me).Squads.Where(q => q.Count >= 20)
                .OrderByDescending(q => q.Units.Count(u => field.IsAlive(u) && math.distance(field.PositionOf(u), hot) < 18f)).First();
            var picked = squad.Units.Where(field.IsAlive).ToList();
            var alive = string.Join("·", Enumerable.Range(0, 4).Select(t => field.UnitsOf((byte)t).Count().ToString()));
            Debug.Log($"[Readability] {seconds}초 뒤 살아 있는 유닛 {alive}, 치열한 곳 {hot}, 고른 부대 {picked.Count}기 ({field.TypeOf(picked[0]).Name})");

            var shot = typeof(StoreShots.Rig).GetMethod("Shot", I, null, new[] { typeof(string), typeof(float2), typeof(float), typeof(Language?) }, null);
            var list = new StringBuilder("zoom\tx\ty\thp\n");
            foreach (float zoom in new[] { 40f, 20f })
            {
                var at = zoom > 30f ? math.lerp(center, hot, 0.5f) : hot;
                foreach (bool safe in new[] { false, true })
                {
                    AccessibilityOptions.UseForNow(safe, 0);
                    string name = $"z{zoom:0}{{0}}{(safe ? "_safe" : "")}";
                    game.Selection.ClearSelection();
                    outline.Refresh(); banners.Refresh();
                    shot.Invoke(rig, new object[] { string.Format(name, "_plain"), at, zoom, null });
                    yield return null;
                    game.Selection.SetSelection(picked);
                    outline.Refresh(); banners.Refresh(); banners.Refresh();
                    shot.Invoke(rig, new object[] { string.Format(name, "_sel"), at, zoom, null });
                    yield return null;
                    shot.Invoke(rig, new object[] { string.Format(name, "_hud"), at, zoom, Language.Korean });
                    yield return null;
                }
                AccessibilityOptions.UseForNow(false, 0);
                // 견줌용: 팀 색만 원색으로 (선택 없음)
                game.Selection.ClearSelection();
                outline.Refresh();
                var pure = new[] { Color.red, Color.green, Color.blue, Color.magenta };
                for (int t = 0; t < 4; t++) UnitRenderer.TeamColors[t] = pure[t];
                shot.Invoke(rig, new object[] { $"z{zoom:0}_mask", at, zoom, null });
                UnitRenderer.RefreshTeamColors();
                var cam = Camera.main;
                foreach (var u in picked)
                {
                    var p = field.PositionOf(u);
                    var v = cam.WorldToViewportPoint(new Vector3(p.x, terrain.HeightAt(p), p.y));
                    if (v.x > 0f && v.x < 1f && v.y > 0f && v.y < 1f) list.Append($"{zoom:0}\t{v.x * 1920f:0}\t{(1f - v.y) * 1080f:0}\t{field.HealthOf(u):0}\n");
                }
                yield return null;
            }
            // 깃발 다시 세기 시간: 안 고름 / 부대 모두 고름 (게임에서는 4프레임에 한 번). 번갈아 재고 중앙값
            var everyone = field.SquadsOf(me).Squads.SelectMany(q => q.Units).Where(field.IsAlive).ToList();
            var times = new[] { new List<double>(), new List<double>() };
            for (int i = 0; i < 400; i++)
            {
                if (i % 2 == 0) game.Selection.ClearSelection(); else game.Selection.SetSelection(everyone);
                banners.Refresh();   // 고른 목록을 옮겨 담는 값은 빼고 잰다
                var sw = System.Diagnostics.Stopwatch.StartNew();
                banners.Refresh();
                times[i % 2].Add(sw.Elapsed.TotalMilliseconds);
            }
            foreach (var t in times) t.Sort();
            Debug.Log($"[Readability] 깃발 다시 세기 (부대 {banners.Banners.Count}개): 안 고름 중앙 {times[0][100]:F3}ms, 모두 고름 {times[1][100]:F3}ms (느린 5% {times[1][190]:F3}ms)");
            // 8,000기 장면 한 장 그리기 시간: 안 고름 / 우리 부대 모두 고름을 한 장씩 번갈아 (에디터 업데이트 한 번에 한 장)
            var drawers = ((MonoBehaviour[])typeof(StoreShots.Rig).GetField("_drawers", I).GetValue(rig)).Concat(rig.Late).ToArray();
            var lates = drawers.Select(d => (Of: d, Call: d.GetType().GetMethod("LateUpdate", I))).ToArray();
            var view = Camera.main;
            foreach (float zoom in new[] { 40f, 20f })
            {
                view.GetComponent<RtsCameraController>().CenterOn(zoom > 30f ? math.lerp(center, hot, 0.5f) : hot);
                view.orthographicSize = zoom;
                var ms = new[] { new List<double>(), new List<double>() };
                for (int i = 0; i < 88; i++)
                {
                    int on = i % 2;
                    if (on == 0) game.Selection.ClearSelection(); else game.Selection.SetSelection(everyone);
                    outline.Refresh(); banners.Refresh();   // 고를 때 한 번 하는 일은 빼고, 늘 드는 값만
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var (of, call) in lates) call.Invoke(of, null);
                    view.Render();
                    UnityEngine.Rendering.AsyncGPUReadback.Request(view.targetTexture, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
                    if (i >= 8) ms[on].Add(sw.Elapsed.TotalMilliseconds);
                    yield return null;
                }
                var gap = ms[0].Zip(ms[1], (off, lit) => lit - off).OrderBy(v => v).ToList();
                foreach (var m in ms) m.Sort();
                Debug.Log($"[Readability] 그리기 줌 {zoom:0}: 안 고름 중앙 {ms[0][20]:F1}ms, {everyone.Count}기 고름 {ms[1][20]:F1}ms, 짝 차이 중앙 {gap[20]:F2}ms (사분위 {gap[10]:F2} ~ {gap[30]:F2})");
            }
            game.Selection.ClearSelection();
            string dir = Arg("-out", "Logs/StoreShots");
            File.WriteAllText(Path.Combine(dir, "units.tsv"), list.ToString(), new UTF8Encoding(false));
        }
    }
}
