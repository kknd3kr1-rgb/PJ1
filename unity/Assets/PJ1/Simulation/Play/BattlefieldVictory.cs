using System.Collections.Generic;
using System.Linq;
using Unity.Entities;

namespace PJ1.Simulation
{
    /// <summary>
    /// 승리·패배 규칙 (사용자 결정 2026-12-22, docs/game-design.md 13-1 B): 사령부가 하나도 없는 채로(짓는 중인 사령부는 있음으로 침)
    /// <see cref="CommandGraceSeconds"/> 초가 지나면 진다. 경제를 시작한 팀이 둘 이상인 판에서 하나만 남으면 그 팀이 이긴다 (동맹 없음).
    /// </summary>
    public static class VictoryRules
    {
        public const float CommandGraceSeconds = 60f;

        /// <summary>사령부 없이 지난 시간이 유예를 넘었는지.</summary>
        public static bool GraceExpired(float secondsWithoutCommand) => secondsWithoutCommand >= CommandGraceSeconds;

        /// <summary>판이 끝났는지와 이긴 팀 (-1 = 모두 짐, 무승부). 경제 팀이 둘 미만이면 끝나지 않는다.</summary>
        public static bool IsOver(int teamsInGame, IReadOnlyList<byte> aliveTeams, out int winner)
        {
            winner = -1;
            if (teamsInGame < 2 || aliveTeams.Count > 1) return false;
            if (aliveTeams.Count == 1) winner = aliveTeams[0];
            return true;
        }
    }

    public sealed partial class Battlefield
    {
        /// <summary>승리·패배 판정을 켠다 (실제 게임만, <see cref="PlaySession"/>). 꺼져 있으면 잃은 병력만 센다.</summary>
        public bool VictoryRulesOn { get; set; }

        /// <summary>판정 주기 (틱, 0.5초).</summary>
        public const int VictoryIntervalTicks = 30;

        readonly Dictionary<byte, float> _noCommandSeconds = new Dictionary<byte, float>();
        readonly HashSet<byte> _defeated = new HashSet<byte>();

        public bool GameOver { get; private set; }
        /// <summary>이긴 팀 (-1 = 아직이거나 무승부).</summary>
        public int Winner { get; private set; } = -1;
        /// <summary>판이 끝난 게임 시간 (초).</summary>
        public float GameOverTime { get; private set; }

        public bool IsDefeated(byte team) => _defeated.Contains(team);

        /// <summary>사령부가 없는 팀의 패배까지 남은 시간 (초). 사령부가 있거나 이미 졌으면 null.</summary>
        public float? DefeatCountdown(byte team)
            => !_defeated.Contains(team) && _noCommandSeconds.TryGetValue(team, out var t) ? VictoryRules.CommandGraceSeconds - t : (float?)null;

        /// <summary>틱 끝에 부른다: 팀별 잃은 병력을 세고, 주기마다 사령부 유예·패배·승리를 판정한다.</summary>
        void UpdateVictory()
        {
            if (_economies.Count == 0) return;
            foreach (var d in _deadThisTick)
                if (_economies.TryGetValue(d.Team, out var e)) e.UnitsLost++;
            UpdateStats();   // 결과 화면 통계: 죽인 수, 30초마다 전투 병력 (13-19)
            if (!VictoryRulesOn || GameOver || _economies.Count < 2 || TickNumber % VictoryIntervalTicks != 5) return;

            float dt = SimTime.TickSeconds * VictoryIntervalTicks;
            var hasCommand = new HashSet<byte>();
            foreach (var b in AllBuildings())
                if (b.Building.Kind == BuildingKind.CommandCenter) hasCommand.Add(b.Team);
            foreach (var team in _economies.Keys.OrderBy(t => t).ToList())
            {
                if (_defeated.Contains(team)) continue;
                if (hasCommand.Contains(team)) { _noCommandSeconds.Remove(team); continue; }
                if (StatsOf(team) is TeamStats stats) stats.LostCommand = true;   // 도전과제용
                _noCommandSeconds.TryGetValue(team, out float t);
                t += dt;
                _noCommandSeconds[team] = t;
                if (VictoryRules.GraceExpired(t)) Defeat(team);
            }
            var alive = _economies.Keys.Where(t => !_defeated.Contains(t)).OrderBy(t => t).ToList();
            if (VictoryRules.IsOver(_economies.Count, alive, out int winner))
                EndGame(winner);
            else UpdatePointVictory(dt);   // 요충지 점령 승리 (13-1 C, 설정에서 켰을 때만)
        }

        void EndGame(int winner)
        {
            SampleArmies(final: true);   // 그래프 마지막 점 (13-19)
            GameOver = true;
            Winner = winner;
            GameOverTime = TickNumber * SimTime.TickSeconds;
        }

        /// <summary>
        /// 진 팀: 남은 유닛·건물의 체력을 0 으로 해 다음 틱에 모두 없앤다 (죽음 연출·건물 파괴 처리를 그대로 탄다, 중립으로 남기지 않음).
        /// </summary>
        void Defeat(byte team)
        {
            _defeated.Add(team);
            _noCommandSeconds.Remove(team);
            var em = EntityManager;
            foreach (var u in UnitsOf(team)) em.SetComponentData(u, new Health { Value = 0f });
            foreach (var b in BuildingsOf(team)) em.SetComponentData(b, new Health { Value = 0f });
            Changed();
        }
    }
}
