using System;
using System.Collections.Generic;
using System.Linq;

namespace PJ1.Presentation
{
    /// <summary>스팀 연결을 언제 켤지 정하는 규칙 (<see cref="SteamLink"/> 가 쓴다). 유니티·스팀에 기대지 않는 정적 함수만 둔다.</summary>
    public static class SteamRules
    {
        /// <summary>밸브가 개발용으로 열어 둔 시험 번호 (Spacewar). 우리 앱 번호가 아니다.</summary>
        public const uint TestAppId = 480;

        /// <summary>★ 스팀 앱 번호는 여기 한 곳. 등록하고 번호를 받으면 이 줄만 바꾼다.</summary>
        public const uint AppId = TestAppId;

        /// <summary>스팀 연결을 켜는지: 에디터·batchmode·"-pj1…" 인자로 켠 확인용 실행(캡처·성능 측정 등)에서는 켜지 않는다.</summary>
        public static bool ShouldStart(bool editor, bool batchMode, IEnumerable<string> args)
            => !editor && !batchMode && !args.Any(a => a.StartsWith("-pj1", StringComparison.Ordinal));

        /// <summary>
        /// 스팀 밖에서 켰을 때 스팀으로 다시 켤지. 시험 번호로는 하지 않는다: 스팀이 우리 게임 대신 Spacewar 를 켜고 게임은 꺼져 버린다.
        /// </summary>
        public static bool ShouldRestartThroughSteam(uint appId) => appId != 0 && appId != TestAppId;

        /// <summary>도전과제를 스팀에 보낼지. 시험 번호에는 우리 도전과제가 없으므로 보내지 않는다.</summary>
        public static bool SendsAchievements(uint appId) => appId != 0 && appId != TestAppId;
    }
}
