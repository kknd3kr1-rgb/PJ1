using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (기획·밸런스 2026-12-27, 세션 4): 한 팀의 부상 회복(설계 13-4)이 얼마나 쓰이는지와, 후퇴(13-16)한 부대가 살아남아 몇 기로 다시 나가는지 센다.
    /// 읽기만 하고 판에는 손대지 않는다.
    /// </summary>
    sealed class RecoveryWatch
    {
        /// <summary>후퇴를 시작하고 이만큼 뒤에 살아 있는지 본다 (AI 가 쉬는 시간과 같다).</summary>
        public const float CheckSeconds = SquadRules.AiRetreatRestSeconds;

        public const string Header = " 회복 ÷ 잃은 체력 % (회복/잃음) | 회복 식량 ÷ 모은 식량 % | 후퇴 60초 뒤 생존/보급 안 % (후퇴 인원) | 후퇴 뒤 다시 나간 인원 평균/최소 (나감/후퇴) |";
        public const string Rule = "---|---|---|---|";
        public static readonly string Note = "회복·잃은 체력 = 전투 병력(정찰·수레 뺌)의 체력을 1초마다 견줘 늘어난 합과 줄어든 합, 죽으면 남아 있던 체력을 잃은 것으로 센다 (진 팀이 끝날 때 한꺼번에 없어지는 병력은 뺌). "
            + $"회복 식량 = 회복한 체력 × {EconomyRules.RecoveryFoodPerHp.ToString(CultureInfo.InvariantCulture)}. 후퇴 {CheckSeconds:0}초 뒤 = 물러난 병력 가운데 그때 살아 있는 비율과 보급 안에 있는 비율 (판이 먼저 끝난 후퇴는 뺌). "
            + "다시 나간 인원 = 물러난 부대가 그 뒤 처음 보급 밖으로 공격 이동할 때 그 명령을 받은 병력 수 (새로 채워진 병력도 들어감, 주둔·합류·제자리로 돌아오기는 뺌, 보급 밖으로 나가는 본진 방어는 들어감). ";

        sealed class Case
        {
            public int Tick, Squad, Start, Alive, InSupply, Sortie;
            public bool Checked, Closed;
            public List<Entity> Units;
        }

        readonly Battlefield _field;
        readonly byte _team;
        readonly int _second = (int)math.round(1f / SimTime.TickSeconds), _check = (int)math.round(CheckSeconds / SimTime.TickSeconds);
        readonly Dictionary<int, int> _ready = new();
        readonly List<Case> _cases = new();
        Dictionary<Entity, float> _last = new();

        public double Healed { get; private set; }
        public double Lost { get; private set; }

        public RecoveryWatch(Battlefield field, byte team) { _field = field; _team = team; }

        /// <summary>매 틱 뒤에 부른다. tick = 지금까지 돈 틱 수.</summary>
        public void Observe(int tick)
        {
            if (_field.GameOver) return;   // 진 팀의 남은 병력은 규칙으로 없어진다
            WatchRetreats(tick);
            if (tick % _second == 0) SampleHealth();
        }

        void SampleHealth()
        {
            var now = new Dictionary<Entity, float>(_last.Count);
            foreach (var u in _field.Units())
            {
                if (u.Team != _team || u.Stats.IsScout || u.Strategy.IsCart || TeamAi.IsWorker(u)) continue;
                float hp = math.max(0f, _field.HealthOf(u.Entity));
                now[u.Entity] = hp;
                if (!_last.TryGetValue(u.Entity, out float old)) continue;
                if (hp > old) Healed += hp - old;
                else Lost += old - hp;
            }
            foreach (var (unit, hp) in _last)
                if (!now.ContainsKey(unit)) Lost += hp;
            _last = now;
        }

        void WatchRetreats(int tick)
        {
            var squads = _field.SquadsOf(_team).Squads;
            foreach (var squad in squads)
            {
                if (_ready.TryGetValue(squad.Index, out int before) && squad.RetreatReadyTick > before)
                {
                    var units = squad.Units.Where(u => _field.IsAlive(u) && _field.OrderOf(u).Retreating).ToList();
                    foreach (var old in _cases) if (old.Squad == squad.Index) old.Closed = true;   // 나가기 전에 또 물러났다
                    if (units.Count > 0) _cases.Add(new Case { Tick = tick, Squad = squad.Index, Start = units.Count, Units = units });
                }
                _ready[squad.Index] = squad.RetreatReadyTick;
            }
            foreach (var c in _cases)
            {
                if (!c.Checked && tick - c.Tick >= _check)
                {
                    c.Checked = true;
                    c.Alive = c.Units.Count(_field.IsAlive);
                    c.InSupply = c.Units.Count(u => _field.IsAlive(u) && !_field.StrategyOf(u).OutOfSupply);
                }
                if (c.Closed) continue;
                if (!c.Units.Any(_field.IsAlive)) { c.Closed = true; continue; }   // 모두 죽었다
                if (!c.Units.Any(GoingOut)) continue;
                c.Sortie = squads[c.Squad].Units.Union(c.Units).Count(GoingOut);
                c.Closed = true;
            }
        }

        /// <summary>보급 밖으로 공격 이동하는 중인지.</summary>
        bool GoingOut(Entity unit)
        {
            if (!_field.IsAlive(unit)) return false;
            var order = _field.OrderOf(unit);
            if (order.Kind != OrderKind.AttackMove || order.Joining || order.Returning || order.Sally || _field.StrategyOf(unit).HasGarrison) return false;
            foreach (var s in _field.SupplySourcesOf(_team))
                if (math.distancesq(s.Position, order.Slot) <= s.Radius * s.Radius) return false;
            return true;
        }

        public string Cells()
        {
            string F(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
            string P(double part, double all, string f = "0.0") => all > 0 ? F(100.0 * part / all, f) : "-";
            var done = _cases.Where(c => c.Checked).ToList();
            int start = done.Sum(c => c.Start);
            var out_ = _cases.Where(c => c.Sortie > 0).Select(c => c.Sortie).ToList();
            return $" {P(Healed, Lost)} ({F(Healed, "0")}/{F(Lost, "0")}) | {P(Healed * EconomyRules.RecoveryFoodPerHp, _field.EconomyOf(_team)?.Produced ?? 0f)}"
                   + $" | {P(done.Sum(c => c.Alive), start, "0")}/{P(done.Sum(c => c.InSupply), start, "0")} ({start})"
                   + $" | {(out_.Count == 0 ? "-" : $"{F(out_.Average())}/{out_.Min()}")} ({out_.Count}/{_cases.Count}) |";
        }
    }

    public class RecoveryWatchTests
    {
        static (Battlefield Field, List<Entity> Units) Setup(float2 at, int count)
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, food: 50f);   // 수레가 나오지 않게 (본진 몫보다 적음)
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            var units = Enumerable.Range(0, count).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i * 1.5f, 0))).ToList();
            foreach (var u in units) field.SquadsOf(0).EnlistNew(u, s => s.Index == 0);
            return (field, units);
        }

        static void SetHealth(Battlefield field, Entity unit, float hp) => field.EntityManager.SetComponentData(unit, new Health { Value = hp });

        static int Run(Battlefield field, RecoveryWatch watch, int tick, float seconds)
        {
            for (int end = tick + (int)math.round(seconds / SimTime.TickSeconds); tick < end;)
            {
                field.Tick();
                watch.Observe(++tick);
            }
            return tick;
        }

        static string[] Row(RecoveryWatch watch) => watch.Cells().Trim().TrimEnd('|').Split('|').Select(c => c.Trim()).ToArray();

        [Test]
        public void 칸_수가_머리글과_맞고_빈_판도_적는다()
        {
            var (field, _) = Setup(new float2(10, 0), 1);
            using var __ = field;
            var watch = new RecoveryWatch(field, 0);
            watch.Observe(0);
            int columns = RecoveryWatch.Header.Count(c => c == '|');
            Assert.That(RecoveryWatch.Rule.Count(c => c == '|'), Is.EqualTo(columns));
            var row = Row(watch);
            Assert.That(row.Length, Is.EqualTo(columns));
            Assert.That(row[0], Is.EqualTo("- (0/0)"));
            Assert.That(row[2], Is.EqualTo("-/- (0)"));
            Assert.That(row[3], Is.EqualTo("- (0/0)"));
        }

        [Test]
        public void 회복한_체력과_죽으며_잃은_체력을_센다()
        {
            var (field, units) = Setup(new float2(10, 0), 2);
            using var _ = field;
            float half = UnitCatalog.Swordsman.Stats.MaxHp * 0.5f;
            SetHealth(field, units[0], half);
            var watch = new RecoveryWatch(field, 0);
            watch.Observe(0);
            int tick = Run(field, watch, 0, 30f);
            Assert.That(watch.Healed, Is.GreaterThan(0));
            Assert.That(watch.Healed, Is.EqualTo(field.HealthOf(units[0]) - half).Within(1e-2));
            Assert.That(watch.Lost, Is.EqualTo(0));
            float left = field.HealthOf(units[0]);
            SetHealth(field, units[0], 0f);
            Run(field, watch, tick, 2f);
            Assert.That(watch.Lost, Is.EqualTo(left).Within(1e-2), "남아 있던 체력만큼 잃음");
        }

        [Test]
        public void 후퇴한_부대의_생존과_다시_나간_인원을_센다()
        {
            var (field, units) = Setup(new float2(100, 0), 4);
            using var _ = field;
            var watch = new RecoveryWatch(field, 0);
            watch.Observe(0);
            Assert.That(field.Retreat(0, 0), Is.EqualTo(RetreatResult.Ok));
            int tick = Run(field, watch, 0, 10f);
            SetHealth(field, units[0], 0f);
            tick = Run(field, watch, tick, 55f);
            Assert.That(Row(watch)[2], Is.EqualTo("75/75 (4)"), "4기 가운데 1기 죽고 3기는 보급 안");
            Assert.That(Row(watch)[3], Is.EqualTo("- (0/1)"), "아직 나가지 않음");
            field.IssueAttackMove(units.Skip(1).ToList(), new float2(15, 0));
            tick = Run(field, watch, tick, 0.5f);
            Assert.That(Row(watch)[3], Is.EqualTo("- (0/1)"), "보급 안으로 움직이는 것은 나간 것이 아님");
            field.IssueAttackMove(units.Skip(1).ToList(), new float2(120, 0));
            Run(field, watch, tick, 0.5f);
            Assert.That(Row(watch)[3], Is.EqualTo("3.0/3 (1/1)"));
        }
    }
}
