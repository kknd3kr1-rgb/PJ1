using System.Collections;
using System.IO;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 공성 병기 미리보기 (설계 docs/game-design.md 13-11): 충차 1대와 투석기 1대가 적 병영을 치는 모습을 실제 화면 코드로 찍는다.
    /// 옆에 크기를 견줄 검병 4기를 세운다. 게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.SiegePreview.Run -logFile 로그 -- -out 폴더
    /// 결과: siege_roll(굴러감)·siege_deploy(세우는 중)·siege_stone(돌이 나는 중)·siege_ram(충차가 치는 중).png
    /// </summary>
    public static class SiegePreview
    {
        const int W = 1600, H = 900;

        public static void Run()
        {
            // 프레임이 넘어가지 않으면 앞 장의 그리기가 비워지지 않아 다음 장에 겹친다 → 에디터 업데이트 한 번에 한 장씩 찍는다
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
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/SiegePreview";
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
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            var shots = root.GetComponentInChildren<ProjectileRenderer>();
            var buildings = new GameObject("Buildings").AddComponent<BuildingRenderer>();
            buildings.Init(game);
            var rts = cam.GetComponent<RtsCameraController>();

            var c = game.Session.StartOf(game.PlayerTeam) + new float2(0, -34f);
            field.SpawnBuilding(BuildingKind.Barracks, 1, c + new float2(0, 14f));
            var ram = field.SpawnSiege(SiegeKind.Ram, 0, c + new float2(5f, -4f), new float2(0, 1));
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, c + new float2(-5f, -10f), new float2(0, 1));
            for (int i = 0; i < 4; i++) field.Spawn(UnitCatalog.Swordsman, 0, c + new float2(-1.5f + i, -10f), new float2(0, 1));
            field.IssueMove(new[] { ram }, c + new float2(5f, 6f));
            field.IssueMove(new[] { catapult }, c + new float2(-5f, -5f));

            int ticks = 0;
            units.Clock = () => ticks * SimTime.TickSeconds;
            void Late()
            {
                units.SendMessage("LateUpdate");
                shots.SendMessage("LateUpdate");
            }
            void Until(System.Func<bool> done, string what)
            {
                for (int i = 0; i < 60 * 40; i++)
                {
                    game.Session.Tick();
                    ticks++;   // 틱마다 LateUpdate 를 부르지 않는다: 그리기가 쌓여 한 장에 겹친다
                    if (done()) return;
                }
                throw new System.Exception($"[SiegePreview] 40초 안에 오지 않은 장면: {what}");
            }
            void Shot(string name, float2 at, float zoom)
            {
                rts.CenterOn(at);
                cam.orthographicSize = zoom;
                Late();
                buildings.SendMessage("LateUpdate");
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = target;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                string file = Path.Combine(dir, name + ".png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log($"[SiegePreview] {ticks * SimTime.TickSeconds:F1}초: 유닛 {units.DrawnCount}, 투사체 {shots.DrawnCount} → {file}");
            }

            Until(() => ticks >= 60, "굴러가기");
            Shot("siege_roll", c + new float2(0, -4f), 10f);
            yield return null;
            Until(() => field.CombatOf(catapult).Setup > SiegeRules.SetupSeconds * 0.5f, "투석기 세우기");
            Shot("siege_deploy", field.PositionOf(catapult), 7f);
            yield return null;
            int fired = -1;
            Until(() =>
            {
                if (fired < 0 && field.CombatOf(catapult).TimeSinceAttack < 0.1f) fired = ticks;
                return fired >= 0 && ticks - fired >= 21;   // 쏘고 0.35초 뒤 = 돌이 날아가는 중
            }, "투석기 발사");
            Shot("siege_stone", c + new float2(-4f, 1f), 8f);   // 돌이 병영 울타리와 겹치지 않는 순간을 가까이
            yield return null;
            Until(() => field.CombatOf(ram).TimeSinceAttack < 0.1f, "충차 공격");
            Shot("siege_ram", field.PositionOf(ram), 7f);
            yield return null;

            Object.DestroyImmediate(buildings.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            target.Release();
        }
    }
}
