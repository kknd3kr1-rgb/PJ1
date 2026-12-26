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
        public static void ReturnToMenu()
        {
            Time.timeScale = 1f;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += AfterReload;
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        private static void AfterReload(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AfterReload;
            var cam = Camera.main;
            if (cam == null) { Debug.LogWarning("[화면] 첫 화면으로: Main Camera 가 없음"); return; }
            if (GameHud.Instance == null) new GameObject("PJ1 Hud").AddComponent<GameHud>();
            MainMenu.Show(cam);
        }

        /// <summary>명령줄에 게임 설정(-pj1-seed=·-pj1-teams=·-pj1-units=·-pj1-real=) 이나 -pj1-skip-menu 가 있으면 메뉴를 건너뛴다.</summary>
        private static bool SkipMenu()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-pj1-skip-menu" || a.StartsWith("-pj1-seed=") || a.StartsWith("-pj1-teams=") || a.StartsWith("-pj1-units=") || a.StartsWith("-pj1-real="))
                    return true;
            return false;
        }

        /// <summary>게임을 만들고 화면(지형·숲·유닛·선택)을 붙인다. 메뉴의 "시작" 과 명령줄 시작이 함께 쓴다.</summary>
        public static PlayGame StartGame(Camera cam, PlaySession.Options options, PlaySession loaded = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float sinceStart = Time.realtimeSinceStartup;
            var game = PlayGame.Create(options, cam, loaded);
            long tGame = sw.ElapsedMilliseconds;
            UnitRenderer.SetTeamColors(game.Session.ColorIndices);
            var skins = SkinSettings.ForTeams(UnitRenderer.TeamColors.Length, game.PlayerTeam, (uint)game.Session.Seed);
            Attach(cam, game.Battlefield, game.PlayerTeam, out var units, skins);
            units.Game = game;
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
            return game;
        }

        /// <summary>전장 하나를 그리는 화면 묶음을 만든다 (지형·숲·카메라·유닛).</summary>
        public static GameObject Attach(Camera cam, Battlefield field, int viewerTeam, out UnitRenderer units, UnitSkin[][] skins = null)
        {
            var root = new GameObject("PJ1 Presentation");
            var terrain = new GameObject("Terrain").AddComponent<TerrainRenderer>();
            terrain.transform.SetParent(root.transform, false);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            terrain.Build(field.Terrain);
            long tTerrain = sw.ElapsedMilliseconds;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.05f);
            PostFx.Apply(cam);   // 톤매핑·색 보정·비네트 (그래픽 2단계)
            GraphicsOptions.Apply();   // 저장된 품질·그림자 설정 (ESC 옵션창)
            var rts = cam.GetComponent<RtsCameraController>();
            if (rts == null) rts = cam.gameObject.AddComponent<RtsCameraController>();
            rts.Init(new float2(terrain.Map.HalfWidth, terrain.Map.HalfHeight), terrain.HeightAt, StartOf(field, viewerTeam));

            var forest = new GameObject("Forest").AddComponent<ForestRenderer>();
            forest.transform.SetParent(root.transform, false);
            forest.Build(terrain, cam);
            var props = new GameObject("Props").AddComponent<PropRenderer>();   // 지형 소품 (R8): 바위·덤불·풀·꽃 무리
            props.transform.SetParent(root.transform, false);
            props.Buildings = () => PropRenderer.BuildingsOf(field);   // 건물이 서면 그 자리 소품을 지운다
            props.Build(terrain, cam);
            Debug.Log($"[시작] 지형 {tTerrain}ms, 숲 {sw.ElapsedMilliseconds - tTerrain}ms");

            units = new GameObject("Units").AddComponent<UnitRenderer>();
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
            return root;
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
