using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 다리 모양 미리보기 (그래픽 세션 2026-12-23, 설계 docs/game-design.md 13-12): 내 시작점에서 가장 가까운 계곡(강) 칸을 찾아,
    /// 강을 따라 떨어진 세 곳에 짓는 중·완성·부서짐 다리를 강을 가로질러 한 줄씩 놓고 찍는다 (BridgeMeshes, 칸마다 한 조각).
    /// 다리 바닥은 양쪽 강가 땅 높이에 맞춘다. 끝으로 가장 가까운 여울 칸 둘레도 다리 없이 찍는다 (ford_26·ford_12).그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.BridgePreview.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class BridgePreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/BridgePreview";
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
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;

            // 시작점에서 가장 가까운 계곡 칸
            var start = game.Session.StartOf(game.PlayerTeam);
            int2 best = new(-1, -1); float bestD = float.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != TerrainType.Valley) continue;
                    float d = math.distancesq(map.CenterOf(x, y), start);
                    if (d < bestD) { bestD = d; best = new int2(x, y); }
                }
            if (best.x < 0) throw new System.Exception("계곡 칸이 없는 맵");
            // 건너는 방향: 계곡 칸이 짧게 이어지는 축
            int RunLen(int2 c, int2 d) { int n = 0; for (var p = c; map.InBounds(p.x, p.y) && map[p.x, p.y] == TerrainType.Valley; p += d) n++; for (var p = c - d; map.InBounds(p.x, p.y) && map[p.x, p.y] == TerrainType.Valley; p -= d) n++; return n; }
            bool crossZ = RunLen(best, new int2(0, 1)) <= RunLen(best, new int2(1, 0));
            int2 cross = crossZ ? new int2(0, 1) : new int2(1, 0), along = crossZ ? new int2(1, 0) : new int2(0, 1);
            float yaw = crossZ ? 0f : math.PI * 0.5f;

            bool Valley(int2 c) => map.InBounds(c.x, c.y) && map[c.x, c.y] == TerrainType.Valley;
            // 강을 따라 o 칸 옮긴 줄에서 강을 가로지르는 양 끝 칸 (강이 비스듬히 흘러도 찾게 넓게 훑음)
            bool Crossing(int o, out int2 a, out int2 b)
            {
                a = b = best + along * o;
                int k = 0;
                while (k <= 60 && !Valley(a + cross * k) && !Valley(a - cross * k)) k++;
                if (k > 60) return false;
                a = b = Valley(a + cross * k) ? a + cross * k : a - cross * k;
                while (Valley(a - cross)) a -= cross;
                while (Valley(b + cross)) b += cross;
                int2 ea = a - cross, eb = b + cross;
                return map.InBounds(ea.x, ea.y) && map.InBounds(eb.x, eb.y) && math.csum(b - a) < 64;
            }
            // 세 다리를 놓을 자리: 셋 다 강을 건너고 둘레에 숲이 가장 적은 곳 (나무에 가리지 않게)
            const int Gap = 5;
            int bestO = 0, bestScore = int.MaxValue;
            for (int o = -60; o <= 60; o++)
            {
                int score = math.abs(o) / 4;
                for (int s = 0; s < 3 && score < int.MaxValue; s++)
                {
                    if (!Crossing(o + s * Gap, out int2 a, out int2 b)) { score = int.MaxValue; break; }
                    score += math.csum(b - a);   // 짧게 건너는 곳
                    for (var p = a - cross * 3; !p.Equals(b + cross * 4); p += cross)
                        for (int side = -3; side <= 3; side++)
                        {
                            var q = p + along * side;
                            if (map.InBounds(q.x, q.y) && map[q.x, q.y] == TerrainType.Forest) score += 2;
                        }
                }
                if (score < bestScore) { bestScore = score; bestO = o; }
            }
            if (bestScore == int.MaxValue) throw new System.Exception("다리 세 개를 놓을 강이 없는 맵");

            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Bridge Preview" };
            material.SetFloat("_WalkFreq", 0f);
            var shapes = new[] { BridgeShape.Building, BridgeShape.Built, BridgeShape.Broken };
            var batches = new InstanceBatch[3];
            var data = new NativeArray<InstanceData>[3];
            var counts = new int[3];
            var team = ((Color)UnitRenderer.TeamColors[game.PlayerTeam]).linear;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int s = 0; s < 3; s++)
            {
                batches[s] = new InstanceBatch(BridgeMeshes.Get(shapes[s]), material);
                data[s] = new NativeArray<InstanceData>(64, Allocator.Persistent);
                if (!Crossing(bestO + s * Gap, out int2 a, out int2 b)) continue;
                // 바닥 높이 = 양쪽 강가 칸 땅 높이 중 높은 쪽
                float bank = math.max(game.HeightAt(map.CenterOf(a.x - cross.x, a.y - cross.y)), game.HeightAt(map.CenterOf(b.x + cross.x, b.y + cross.y)));
                float baseY = bank - BridgeMeshes.DeckY * map.CellSize;
                int n = 0;
                for (var p = a; ; p += cross)
                {
                    var w = map.CenterOf(p.x, p.y);
                    data[s][n++] = new InstanceData { PosYaw = new float4(w.x, baseY, w.y, yaw), Color = new float4(team.r, team.g, team.b, map.CellSize), Anim = new float4(0f, 1f, 0f, 0f) };
                    lo = math.min(lo, w); hi = math.max(hi, w);
                    if (p.Equals(b) || n >= 64) break;
                }
                counts[s] = n;
                Debug.Log($"[BridgePreview] {shapes[s]}: 계곡 칸 {n}개 가로지름 ({(crossZ ? "z" : "x")} 방향), 바닥 높이 {bank:F2}, 삼각형 {BridgeMeshes.Build(shapes[s]).TriangleCount}");
            }
            var mid = (lo + hi) * 0.5f;
            var bounds = new Bounds(new Vector3(mid.x, 0, mid.y), new Vector3(hi.x - lo.x + 40f, 400f, hi.y - lo.y + 40f));

            void Shot(string file, bool drawBridges = true)
            {
                root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
                if (drawBridges) for (int s = 0; s < 3; s++) { batches[s].Upload(data[s], counts[s]); if (counts[s] > 0) batches[s].Draw(bounds); }
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[BridgePreview] → {file}");
            }

            rts.CenterOn(mid);
            cam.orthographicSize = 26f;
            Shot(Path.Combine(dir, "bridges_26.png"));
            cam.orthographicSize = 60f;
            Shot(Path.Combine(dir, "bridges_60.png"));
            for (int s = 0; s < 3; s++)   // 하나씩 가까이
            {
                if (counts[s] == 0) continue;
                var p = data[s][counts[s] / 2].PosYaw;
                rts.CenterOn(new float2(p.x, p.z));
                cam.orthographicSize = 9f;
                Shot(Path.Combine(dir, $"bridge_{shapes[s]}_9.png"));
            }

            // 여울 (설계 13-12, 그래픽 세션 2026-12-24): 시작점에서 가장 가까운 여울 칸 둘레를 다리 없이 찍는다 (Terrain.shader 여울 모습 확인)
            int2 ford = new(-1, -1); float fordD = float.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map.WaterAt(x, y) != WaterKind.Ford) continue;
                    float d = math.distancesq(map.CenterOf(x, y), start);
                    if (d < fordD) { fordD = d; ford = new int2(x, y); }
                }
            if (ford.x < 0) Debug.LogWarning("[BridgePreview] 여울 칸이 없는 맵 — 여울 촬영 건너뜀");
            else
            {
                Debug.Log($"[BridgePreview] 여울 칸 {ford} 둘레 촬영");
                rts.CenterOn(map.CenterOf(ford.x, ford.y));
                cam.orthographicSize = 26f;
                Shot(Path.Combine(dir, "ford_26.png"), false);
                cam.orthographicSize = 12f;
                Shot(Path.Combine(dir, "ford_12.png"), false);
            }

            for (int s = 0; s < 3; s++) { batches[s].Dispose(); data[s].Dispose(); }
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
