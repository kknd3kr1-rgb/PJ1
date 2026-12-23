using System.Collections.Generic;

namespace PJ1.Simulation
{
    /// <summary>
    /// 요충지 점령 승리 (사용자 결정 2026-12-22, docs/game-design.md 13-1 C): 게임 설정에서 켜면,
    /// 맵 요충지의 절반 넘게를 이어서 <see cref="HoldSeconds"/> 초 지킨 팀이 이긴다. 요충지가 <see cref="MinPoints"/> 곳보다 적은 맵에서는 쓰지 않는다.
    /// </summary>
    public static class PointVictoryRules
    {
        public const float HoldSeconds = 300f;
        public const int MinPoints = 3;

        /// <summary>절반 넘게 지키는 팀 (없으면 -1). holders[i] = i 번 요충지를 지키는 팀 (-1 = 없음).</summary>
        public static int Leader(IReadOnlyList<int> holders)
        {
            if (holders.Count < MinPoints) return -1;
            var counts = new Dictionary<int, int>();
            foreach (int team in holders)
            {
                if (team < 0) continue;
                counts.TryGetValue(team, out int n);
                counts[team] = ++n;
                if (n * 2 > holders.Count) return team;
            }
            return -1;
        }
    }

    public sealed partial class Battlefield
    {
        /// <summary>요충지 점령 승리를 쓰는지 (게임 설정).</summary>
        public bool PointVictoryOn { get; set; }

        /// <summary>지금 요충지 절반 넘게를 지키는 팀 (-1 = 없음)과 이어서 지킨 시간 (초).</summary>
        public int PointLeader { get; private set; } = -1;
        public float PointHeldSeconds { get; private set; }

        /// <summary>팀이 지키는 요충지 수 (표시용).</summary>
        public int PointsHeldBy(byte team)
        {
            int n = 0;
            foreach (int h in StrategicHolders) if (h == team) n++;
            return n;
        }

        /// <summary>승패 판정 주기마다: 지킨 시간을 더하고, 다 채우면 그 팀이 이긴다. 주인이 바뀌거나 절반 아래로 줄면 처음부터.</summary>
        void UpdatePointVictory(float dt)
        {
            if (!PointVictoryOn) return;
            int leader = PointVictoryRules.Leader(StrategicHolders);
            if (leader >= 0 && (_defeated.Contains((byte)leader) || !_economies.ContainsKey((byte)leader))) leader = -1;
            if (leader != PointLeader)
            {
                PointLeader = leader;
                PointHeldSeconds = 0f;
                return;
            }
            if (leader < 0) return;
            PointHeldSeconds += dt;
            if (PointHeldSeconds >= PointVictoryRules.HoldSeconds) EndGame(leader);
        }
    }
}
