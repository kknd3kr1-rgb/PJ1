using System;
using System.IO;
using System.Linq;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 화면 캡처 모드 (그래픽 확인용, 사용자가 요청할 때만 실행): 명령줄 -pj1-capture=폴더 [-pj1-capture-seconds=N] 일 때만 켜진다.
    /// 3초부터 1.5초마다 화면을 PNG 로 저장하고 fps 를 로그에 남긴다. 9초에 (첫 그리기 준비가 끝난 뒤) 내 유닛을 선택해 적 시작 지점으로 공격 이동시키고, 중간부터 확대해 그 무리를 따라간다. N초(기본 30) 뒤 종료.
    /// </summary>
    public sealed class CaptureMode : MonoBehaviour
    {
        private string _folder;
        private float _seconds = 30f, _time, _nextShot = 3f;
        private int _shot, _frames;
        private float _worstFrame;
        private bool _selected, _zoomed, _showcase, _showcaseDone;
        private RtsCameraController _camera;

        /// <summary>명령줄에 -pj1-capture= 가 있는지.</summary>
        public static bool Requested => Environment.GetCommandLineArgs().Any(a => a.StartsWith("-pj1-capture=", StringComparison.Ordinal));

        /// <summary>-pj1-capture-menu: 메뉴부터 띄워 첫 화면·게임 설정·스킨·로딩을 차례로 찍은 뒤 게임으로 들어간다 (<see cref="MainMenu"/>).</summary>
        public static bool MenuRequested => Requested && Environment.GetCommandLineArgs().Contains("-pj1-capture-menu");

        /// <summary>캡처 저장 폴더 (없으면 null).</summary>
        public static string Folder => Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-pj1-capture=", StringComparison.Ordinal))?.Substring("-pj1-capture=".Length);

        public static void StartIfRequested(RtsCameraController camera)
        {
            var args = Environment.GetCommandLineArgs();
            var folder = args.FirstOrDefault(a => a.StartsWith("-pj1-capture=", StringComparison.Ordinal));
            if (folder == null) return;
            var mode = new GameObject("PJ1 Capture").AddComponent<CaptureMode>();
            mode._folder = folder.Substring("-pj1-capture=".Length);
            mode._camera = camera;
            var secs = args.FirstOrDefault(a => a.StartsWith("-pj1-capture-seconds=", StringComparison.Ordinal));
            if (secs != null && float.TryParse(secs.Substring("-pj1-capture-seconds=".Length), out float s)) mode._seconds = s;
            mode._showcase = args.Contains("-pj1-capture-showcase");
            Directory.CreateDirectory(mode._folder);
            Debug.Log($"[캡처] {mode._folder} 에 {mode._seconds}초 동안 저장");
        }

        /// <summary>
        /// 건물·길 확인용 진열 (-pj1-capture-showcase): 본진 옆에 병영·밭·저장소를 세우고 가로 흙길을 깐 뒤 그쪽을 확대해 본다.
        /// 길은 지형 칸을 직접 바꾸고 RefreshTerrain 을 부른다 (화면이 바뀐 칸을 다시 그리는지 보려는 확인용).
        /// </summary>
        private void Showcase(PlayGame game)
        {
            var field = game.Battlefield;
            byte me = game.PlayerTeam;
            float2 home = game.Session.StartOf(me);
            field.SpawnBuilding(BuildingKind.Barracks, me, home + new float2(-18f, 14f));
            field.SpawnBuilding(BuildingKind.Farm, me, home + new float2(18f, 14f));
            field.SpawnBuilding(BuildingKind.Storehouse, me, home + new float2(0f, 22f));
            field.SpawnBuilding(BuildingKind.Barracks, me, home + new float2(30f, 26f), complete: false);
            var map = field.Terrain;
            var a = map.CellOf(home + new float2(-40f, 6f));
            for (int x = a.x; x < a.x + 40; x++)
                if (map.InBounds(x, a.y) && map.IsPassable(x, a.y)) map[x, a.y] = TerrainType.DirtRoad;
            field.RefreshTerrain();
            _camera.CenterOn(home + new float2(0f, 12f));
            _camera.SetZoom(_camera.MinSize * 2f);
            Debug.Log("[캡처] 진열: 병영·밭·저장소·짓는 중 병영, 흙길 40칸");
        }

        private void Update()
        {
            _time += Time.unscaledDeltaTime;
            _frames++;
            if (_frames <= 8) Debug.Log($"[시작] {_frames}번째 프레임 {Time.unscaledDeltaTime * 1000f:F0}ms (실행 후 {Time.realtimeSinceStartup:F2}초)");
            if (_time > 3f) _worstFrame = math.max(_worstFrame, Time.unscaledDeltaTime);
            var game = PlayGame.Current;
            if (_showcase && !_showcaseDone && _time > 5f && game != null)
            {
                Showcase(game);
                _showcaseDone = true;
            }
            if (!_showcase && !_selected && _time > 9f && game != null && game.Selection != null)
            {
                // 화면 가운데 넓은 사각형으로 내 유닛을 고르고 적 시작 지점으로 공격 이동
                int n = game.Selection.SelectInRect(new Rect(Screen.width * 0.25f, Screen.height * 0.25f, Screen.width * 0.5f, Screen.height * 0.5f), false);
                byte enemy = (byte)(game.PlayerTeam == 0 ? 1 : 0);
                if (n > 0) game.Battlefield.IssueAttackMove(game.Selection.Selected, game.Session.StartOf(enemy));
                Debug.Log($"[캡처] {n}기 선택, 공격 이동");
                _selected = true;
            }
            if (!_showcase && !_zoomed && _time > _seconds * 0.55f && _camera != null)
            {
                _camera.SetZoom(_camera.MinSize * 1.3f);
                _zoomed = true;
            }
            // 확대한 뒤에는 선택한 무리 가운데를 따라간다 (병사 모습을 보려고)
            if (_zoomed && game != null && game.Selection != null && game.Selection.Selected.Count > 0)
            {
                var list = game.Selection.Selected;
                float2 sum = 0; int n = 0;
                for (int i = 0; i < list.Count && n < 200; i += math.max(1, list.Count / 200))
                    if (game.Battlefield.IsAlive(list[i])) { sum += game.Battlefield.PositionOf(list[i]); n++; }
                if (n > 0) _camera.CenterOn(sum / n);
            }
            if (_time >= _nextShot)
            {
                if (!Application.isBatchMode) ScreenCapture.CaptureScreenshot(Path.Combine(_folder, $"shot{_shot++:D3}.png"));
                Debug.Log($"[캡처] {_shot}장째 {_time:F1}초, 평균 {_frames / _time:F1} fps, 가장 긴 프레임 {_worstFrame * 1000f:F0}ms, 그린 유닛 {FindAnyObjectByType<UnitRenderer>()?.DrawnCount}");
                _nextShot += 1.5f;
            }
            if (_time >= _seconds)
            {
                Debug.Log($"[캡처] {_shot}장 저장, 종료");
                Application.Quit();
            }
        }
    }
}
