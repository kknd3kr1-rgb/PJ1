using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (테스트 세션, 2026-12-24): 한 팀의 공격을 밖에서 지켜본다. AI 에 "공격 중" 상태가 없어 명령으로 판정한다.
    /// 공격 중 = 주둔(요충지·수비대)이 아닌 전투 병력 <see cref="TeamAi.AttackArmySize"/>기 이상이 공격 이동 중. 그 아래로 30초 넘게 내려가 있으면 끝(내려간 때를 끝으로 친다).
    /// 주력 = 공격 이동 중인 병력이 가장 많은 부대.
    /// </summary>
    sealed class AttackWatch
    {
        public const int IntervalTicks = 30;
        const float EndAfterSeconds = 30f;
        static readonly int[] GapMinutes = { 10, 15, 20 };

        public const string Header = " 공격 횟수 | 공격 평균 초 | 가장 긴 공격 초 | 끝날 때 공격 중 | 주력→보급 끝 m (10분) | (15분) | (20분) | 저장소 10/15/20분 | 수비대 10/15/20분 |";
        public const string Rule = "---|---|---|---|---|---|---|---|---|";
        public const string Note = "공격 = 전투 병력 12기 이상(요충지·저장소 주둔 제외)이 공격 이동 중인 동안, 30초 넘게 그 아래면 끝. 끝날 때 공격 중이던 것도 횟수·시간에 넣는다. "
                                   + "주력→보급 끝 = 공격 이동 병력이 가장 많은 부대 가운데에서 가장 가까운 보급 반경 끝까지, 음수 = 보급 안, - = 그때 공격 이동 중인 부대가 없거나 판이 끝남. 저장소 = 완성된 것, 수비대 = 주둔 명령을 받은 병력(요충지 포함).\n";

        readonly Battlefield _field;
        readonly byte _team;
        readonly List<float> _attacks = new();
        readonly float[] _gaps = { float.NaN, float.NaN, float.NaN };
        readonly int[] _stores = { -1, -1, -1 }, _guards = { -1, -1, -1 };
        float _start = -1, _below = -1, _now;

        public AttackWatch(Battlefield field, byte team) { _field = field; _team = team; }

        /// <summary>매 틱 뒤에 부른다. tick = 지금까지 돈 틱 수.</summary>
        public void Observe(int tick)
        {
            _now = tick * SimTime.TickSeconds;
            if (tick % IntervalTicks == 0)
            {
                int moving = 0;
                foreach (var u in _field.Units())
                    if (u.Team == _team && !u.Stats.IsScout && !TeamAi.IsWorker(u) && u.Order.Kind == OrderKind.AttackMove && !Garrisoned(u.Strategy)) moving++;
                if (moving >= TeamAi.AttackArmySize) { if (_start < 0) _start = _now; _below = -1; }
                else if (_start >= 0)
                {
                    if (_below < 0) _below = _now;
                    else if (_now - _below > EndAfterSeconds) { _attacks.Add(_below - _start); _start = _below = -1; }
                }
            }
            for (int i = 0; i < GapMinutes.Length; i++)
                if (tick == (int)math.round(GapMinutes[i] * 60f / SimTime.TickSeconds))
                {
                    _gaps[i] = MainGap();
                    _stores[i] = _field.BuildingsOf(_team).Select(_field.BuildingOf).Count(b => b.Kind == BuildingKind.Storehouse && b.Complete);
                    _guards[i] = _field.Units().Count(u => u.Team == _team && Garrisoned(u.Strategy));
                }
        }

        float MainGap()
        {
            var sources = _field.SupplySourcesOf(_team);
            float gap = float.NaN;
            int most = 0;
            foreach (var squad in _field.SquadsOf(_team).Squads)
            {
                int moving = squad.Units.Count(Attacking);
                if (moving <= most || sources.Count == 0 || !(_field.SquadCenter(squad) is float2 center)) continue;
                most = moving;
                gap = sources.Min(s => math.distance(s.Position, center) - s.Radius);
            }
            return gap;
        }

        bool Attacking(Entity u) => _field.IsAlive(u) && _field.OrderOf(u).Kind == OrderKind.AttackMove && !Garrisoned(_field.StrategyOf(u));

        /// <summary>주둔(요충지·전선 저장소 수비대). HeldPoint 는 요충지를 지나가기만 해도 붙어서 쓰지 않는다.</summary>
        static bool Garrisoned(in UnitStrategy s) => s.HasGarrison;

        public string Cells()
        {
            var all = new List<float>(_attacks);
            if (_start >= 0) all.Add((_below >= 0 ? _below : _now) - _start);
            string F(float v) => float.IsNaN(v) ? "-" : v.ToString("0", CultureInfo.InvariantCulture);
            string N(int[] v) => string.Join("/", v.Select(x => x < 0 ? "-" : x.ToString()));
            return $" {all.Count} | {(all.Count == 0 ? "-" : F(all.Average()))} | {(all.Count == 0 ? "-" : F(all.Max()))} | {(_start >= 0 && _below < 0 ? "예" : "아니요")} | "
                   + string.Join(" | ", _gaps.Select(F)) + $" | {N(_stores)} | {N(_guards)} |";
        }
    }
}
