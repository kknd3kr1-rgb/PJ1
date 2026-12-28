using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 한 판을 지켜보다 도전과제를 주는 감시자 (docs/achievements-plan.md). 전장을 읽기만 한다 (<see cref="Battlefield.Ticked"/> 구독, 1초에 한 번).
    /// 한 판의 합계는 <see cref="TeamStats"/> 에 있어 판과 함께 저장되므로, 불러온 판에서도 이어서 센다.
    /// </summary>
    public sealed class AchievementWatcher : IDisposable
    {
        /// <summary>확인 주기 (틱, 1초)와 위상 (다른 주기 일과 겹치지 않게).</summary>
        public const int IntervalTicks = 60, Phase = 9;

        readonly PlaySession _session;
        readonly AchievementRecord _record;
        readonly FormationKind[] _formations;
        readonly FormationKind _armyFormation;
        bool _formationChanged, _finished;

        /// <summary>도전과제를 줄 판인지: 플레이어가 직접 하는 판만 (자동 시험·관전처럼 플레이어 팀도 AI 가 움직이면 아님).</summary>
        public static bool Counts(PlaySession session)
        {
            foreach (var ai in session.Ais) if (ai.Team == session.PlayerTeam) return false;
            return true;
        }

        public AchievementWatcher(PlaySession session, AchievementRecord record)
        {
            _session = session;
            _record = record;
            var roster = session.Battlefield.SquadsOf(session.PlayerTeam);
            _formations = new FormationKind[roster.Squads.Count];
            for (int i = 0; i < _formations.Length; i++) _formations[i] = roster.Squads[i].Formation;
            _armyFormation = roster.ArmyFormation;
            _finished = session.Battlefield.GameOver || !Counts(session);   // 이미 끝난 판을 다시 열어도 또 세지 않는다
            if (!_finished) session.Battlefield.Ticked += OnTick;
        }

        public void Dispose() => _session.Battlefield.Ticked -= OnTick;

        void OnTick()
        {
            if (_finished) return;
            var field = _session.Battlefield;
            if (!field.GameOver && field.TickNumber % IntervalTicks != Phase) return;
            var facts = Read();
            if (field.GameOver)   // 끝난 틱에 바로 (잠시 뒤 결과 화면이 판을 멈춘다), 한 번만
            {
                _finished = true;
                if (facts.MainGame) _record.AddProgress(Achievements.FieldMaster, facts.Kills);
            }
            _record.Check(facts);
        }

        /// <summary>지금 판의 값을 모은다.</summary>
        public AchievementFacts Read()
        {
            var field = _session.Battlefield;
            byte me = _session.PlayerTeam;
            var f = new AchievementFacts
            {
                UnitsPerTeam = _session.UnitsPerTeam,
                Teams = _session.Teams,
                Won = field.GameOver && field.Winner == me,
                SupplyPoints = field.SupplySourcesOf(me).Count,
            };
            f.WonByPoints = f.Won && field.PointVictoryOn && field.PointLeader == me && field.PointHeldSeconds >= PointVictoryRules.HoldSeconds;

            foreach (var ai in _session.Ais)
                if (ai.Difficulty == AiDifficulty.Easy) f.EasyAis++;
                else if (ai.Difficulty == AiDifficulty.Hard || ai.Difficulty == AiDifficulty.VeryHard) f.HardAis++;   // 매우 어려움도 어려움 칸
                else f.NormalAis++;

            var roster = field.SquadsOf(me);
            _formationChanged |= roster.ArmyFormation != _armyFormation;
            for (int i = 0; i < roster.Squads.Count; i++)
            {
                var squad = roster.Squads[i];
                if (i < _formations.Length) _formationChanged |= squad.Formation != _formations[i];
                if (squad.Count >= AchievementRules.VeteranSquadSize) f.BestVeterancy = math.max(f.BestVeterancy, squad.Veterancy);
            }
            f.FormationChanged = _formationChanged;

            if (field.StatsOf(me) is TeamStats s)
            {
                f.Kills = s.Kills;
                f.ScoutKills = s.ScoutKills;
                f.CartKills = s.CartKills;
                f.HillKills = s.HillKills;
                f.PeakArmy = s.PeakArmy;
                f.LostCommand = s.LostCommand;
                var economy = field.EconomyOf(me);
                f.LowestResearch = int.MaxValue;
                foreach (var group in TroopResearch.Groups) f.LowestResearch = math.min(f.LowestResearch, economy.ResearchOf(group));
            }

            var farms = new List<float2>();
            var forts = new List<(float2 Position, float Radius)>();
            foreach (var e in field.BuildingsOf(me))
            {
                var b = field.BuildingOf(e);
                if (!b.Complete) continue;
                if (b.Kind == BuildingKind.Farm) farms.Add(field.PositionOf(e));
                else if (b.Kind == BuildingKind.PlainFort) forts.Add((field.PositionOf(e), b.Radius));
                else if (b.Kind == BuildingKind.Fortress) f.FortressLevel = math.max(f.FortressLevel, math.max(1, (int)b.Level));
            }
            foreach (var fort in forts)
            {
                int inside = 0;
                foreach (var p in farms) if (math.distance(fort.Position, p) <= fort.Radius) inside++;   // 밭 생산 보너스와 같은 기준 (Battlefield.FarmInPlainFort)
                f.FarmsInOneFort = math.max(f.FarmsInOneFort, inside);
            }
            return f;
        }
    }
}
