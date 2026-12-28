using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 연습 미션 화면 (docs/tutorial-missions.md): "처음 하기" 안내 창과 같은 자리·모양에 지금 단계와 "건너뛰기",
    /// 땅·미니맵의 표시한 곳(<see cref="MissionMarkers"/>), 판이 끝나면 미션 끝 화면(<see cref="MissionEndScreen"/>).
    /// 판정은 <see cref="MissionRunner"/> 가 하고, 시뮬레이션이 모르는 카메라 움직임과 고른 유닛을 여기서 알려 준다.
    /// </summary>
    public sealed class MissionOverlay : MonoBehaviour
    {
        private const float FlashSeconds = 1.5f;

        private static MissionOverlay _instance;
        private PlayGame _game;
        private MissionRunner _runner;
        private MissionInfo _info;
        private readonly MissionEndScreen _end = new();
        private GUIStyle _title, _text, _button;
        private float _styleScale, _flash;
        private bool _recorded;
        private float3 _lastFocus;
        private float _lastYaw, _lastSize;
        private bool _cameraSeen;

        /// <summary>미션 화면을 붙인다 (미션 판을 차린 뒤 한 번).</summary>
        public static MissionOverlay Attach(PlayGame game)
        {
            var runner = game.Session.MissionRunner;
            if (runner == null) return null;
            var overlay = new GameObject("PJ1 Mission").AddComponent<MissionOverlay>();
            overlay._game = game;
            overlay._runner = runner;
            overlay._info = System.Array.Find(MissionInfo.All(), m => m.Number == runner.Mission);
            runner.Completed += _ => { overlay._flash = FlashSeconds; GameSound.Play(SoundKind.Achievement, 0.6f); };
            MissionMarkers.Attach(game, () => runner.Finished ? null : runner.Marks, overlay.transform);
            _instance = overlay;
            return overlay;
        }

        /// <summary>안내 창 위인지 (GUI 좌표). 이 자리의 클릭은 전장 명령이 되지 않는다.</summary>
        public static bool Contains(Vector2 gui) => _instance != null && !_instance._runner.Finished && _instance.Box.Contains(gui);

        private static float S => AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight);
        private Rect Box => new Rect(10f * S, AccessibilityOptions.GuideTop * S, 560f * S, 118f * S);

        private void Update()
        {
            if (_runner == null) return;
            if (_flash > 0f) _flash -= Time.unscaledDeltaTime;
            NoteCamera();
            if (_game.Selection != null) _runner.NoteSelection(_game.Selection.Selected);
            bool over = _game.Battlefield.GameOver;
            _end.Advance(over, Time.unscaledDeltaTime);
            if (over && !_recorded)
            {
                _recorded = true;
                if (_runner.Won) MissionProgress.MarkDone(_runner.Mission);
            }
        }

        /// <summary>카메라: 움직인 거리, 확대, 돌린 각도를 미션에 알린다 (미션 1 의 둘러보기·화면 돌리기).</summary>
        private void NoteCamera()
        {
            var cam = _game.Selection != null ? _game.Selection.Camera : null;
            var rts = cam != null ? cam.GetComponent<RtsCameraController>() : null;
            if (rts == null) return;
            if (!_cameraSeen)
            {
                (_lastFocus, _lastYaw, _lastSize, _cameraSeen) = (rts.Focus, rts.Yaw, cam.orthographicSize, true);
                return;
            }
            float panned = math.distance(rts.Focus.xz, _lastFocus.xz);
            float turned = math.abs(Mathf.DeltaAngle(_lastYaw, rts.Yaw));
            bool zoomed = cam.orthographicSize < _lastSize - 0.01f;
            if (panned > 0f || turned > 0f || zoomed) _runner.NoteCamera(panned, zoomed, turned);
            (_lastFocus, _lastYaw, _lastSize) = (rts.Focus, rts.Yaw, cam.orthographicSize);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, S)) return;
            _styleScale = S;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(19f * S), fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
            _title.normal.textColor = new Color(1f, 0.85f, 0.45f);
            _text = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(16f * S), wordWrap = true };
            _text.normal.textColor = new Color(0.94f, 0.93f, 0.88f);
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(14f * S) });
        }

        /// <summary>안내 글의 키 이름: 기본 키(F1·F2·V·`) → 지금 키 설정.</summary>
        private static string KeyName(string key) => key switch
        {
            "F1" => KeyBindings.SquadName(0),
            "F2" => KeyBindings.SquadName(1),
            "V" => KeyBindings.BuildKey(BuildingKind.Storehouse) is { } k ? KeyBindings.Label(k) : key,
            _ => key,
        };

        private void OnGUI()
        {
            if (_runner == null) return;
            Styles();
            if (_game.Battlefield.GameOver)
            {
                if (OptionsMenu.IsOpen) return;
                var action = _end.Draw(_info, _runner.Won, _runner.LossReason, S, GameHud.ScreenWidth, GameHud.ScreenHeight);
                switch (action)
                {
                    case MissionEndAction.Next: Leave(MainMenu.PendingStart.Mission, _runner.Mission + 1); break;
                    case MissionEndAction.Retry: Leave(MainMenu.PendingStart.Mission, _runner.Mission); break;
                    case MissionEndAction.FirstGame: Leave(MainMenu.PendingStart.FirstGame, 0); break;
                    case MissionEndAction.Title: PresentationBootstrap.ReturnToMenu(); break;
                }
                return;
            }
            var r = Box;
            HudArt.Panel(r, S);
            var (title, how) = _runner.Text(KeyName);
            float pad = 12f * S, bw = 86f * S, bh = 24f * S;
            string head = Lang.F($"{_runner.Mission}. {TutorialMissions.Title(_runner.Mission)}  ·  {_runner.Step}/{_runner.StepCount}  {title}");
            if (_flash > 0f) head = Lang.T("<color=#9be08a>해냈습니다!</color>  ") + head;
            GUI.Label(new Rect(r.x + pad, r.y + 8f * S, r.width - 2f * pad, 28f * S), head, _title);
            GUI.Label(new Rect(r.x + pad, r.y + 36f * S, r.width - 2f * pad, 48f * S), how, _text);
            if (_runner.CanSkip && GUI.Button(new Rect(r.xMax - pad - bw, r.yMax - bh - 8f * S, bw, bh), Lang.T("건너뛰기"), _button)) _runner.Skip();
        }

        /// <summary>판을 지우고 첫 화면을 거쳐 다음 판을 바로 시작한다.</summary>
        private static void Leave(MainMenu.PendingStart what, int mission)
        {
            MainMenu.Pending = what;
            MainMenu.PendingMission = mission;
            PresentationBootstrap.ReturnToMenu();
        }
    }
}
