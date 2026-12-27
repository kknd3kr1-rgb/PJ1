using System.Globalization;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (기획·밸런스 2026-12-26): AI 한 판의 흐름을 <see cref="EveryMinutes"/> 분마다와 끝날 때 적는다.
    /// econ7 의 긴 판에서 언제 기울었는지, 앞선 쪽이 적 사령부까지 갔는지를 끝난 뒤 값만으로는 알 수 없어서 만들었다.
    /// </summary>
    sealed class ArmyTimeline
    {
        public const int EveryMinutes = 5;

        /// <summary>주둔·합류 중인 병력을 빼고 이만큼 있는 부대만 거리를 잰다.</summary>
        public const int MinSquad = 12;

        public const string Title = "## 5분마다의 흐름\n\n"
            + "전투 병력 = 정찰·일꾼 빼고, 주둔 포함. 공격 이동 = 주둔 빼고. 적 사령부까지 = 주둔·합류 중인 병력을 빼고 12명 이상인 부대 가운데 가장 가까운 부대의 가운데에서 잰 거리(m), - = 그런 부대나 적 사령부가 없음. "
            + "사령부 체력 = 가장 튼튼한 것, 0 = 사령부 없음. 만든·잃은 병력은 그때까지의 합계.\n\n"
            + "| 시드 | 자리 | 분 | 팀 | 난이도 | 전투 병력 | 공격 이동 | 주둔 | 적 사령부까지 m | 사령부 체력 | 만든 병력 | 잃은 병력 |\n"
            + "|---|---|---|---|---|---|---|---|---|---|---|---|\n";

        readonly Battlefield _field;
        readonly string _seat;
        readonly string[] _names;
        readonly StringBuilder _rows = new();
        readonly int _every = (int)math.round(EveryMinutes * 60f / SimTime.TickSeconds);
        int _last = -1;

        /// <param name="seat">줄 앞에 적을 "시드 | 자리".</param>
        /// <param name="names">팀별 난이도 이름.</param>
        public ArmyTimeline(Battlefield field, string seat, string[] names) { _field = field; _seat = seat; _names = names; }

        /// <summary>매 틱 뒤에 부른다. tick = 지금까지 돈 틱 수.</summary>
        public void Observe(int tick)
        {
            if (tick % _every == 0) Sample(tick);
        }

        /// <summary>끝날 때의 값까지 넣은 줄들.</summary>
        public string Finish(int tick)
        {
            if (tick != _last) Sample(tick);
            return _rows.ToString();
        }

        void Sample(int tick)
        {
            _last = tick;
            var units = _field.Units();
            string minute = (tick * SimTime.TickSeconds / 60f).ToString("0.0", CultureInfo.InvariantCulture);
            for (byte t = 0; t < _names.Length; t++)
            {
                int army = 0, attacking = 0, posted = 0;
                foreach (var u in units)
                {
                    if (u.Team != t || u.Stats.IsScout || TeamAi.IsWorker(u)) continue;
                    army++;
                    if (u.Strategy.HasGarrison) posted++;
                    else if (u.Order.Kind == OrderKind.AttackMove) attacking++;
                }
                float gap = NearestSquad(t);
                var e = _field.EconomyOf(t);
                _rows.Append($"| {_seat} | {minute} | {t} | {_names[t]} | {army} | {attacking} | {posted} | {(float.IsNaN(gap) ? "-" : Whole(gap))} | {Whole(CommandHp(t))} | {e.UnitsTrained} | {e.UnitsLost} |\n");
            }
        }

        static string Whole(float v) => v.ToString("0", CultureInfo.InvariantCulture);

        float NearestSquad(byte team)
        {
            var goals = _field.AllBuildingEntities().Where(b => _field.TeamOf(b) != team && _field.BuildingOf(b).Kind == BuildingKind.CommandCenter)
                .Select(b => _field.PositionOf(b)).ToList();
            float best = float.NaN;
            foreach (var squad in _field.SquadsOf(team).Squads)
            {
                // 떼어 보낸 수비대와 아직 합류하러 가는 병력은 부대에 남아 있어도 뺀다 (가운데가 뒤로 끌린다)
                var main = squad.Units.Where(u => _field.IsAlive(u) && !_field.StrategyOf(u).HasGarrison && !_field.IsJoining(u)).Select(u => _field.PositionOf(u)).ToList();
                if (goals.Count == 0 || main.Count < MinSquad) continue;
                var center = float2.zero;
                foreach (var p in main) center += p;
                center /= main.Count;
                float d = goals.Min(g => math.distance(g, center));
                if (!(d >= best)) best = d;   // best 가 NaN 이면 처음 값
            }
            return best;
        }

        float CommandHp(byte team) => _field.BuildingsOf(team).Where(b => _field.BuildingOf(b).Kind == BuildingKind.CommandCenter)
            .Select(b => _field.EntityManager.GetComponentData<Health>(b).Value).DefaultIfEmpty(0f).Max();
    }

    public class ArmyTimelineTests
    {
        [Test]
        public void 흐름_표는_팀마다_한_줄이고_사령부가_부서지면_0()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 160 });
            var field = session.Battlefield;
            var line = new ArmyTimeline(field, "5 | 그대로", new[] { "보통", "쉬움" });
            session.Tick();
            line.Observe(1);
            string[][] Rows(string s) => s.Trim().Split('\n').Select(r => r.Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToArray();
            var rows = Rows(line.Finish(1));
            Assert.That(rows.Length, Is.EqualTo(2), "5분이 안 됐으니 끝날 때 한 번만");
            int columns = ArmyTimeline.Title.Trim().Split('\n').Last().Count(c => c == '|') - 1;
            foreach (var r in rows) Assert.That(r.Length, Is.EqualTo(columns));
            Assert.That(rows[1][4], Is.EqualTo("쉬움"));
            Assert.That(rows[0][9], Is.Not.EqualTo("0"), "사령부 체력");
            Assert.That(line.Finish(1).Trim().Split('\n').Length, Is.EqualTo(2), "같은 틱은 두 번 적지 않는다");

            foreach (var b in field.BuildingsOf(1)) field.EntityManager.SetComponentData(b, new Health { Value = 0f });
            session.Tick();
            session.Tick();
            var after = Rows(line.Finish(3));
            Assert.That(after.Last()[9], Is.EqualTo("0"));
        }

        [Test]
        public void 적_사령부까지_거리는_부대에_남은_수비대를_빼고_잰다()
        {
            using var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0);
            field.StartEconomy(1);
            field.SpawnBuilding(BuildingKind.CommandCenter, 1, new float2(150, 0));
            string Distance() => new ArmyTimeline(field, "0 | 그대로", new[] { "보통", "보통" }).Finish(1).Split('\n')[0].Trim('|').Split('|')[8].Trim();
            void Add(float x, int count, bool guard)
            {
                for (int i = 0; i < count; i++)
                {
                    var u = field.Spawn(UnitCatalog.Swordsman, 0, new float2(x, 0));
                    field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
                    if (guard) field.SetGarrison(u, new float2(x, 0));
                }
            }
            Add(-150f, 20, guard: true);
            Add(50f, 11, guard: false);
            Assert.That(Distance(), Is.EqualTo("-"), "수비대를 빼면 11명이라 재지 않는다");
            Add(50f, 1, guard: false);
            Assert.That(Distance(), Is.EqualTo("100"), "뒤에 남은 수비대 20명에 끌리지 않는다");
        }
    }
}
