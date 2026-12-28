using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 장면이 열리면 로딩 → 첫 화면 메뉴(<see cref="MainMenu"/>)를 띄우고, "시작" 을 누르면 화면 쪽을 차린다: 지형·숲 → 쿼터뷰 카메라 → 선 유닛 그리기.
    /// 장면 파일을 고치지 않도록 코드로 만든다.
    /// 게임 진행은 <see cref="PlayGame"/> (명령줄 -pj1-seed=·-pj1-teams=·-pj1-units=) 이 맡고, 화면은 그 Battlefield 를 읽기만 한다.
    /// </summary>
    public static class PresentationBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Setup()
        {
            // 측정·테스트 batchmode 에서는 그리지 않는다 (캡처 모드면 창 없이 시간만 재려고 batchmode 에서도 차린다)
            if (Application.isBatchMode && !CaptureMode.Requested && !BenchMode.Requested) return;
            var cam = Camera.main;
            if (cam == null) { Debug.LogWarning("[화면] Main Camera 가 없어 화면을 차리지 않음"); return; }
            if (BenchMode.Requested) { BenchMode.Begin(cam); return; }   // 성능 측정 (-pj1bench): 메뉴 없이 재고 스스로 끝남
            // 캡처·명령줄로 게임을 정했으면 메뉴 없이 바로 시작, 아니면 로딩 → 첫 화면 메뉴
            if ((CaptureMode.Requested && !CaptureMode.MenuRequested) || SkipMenu()) StartGame(cam, PlayGame.OptionsFromCommandLine());
            else MainMenu.Show(cam);
        }

        /// <summary>
        /// 결과 화면 "첫 화면으로" (13-19): 장면을 다시 열어 판·화면 묶음을 모두 지우고 (PlayGame.OnDestroy 가 판을 정리), HUD 와 첫 화면 메뉴를 새로 띄운다.
        /// RuntimeInitializeOnLoadMethod 는 처음 한 번만 불리므로 다시 연 장면에서는 여기서 직접 차린다.
        /// </summary>
        public static void ReturnToMenu() => LoadFromGame(null);

        private static SaveEntry _openAfter;   // 첫 화면을 거쳐 바로 열 저장

        /// <summary>게임 중 불러오기 (사용자 결정 2026-12-27): 첫 화면으로 돌아가듯 판을 지운 뒤 고른 저장을 바로 연다. slot 이 없으면 첫 화면에 머문다.</summary>
        public static void LoadFromGame(SaveEntry slot)
        {
            if (ScreenFade.Darkening) return;
            _openAfter = slot;
            ScreenFade.Out(() =>
            {
                Time.timeScale = 1f;
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += AfterReload;
                UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
            });
        }

        private static void AfterReload(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AfterReload;
            ScreenFade.In(holdFrames: 1);
            var cam = Camera.main;
            if (cam == null) { Debug.LogWarning("[화면] 첫 화면으로: Main Camera 가 없음"); return; }
            if (GameHud.Instance == null) new GameObject("PJ1 Hud").AddComponent<GameHud>();
            MainMenu.Show(cam, _openAfter);
            _openAfter = null;
        }

        /// <summary>명령줄에 게임 설정(-pj1-seed=·-pj1-teams=·-pj1-units=·-pj1-real=) 이나 -pj1-skip-menu 가 있으면 메뉴를 건너뛴다.</summary>
        private static bool SkipMenu()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-pj1-skip-menu" || a.StartsWith("-pj1-seed=") || a.StartsWith("-pj1-teams=") || a.StartsWith("-pj1-units=") || a.StartsWith("-pj1-real="))
                    return true;
            return false;
        }

        /// <summary>게임을 만들고 화면(지형·숲·유닛·선택)을 한 번에 붙인다. 명령줄 시작·측정이 쓴다 (메뉴는 <see cref="StartSteps"/>).</summary>
        public static PlayGame StartGame(Camera cam, PlaySession.Options options, PlaySession loaded = null)
        {
            var steps = StartSteps(cam, options, loaded);
            while (steps.MoveNext()) { }
            Begin(PlayGame.Current);
            return PlayGame.Current;
        }

        /// <summary>
        /// <see cref="StartGame"/> 과 같은 일을 나누어 한다: 한 걸음 끝날 때마다 진행 정도(0~1)와 다음에 할 일을 내놓아 로딩 화면이 그 사이에 그려진다.
        /// spread 면 작업 스레드가 도는 동안에도 멈추지 않고 진행을 내놓는다 (한 번에 만들 때는 끈다).
        /// 끝날 때까지 게임·선택·카메라 조작은 멈춰 있으니, 다 되면 <see cref="Begin"/> 을 부른다.
        /// </summary>
        public static System.Collections.Generic.IEnumerator<(float Progress, string Text)> StartSteps(Camera cam, PlaySession.Options options, PlaySession loaded = null, bool spread = false)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float sinceStart = Time.realtimeSinceStartup;
            var game = PlayGame.Create(options, cam, loaded);
            SetRunning(game, false);
            long tGame = sw.ElapsedMilliseconds;
            yield return (0.4f, Lang.T("땅 높이 재기"));
            UnitRenderer.SetTeamColors(game.Session.ColorIndices);
            var skins = SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, game.PlayerTeam, (uint)game.Session.Seed);
            var made = new Attached();
            var parts = AttachSteps(cam, game.Battlefield, game.PlayerTeam, made, skins, spread);
            while (parts.MoveNext())
            {
                SetRunning(game, false);   // 방금 붙은 카메라 조작도 멈춘다
                yield return parts.Current;
            }
            made.Units.Game = game;
            var terrain = Object.FindAnyObjectByType<TerrainRenderer>();
            game.HeightAt = terrain.HeightAt;   // 선택 판정이 실제 지면 높이로 투영하게
            var selection = new GameObject("Selection").AddComponent<SelectionRenderer>();
            selection.Init(game, terrain);
            new GameObject("Strategic Overlay").AddComponent<StrategicOverlay>().Init(game, terrain);   // 요충지·적 목격·성문·은신·굶주림 (graphics-plan 2단계)
            new GameObject("Command Markers").AddComponent<CommandMarkers>().Init(game, terrain);   // 명령 고리·도착 자리 점 (graphics-plan 6단계)
            new GameObject("Squad Banners").AddComponent<SquadBanners>().Init(game, terrain);   // 전장 부대 깃발 (graphics-plan 7단계 18번)
            new GameObject("Fx Effects").AddComponent<FxEffects>().Init(game);   // 칼·창·흙먼지·부스러기·먼지 효과 (pixelfx 그림 묶음)
            new GameObject("Rear Hit Marks").AddComponent<RearHitMarks>().Init(game);   // 후방 피격 주황 불꽃 (기획 할당 ④)
            new GameObject("Formation Outline").AddComponent<FormationOutline>().Init(game, terrain);   // 고른 부대 진형 덩어리 테두리 (graphics-plan 7단계 19번)
            new GameObject("Game Sound").AddComponent<GameSound>().Init(game);   // 전투 소음·효과음·음악 (설계 13-7)
            new GameObject("Achievement Toast").AddComponent<AchievementToast>().Init(AchievementStore.Record);   // 도전과제 달성 알림
            CaptureMode.StartIfRequested(cam.GetComponent<RtsCameraController>());
            Debug.Log($"[시작] 실행 후 {sinceStart:F2}초에 차리기 시작: 게임 만들기 {tGame}ms, 화면 차리기 {sw.ElapsedMilliseconds - tGame}ms");
        }

        /// <summary>다 차린 판을 움직이기 시작한다. 이때부터 HUD 도 붙는다.</summary>
        public static void Begin(PlayGame game) => SetRunning(game, true);

        private static void SetRunning(PlayGame game, bool on)
        {
            game.enabled = game.Selection.enabled = game.Groups.enabled = on;
            var rts = game.Selection.Camera != null ? game.Selection.Camera.GetComponent<RtsCameraController>() : null;
            if (rts != null) rts.enabled = on;
        }

        /// <summary><see cref="AttachSteps"/> 가 만든 것.</summary>
        internal sealed class Attached { public GameObject Root; public UnitRenderer Units; }

        /// <summary>전장 하나를 그리는 화면 묶음을 만든다 (지형·숲·카메라·유닛).</summary>
        public static GameObject Attach(Camera cam, Battlefield field, int viewerTeam, out UnitRenderer units, UnitSkin[][] skins = null)
        {
            var made = new Attached();
            var steps = AttachSteps(cam, field, viewerTeam, made, skins, spread: false);
            while (steps.MoveNext()) { }
            units = made.Units;
            return made.Root;
        }

        internal static System.Collections.Generic.IEnumerator<(float Progress, string Text)> AttachSteps(Camera cam, Battlefield field, int viewerTeam, Attached made, UnitSkin[][] skins, bool spread)
        {
            var root = made.Root = new GameObject("PJ1 Presentation");
            var terrain = new GameObject("Terrain").AddComponent<TerrainRenderer>();
            terrain.transform.SetParent(root.transform, false);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var land = terrain.BuildSteps(field.Terrain, spread);
            while (land.MoveNext()) yield return (0.4f + 0.4f * land.Current.Progress, land.Current.Text);
            long tTerrain = sw.ElapsedMilliseconds;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.05f);
            PostFx.Apply(cam);   // 톤매핑·색 보정·비네트 (그래픽 2단계)
            GraphicsOptions.Apply();   // 저장된 품질·그림자 설정 (ESC 옵션창)
            var rts = cam.GetComponent<RtsCameraController>();
            if (rts == null) rts = cam.gameObject.AddComponent<RtsCameraController>();
            rts.Init(new float2(terrain.Map.HalfWidth, terrain.Map.HalfHeight), terrain.HeightAt, StartOf(field, viewerTeam));

            yield return (0.8f, Lang.T("숲 심기"));
            var forest = new GameObject("Forest").AddComponent<ForestRenderer>();
            forest.transform.SetParent(root.transform, false);
            forest.Build(terrain, cam);
            yield return (0.88f, Lang.T("바위와 풀 놓기"));
            var props = new GameObject("Props").AddComponent<PropRenderer>();   // 지형 소품 (R8): 바위·덤불·풀·꽃 무리
            props.transform.SetParent(root.transform, false);
            props.Buildings = () => PropRenderer.BuildingsOf(field);   // 건물이 서면 그 자리 소품을 지운다
            props.Build(terrain, cam);
            Debug.Log($"[시작] 지형 {tTerrain}ms, 숲 {sw.ElapsedMilliseconds - tTerrain}ms");

            yield return (0.94f, Lang.T("병력 배치"));
            var units = made.Units = new GameObject("Units").AddComponent<UnitRenderer>();
            units.transform.SetParent(root.transform, false);
            units.ViewerTeam = viewerTeam;   // 스킨(내 팀 = 저장값)을 고르려면 Init 전에
            units.Skins = skins;
            units.Props = props;   // 바위·건물 자리 (가려진 유닛 실루엣 고르기)
            units.Init(terrain, rts);
            units.Source = field;

            var shots = new GameObject("Projectiles").AddComponent<ProjectileRenderer>();
            shots.transform.SetParent(root.transform, false);
            shots.Init(terrain, rts);
            shots.Units = units;
            shots.Source = field;
        }

        /// <summary>카메라 시작 위치: 플레이 중이면 보는 팀 시작 지점, 아니면 맵 가운데.</summary>
        private static float2 StartOf(Battlefield field, int team)
        {
            var game = PlayGame.Current;
            if (game != null && game.Battlefield == field && team >= 0) return game.Session.StartOf((byte)team);
            return float2.zero;
        }
    }
}
