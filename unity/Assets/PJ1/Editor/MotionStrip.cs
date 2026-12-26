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
    /// 움직임 띠 그림: 카메라를 세워 두고 같은 자리를 이어 찍어 한 장에 늘어놓는다 (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 줄마다 병종 하나, 칸마다 0.1초쯤 뒤. 땅에 닿은 발이 칸마다 같은 자리에 있으면 미끄러지지 않는 것이다. 연기는 칸마다 0.5초.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.MotionStrip.Run -logFile 로그 -- -out Logs/MotionStrip
    /// 결과: feet.png (창병·단검병·일꾼·기병(검)·중갑기병·충차), smoke.png (본영·병영, 체력 20%)
    /// </summary>
    public static class MotionStrip
    {
        const int W = 520, H = 300, Frames = 8;

        public static void Run()
        {
            var steps = Render();
            int drawn = -1; double since = 0;
            void Step()
            {
                if (!StoreShots.NextFrame(drawn, since)) return;   // 앞 칸과 겹치지 않게
                drawn = Time.frameCount; since = EditorApplication.timeSinceStartup;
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
            int oi = System.Array.IndexOf(args, "-out");
            string dir = oi >= 0 && oi + 1 < args.Length ? args[oi + 1] : "Logs/MotionStrip";
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var flat = new RenderTexture(W, H, 0);
            var cam = new GameObject("촬영 카메라") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.gameObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;
            var rts = cam.GetComponent<RtsCameraController>();

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 0 }, cam);
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            var root = PresentationBootstrap.Attach(cam, field, me, out var units, SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, me, (uint)game.Session.Seed));
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            var forest = root.GetComponentInChildren<ForestRenderer>();
            var props = root.GetComponentInChildren<PropRenderer>();
            game.HeightAt = terrain.HeightAt;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            field.VisionOf(me).RevealAll = true;
            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            var buildings = new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>();
            buildings.Clock = units.Clock;
            buildings.Init(game);

            void Advance(int n) { for (int i = 0; i < n; i++) { game.Session.Tick(); ticks++; } }

            void Shot(Texture2D sheet, int col, int row, int rows)
            {
                terrain.CheckChangesNow();
                forest.SendMessage("LateUpdate");
                props.SendMessage("LateUpdate");
                units.SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                cam.Render();
                Graphics.Blit(target, flat);
                var prev = RenderTexture.active;
                RenderTexture.active = flat;
                sheet.ReadPixels(new Rect(0, 0, W, H), col * W, (rows - 1 - row) * H);
                RenderTexture.active = prev;
            }

            void Save(Texture2D sheet, string name)
            {
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(dir, name), sheet.EncodeToPNG());
                Object.DestroyImmediate(sheet);
            }

            // 들판이 가장 넓은 곳 (본진에서 떨어진)
            var map = field.Terrain;
            int top = -1; int2 spot = default;
            for (int y = 40; y < map.Height - 40; y += 3)
                for (int x = 40; x < map.Width - 40; x += 3)
                {
                    bool nearBase = false;
                    for (int t = 0; t < game.Session.Teams; t++) nearBase |= math.distance(map.CenterOf(x, y), game.Session.StartOf(t)) < 80f;
                    if (nearBase) continue;
                    int n = 0;
                    for (int dy = -16; dy <= 16; dy += 2)
                        for (int dx = -16; dx <= 16; dx += 2)
                            if (map[x + dx, y + dy] == TerrainType.Field) n++;
                    if (n > top) { top = n; spot = new int2(x, y); }
                }
            var open = map.CenterOf(spot.x, spot.y);

            // 발: 화면 오른쪽으로 곧게 걷게 해 옆모습을 찍는다
            rts.CenterOn(open);
            var right = math.normalize(new float2(cam.transform.right.x, cam.transform.right.z));
            var up = new float2(-right.y, right.x);
            var types = new[] { UnitCatalog.Spearman, UnitCatalog.Dagger, UnitCatalog.Worker, UnitCatalog.SwordCavalry, UnitCatalog.HeavyCavalry };
            int rowsF = types.Length + 1;
            var feet = new Texture2D(W * Frames, H * rowsF, TextureFormat.RGB24, false);
            for (int r = 0; r < rowsF; r++)
            {
                var lane = open + up * ((r - rowsF * 0.5f) * 5f) - right * 14f;
                bool ram = r == types.Length;
                var unit = ram ? field.SpawnSiege(SiegeKind.Ram, me, lane, right) : field.Spawn(types[r], me, lane, right);
                field.IssueMove(new List<Entity> { unit }, lane + right * 40f);
                Advance((int)math.ceil(1.2f / SimTime.TickSeconds));
                int gap = math.max(1, (int)math.round(0.1f / SimTime.TickSeconds));
                var p0 = field.PositionOf(unit);
                Advance(1);
                float perTick = math.distance(field.PositionOf(unit), p0);
                rts.CenterOn(p0 + right * (perTick * gap * (Frames - 1) * 0.5f));
                cam.orthographicSize = (perTick * gap * (Frames - 1) + (ram ? 3.4f : 1.8f)) * 0.5f * H / W;   // 지나가는 길이에 딱 맞게
                for (int f = 0; f < Frames; f++) { Shot(feet, f, r, rowsF); Advance(gap); yield return null; }
                Debug.Log($"[MotionStrip] {(ram ? "충차" : types[r].Name)}: 초속 {perTick / SimTime.TickSeconds:0.00}m, 칸 사이 {gap * SimTime.TickSeconds:0.00}초");
            }
            Save(feet, "feet.png");

            // 연기: 체력 20% 본영·병영
            var kinds = new[] { BuildingKind.CommandCenter, BuildingKind.Barracks };
            var smoke = new Texture2D(W * Frames, H * kinds.Length, TextureFormat.RGB24, false);
            var em = field.EntityManager;
            for (int r = 0; r < kinds.Length; r++)
            {
                var at = open + right * (r * 30f - 15f) + up * 30f;
                var b = field.SpawnBuilding(kinds[r], me, at);
                for (int f = 0; f < Frames; f++)
                {
                    em.SetComponentData(b, new Health { Value = BuildingCatalog.Of(kinds[r]).MaxHp * 0.2f });
                    rts.CenterOn(at + up * 3f);
                    cam.orthographicSize = 9f;
                    Shot(smoke, f, r, kinds.Length);
                    Advance((int)math.round(0.5f / SimTime.TickSeconds));
                    yield return null;
                }
            }
            Save(smoke, "smoke.png");
            target.Release();
            flat.Release();
        }
    }
}
