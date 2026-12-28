using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 여러 팀 판의 AI 목표 고르기 (2026-12-27 TODO "4팀 판 AI 목표 고르기", 코딩 조사 unity/Logs/drafts-coding-ai-ffa/README.md).
    /// · 적 무리 칸을 팀마다 따로 센다: 전에는 64m 칸 하나에 서로 싸우는 두 적 팀을 한 무리로 합쳐, 두 팀의 가운데(싸움 한복판)를 노리고
    ///   첫 공격 비교에서도 두 팀을 함께 셌다. 이제는 가까운 팀의 무리를 노리고 그 팀만 센다.
    /// · 본진에 여러 팀이 함께 오면 팀마다 따로, 큰 무리부터 막는다 (전에는 모두의 가운데로 갔다).
    /// 적 팀이 하나뿐인 판(2팀 판)은 전과 똑같다 (칸 번호 차례도 같다). 규칙·수치는 그대로.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>시험용: false 면 전처럼 팀을 가리지 않는다 (켬·끔 견주기). 게임에서는 늘 true.</summary>
        public static bool SplitEnemyTeams = true;

        /// <summary>기억하는 적 건물 무리의 팀 자리 (부서졌을 수도 있어 팀을 묻지 않는다).</summary>
        const int MemoryTeam = 7;

        /// <summary>적 무리 열쇠: 칸 × 8 + 팀. 팀이 하나면 칸 차례와 같은 차례다.</summary>
        static int EnemyKey(int cell, int team) => SplitEnemyTeams ? cell * 8 + (team & 7) : cell;

        static bool SameEnemyTeam(int a, int b) => !SplitEnemyTeams || (a & 7) == (b & 7);

        /// <summary>
        /// 본진에 온 적이 살아 있는 팀 둘 이상이면 팀마다 (수, 가운데) — 큰 무리부터, 같으면 팀 번호 순. 한 팀뿐이면 null (전과 같이 모두의 가운데).
        /// </summary>
        List<(int Count, float2 At)> HomeThreatGroups()
        {
            if (!SplitEnemyTeams) return null;
            var byTeam = new SortedDictionary<int, (float2 Sum, int Count)>();
            foreach (var kv in _homeSeen)
            {
                if (!_world.IsAlive(kv.Key)) continue;
                int team = _world.TeamOf(kv.Key);
                byTeam.TryGetValue(team, out var g);
                byTeam[team] = (g.Sum + kv.Value.Position, g.Count + 1);
            }
            if (byTeam.Count <= 1) return null;
            return byTeam.OrderByDescending(g => g.Value.Count).ThenBy(g => g.Key).Select(g => (g.Value.Count, g.Value.Sum / g.Value.Count)).ToList();
        }
    }
}
