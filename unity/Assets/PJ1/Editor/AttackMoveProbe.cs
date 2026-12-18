using System.Diagnostics;
using System.Linq;
using PJ1.Simulation;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 실제 게임(PlaySession, 2팀 × 2000기)에서 플레이어 군대 전체를 적 시작 지점으로 공격 이동시킨 직후의 비용을 잰다.
    /// 그래픽 세션 캡처에서 이 순간 프레임이 2.8초 걸린 원인 찾기용.
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.AttackMoveProbe.Run -logFile 로그
    /// </summary>
    public static class AttackMoveProbe
    {
        public static void Run()
        {
            using (var session = new PlaySession(new PlaySession.Options { UnitsPerTeam = 2000 }))
            {
                var field = session.Battlefield;
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < 240; i++) session.Tick();   // 캡처처럼 4초 지나고 명령
                Log($"처음 240틱 {watch.Elapsed.TotalMilliseconds:F0}ms");

                var mine = field.UnitsOf(session.PlayerTeam);
                watch.Restart();
                field.IssueAttackMove(mine, session.StartOf(1));
                Log($"IssueAttackMove {mine.Count}기: {watch.Elapsed.TotalMilliseconds:F1}ms");

                for (int k = 1; k <= 180; k++)
                {
                    field.Profile = new TickPhaseProfile(Battlefield.ProfileNames.Length);
                    watch.Restart();
                    session.Tick();
                    double ms = watch.Elapsed.TotalMilliseconds;
                    if (ms < 20 && k != Battlefield.FlowApplyDelayTicks) continue;
                    double sim = field.Profile.Ms.Sum();
                    var parts = Battlefield.ProfileNames.Select((n, i) => $"{n} {field.Profile.Ms[i]:F1}");
                    Log($"명령 뒤 {k}틱: {ms:F1}ms (전장 {sim:F1}ms, 그 밖 AI·정찰 {ms - sim:F1}ms) — {string.Join(", ", parts)}");
                }
            }
            Log("끝");
            EditorApplication.Exit(0);
        }

        static void Log(string s) => Debug.Log("[AttackMoveProbe] " + s);
    }
}
