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
            GameHud hud = null;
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
                var markers = new GameObject("Command Markers").AddComponent<CommandMarkers>();   // 명령 표시 (graphics-plan 6단계), 게임과 함께 지운다
                markers.transform.SetParent(game.transform);
                markers.Init(game, null);
                var fxEffects = new GameObject("Fx Effects").AddComponent<FxEffects>();   // 전투·작업 효과 (사용자 요청 2026-12-19)
                fxEffects.transform.SetParent(game.transform);
                fxEffects.Init(game);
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
                Check(mine.Where(e => !field.IsScoutUnit(e)).All(e => roster.SquadOf(e).HasValue), $"시작 군대(정찰대 제외)가 모두 부대에 듦 (F1 {roster.Squads[0].Count}기, F2 {roster.Squads[1].Count}기)");
                Check(mine.Where(field.IsScoutUnit).All(e => !roster.SquadOf(e).HasValue && field.ScoutsOf(game.PlayerTeam).TeamOf(e) != null),
                    $"정찰병·기병 정찰대는 부대가 아니라 정찰대에 듦 ({mine.Count(field.IsScoutUnit)}기)");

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
                int ordered = selection.Selected.Count(e => field.EntityManager.GetComponentData<UnitOrder>(e).Kind != OrderKind.None);
                Check(markers.LastKind == CommandMarkKind.Move && math.distance(markers.LastTarget, ground) < 0.01f && markers.PendingDots == ordered && ordered > 0,
                    $"이동 명령 표시: 초록 고리가 클릭 지점, 도착 자리 점 {markers.PendingDots}/{ordered}개");

                // 안개 속 적은 우클릭으로 고르지 않음 (공격 대신 이동)
                {
                    var vision = field.VisionOf(game.PlayerTeam);
                    var fogged = field.Units().Where(u => u.Team != game.PlayerTeam && !vision.IsVisible(u.Position) && selection.ScreenOf(u.Position).HasValue)
                        .Select(u => (u.Entity, u.Position)).FirstOrDefault();
                    if (fogged.Entity == Entity.Null) Debug.Log("[autotest] 안개 속 적이 없어 안개 고르기 단계를 건너뜀");
                    else
                    {
                        var hit = selection.Pick(selection.ScreenOf(fogged.Position).Value, mine: false);
                        // 가까이 보이는 적이 있으면 그 적은 골라도 된다
                        Check(hit == Entity.Null || vision.IsVisible(field.PositionOf(hit)), "안개 속 적은 우클릭으로 고르지 않음");
                    }
                }

                // 짓기 자리 칸 (사용자 요청 2026-12-18): 클릭 지점에 농장 자리 칸이 그려지고, 맵 구석(탐색 안 함)은 모두 빨강
                markers.ShowBuildSite(BuildingKind.Farm, ground);
                Check(markers.SiteCellCount > 0, $"짓기 자리 칸 {markers.SiteCellCount}개 (못 짓는 칸 {markers.SiteBadCount}개)");
                var corner = field.Terrain.CenterOf(2, 2);
                markers.ShowBuildSite(BuildingKind.Farm, corner);
                Check(markers.SiteCellCount > 0 && markers.SiteBadCount == markers.SiteCellCount, $"탐색 안 한 맵 구석은 모든 칸이 빨강 ({markers.SiteBadCount}/{markers.SiteCellCount})");

                // 유닛 공격 동작 (사용자 요청 2026-12-20): 맞는 장면이 피해 순간이고 맞음 동작이 있다
                Check(UnitModelData.Shared.Clips.ContainsKey("hit") && UnitModelData.Shared.Clips["atk_2h_chop"].Impact > 0.1f
                      && System.Math.Abs(UnitRenderer.AttackProgress(true, false, 0f, 1f, 1f, 1f, 0.5f) - 0.5f) < 1e-4f, "공격 동작 맞는 순간·맞음 동작");

                // 전투·작업 효과 (사용자 요청 2026-12-19): 그림 묶음 9가지가 읽히고, 띄우면 그려지고, 다 돌면 사라진다
                var fx = FxEffects.Current;
                Check(fx != null && System.Enum.GetValues(typeof(FxKind)).Cast<FxKind>().All(fx.Loaded), $"효과 그림 묶음 {FxEffects.KindCount}가지 읽힘");
                int fx0 = fx.Active;
                Check(fx.Spawn(FxKind.Hit, ground) && fx.Spawn(FxKind.Sword, ground, flip: true), "효과 띄우기");
                fx.Draw();
                int fxAdded = FxEffects.SoftMode ? SoftParticleRules.CountOf(FxKind.Hit) + SoftParticleRules.CountOf(FxKind.Sword) : 2;   // 부드러운 입자는 알 수로 센다
                Check(fx.Active == fx0 + fxAdded && fx.Drawn >= fxAdded, $"띄운 효과가 그려짐 ({fx.Drawn}개)");
                Check(fx.Spawn(FxKind.Fall, ground) && fx.Spawn(FxKind.Done, ground, scale: 1.5f), "쓰러짐·완공 먼지 띄우기");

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
                Check(markers.LastKind == CommandMarkKind.AttackMove && markers.PendingDots > 0, $"공격 이동 표시: 빨강 고리, 점 {markers.PendingDots}개");
                Check(finalViews.Count > 0 && field.Units().Any(u => u.Team == game.PlayerTeam && u.HasMoveOrder), "공격 이동 명령");
                selection.StopSelected();
                Check(!field.Units().Any(u => u.Team == game.PlayerTeam && u.HasMoveOrder), "정지 명령");

                // 7) 인터페이스: 미니맵 클릭·부대 지정·스킬 키·순찰 자동 토글·자원 표시 (HUD 를 직접 붙여 같은 메서드를 부른다)
                hud = new GameObject("시험 HUD").AddComponent<GameHud>();
                hud.Attach(game);
                CheckInterface(game, hud, rts);
            }
            catch (System.Exception e)
            {
                Check(false, $"예외: {e}");
            }
            finally
            {
                if (hud != null) Object.DestroyImmediate(hud.gameObject);
                if (game != null) Object.DestroyImmediate(game.gameObject);
                if (camObject != null) Object.DestroyImmediate(camObject);
                if (target != null) Object.DestroyImmediate(target);
            }

            Log(_failures == 0 ? "[autotest] 통과" : $"[autotest] 실패 ({_failures}개)");
            EditorApplication.Exit(_failures == 0 ? 0 : 1);
        }

        static void CheckInterface(PlayGame game, GameHud hud, RtsCameraController rts)
        {
            var field = game.Battlefield;
            var selection = game.Selection;
            var map = game.Map;

            // 미니맵 클릭: 왼쪽 위 1/4 지점 → 화면이 그 지면으로
            var ground = hud.MinimapClick(new float2(0.25f, 0.75f));
            Check(math.distance(rts.Destination, ground) < 0.5f && ground.x < 0 && ground.y > 0,
                $"미니맵 클릭으로 화면 이동 (지면 {ground}, 카메라 목적지 {rts.Destination})");
            rts.CenterOn(game.Session.StartOf(game.PlayerTeam));

            // 오른쪽 클릭 두 번 = 화면 회전 정방향으로. 느린 두 번·먼 두 번은 되돌리지 않는다
            rts.SetYaw(130f);
            bool reset1 = rts.RightClick(new Vector2(400, 300), 50f);
            bool resetSlow = rts.RightClick(new Vector2(400, 300), 51f);
            bool resetFar = rts.RightClick(new Vector2(600, 300), 51.1f);
            Check(!reset1 && !resetSlow && !resetFar && Mathf.Approximately(rts.Yaw, 130f), $"오른쪽 클릭 한 번·느린 두 번·먼 두 번은 회전 그대로 ({rts.Yaw})");
            bool reset2 = rts.RightClick(new Vector2(605, 302), 51.3f);
            Check(reset2 && Mathf.Approximately(rts.Yaw, RtsCameraController.DefaultYaw), $"오른쪽 클릭 두 번이면 화면 정방향 ({rts.Yaw})");

            // 행군과 뛰기: 우클릭 한 번 = 가장 느린 속도로 함께(GroupSpeed > 0), 빠르게 두 번 = 각자 속도(GroupSpeed 0), 고른 유닛이 있으면 화면은 안 되돌림
            {
                selection.SetSelection(field.UnitsOf(game.PlayerTeam).Where(e => !field.IsScoutUnit(e)));
                Check(rts.Selection == selection && selection.Selected.Count > 1, $"카메라가 선택을 앎 (우클릭 두 번 = 뛰기, {selection.Selected.Count}기)");
                rts.CenterOn(field.PositionOf(selection.Selected[0]));
                var marchAt = selection.ScreenOf(field.PositionOf(selection.Selected[0]) + new float2(10, 0)).Value;
                List<UnitOrder> Moving() => selection.Selected.Select(e => field.OrderOf(e)).Where(o => o.Kind == OrderKind.Move || o.Kind == OrderKind.AttackMove).ToList();
                bool march = selection.ClickCommand(marchAt, left: false, 200f);
                var marching = Moving();
                Check(march && marching.Any(o => o.GroupSpeed > 0f), $"우클릭 한 번 = 행군 ({marching.Count}기, 함께 가는 속도)");
                bool sprint = selection.ClickCommand(marchAt + new Vector2(8, 4), left: false, 200.2f);
                var sprinting = Moving();
                Check(sprint && sprinting.Count == marching.Count && sprinting.All(o => o.GroupSpeed == 0f), $"우클릭 두 번 = 뛰기 ({sprinting.Count}기 각자 속도)");
                selection.ClickCommand(marchAt, left: false, 200.4f);
                Check(Moving().Any(o => o.GroupSpeed > 0f), "세 번째 클릭은 새 행군 명령");
                field.Stop(selection.Selected);
            }

            // 부대 지정: Ctrl+1 지정 → 다른 선택 → 1 로 되부르기 → 곧바로 다시 1 이면 화면 이동
            var groups = game.Groups;
            selection.SetSelection(field.UnitsOf(game.PlayerTeam));   // 군대가 움직였으므로 드래그 대신 전체를 고른다
            int all = selection.Selected.Count;
            Check(groups.Assign(0) == all && groups.Group(0).Count == all, $"Ctrl+1 부대 지정 {groups.Group(0).Count}/{all}기");
            selection.ClickSelect(selection.ScreenOf(field.PositionOf(selection.Selected[0])).Value, additive: false);
            groups.Assign(1);
            Check(groups.Group(1).Count == 1, "Ctrl+2 에 1기 지정");
            rts.CenterOn(float2.zero);
            bool moved = groups.Recall(0, additive: false, now: 100f);
            Check(!moved && selection.Selected.Count == all, $"1 로 부대 선택 ({selection.Selected.Count}기, 화면은 그대로)");
            moved = groups.Recall(0, additive: false, now: 100.2f);
            var center = groups.Group(0).Aggregate(float2.zero, (s, e) => s + field.PositionOf(e)) / all;
            Check(moved && math.distance(rts.Destination, center) < 1f, $"1 을 두 번 누르면 그 부대로 화면 이동 (목적지 {rts.Destination}, 부대 중심 {center})");
            groups.Recall(1, additive: true, now: 101f);
            Check(selection.Selected.Count == all, "Shift+2 로 더하기 (겹치는 유닛은 한 번만)");

            // 혼성 부대와 진형: F1 은 여러 병종이 섞이고, 진형 버튼(추행진)을 누르면 기억하고 쐐기 끝에 근접·기병이 선다
            var roster = field.SquadsOf(game.PlayerTeam);
            var f1 = roster.Squads[0];
            Check(f1.Count == UnitsPerTeam && f1.CountsByType.Count >= 4,
                $"시작 부대 F1 혼성 {f1.Count}기 ({string.Join(" ", f1.CountsByType.Select(kv => $"{kv.Key} {kv.Value}"))})");
            hud.SelectSquad(0, additive: false);
            Check(selection.Selected.Count == f1.Count, $"F1 카드로 부대 선택 {selection.Selected.Count}기");
            field.ApplyFormation(game.PlayerTeam, selection.Selected, FormationKind.Wedge);
            var wedgeSlots = selection.Selected.Select(e => (e, field.EntityManager.GetComponentData<UnitOrder>(e).Slot)).ToList();
            var fwd = field.EntityManager.GetComponentData<Facing>(selection.Selected[0]).Value;
            var tip = wedgeSlots.OrderByDescending(x => math.dot(x.Slot, fwd)).First().e;
            Check(f1.Formation == FormationKind.Wedge && !field.TypeOf(tip).Stats.IsRanged,
                $"F1 추행진: 진형 기억 {Formation.Name(f1.Formation)}, 쐐기 끝 {field.TypeOf(tip).Key}");

            // 전군 선택 (Ctrl+A): 보급 수레를 뺀 내 병력 전부
            selection.ClearSelection();
            var myUnits = field.Units().Where(u => u.Team == game.PlayerTeam).ToList();
            var cartSet = new HashSet<Entity>(myUnits.Where(u => u.Core.TypeId == SupplyCartRules.TypeId).Select(u => u.Entity));
            int army = myUnits.Count - cartSet.Count;
            Check(selection.SelectArmy() == army && army > 0 && !selection.Selected.Any(cartSet.Contains),
                $"Ctrl+A 전군 선택 {selection.Selected.Count}/{army}기 (수레 {cartSet.Count}대 뺌)");

            // 스킬 키: 정찰병이 섞인 선택의 Q 칸은 순찰 → 자리 찍기 → 정찰병만 순찰
            var slots = hud.SkillSlots;
            Check(slots.Length == UnitSkills.SlotCount && slots[0].Kind == SkillKind.Patrol && slots.Skip(1).All(s => s.Kind == SkillKind.None),
                $"스킬 칸 Q·W·E·R = {string.Join(", ", slots.Select(s => s.Kind == SkillKind.None ? "-" : s.Name))}");
            hud.PressSkill(0);
            Check(hud.PendingSkill == SkillKind.Patrol, "Q 를 누르면 순찰 자리 고르기");
            var start = game.Session.StartOf(game.PlayerTeam);
            hud.ApplyPendingAt(start + math.normalize(-start) * 20f);
            var scouts = selection.Selected.Where(e => field.TypeOf(e).Stats.IsScout).ToList();
            var others = selection.Selected.Where(e => !field.TypeOf(e).Stats.IsScout).ToList();
            Check(CommandMarkers.Current != null && CommandMarkers.Current.LastKind == CommandMarkKind.Patrol, "순찰 표시: 노랑 고리");
            Check(scouts.Count > 0 && scouts.All(field.IsPatrolling) && !others.Any(field.IsPatrolling),
                $"순찰은 정찰병만 ({scouts.Count(field.IsPatrolling)}/{scouts.Count}기 순찰, 다른 병종 {others.Count(field.IsPatrolling)}기)");
            Check(hud.PendingSkill == SkillKind.None, "자리를 찍으면 자리 고르기가 끝남");

            // 순찰 자동 사용 토글 (버튼 오른쪽 클릭과 같은 메서드)
            bool on = hud.ToggleSkillAuto(0);
            Check(on && field.IsSkillAuto(selection.Selected, SkillKind.Patrol) && scouts.All(e => field.StrategyOf(e).AutoExplore), "순찰 자동 사용 켬 = 정찰병 자동 정찰");
            bool off = hud.ToggleSkillAuto(0);
            Check(!off && !field.IsSkillAuto(selection.Selected, SkillKind.Patrol), "순찰 자동 사용 끔");

            // 자원 표시
            var text = hud.ResourceText;
            var economy = field.EconomyOf(game.PlayerTeam);
            Check(economy != null && text.Contains($"식량 {economy.Food:0}") && text.Contains($"나무 {economy.Wood:0}") && text.Contains($"돌 {economy.Stone:0}"),
                $"오른쪽 위 자원 표시: {text}");

            // 버튼 설명 상자: 버튼 글자는 이름·단축키만, 이름·자원 소모량은 마우스를 올린 설명 상자에 (사용자 요청 2026-12-17)
            {
                selection.ClearSelection();   // 아무것도 고르지 않으면 건설 판 (일꾼 없음, 13-18)
                var tips = hud.PanelTips;
                var barracks = BuildingCatalog.Of(BuildingKind.Barracks);
                var bt = tips.FirstOrDefault(t => t.Tip?.Title == barracks.Name).Tip;
                Check(tips.Count > 0 && tips.All(t => t.Tip != null && !t.Label.Contains(barracks.Cost.Short()) || t.Tip?.Title != barracks.Name)
                      && bt != null && bt.Cost is { } bc && bc.Food == barracks.Cost.Food && bc.Wood == barracks.Cost.Wood && bt.Key == "B",
                    $"명령 버튼 설명 상자: {tips.Count}개, 병영 = {bt}");
                Check(tips.All(t => t.Tip != null), "명령 버튼마다 설명 상자가 있음");
                Check(new[] { BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Quarry, BuildingKind.Lodge, BuildingKind.Stable }.All(k => tips.Any(t => t.Tip?.Title == BuildingCatalog.Of(k).Name)),
                    "건설 판에 밭·벌목장·채석장·일꾼 숙소·기마병영");

                // 병영·기마병영: 둘을 합쳐 일꾼 말고 모든 병종을 뽑을 수 있고, 단추가 모두 판 안에 있고, 단축키가 겹치지 않음
                var buildingField = typeof(GameHud).GetField("_building", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var panelCount = typeof(GameHud).GetField("_panelCount", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var labels = new System.Collections.Generic.List<string>();
                foreach (var (kind, x) in new[] { (BuildingKind.Barracks, -24f), (BuildingKind.Stable, 24f) })
                {
                    buildingField.SetValue(hud, field.SpawnBuilding(kind, game.PlayerTeam, game.Session.StartOf(game.PlayerTeam) + new Unity.Mathematics.float2(x, 18f)));
                    var unitTips = hud.PanelTips;
                    labels.AddRange(unitTips.Select(t => t.Label));
                    var keys = unitTips.Select(t => t.Tip.Key).Where(k => !string.IsNullOrEmpty(k)).ToList();
                    Check(keys.Distinct().Count() == keys.Count, $"{BuildingCatalog.Of(kind).Name} 단축키가 겹치지 않음: {string.Join(" ", keys)}");
                    panelCount.SetValue(hud, unitTips.Count);
                    Check(Enumerable.Range(0, unitTips.Count).All(i => hud.PanelRect.Contains(hud.PanelCell(i).min) && hud.PanelRect.Contains(hud.PanelCell(i).max)), $"{BuildingCatalog.Of(kind).Name} 단추 {unitTips.Count}개가 모두 명령판 안에 있음");
                }
                var missing = UnitCatalog.All.Where(u => u.Id != UnitCatalog.Worker.Id && !labels.Any(l => l.StartsWith(u.Name + "\n"))).Select(u => u.Name).ToList();
                Check(missing.Count == 0, $"병영·기마병영에서 모든 병종을 뽑음 (빠진 것: {string.Join(", ", missing)})");
                buildingField.SetValue(hud, Unity.Entities.Entity.Null);
            }

            // 전장 부대 깃발 (graphics-plan 7단계 18번): 부대마다 깃발 하나, 깃발을 누르면 그 부대를 고름
            {
                if (GameHud.Instance != hud) hud.SendMessage("Awake");   // batchmode 에서는 Awake 가 돌지 않는다
                var banners = new GameObject("시험 부대 깃발").AddComponent<SquadBanners>();
                banners.transform.SetParent(game.transform);
                banners.Init(game, null);
                var squads = field.SquadsOf(game.PlayerTeam);
                int alive = squads.Squads.Count(q => q.Units.Any(field.IsAlive));
                banners.Refresh();
                Check(banners.Banners.Count(b => b.Mine && !b.Scout) == alive, $"우리 부대 깃발 {banners.Banners.Count(b => b.Mine && !b.Scout)}개 = 병사가 있는 부대 {alive}개");
                int pickIndex = banners.Banners.Where(b => b.Mine && !b.Scout).Select(b => b.Index).DefaultIfEmpty(-1).Last();
                if (pickIndex >= 0)
                {
                    rts.CenterOn(banners.Banners.First(b => b.Mine && !b.Scout && b.Index == pickIndex).Target);
                    banners.Refresh();
                    banners.Follow(10f);
                    banners.Layout();
                    var flag = banners.Banners.First(b => b.Mine && !b.Scout && b.Index == pickIndex);
                    selection.ClearSelection();
                    var c = flag.Screen.center;
                    bool took = SquadBanners.TryClick(new Vector2(c.x, rts.GetComponent<Camera>().pixelHeight - c.y), additive: false);
                    Check(took && flag.OnScreen && selection.Selected.Count > 0 && selection.Selected.All(u => squads.SquadOf(u) == pickIndex),
                        $"F{pickIndex + 1} 깃발 클릭 → F{pickIndex + 1} 부대 {selection.Selected.Count}기 고름 (눌림 {took}, 화면 안 {flag.OnScreen}, 자리 {flag.Screen})");
                }
                Object.DestroyImmediate(banners.gameObject);
            }

            // 진형 덩어리 테두리 (graphics-plan 7단계 19번): 고른 부대마다 덩어리 하나, 안 고르면 없음
            {
                var outline = new GameObject("시험 진형 테두리").AddComponent<FormationOutline>();
                outline.transform.SetParent(game.transform);
                outline.Init(game, null);
                var squads = field.SquadsOf(game.PlayerTeam);
                var full = squads.Squads.Where(q => q.Units.Count(field.IsAlive) >= 3).ToList();
                selection.ClearSelection();
                outline.Refresh();
                Check(outline.Blobs == 0 && outline.Segments == 0, "고른 부대가 없으면 테두리 없음");
                if (full.Count > 0)
                {
                    selection.SetSelection(full[0].Units.Where(field.IsAlive).ToList());
                    outline.Refresh();
                    Check(outline.Blobs == 1 && outline.Segments >= 8, $"부대 하나 고름 → 테두리 덩어리 {outline.Blobs}개, 선 조각 {outline.Segments}개");
                }
                Object.DestroyImmediate(outline.gameObject);
            }

            // 부서진 건물 잔해: 체력 0 건물 → 다음 틱 잔해 하나 + 무너짐 먼지·연기 효과 하나 → 30초 뒤 잔해 사라짐
            {
                var collapseFx = FxEffects.Current;
                int CollapseCount() => collapseFx == null ? -1 : FxEffects.SoftMode ? collapseFx.Active : collapseFx.CountOf(FxKind.Collapse);   // 부드러운 입자는 종류를 모르니 알 수로
                int collapse0 = CollapseCount();
                var rubble = new GameObject("시험 건물 잔해").AddComponent<BuildingRubble>();
                rubble.transform.SetParent(game.transform);
                rubble.Init(game);
                var at = game.Session.StartOf(game.PlayerTeam) + new float2(0f, -30f);
                var doomed = field.SpawnBuilding(BuildingKind.Storehouse, game.PlayerTeam, at);
                field.EntityManager.SetComponentData(doomed, new Health { Value = 0f });
                field.Tick();
                Check(rubble.Count == 1, $"부서진 건물 1채 → 잔해 {rubble.Count}개");
                int collapse1 = CollapseCount();
                Check(collapseFx != null && (FxEffects.SoftMode ? collapse1 >= collapse0 + SoftParticleRules.CountOf(FxKind.Collapse) : collapse1 == collapse0 + 1), $"부서진 우리 건물 1채 → 무너짐 먼지·연기 {collapse1 - collapse0}개");
                rubble.Advance(BuildingRubble.Lifetime + 0.1f);
                Check(rubble.Count == 0, $"{BuildingRubble.Lifetime}초 뒤 잔해 사라짐 (남은 {rubble.Count}개)");
                Object.DestroyImmediate(rubble.gameObject);
            }

            // ESC 옵션창 (사용자 요청 2026-12-20): 열고 닫기, 일시정지 → 시간 멈춤 → 계속, 그림자 끄기 → 전역 _PJ1ShadowsOff = 1, 품질 바꾸기 (끝나면 원래 설정으로)
            {
                bool wasOpen = OptionsMenu.IsOpen;
                OptionsMenu.Toggle();
                Check(OptionsMenu.IsOpen != wasOpen, $"옵션창 열기/닫기 (열림 {OptionsMenu.IsOpen})");
                {
                    var menuHud = Object.FindFirstObjectByType<GameHud>();   // ESC: 떠 있는 것부터 한 겹씩, 아무것도 없을 때만 메뉴
                    if (OptionsMenu.IsOpen) OptionsMenu.Toggle();
                    if (menuHud != null)
                    {
                        menuHud.TogglePresets();
                        menuHud.Escape();
                        Check(!menuHud.PresetsOpen && !OptionsMenu.IsOpen, "ESC → 프리셋 창만 닫힘");
                        menuHud.Escape();
                        Check(OptionsMenu.IsOpen, "ESC → 메뉴 열림");
                        menuHud.Escape();
                        Check(!OptionsMenu.IsOpen, "ESC → 메뉴 닫힘");
                        HelpOverlay.Open();
                        menuHud.Escape();
                        Check(!HelpOverlay.IsOpen && OptionsMenu.IsOpen, "도움말에서 ESC → 메뉴로");
                    }
                }
                OptionsMenu.SetPaused(true);
                Check(Time.timeScale == 0f && OptionsMenu.Paused, $"일시정지 → 시간 멈춤 (timeScale {Time.timeScale})");
                OptionsMenu.SetPaused(false);
                Check(Time.timeScale == 1f && !OptionsMenu.Paused, $"계속 → 시간 흐름 (timeScale {Time.timeScale})");
                // 게임 속도 (13-20): ×2 면 같은 실제 시간에 틱이 두 배, 다시 ×1 로
                {
                    var speed = game.Speed;
                    Check(speed.Allowed && speed.Factor == 1f, $"게임 속도 기본 ×1 (바꿀 수 있음 {speed.Allowed})");
                    speed.Faster(); speed.Faster();
                    int t0 = game.Battlefield.TickNumber;
                    for (int i = 0; i < 30; i++) game.Session.Advance(speed.GameDt(1f / 60f));
                    int fastTicks = game.Battlefield.TickNumber - t0;
                    Check(speed.Factor == 2f && fastTicks >= 58 && fastTicks <= 62, $"속도 ×2 → 실제 0.5초에 {fastTicks}틱 (60 기대)");
                    speed.Slower(); speed.Slower();
                    Check(speed.Factor == 1f, $"속도 되돌림 ×{speed.Factor}");
                }
                bool shadows0 = GraphicsOptions.Shadows; int quality0 = GraphicsOptions.Quality;
                GraphicsOptions.SetShadows(false);
                Check(Shader.GetGlobalFloat("_PJ1ShadowsOff") == 1f, "그림자 끄기 → 전역 _PJ1ShadowsOff = 1");
                GraphicsOptions.SetShadows(true);
                Check(Shader.GetGlobalFloat("_PJ1ShadowsOff") == 0f, "그림자 켜기 → 전역 _PJ1ShadowsOff = 0");
                GraphicsOptions.SetQuality(0);
                Check(GraphicsOptions.Quality == 0, $"그래픽 품질 낮음 ({GraphicsOptions.QualityNames[GraphicsOptions.Quality]})");
                bool sil0 = GraphicsOptions.Silhouettes;
                var silMat = UnitRenderer.CreateSilhouetteMaterial();
                Check(silMat.shader != null && silMat.shader.isSupported && silMat.renderQueue == UnitRenderer.SilhouetteQueue, $"가려진 유닛 실루엣 셰이더 (지원 {silMat.shader != null && silMat.shader.isSupported}, 대기열 {silMat.renderQueue})");
                Object.DestroyImmediate(silMat);   // 에디터 모드라 Destroy 는 경고가 난다
                GraphicsOptions.SetSilhouettes(false);
                Check(!GraphicsOptions.Silhouettes, "가려진 유닛 실루엣 끄기");
                GraphicsOptions.SetSilhouettes(sil0);
                GraphicsOptions.SetQuality(quality0);
                GraphicsOptions.SetShadows(shadows0);
                if (OptionsMenu.IsOpen != wasOpen) OptionsMenu.Toggle();
            }

            // 소리 (설계 13-7): 소리 자리 22개, 합성 끝, 명령 → 효과음 1번, 크기 0 이면 안 남, 크기 저장 (끝나면 원래 크기로)
            {
                float master0 = SoundOptions.Master, effects0 = SoundOptions.Effects, music0 = SoundOptions.Music;
                var sound = new GameObject("시험 소리").AddComponent<GameSound>();
                sound.transform.SetParent(game.transform);
                sound.Init(game);
                Check(sound.SourceCount == 22, $"소리 자리 {sound.SourceCount}개 (효과음 16·소음 4·음악 2)");
                sound.FinishLoading();
                Check(sound.Ready && sound.MusicReady, "효과음·소음·음악 합성");
                SoundOptions.Set(0.8f, 0.8f, 0.5f);
                CommandMarkers.Notify(float2.zero, CommandMarkKind.Move, System.Array.Empty<Entity>());
                Check(sound.Played == 1, $"이동 명령 → 효과음 {sound.Played}번");
                SoundOptions.Set(0f, 0.8f, 0.5f);
                Check(SoundOptions.Master == 0f, "전체 소리 크기 0 저장");
                GameSound.Play(SoundKind.Built);
                Check(sound.Played == 1, "전체 크기 0 → 효과음 안 남");
                SoundOptions.Set(master0, effects0, music0);
                Object.DestroyImmediate(sound.gameObject);
                Check(GameSound.Current == null, "소리 정리");
            }

            // 강 건너기 (설계 13-12): 물줄기 칸에 다리 → 100% 속도·미니맵 여울 색, 부수면 물줄기로 (강 없는 맵이면 건너뜀)
            {
                var rivers = field.Terrain;
                var cells = Enumerable.Range(0, rivers.Width * rivers.Height).Select(i => new int2(i % rivers.Width, i / rivers.Width)).ToList();
                int stream = cells.Count(c => rivers.WaterAt(c.x, c.y) == WaterKind.Stream), fords = cells.Count(c => rivers.WaterAt(c.x, c.y) == WaterKind.Ford);
                Debug.Log($"[PlayAutoTest] 물줄기 {stream}칸, 여울 {fords}칸");
                if (stream > 0)
                {
                    var c = cells.First(q => rivers.WaterAt(q.x, q.y) == WaterKind.Stream);
                    var bridge = field.SpawnBuilding(BuildingKind.Bridge, game.PlayerTeam, rivers.CenterOf(c.x, c.y));
                    Check(rivers.InfoAt(c.x, c.y).InfantrySpeed == 1f, "다리 위 속도 100%");
                    field.EntityManager.SetComponentData(bridge, new Health { Value = 0f });
                    field.Tick();
                    Check(rivers.WaterAt(c.x, c.y) == WaterKind.Stream, "부서진 다리 → 물줄기");
                }
                Check(HudIcons.Building(BuildingKind.Bridge) != null, "다리 아이콘");
            }

            // 굶주림 단계·후방 피격 표시 (기획 할당 ②④): 부대 단계가 깃발 점·카드에 들어가고, 뒤에서 맞은 부대원 → 불꽃·카드 주황 → 시간이 지나면 사라짐
            {
                var squads = field.SquadsOf(game.PlayerTeam);
                int si = squads.Squads.Select((q, k) => (q, k)).Where(t => t.q.Units.Count(field.IsAlive) >= 3).Select(t => t.k).DefaultIfEmpty(-1).First();
                if (si >= 0)
                {
                    var squad = squads.Squads[si];
                    typeof(Squad).GetProperty("Starving").SetValue(squad, true);
                    typeof(Squad).GetProperty("StarvationStage").SetValue(squad, (byte)2);
                    var banners = new GameObject("시험 굶주림 깃발").AddComponent<SquadBanners>();
                    banners.transform.SetParent(game.transform);
                    banners.Init(game, null);
                    banners.Refresh();
                    var flag = banners.Banners.FirstOrDefault(b => b.Mine && !b.Scout && b.Index == si);
                    Check(flag.Starving && flag.Starvation == 2, $"F{si + 1} 심한 굶주림 → 깃발 단계 {flag.Starvation}");
                    Check(new SquadCard { Starvation = 2 }.Stage == 2 && new SquadCard { Starving = true }.Stage == 1, "카드 굶주림 단계 (단계 2 → 2, 단계 없이 굶주림 → 1)");
                    Object.DestroyImmediate(banners.gameObject);
                    typeof(Squad).GetProperty("Starving").SetValue(squad, false);
                    typeof(Squad).GetProperty("StarvationStage").SetValue(squad, (byte)0);

                    var rearMarks = new GameObject("시험 후방 피격").AddComponent<RearHitMarks>();
                    rearMarks.transform.SetParent(game.transform);
                    rearMarks.Init(game);
                    rearMarks.Note(squad.Units.First(field.IsAlive));
                    rearMarks.Draw();
                    Check(rearMarks.Drawn == 1 && rearMarks.SquadFlash(si) > 0.99f, $"뒤에서 맞은 F{si + 1} 부대원 → 불꽃 {rearMarks.Drawn}개, 카드 주황 {rearMarks.SquadFlash(si):F2}");
                    rearMarks.Advance(RearHitMarks.CardSeconds + 0.01f);
                    rearMarks.Draw();
                    Check(rearMarks.Drawn == 0 && rearMarks.Active == 0 && rearMarks.SquadFlash(si) == 0f, "0.5초 뒤 불꽃·카드 주황 사라짐");
                    Object.DestroyImmediate(rearMarks.gameObject);
                }
            }

            // 인컴·동시 건설 (13-18): 시작 숙소 1개 = 한 곳, 다음 자리는 차례를 기다린다
            {
                byte me = game.PlayerTeam;
                Check(field.CountBuildings(me, BuildingKind.Lodge, completeOnly: true) == EconomySetup.StartLodges && field.BuildSlotsOf(me) == 1,
                    $"시작 일꾼 숙소 {EconomySetup.StartLodges}개, 동시 건설 {field.BuildSlotsOf(me)}곳");
                var at = field.PositionOf(field.BuildingsOf(me)[0]);
                var sites = new List<Entity>();
                for (int i = 0; i < 2; i++) sites.Add(field.SpawnBuilding(BuildingKind.Farm, me, field.Terrain.NearestPassable(at + new float2(-30f + i * 60f, 30f)), complete: false));
                Check(field.IsBeingBuilt(sites[0]) && !field.IsBeingBuilt(sites[1]), "먼저 정한 건물만 짓고 다음은 차례를 기다림");
                foreach (var s in sites) field.EntityManager.DestroyEntity(s);
                Check(hud.ResourceText.Contains("/초"), $"자원 옆 초당 인컴: {hud.ResourceText}");
            }

            // 보급 경로 (13-18): 부대를 고르고 지날 자리를 찍으면 그 부대의 경유지가 되고, 자동으로 되돌릴 수 있다
            if (roster.Squads.FirstOrDefault(q => q.Units.Any(field.IsAlive)) is { } supplied)
            {
                selection.SetSelection(supplied.Units.Where(field.IsAlive));
                hud.BeginSupplyRoute();
                hud.ApplyPendingAt(float2.zero);
                Check(supplied.SupplyWaypoints.Count == 1, $"F{supplied.Index + 1} 보급 경로 경유지 {supplied.SupplyWaypoints.Count}곳");
                hud.ClearSupplyRoute();
                Check(supplied.SupplyWaypoints.Count == 0, "자동 경로로 되돌림");
            }
            else Log("  (부대가 없어 보급 경로 확인은 건너뜀)");

            // 평야 성채: 본진 근처 탐색한 들판에 자리가 있다 (자원이 모자라도 자리 판정은 통과)
            var home = field.BuildingsOf(game.PlayerTeam).FirstOrDefault(e => field.BuildingOf(e).Kind == BuildingKind.CommandCenter);
            if (home != Entity.Null)
            {
                var hp = field.PositionOf(home);
                PlaceResult best = PlaceResult.BadTerrain;
                float2 site = hp;
                for (int r = 20; r <= 40 && !SiteOk(best); r += 4)
                    for (int a = 0; a < 16 && !SiteOk(best); a++)
                    {
                        site = hp + r * new float2(math.cos(a * math.PI / 8f), math.sin(a * math.PI / 8f));
                        best = field.CanPlace(game.PlayerTeam, BuildingKind.PlainFort, site);
                    }
                Check(SiteOk(best), $"본진 근처 평야 성채 자리 {site} ({best})");
            }
            else Log("  (사령부가 없어 평야 성채 자리 확인은 건너뜀)");

            // 정찰대 편성: 시작 정찰대 2팀 (보병 3·기병 3), ` 로 특수 칸 → 1·2 로 팀 고르기, 사령부 "정찰 훈련" 연구
            var scoutRoster = field.ScoutsOf(game.PlayerTeam);
            var scoutTeams = scoutRoster.Teams.ToList();
            Check(scoutTeams.Count == 2 && scoutTeams[0].Count == PlaySession.StartScoutsPerTeam && !scoutTeams[0].Mounted
                  && scoutTeams[1].Count == PlaySession.StartScoutsPerTeam && scoutTeams[1].Mounted && scoutRoster.Cap == ScoutRules.CapFor(0),
                $"시작 정찰대 {string.Join(", ", scoutTeams.Select(t => $"{t.Name} {(t.Mounted ? "기병" : "보병")} {t.Count}명"))}, 팀당 {scoutRoster.Cap}명");
            hud.PickScoutSlot();
            Check(hud.ScoutPicking && selection.Selected.Count == scoutTeams.Sum(t => t.Count), $"` 로 특수 칸: 특수 병종 전부 {selection.Selected.Count}기 선택");
            Check(hud.DigitKeysTaken, "정찰 칸을 고른 동안 숫자는 정찰대 고르기 (부대 지정이 쓰지 않음)");
            Check(hud.SelectScoutTeam(1, additive: false) && selection.Selected.All(e => scoutRoster.TeamOf(e)?.Index == 1) && selection.Selected.Count == scoutTeams[1].Count,
                $"2 로 1-2부대 선택 ({selection.Selected.Count}기)");
            if (home != Entity.Null)
            {
                var purse = field.EconomyOf(game.PlayerTeam);   // 시작 군대의 보급 수레가 식량을 쓰므로 연구 값을 채워 둔다
                typeof(TeamEconomy).GetProperty("Food").SetValue(purse, math.max(purse.Food, ScoutRules.TrainingCost(1).Food + 50f));
                var research = field.ResearchScoutTraining(home);
                Check(research == TrainResult.Ok && field.ScoutTrainingPending(game.PlayerTeam) && field.ResearchScoutTraining(home) == TrainResult.AlreadyResearched,
                    $"사령부 정찰 훈련 1단계 연구 시작 ({research}), 두 번은 안 됨");
            }

            // 병영 묶음 생산·후방 공격·굶주림 단계 (사용자 결정 2026-12-18)
            Check(EconomyRules.BatchCount(UnitCatalog.Spearman) == 4 && EconomyRules.BatchCount(UnitCatalog.Scout) == 1
                  && EconomyRules.BatchPrice(UnitCatalog.Spearman).Food == EconomyRules.UnitPrice(UnitCatalog.Spearman).Food * 2f,
                $"병영 묶음: 창병 4기 {EconomyRules.BatchPrice(UnitCatalog.Spearman)}, 정찰병 한 기씩");
            var squadMembers = field.UnitsOf(game.PlayerTeam).Where(u => roster.SquadOf(u).HasValue).ToList();
            if (squadMembers.Count > 0)
            {
                var fs = field.StrategyOf(squadMembers[0]);
                Check(fs.HasFront && math.lengthsq(fs.Front) > 0.9f, $"부대원은 부대 앞 방향이 있음 ({fs.Front}) — 후방 공격 판정");
            }
            Check(field.UnitsOf(game.PlayerTeam).All(u => field.StrategyOf(u).StarvationStage == 0), "시작 때는 굶주림 단계 0");

            // 후퇴 (13-16): 선택한 부대가 보급원으로 물러나고, 바로 다시는 쿨타임
            if (squadMembers.Count > 0 && roster.SquadOf(squadMembers[0]) is int retreatSquad && field.SupplySourcesOf(game.PlayerTeam).Count > 0)
            {
                var members = roster.Squads[retreatSquad].Units.Where(field.IsAlive).ToList();
                selection.SetSelection(members);
                var retreatText = selection.RetreatSelected();
                Check(members.All(u => field.OrderOf(u).Kind != OrderKind.Move || field.OrderOf(u).Retreating) && field.RetreatCooldownLeft(roster.Squads[retreatSquad]) > 0f,
                    $"F{retreatSquad + 1} 후퇴 명령 ({retreatText})");
                Check(field.Retreat(game.PlayerTeam, retreatSquad) == RetreatResult.Cooldown, "바로 다시 후퇴하면 쿨타임");
            }
            else Log("  (부대나 보급원이 없어 후퇴 확인은 건너뜀)");
            Check(game.Session.Ais.All(a => a.Difficulty == AiDifficulty.Normal), "난이도를 고르지 않으면 AI 는 보통");
        }

        static bool SiteOk(PlaceResult r)
            => r == PlaceResult.Ok || r == PlaceResult.NotEnoughFood || r == PlaceResult.NotEnoughWood || r == PlaceResult.NotEnoughStone;

        static void Check(bool ok, string what)
        {
            if (!ok) _failures++;
            Log($"  {(ok ? "OK" : "실패")}: {what}");
        }

        static void Log(string text) => Debug.Log($"[PlayAutoTest] {text}");
    }
}
