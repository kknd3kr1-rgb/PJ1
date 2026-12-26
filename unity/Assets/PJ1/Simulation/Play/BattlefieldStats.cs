using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 게임 끝 결과 화면 통계 규칙 (사용자 결정 2026-12-26, docs/game-design.md 13-19).
    /// 전투 병력 수를 30초마다 기록하고, 팀당 <see cref="MaxPoints"/> 점을 넘으면 이웃 두 점을 하나로 묶는다 (그 뒤로는 기록 간격도 두 배).
    /// </summary>
    public static class GameStatsRules
    {
        /// <summary>전투 병력 기록 간격 (초).</summary>
        public const float SampleSeconds = 30f;

        /// <summary>팀당 그래프 점 상한 (30초 간격이면 60분).</summary>
        public const int MaxPoints = 120;

        /// <summary>기록 간격 (틱).</summary>
        public static int SampleIntervalTicks => (int)math.round(SampleSeconds / SimTime.TickSeconds);

        /// <summary>기록 틱의 위상 (다른 주기 일과 겹치지 않게: 경제 0·6·12·18·24, 시야 1·11·21, 주둔 2, 부대 앞 4, 승패 5).</summary>
        public const int SamplePhase = 7;

        /// <summary>전투 병력인지 (일꾼·보급 수레·정찰병은 빼고 공성 병기는 넣는다).</summary>
        public static bool IsCombat(int typeId)
            => typeId != UnitCatalog.Worker.Id && typeId != SupplyCartRules.TypeId && !ScoutRules.IsScoutType(typeId);

        /// <summary>이웃 두 점을 하나로 묶는다 (평균, 반올림). 홀수면 마지막 점은 그대로 남는다.</summary>
        public static void MergePairs(List<int> points)
        {
            int n = 0;
            for (int i = 0; i < points.Count; i += 2, n++)
                points[n] = i + 1 < points.Count ? (points[i] + points[i + 1] + 1) / 2 : points[i];
            points.RemoveRange(n, points.Count - n);
        }
    }

    /// <summary>한 팀의 결과 화면 통계 (만든·잃은 병력과 모은 식량은 <see cref="TeamEconomy"/> 에 있다).</summary>
    public sealed class TeamStats
    {
        /// <summary>이 팀 유닛이 마지막 타격으로 죽인 다른 팀 유닛 수.</summary>
        public int Kills { get; internal set; }

        /// <summary>도전과제용 (docs/achievements-plan.md): 죽인 정찰병, 부순 식량 실은 수레, 언덕 지킴 보너스를 받는 병사가 죽인 수.</summary>
        public int ScoutKills { get; internal set; }
        public int CartKills { get; internal set; }
        public int HillKills { get; internal set; }

        /// <summary>사령부를 모두 잃은 적이 있는지 (도전과제용, 다시 세워도 남는다).</summary>
        public bool LostCommand { get; internal set; }

        /// <summary>벌목장·채석장에서 모은 나무·돌 (쓴 것과 상관없이 모은 합).</summary>
        public float WoodGathered { get; internal set; }
        public float StoneGathered { get; internal set; }

        /// <summary>완성한 건물 수 (길은 빼고, 산성 증설은 세지 않는다).</summary>
        public int BuildingsBuilt { get; internal set; }

        /// <summary>기록 때 가장 많았던 전투 병력 수.</summary>
        public int PeakArmy { get; internal set; }

        /// <summary>전투 병력 수 그래프 점 (점 하나 = <see cref="PointSeconds"/> 초, 묶인 점은 평균).</summary>
        public IReadOnlyList<int> ArmyPoints => _points;

        /// <summary>그래프 점 하나가 맡는 시간 (초): 30초에서 묶을 때마다 두 배.</summary>
        public float PointSeconds => GameStatsRules.SampleSeconds * Stride;

        internal int Stride = 1;
        internal int PendingSum, PendingCount;
        internal readonly List<int> _points = new List<int>();

        /// <summary>30초 기록 하나를 넣는다 (전장이 부른다, 시험도 직접 부른다).</summary>
        public void AddSample(int army)
        {
            PeakArmy = math.max(PeakArmy, army);
            PendingSum += army;
            PendingCount++;
            if (PendingCount < Stride) return;
            _points.Add((PendingSum + PendingCount / 2) / PendingCount);
            PendingSum = PendingCount = 0;
            if (_points.Count <= GameStatsRules.MaxPoints) return;
            GameStatsRules.MergePairs(_points);
            Stride *= 2;
        }

        /// <summary>판이 끝날 때: 아직 점이 되지 못한 기록을 평균해 마지막 점으로 내보낸다.</summary>
        internal void Flush()
        {
            if (PendingCount == 0) return;
            _points.Add((PendingSum + PendingCount / 2) / PendingCount);
            PendingSum = PendingCount = 0;
            if (_points.Count <= GameStatsRules.MaxPoints) return;
            GameStatsRules.MergePairs(_points);
            Stride *= 2;
        }
    }

    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, TeamStats> _stats = new Dictionary<byte, TeamStats>();

        /// <summary>결과 화면 통계 (경제를 시작한 팀만, 없으면 null).</summary>
        public TeamStats StatsOf(byte team)
        {
            if (_stats.TryGetValue(team, out var s)) return s;
            if (!_economies.ContainsKey(team)) return null;
            s = new TeamStats();
            _stats.Add(team, s);
            return s;
        }

        /// <summary>벌목장·채석장 수입 (경제 갱신이 부른다).</summary>
        internal void AddGathered(byte team, float wood, float stone)
        {
            if (wood <= 0f && stone <= 0f) return;
            var s = StatsOf(team);
            if (s == null) return;
            s.WoodGathered += wood;
            s.StoneGathered += stone;
        }

        /// <summary>건물이 완성됐을 때 (경제 갱신이 부른다).</summary>
        internal void CountBuilt(byte team)
        {
            var s = StatsOf(team);
            if (s != null) s.BuildingsBuilt++;
        }

        /// <summary>
        /// 틱 끝 (<see cref="UpdateVictory"/> 안): 이번 틱 죽은 유닛의 마지막 타격 팀에 죽인 수를 더하고, 30초마다 팀별 전투 병력 수를 기록한다.
        /// 유닛 전체를 도는 일은 30초에 한 번뿐이다.
        /// </summary>
        void UpdateStats()
        {
            if (GameOver) return;
            var em = EntityManager;
            foreach (var d in _deadThisTick)
            {
                if (d.Killer == Entity.Null || !em.Exists(d.Killer) || !em.HasComponent<Team>(d.Killer)) continue;
                byte killer = em.GetComponentData<Team>(d.Killer).Value;
                if (killer == d.Team || !(StatsOf(killer) is TeamStats s)) continue;
                s.Kills++;
                if (ScoutRules.IsScoutType(d.TypeId)) s.ScoutKills++;
                if (d.CartLoad > 0f) s.CartKills++;
                if (em.HasComponent<UnitStrategy>(d.Killer) && em.GetComponentData<UnitStrategy>(d.Killer).HillGuard) s.HillKills++;
            }
            // 첫 점은 30초 (그래프 점 i 는 (i+1)×30초): 시작 직후 위상 틱은 건너뛴다
            if (TickNumber >= GameStatsRules.SampleIntervalTicks && TickNumber % GameStatsRules.SampleIntervalTicks == GameStatsRules.SamplePhase) SampleArmies();
        }

        /// <summary>팀별 전투 병력 수를 한 번 세어 기록한다 (30초마다, 판이 끝날 때 한 번 더: final 이면 묶다 만 점도 내보낸다).</summary>
        void SampleArmies(bool final = false)
        {
            var counts = new Dictionary<byte, int>();
            using (var teams = _unitTeams.ToComponentDataArray<Team>(Allocator.Temp))
            using (var cores = _unitTeams.ToComponentDataArray<UnitCore>(Allocator.Temp))
                for (int i = 0; i < teams.Length; i++)
                    if (GameStatsRules.IsCombat(cores[i].TypeId))
                    {
                        counts.TryGetValue(teams[i].Value, out int n);
                        counts[teams[i].Value] = n + 1;
                    }
            foreach (var team in _economies.Keys)
            {
                counts.TryGetValue(team, out int n);
                var s = StatsOf(team);
                s.AddSample(n);
                if (final) s.Flush();
            }
        }

        // ── 저장·불러오기 (SaveGame.Version 4) ──

        internal void SaveStats(SaveWriter w)
        {
            w.Map(_stats, w.Byte, s =>
            {
                w.Int(s.Kills);
                w.Float(s.WoodGathered);
                w.Float(s.StoneGathered);
                w.Int(s.BuildingsBuilt);
                w.Int(s.PeakArmy);
                w.Int(s.Stride);
                w.Int(s.PendingSum);
                w.Int(s.PendingCount);
                w.List(s._points, w.Int);
                w.Int(s.ScoutKills);
                w.Int(s.CartKills);
                w.Int(s.HillKills);
                w.Bool(s.LostCommand);
            });
        }

        internal void LoadStats(SaveReader r)
        {
            r.Map(_stats, r.Byte, () =>
            {
                var s = new TeamStats
                {
                    Kills = r.Int(), WoodGathered = r.Float(), StoneGathered = r.Float(), BuildingsBuilt = r.Int(), PeakArmy = r.Int(),
                    Stride = r.Int(), PendingSum = r.Int(), PendingCount = r.Int(),
                };
                s._points.AddRange(r.List(r.Int));
                s.ScoutKills = r.Int();
                s.CartKills = r.Int();
                s.HillKills = r.Int();
                s.LostCommand = r.Bool();
                return s;
            });
        }
    }
}
