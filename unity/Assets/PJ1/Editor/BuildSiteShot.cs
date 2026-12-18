using System.IO;
using System.Linq;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 짓기 자리 미리보기 그림 (사용자 요청 2026-12-18): 본진 사령부 옆에 병영 자리를 겹치게 / 숲 가장자리에 / 빈 풀밭에 놓아
    /// 초록(지을 수 있음)·빨강(못 지음) 칸을 찍는다. 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.BuildSiteShot.Run -logFile 로그 -- -out 폴더
    /// </summary>
    public static class BuildSiteShot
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/BuildSiteShot";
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
            UnitPortrait.ClearFog();
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var site = new GameObject("Command Markers").AddComponent<CommandMarkers>();
            site.Init(game, root.GetComponentInChildren<TerrainRenderer>());
            var rts = cam.GetComponent<RtsCameraController>();
            var map = field.Terrain;
            byte me = game.PlayerTeam;
            var cc = field.BuildingsOf(me).First();
            var ccPos = field.PositionOf(cc);
            // 본진 둘레 탐색한 곳에서 숲 가장자리 자리 찾기 (가운데 칸은 풀밭, 반경 안에 숲 칸)
            float2 forestEdge = ccPos + new float2(20, 0);
            float best = float.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] != TerrainType.Field) continue;
                    var p = map.CenterOf(x, y);
                    float d = math.distance(p, ccPos);
                    if (d < 16f || d > 40f || d >= best) continue;
                    bool forest = false;
                    for (int dy = -2; dy <= 2 && !forest; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (map.InBounds(x + dx, y + dy) && map[x + dx, y + dy] == TerrainType.Forest) { forest = true; break; }
                    if (forest) { best = d; forestEdge = p; }
                }
            var cases = new[] { ("overlap_cc", ccPos + new float2(8f, 3f)), ("forest_edge", forestEdge) };
            foreach (var (name, p) in cases)
            {
                site.ShowBuildSite(BuildingKind.Barracks, p);
                Debug.Log($"[BuildSiteShot] {name}: 칸 {site.SiteCellCount}개, 못 짓는 칸 {site.SiteBadCount}개, 판정 {field.CanPlace(me, BuildingKind.Barracks, p)}");
                rts.CenterOn(p);
                cam.orthographicSize = 16f;
                root.GetComponentInChildren<ForestRenderer>().SendMessage("LateUpdate");
                buildings.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(dir, $"site_{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
