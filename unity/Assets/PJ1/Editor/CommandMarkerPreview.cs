using System.Collections.Generic;
using System.IO;
using System.Linq;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 명령 표시 미리보기 (graphics-plan 6단계): 실제 화면 코드로 명령 고리·도착 자리 점을 그려 PNG 로 저장하고, 고른 2,000기의 점 그리기 시간을 잰다.
    /// 게임 창 없음, 그래픽 장치 필요 → -nographics 빼고 실행.
    /// 실행: Unity.exe -batchmode -projectPath unity -executeMethod PJ1.EditorTools.CommandMarkerPreview.Run -logFile 로그 -- -out 폴더
    /// 결과: cmd_{장면}_z{직교 크기}.png, 로그에 점 수·그리기 시간.
    /// </summary>
    public static class CommandMarkerPreview
    {
        const int W = 1600, H = 900;
        const byte Team = 0;

        public static void Run()
        {
            int code = 0;
            try { Render(); }
            catch (System.Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }

        static RenderTexture _target;
        static Camera _cam;
        static float _clock;

        static void Render()
        {
            var args = System.Environment.GetCommandLineArgs();
            int ai = System.Array.IndexOf(args, "-out");
            string dir = ai >= 0 && ai + 1 < args.Length ? args[ai + 1] : "Temp/CommandMarkerPreview";
            Directory.CreateDirectory(dir);

            _target = new RenderTexture(W, H, 24) { antiAliasing = 4 };
            var camObject = new GameObject("미리보기 카메라");
            _cam = camObject.AddComponent<Camera>();
            _cam.targetTexture = _target;
            camObject.AddComponent<RtsCameraController>().SendMessage("Awake");   // batchmode 에디터에서는 Awake 가 돌지 않는다
            _cam.orthographic = true;
            _cam.nearClipPlane = 1f;
            _cam.farClipPlane = 2000f;

            var game = PlayGame.Create(new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = 1 }, _cam);
            var field = game.Battlefield;
            var root = PresentationBootstrap.Attach(_cam, field, game.PlayerTeam, out var units);
            units.Game = game;
            var terrain = root.GetComponentInChildren<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;
            units.ViewerTeam = -1;
            UnitPortrait.ClearFog();
            var rts = _cam.GetComponent<RtsCameraController>();
            var markers = new GameObject("Command Markers").AddComponent<CommandMarkers>();
            markers.Init(game, terrain);
            markers.Clock = () => _clock;
            units.Clock = () => _clock;

            // batchmode 에서는 프레임이 넘어가지 않아 앞 장면의 그리기가 남는다 → 장면마다 160m 씩 떨어진 곳에서 찍는다
            var north = new float2(0, 1);
            int sceneIndex = 0;
            float2 NextPlace() => new float2(-400f + 160f * sceneIndex++, -60f);

            void Shot(string name, float2 focus, params float[] sizes)
            {
                foreach (var s in sizes)
                {
                    rts.CenterOn(focus);
                    _cam.orthographicSize = s;
                    units.SendMessage("LateUpdate");
                    markers.SendMessage("LateUpdate");
                    Save(Path.Combine(dir, $"cmd_{name}_z{s:0}.png"));
                }
                Debug.Log($"[CommandMarkerPreview] {name}: 고리 {markers.RingCount}개, 점 {markers.DotCount}개");
            }
            void Order(List<Entity> list, float2 target, CommandMarkKind kind, float after = 0.35f)
            {
                _clock += 10f;   // 앞 장면 표시가 사라지게
                field.IssueMoveKeepingFormation(Team, list, target, attackMove: kind == CommandMarkKind.AttackMove);
                CommandMarkers.Notify(target, kind, list);
                Step(game, after);
            }
            List<Entity> Squad(int template, int count, float2 at, int index, FormationKind kind)
            {
                var list = Spawn(field, PlaySession.StartSquadUnits(template, count), at, index);
                field.ApplyFormation(Team, list, kind);
                return list;
            }

            // 부대 하나 (보병대 40기): 방진 이동(초록) — 줌인 14·기본 60
            var p1 = NextPlace();
            var box = Squad(0, 40, p1, 1, FormationKind.Box);
            Step(game, 2f);
            Order(box, p1 + north * 18f, CommandMarkKind.Move);
            Shot("1_box_move", p1 + north * 9f, 14f, 60f);

            // 공격 이동(빨강) + 순찰 고리(노랑)
            var p2 = NextPlace();
            var atk = Squad(0, 40, p2, 2, FormationKind.Box);
            Step(game, 2f);
            var t2 = p2 + new float2(10f, 16f);
            Order(atk, t2, CommandMarkKind.AttackMove);
            CommandMarkers.Notify(p2 + new float2(-10f, 14f), CommandMarkKind.Patrol, null);   // 순찰 고리 색도 함께 (점은 공격 이동 것)
            Shot("2_attack_move", p2 + new float2(0f, 8f), 14f);

            // 횡진·학익진
            int index = 3;
            foreach (var kind in new[] { FormationKind.Line, FormationKind.Crane })
            {
                var p = NextPlace();
                var sq = Squad(0, 40, p, index++, kind);
                Step(game, 2f);
                Order(sq, p + north * 16f, CommandMarkKind.Move);
                Shot($"3_{kind.ToString().ToLowerInvariant()}", p + north * 8f, 14f);
            }

            // 부대 3개 (보병대·기병대·궁병대) → 전군 횡진 (궁병 부대는 둘째 줄) — 줌인 22·기본 60
            var p4 = NextPlace();
            var army = new List<Entity>();
            foreach (var (template, dx) in new[] { (0, -14f), (2, 0f), (1, 14f) })
                army.AddRange(Spawn(field, PlaySession.StartSquadUnits(template, 30), p4 + new float2(dx, 0), index++));
            field.SquadsOf(Team).ArmyFormation = FormationKind.Line;
            Step(game, 1f);
            Order(army, p4 + north * 22f, CommandMarkKind.Move);
            Shot("4_army_line", p4 + north * 11f, 22f, 60f);

            // 성능: 부대 없는 2,000기를 골라 이동 (격자 대열) → 점 2,000개, 점만 켠 때와 끈 때의 한 장 시간 차이
            var crowd = new List<Entity>();
            var cc = NextPlace() + new float2(0, -40f);
            var grid = Formation.Grid(2000, 1.1f, north);
            for (int i = 0; i < grid.Count; i++) crowd.Add(field.Spawn(UnitCatalog.Spearman, Team, cc + grid[i], north));
            var ct = cc + north * 30f;
            _clock += 10f;
            field.IssueMove(crowd, ct);
            CommandMarkers.Notify(ct, CommandMarkKind.Move, crowd);
            Step(game, 0.2f);
            rts.CenterOn(cc + north * 15f);
            _cam.orthographicSize = 60f;
            units.SendMessage("LateUpdate");
            markers.SendMessage("LateUpdate");
            Save(Path.Combine(dir, "cmd_5_crowd2000_z60.png"));
            // 점만 따로: 같은 화면 행렬로 지운 뒤 점 2,000개를 10번 그린 시간 - 지우기만 한 시간 (GPU 끝까지 기다림), 가장 빠른 값
            using var buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, markers.DotCount, InstanceData.Stride);
            double withDots = double.MaxValue, without = double.MaxValue, cpu = double.MaxValue;
            const int Repeat = 10;
            for (int r = 0; r < 8; r++)
            {
                markers.SendMessage("LateUpdate");
                cpu = System.Math.Min(cpu, markers.LastDotMs);
                withDots = System.Math.Min(withDots, TimeDots(markers, buffer, Repeat));
                without = System.Math.Min(without, TimeDots(markers, buffer, 0));
            }
            double gpu = System.Math.Max(0, withDots - without) / Repeat;
            Debug.Log($"[CommandMarkerPreview] 점 {markers.DotCount}개: 올리기(CPU) {cpu:F3}ms, 그리기(GPU) {gpu:F3}ms → 합 {cpu + gpu:F3}ms (한도 0.5ms {(cpu + gpu <= 0.5 ? "안" : "넘음")})");

            Object.DestroyImmediate(markers.gameObject);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(game.gameObject);
            Object.DestroyImmediate(camObject);
            _target.Release();
        }

        static void Step(PlayGame game, float seconds)
        {
            for (float t = 0; t < seconds; t += SimTime.TickSeconds)
            {
                game.Session.Tick();
                _clock += SimTime.TickSeconds;
            }
        }

        static float2 Center(Battlefield f, List<Entity> list)
        {
            var c = float2.zero;
            foreach (var u in list) c += f.EntityManager.GetComponentData<Position>(u).Value;
            return c / list.Count;
        }

        static List<Entity> Spawn(Battlefield field, List<UnitType> types, float2 at, int squad)
        {
            var north = new float2(0, 1);
            var offsets = Formation.Grid(types.Count, 1.1f, north);
            var list = new List<Entity>();
            for (int i = 0; i < types.Count; i++)
            {
                var e = field.Spawn(types[i], Team, at + offsets[i], north);
                field.SquadsOf(Team).EnlistNew(e, _ => true, squad);
                list.Add(e);
            }
            return list;
        }

        /// <summary>화면을 지우고 점을 repeat 번 그려 GPU 가 끝날 때까지 기다린 시간 (ms).</summary>
        static double TimeDots(CommandMarkers markers, GraphicsBuffer buffer, int repeat)
        {
            var cb = new CommandBuffer { name = "점 측정" };
            cb.SetRenderTarget(_target);
            cb.ClearRenderTarget(true, true, Color.black);
            cb.SetViewProjectionMatrices(_cam.worldToCameraMatrix, _cam.projectionMatrix);
            for (int i = 0; i < repeat; i++) markers.DrawDotsTo(cb, buffer);
            AsyncGPUReadback.Request(_target, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();   // 앞 일 끝내기
            var sw = Stopwatch.StartNew();
            Graphics.ExecuteCommandBuffer(cb);
            AsyncGPUReadback.Request(_target, 0, 0, 1, 0, 1, 0, 1).WaitForCompletion();
            double ms = sw.Elapsed.TotalMilliseconds;
            cb.Release();
            return ms;
        }

        static void Save(string file)
        {
            _cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = _target;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
