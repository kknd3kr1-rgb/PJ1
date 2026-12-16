using System.Collections.Generic;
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
    /// 플레이 화면 자동 테스트 (Godot --autotest 의 1차 옮김). 창 없이 실제 플레이와 같은 코드 경로로:
    /// 쿼터뷰 카메라 → 화면 사각형 드래그 선택 → 화면 지점 우클릭 이동 → 도착을 확인한다. 마우스만 빼고 같은 메서드를 부른다.
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.PlayAutoTest.Run -logFile 로그
    /// 결과: 로그의 "[autotest] 통과" 또는 "[autotest] 실패" 줄, 종료 코드 0/1.
    /// </summary>
    public static class PlayAutoTest
    {
        const int UnitsPerTeam = 200;
        const float MoveDistance = 30f;     // 대열 중심에서 맵 가운데 쪽으로 이만큼 이동
        const float ArriveLimit = 40f;      // 게임 초

        static int _failures;

        public static void Run()
        {
            _failures = 0;
            PlayGame game = null;
            GameObject camObject = null;
            RenderTexture target = null;
            try
            {
                // 화면 크기를 정하려고 1600×900 렌더 텍스처를 카메라 대상으로 (창 없이도 화면 좌표 계산이 같다)
                target = new RenderTexture(1600, 900, 0);
                camObject = new GameObject("시험 카메라");
                var cam = camObject.AddComponent<Camera>();
                cam.targetTexture = target;
                var rts = camObject.AddComponent<RtsCameraController>();
                // 에디터 batchmode 에서는 Awake 가 돌지 않으므로 실제 플레이와 같은 직교·기본 크기를 직접 맞춘다
                cam.orthographic = true;
                cam.orthographicSize = rts.DefaultSize;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 2000f;

                var options = new PlaySession.Options { Seed = 12345, Teams = 2, UnitsPerTeam = UnitsPerTeam };
                game = PlayGame.Create(options, cam);
                var session = game.Session;
                var field = game.Battlefield;
                var map = game.Map;
                var start = session.StartOf(game.PlayerTeam);
                rts.Init(new float2(map.HalfWidth, map.HalfHeight), game.HeightAt, start);
                var selection = game.Selection;
                Log($"[시작] 맵 {map.Width}칸, 팀 {session.Teams}, 팀당 {UnitsPerTeam}기, 화면 {cam.pixelWidth}×{cam.pixelHeight}, 카메라 크기 {cam.orthographicSize}");

                // 1) 화면 ↔ 지면 왕복
                var probe = start + new float2(5f, -3f);
                var screen = selection.ScreenOf(probe);
                var back = screen is { } sp ? selection.GroundAt(sp) : null;
                Check(back is { } b && math.distance(b, probe) < 0.05f, $"화면 좌표 ↔ 지면 왕복 (지면 {probe} → 화면 {screen} → 지면 {back})");

                // 2) 드래그 선택: 내 군대를 다 덮는 화면 사각형
                var mine = field.UnitsOf(game.PlayerTeam);
                var points = mine.Select(u => selection.ScreenOf(field.PositionOf(u))).Where(p => p.HasValue).Select(p => p.Value).ToList();
                Check(points.Count == mine.Count, $"내 유닛이 모두 화면 앞쪽에 있음 ({points.Count}/{mine.Count})");
                var rect = Rect.MinMaxRect(points.Min(p => p.x) - 3, points.Min(p => p.y) - 3, points.Max(p => p.x) + 3, points.Max(p => p.y) + 3);
                Check(rect.xMin >= 0 && rect.yMin >= 0 && rect.xMax <= cam.pixelWidth && rect.yMax <= cam.pixelHeight, $"드래그 사각형이 화면 안 ({rect})");
                int picked = selection.SelectInRect(rect, additive: false);
                Check(picked == mine.Count && selection.Selected.Count == mine.Count, $"드래그 선택: {picked}/{mine.Count}기");
                Check(selection.Selected.All(e => field.EntityManager.GetComponentData<Team>(e).Value == game.PlayerTeam), "드래그 선택은 내 유닛만");
                var roster = field.SquadsOf(game.PlayerTeam);   // 부대 단위 운용: 시작 군대는 모두 부대에 든다
                Check(mine.Where(e => field.TypeOf(e)?.Id != UnitCatalog.Worker.Id).All(e => roster.SquadOf(e).HasValue), $"시작 군대(일꾼 제외)가 모두 부대에 듦 (F1 {roster.Squads[0].Count}기, F2 {roster.Squads[1].Count}기)");

                // 3) 빈 땅 클릭은 선택을 비우고, 유닛 클릭은 그 유닛 하나만
                var one = mine[mine.Count / 2];
                var oneScreen = selection.ScreenOf(field.PositionOf(one)).Value;
                var clicked = selection.ClickSelect(oneScreen, additive: false);
                Check(clicked != Entity.Null && selection.Selected.Count == 1, $"클릭 선택: 1기 ({selection.Selected.Count})");
                selection.SelectInRect(rect, additive: false);

                // 4) 우클릭 이동: 대열 중심에서 맵 가운데 쪽으로 MoveDistance m
                var target2 = start + math.normalize(-start) * MoveDistance;
                var targetScreen = selection.ScreenOf(target2).Value;
                Check(selection.Pick(targetScreen, mine: false) == Entity.Null, "이동 지점에 적이 없음");
                Check(selection.CommandAt(targetScreen), "우클릭 이동 명령");
                var ground = selection.GroundAt(targetScreen).Value;

                // 5) 도착: 모두 멈추고, 무리 중심이 목표 가까이, 가장 먼 유닛도 대열 크기 안
                float side = math.ceil(math.sqrt(UnitsPerTeam)) * PlaySession.FormationSpacing;
                bool arrived = false;
                int ticks = 0;
                while (ticks * SimTime.TickSeconds < ArriveLimit)
                {
                    session.Tick();
                    ticks++;
                    if (ticks % 30 != 0) continue;
                    var views = field.Units().Where(u => u.Team == game.PlayerTeam).ToList();
                    if (views.Any(u => u.HasMoveOrder)) continue;
                    arrived = true;
                    break;
                }
                var finalViews = field.Units().Where(u => u.Team == game.PlayerTeam).ToList();
                var center = finalViews.Aggregate(float2.zero, (s, u) => s + u.Position) / math.max(1, finalViews.Count);
                float far = finalViews.Max(u => math.distance(u.Position, ground));
                Log($"[도착] {ticks * SimTime.TickSeconds:F1}초, 목표 {ground}, 무리 중심 {center} (거리 {math.distance(center, ground):F1}m), 가장 먼 유닛 {far:F1}m (대열 한 변 {side:F1}m)");
                Check(arrived, $"게임 {ArriveLimit}초 안에 모두 이동을 마침");
                Check(math.distance(center, ground) < 3f, "무리 중심이 목표 3m 안");
                Check(far < side, $"가장 먼 유닛이 대열 한 변({side:F1}m) 안");

                // 6) 정지·공격 이동 명령 경로
                selection.AttackMoveAt(selection.ScreenOf(start).Value);
                Check(finalViews.Count > 0 && field.Units().Any(u => u.Team == game.PlayerTeam && u.HasMoveOrder), "공격 이동 명령");
                selection.StopSelected();
                Check(!field.Units().Any(u => u.Team == game.PlayerTeam && u.HasMoveOrder), "정지 명령");
            }
            catch (System.Exception e)
            {
                Check(false, $"예외: {e}");
            }
            finally
            {
                if (game != null) Object.DestroyImmediate(game.gameObject);
                if (camObject != null) Object.DestroyImmediate(camObject);
                if (target != null) Object.DestroyImmediate(target);
            }

            Log(_failures == 0 ? "[autotest] 통과" : $"[autotest] 실패 ({_failures}개)");
            EditorApplication.Exit(_failures == 0 ? 0 : 1);
        }

        static void Check(bool ok, string what)
        {
            if (!ok) _failures++;
            Log($"  {(ok ? "OK" : "실패")}: {what}");
        }

        static void Log(string text) => Debug.Log($"[PlayAutoTest] {text}");
    }
}
