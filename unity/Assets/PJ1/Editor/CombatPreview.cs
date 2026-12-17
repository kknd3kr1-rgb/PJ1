using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 전투 화면 미리보기: 실제 화면 코드(지형·유닛·화살 그리기)로 작은 교전을 그려 PNG 로 저장한다 (게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행).
    /// 궁병·석궁병 무리와 적 보병 무리를 마주 세워 몇 초 돌린 뒤, 날아가는 화살·볼트, 맞아 번쩍이는 유닛, 쓰러진 시체를 찍는다.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.CombatPreview.Run -logFile 로그 -- -out 폴더
    /// 결과: combat_{초}.png, 로그에 그린 유닛·투사체 수.
    /// </summary>
    public static class CombatPreview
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/CombatPreview";
            Directory.CreateDirectory(dir);

            var target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            var cam = camObject.AddComponent<Camera>();
            cam.targetTexture = target;
            var rtsInit = camObject.AddComponent<RtsCameraController>();
            rtsInit.SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;

            var options = new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 1 };
            var game = PlayGame.Create(options, cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            game.HeightAt = root.GetComponentInChildren<TerrainRenderer>().HeightAt;   // 건물·선택 표시가 땅 높이를 쓴다 (게임은 시작할 때 넣는다)
            var shots = root.GetComponentInChildren<ProjectileRenderer>();
            var rts = cam.GetComponent<RtsCameraController>();

            // 내 시작 지점 앞에 궁병·석궁병 (팀 0), 22m 앞에 적 창병·검병 (팀 1)
            units.ViewerTeam = -1;   // 안개 없이 모두
            UnitPortrait.ClearFog();
            var c = game.Session.StartOf(game.PlayerTeam) + new float2(0, -12f);
            var archers = new System.Collections.Generic.List<Unity.Entities.Entity>();
            var enemies = new System.Collections.Generic.List<Unity.Entities.Entity>();
            for (int i = 0; i < 24; i++)
            {
                var type = i < 16 ? UnitCatalog.Archer : UnitCatalog.Crossbowman;
                archers.Add(field.Spawn(type, 0, c + new float2((i % 8 - 3.5f) * 1.2f, -(i / 8) * 1.2f), new float2(0, 1)));
            }
            for (int i = 0; i < 24; i++)
            {
                var type = i % 2 == 0 ? UnitCatalog.Spearman : UnitCatalog.Swordsman;
                enemies.Add(field.Spawn(type, 1, c + new float2((i % 8 - 3.5f) * 1.2f, 14f + (i / 8) * 1.2f), new float2(0, -1)));
            }
            field.IssueAttackMove(archers, c + new float2(0, 14f));
            field.IssueAttackMove(enemies, c);

            rts.CenterOn(c + new float2(0, 7f));
            // 내 유닛 모두 선택 → 발밑 고리·머리 위 체력 막대
            var selection = new GameObject("Selection").AddComponent<SelectionRenderer>();
            selection.Init(game, root.GetComponentInChildren<TerrainRenderer>());
            cam.orthographicSize = 13f;

            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;   // 에디터에서는 Time.time 이 멈춰 있으므로 시뮬레이션 시간으로 (맞음 번쩍임·시체)
            foreach (float at in new[] { 3.5f, 6.0f, 9.0f })
            {
                while (ticks * SimTime.TickSeconds < at)
                {
                    game.Session.Tick();
                    ticks++;
                    units.SendMessage("LateUpdate");   // 틱마다 체력 비교 (맞음 표시)
                }
                units.SendMessage("LateUpdate");
                shots.SendMessage("LateUpdate");
                game.Selection.SelectArmy();
                selection.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                string file = Path.Combine(dir, $"combat_{at:F1}.png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[CombatPreview] {at:F1}초: 그린 유닛·시체 {units.DrawnCount}, 시체 {units.CorpseCount}구, 투사체 {shots.DrawnCount}개 → {file}");
            }

            Object.DestroyImmediate(selection.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
