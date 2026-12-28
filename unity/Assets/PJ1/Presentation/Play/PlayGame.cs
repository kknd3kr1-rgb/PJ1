using System;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 실제 플레이 화면의 중심: <see cref="PlaySession"/>(맵·Battlefield·군대·적 AI)을 갖고 Update 에서 고정 틱을 돌린다.
    /// 화면 쪽(지형·숲·유닛 그리기)은 <see cref="Current"/> 를 LateUpdate 에서 읽기만 한다. Current 가 null 이면 화면 쪽은 아무것도 하지 않는다.
    /// 명령줄: -pj1-seed=N, -pj1-teams=2~4, -pj1-units=팀당 유닛 수.
    /// </summary>
    public sealed class PlayGame : MonoBehaviour
    {
        /// <summary>지금 진행 중인 플레이 (없으면 null).</summary>
        public static PlayGame Current { get; private set; }

        public PlaySession Session { get; private set; }
        public Battlefield Battlefield => Session?.Battlefield ?? _scene;
        private Battlefield _scene;   // 첫 화면 배경 (ForScene)
        public TerrainMap Map => Session?.Map;
        public byte PlayerTeam => Session?.PlayerTeam ?? 0;
        public SelectionController Selection { get; private set; }
        /// <summary>Ctrl+숫자 부대 지정.</summary>
        public ControlGroups Groups { get; private set; }

        /// <summary>게임 속도 ×0.5~×2 (13-20). 지금은 모든 판이 AI 상대라 늘 바꿀 수 있다 (대전이 생기면 allowed: false).</summary>
        public GameSpeed Speed { get; } = new GameSpeed(allowed: true);

        /// <summary>속도를 자동으로 낮췄을 때 화면이 알림을 띄우게 부른다.</summary>
        public event Action<GameSpeed> SpeedAutoLowered;

        /// <summary>마지막 틱 뒤로 흐른 시간 비율 (0~1). 두 틱 사이를 부드럽게 그릴 때 (TickStart → Position).</summary>
        public float TickAlpha => Session?.TickAlpha ?? 0f;

        /// <summary>
        /// 지면 높이 (m). 선택 판정이 유닛·지면을 화면에 투영할 때 쓴다. 지형을 그리는 쪽이 자기 높이 함수로 바꿔 끼운다 (기본 0).
        /// </summary>
        public Func<float2, float> HeightAt
        {
            get => _heightAt;
            set => _heightAt = value ?? (_ => 0f);
        }

        private Func<float2, float> _heightAt = _ => 0f;

        /// <summary>플레이를 시작한다 (이미 있으면 그것을 돌려준다). camera 는 선택·명령의 화면 좌표 기준. loaded 는 불러온 판 (있으면 options 는 쓰지 않는다).</summary>
        public static PlayGame Create(PlaySession.Options options, Camera camera, PlaySession loaded = null)
        {
            if (Current != null) return Current;
            var go = new GameObject("PJ1 PlayGame");
            var game = go.AddComponent<PlayGame>();
            game.Session = loaded ?? new PlaySession(options);
            game.Selection = go.AddComponent<SelectionController>();
            game.Selection.Init(game, camera);
            game.Groups = go.AddComponent<ControlGroups>();
            game.Groups.Init(game);
            Current = game;
            Debug.Log($"[플레이] {(loaded != null ? "불러옴, " : "")}시드 {game.Session.Seed}, 팀 {game.Session.Teams}, 팀당 {game.Session.UnitsPerTeam}기, 플레이어 팀 {game.PlayerTeam}");
            return game;
        }

        /// <summary>그리기만 하는 무대 (첫 화면 배경 <see cref="MenuScene"/>). <see cref="Current"/> 가 되지 않고 틱도 돌지 않는다. 지울 때 전장도 함께 지운다.</summary>
        public static PlayGame ForScene(Battlefield field)
        {
            var stage = new GameObject("PJ1 Menu Stage").AddComponent<PlayGame>();
            stage._scene = field;
            stage.enabled = false;
            return stage;
        }

        /// <summary>명령줄 값으로 옵션을 만든다 (없으면 기본값).</summary>
        public static PlaySession.Options OptionsFromCommandLine()
        {
            var o = new PlaySession.Options();
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (TryInt(arg, "-pj1-seed=", out int seed)) o.Seed = seed;
                else if (TryInt(arg, "-pj1-teams=", out int teams)) o.Teams = teams;
                else if (TryInt(arg, "-pj1-units=", out int units)) o.UnitsPerTeam = units;
                else if (arg.StartsWith("-pj1-real=", StringComparison.Ordinal))   // StreamingAssets 기준 경로, 예: Terrain/yangpyeong_600.hgt
                    o.RealTerrainPath = System.IO.Path.Combine(Application.streamingAssetsPath, arg.Substring("-pj1-real=".Length));
            }
            return o;
        }

        private static bool TryInt(string arg, string prefix, out int value)
        {
            value = 0;
            return arg.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(arg.Substring(prefix.Length), out value);
        }

        private void Update()
        {
            if (Session == null) return;
            if (ResultScreen.ShouldFreeze(Battlefield, Session.GameTime)) return;   // 판이 끝나면 멈춘다 (결과 화면 13-19, 진 팀이 사라지는 틱까지는 돌림)
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            float gameDt = Speed.GameDt(Time.deltaTime);   // 틱 길이는 그대로, 프레임당 틱 수만 배율만큼 (13-20)
            int ticks = Session.Advance(gameDt);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            // 멈춤이 시뮬레이션 탓인지 그리기 탓인지 가르려고, 한 프레임 시뮬레이션이 100ms 를 넘으면 남긴다
            if (ms > 100) Debug.Log($"[PlayGame] 시뮬레이션 {ticks}틱에 {ms:F0}ms (게임 시간 {Session.GameTime:F1}초)");
            if (Time.deltaTime > 0f && Speed.Observe(Time.deltaTime, gameDt, Session.DroppedTime)) SpeedAutoLowered?.Invoke(Speed);
            AutoSave(gameDt);
            if (CrashLog.TakeEmergencyRequest() && !Battlefield.GameOver && Session.Mission == 0) SaveFiles.SaveEmergency(Session);   // 연습 미션은 저장하지 않는다   // 처음 오류가 난 다음 프레임에 한 번
        }

        private float _sinceSave;

        /// <summary>게임 시간 5분마다 자동 저장 1칸 (설계 13-8·13-20). 일시정지 중에는 시간이 흐르지 않고, 끝난 판은 저장하지 않는다.</summary>
        private void AutoSave(float gameDt)
        {
            _sinceSave += gameDt;
            if (_sinceSave < SaveFiles.AutoSaveSeconds) return;
            _sinceSave = 0f;
            if (SaveFiles.AutoSaveOn && !Battlefield.GameOver && Session.Mission == 0) SaveFiles.SaveAuto(Session);   // 연습 미션은 진짜 판의 자동 저장 칸을 덮지 않는다
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            Session?.Dispose();
            Session = null;
            _scene?.Dispose();
            _scene = null;
        }
    }
}
