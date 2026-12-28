using System;
using Steamworks;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 스팀 연결 (사용자 결정 2026-12-26, Steamworks.NET): 시작할 때 한 번 초기화하고, 프레임마다 스팀 소식을 받고, 끝날 때 정리한다.
    /// 초기화하면 스팀에서 켠 게임에 오버레이(Shift+Tab)가 뜬다. 도전과제는 <see cref="SteamAchievements"/> 가 알린다. 클라우드는 아직 쓰지 않는다.
    /// 스팀이 없거나 실패해도 로그만 남기고 게임은 그대로 돌아간다.
    /// 개발 중 시험: 스팀을 켜고 빌드의 PJ1.exe 옆에 "480" 만 적은 steam_appid.txt 를 두고 실행. 이 파일은 출시 빌드에 넣지 않는다 (PlayerBuild 가 빼낸다).
    /// </summary>
    public sealed class SteamLink : MonoBehaviour
    {
        /// <summary>스팀과 연결되어 있는지. false 면 스팀 기능을 부르지 않는다.</summary>
        public static bool Connected { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Begin()
        {
            Connected = false;
            if (!SteamRules.ShouldStart(Application.isEditor, Application.isBatchMode, Environment.GetCommandLineArgs())) return;
            try
            {
                if (SteamRules.ShouldRestartThroughSteam(SteamRules.AppId) && SteamAPI.RestartAppIfNecessary(new AppId_t(SteamRules.AppId)))
                {
                    Debug.Log("[스팀] 스팀으로 다시 켭니다");
                    Application.Quit();
                    return;
                }
                var result = SteamAPI.InitEx(out string why);
                if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
                {
                    Debug.Log($"[스팀] 연결하지 않고 계속함: {result} ({why})");
                    return;
                }
                Connected = true;
                var go = new GameObject("PJ1 Steam");
                DontDestroyOnLoad(go);   // 첫 화면으로 돌아가며 장면을 다시 열어도 남는다
                go.AddComponent<SteamLink>();
                if (SteamRules.SendsAchievements(SteamRules.AppId))
                {
                    ulong account = SteamUser.GetSteamID().m_SteamID;
                    SaveFolder.UseAccount(account);         // 저장 폴더도 기록 파일도 계정마다 따로
                    AchievementStore.UseAccount(account);
                    go.AddComponent<SteamAchievements>();
                }
                Debug.Log($"[스팀] 연결됨: 앱 {SteamUtils.GetAppID()}, 오버레이 {(SteamUtils.IsOverlayEnabled() ? "켜짐" : "아직 꺼짐")}");
            }
            catch (Exception e)   // dll 이 없거나 맞지 않음 등
            {
                Debug.LogWarning($"[스팀] 연결하지 않고 계속함: {e.GetType().Name}: {e.Message}");
                Close();
            }
        }

        private void Update()
        {
            if (!Connected) return;
            try { SteamAPI.RunCallbacks(); }
            catch (Exception e)
            {
                Debug.LogWarning($"[스팀] 연결을 끊고 계속함: {e.GetType().Name}: {e.Message}");
                Close();
            }
        }

        private void OnDestroy() => Close();

        private static void Close()
        {
            if (!Connected) return;
            Connected = false;
            try { SteamAPI.Shutdown(); }
            catch (Exception e) { Debug.LogWarning($"[스팀] 정리 실패: {e.Message}"); }
        }
    }
}
