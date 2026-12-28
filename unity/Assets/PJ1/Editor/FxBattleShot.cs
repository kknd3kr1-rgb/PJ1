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
    /// 큰 전투에서 효과가 읽히는지 보는 그림 (기획 2026-12-27 "전투 효과 다듬기"): 팀당 약 800기 (창·검 줄, 궁병·석궁병, 옆구리 창기병 돌격, 투석기, 부서지기 직전의 병영).
    /// 같은 때를 기본 줌(40)과 줌인(16)으로 찍는다. 그래픽 장치 필요 → -nographics 빼고 실행 (게임 창 없음).
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.FxBattleShot.Run -logFile 로그 -- -out 폴더
    /// 결과: t{초}_far.png, t{초}_near.png, 로그에 살아 있는 입자·투사체 수와 효과 준비 시간(ms).
    /// </summary>
    public static class FxBattleShot
    {
        const int W = 1920, H = 1080;

        public static void Run()
        {
            var steps = Render();   // 한 장마다 에디터 프레임을 넘겨 그리기 요청이 겹치지 않게 (SceneShots 와 같은 까닭)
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Logs/FxBattleShot";
            Directory.CreateDirectory(dir);
            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var cam = new GameObject("촬영 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam, foe = (byte)(1 - me);
            var root = PresentationBootstrap.Attach(cam, field, me, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            var shots = root.GetComponentInChildren<ProjectileRenderer>();
            game.HeightAt = terrain.HeightAt;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            field.VisionOf(me).RevealAll = true;
            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var fx = new GameObject("Fx").AddComponent<FxEffects>();
            fx.Init(game);
            var rubble = new GameObject("Rubble").AddComponent<BuildingRubble>();
            rubble.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();

            // 본진에서 먼 넓은 들판 (45×45칸 안 들판이 가장 많은 자리)
            var map = field.Terrain;
            int best = int.MinValue; int2 spot = default;
            var starts = Enumerable.Range(0, 2).Select(t => map.CellOf(game.Session.StartOf(t))).ToArray();
            for (int y = 40; y < map.Height - 40; y += 3)
                for (int x = 40; x < map.Width - 40; x += 3)
                {
                    if (starts.Any(s => math.max(math.abs(s.x - x), math.abs(s.y - y)) < 45)) continue;
                    int n = 0;
                    for (int dy = -22; dy <= 22; dy += 2)
                        for (int dx = -22; dx <= 22; dx += 2)
                            if (map[x + dx, y + dy] == TerrainType.Field) n++;
                    if (n > best) { best = n; spot = new int2(x, y); }
                }
            float2 c = map.CenterOf(spot.x, spot.y);
            float2 north = new(0, 1), east = new(1, 0);

            List<Entity> Block(UnitType type, byte team, float2 at, float2 face, int count, int wide, float gap)
            {
                float2 side = new(face.y, -face.x);
                return Enumerable.Range(0, count).Select(i => field.Spawn(type, team, at + side * ((i % wide - (wide - 1) * 0.5f) * gap) - face * (i / wide * gap), face)).ToList();
            }

            foreach (byte team in new[] { me, foe })
            {
                float2 face = team == me ? north : -north;
                float2 back = c - face * 9f;
                var line = Block(UnitCatalog.Spearman, team, back, face, 200, 40, 1.1f);
                line.AddRange(Block(UnitCatalog.Swordsman, team, back - face * 6f, face, 200, 40, 1.1f));
                line.AddRange(Block(UnitCatalog.Hammerman, team, back - face * 12f, face, 80, 40, 1.1f));
                line.AddRange(Block(UnitCatalog.Archer, team, back - face * 15f, face, 120, 40, 1.1f));
                line.AddRange(Block(UnitCatalog.Crossbowman, team, back - face * 19f, face, 80, 40, 1.1f));
                field.IssueAttackMove(line, c + face * 12f);
                if (team == me) Block(UnitCatalog.Scout, team, back - face * 24f, face, 4, 4, 2f);   // 시야
            }
            var riders = Block(UnitCatalog.Lancer, me, c - east * 52f + north * 9f, east, 90, 15, 1.8f);
            field.IssueAttackMove(riders, c + north * 9f);
            var stones = new[] { -14f, 0f, 14f }.Select(x => field.SpawnSiege(SiegeKind.Catapult, me, c + new float2(x, -34f), north)).ToList();
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, foe, c + new float2(30f, 12f));
            field.IssueAttack(stones, barracks);
            var hp = field.EntityManager.GetComponentData<Health>(barracks);
            hp.Value = math.min(hp.Value, 60f);   // 돌 몇 발에 부서지게
            field.EntityManager.SetComponentData(barracks, hp);
            float barracksDownAt = -1f;

            foreach (float at in new[] { 2.5f, 4.5f, 7f, 10f, 14f })
            {
                int peak = 0;
                while (ticks * SimTime.TickSeconds < at)
                {
                    game.Session.Tick();
                    ticks++;
                    fx.Advance(SimTime.TickSeconds);
                    rubble.Advance(SimTime.TickSeconds);
                    peak = math.max(peak, fx.Active);
                    if (barracksDownAt < 0f && !field.EntityManager.Exists(barracks)) barracksDownAt = ticks * SimTime.TickSeconds;
                }
                foreach (var (name, zoom, look) in new[] { ("far", 40f, c), ("near", 16f, c + new float2(-14f, 4f)) })
                {
                    rts.CenterOn(look);
                    cam.orthographicSize = zoom;
                    // 효과는 줌에 따라 다르게 나므로 이 줌에서 0.5초 더 싸운 모습을 찍는다
                    for (int i = 0; i < 30; i++) { game.Session.Tick(); ticks++; fx.Advance(SimTime.TickSeconds); rubble.Advance(SimTime.TickSeconds); }
                    terrain.CheckChangesNow();
                    terrain.CheckBuildingsNow();
                    root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
                    root.GetComponentInChildren<PropRenderer>()?.SendMessage("LateUpdate");
                    units.SendMessage("LateUpdate");
                    buildings.SendMessage("LateUpdate");
                    shots.SendMessage("LateUpdate");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    fx.Draw();
                    float ms = (float)sw.Elapsed.TotalMilliseconds;
                    rubble.Draw();
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = target;
                    var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(dir, $"t{at:00.0}_{name}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    Debug.Log($"[FxBattleShot] {at:0.0}초 {name}: 유닛 {units.DrawnCount}, 투사체 {shots.DrawnCount}, 입자 {fx.Active} (구간 최대 {peak}), 효과 그리기 준비 {ms:0.000}ms, 병영 부서짐 {barracksDownAt:0.0}초");
                    yield return null;
                }
            }
            target.Release();
        }
    }
}
