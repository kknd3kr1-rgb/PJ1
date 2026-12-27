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
    /// 측정용 (기획·밸런스 2026-12-27, 세션 5): 한 팀의 주둔이 어디에 묶였는지와, 보급 밖 병력이 기다리는 중인지·곧장 공격 중인지·굶는지를 <see cref="EverySeconds"/> 초마다 센다.
    /// 읽기만 하고 판에는 손대지 않는다.
    /// </summary>
    sealed class SupplyWatch
    {
        public const int EverySeconds = 5;

        /// <summary>보급 끝에서 이 거리 안이면 기다리는 중으로 본다 (전진 지점은 보급 끝 + 15m).</summary>
        public const float WaitReach = 25f;

        /// <summary>곧장 공격 중인 병력이 이만큼은 있어야 공격하는 부대로 센다.</summary>
        public const int MinSquad = 4;

        public const string Header = " 요충지 주둔 평균/최대 | 전선 저장소 주둔 평균/최대 | 전선 저장소 한 곳 최대 | 전선 한 곳 12기 넘은 때 % | 파수 평균/보낸 합 | 보급 밖 %: 기다림/곧장 공격/그 밖 | 곧장 공격 부대 평균/최대 | 수레 없는 보급 밖 평균/최대 | 굶은 병력 최대 | 굶은 병력×분 | 나간 부대 식량 % 평균/최저 |";
        public const string Rule = "---|---|---|---|---|---|---|---|---|---|---|";
        public static readonly string Note = $"요충지·전선 저장소 주둔, 보급 밖 관련 열은 {EverySeconds}초마다 센 값이고, 평균은 전투 병력이 있던 때의 평균이다. 요충지 = 주둔 자리가 요충지인 병력, 전선 저장소 = 파수를 뺀 나머지 주둔. "
            + $"보급 밖 % = 전투 병력 가운데 (파수·주둔은 뺌). 기다림 = 보급 끝에서 {WaitReach:0}m 안 (지나가는 중인 병력도 들어감), 곧장 공격 = 더 멀리서 공격 이동 중이거나 싸우는 중, 그 밖 = 더 멀리서 돌아오거나 물러나거나 서 있음. "
            + $"곧장 공격 부대 = 그런 병력이 {MinSquad}기 이상인 부대 수. 수레 없는 보급 밖 = 맡은 수레가 한 대도 없는 부대와 부대 밖의 보급 밖 병력 (기다림 포함). 나간 부대 식량 = 보급 밖 병력이 있는 부대들의 식량 ÷ 최대 식량.\n";

        readonly Battlefield _field;
        readonly byte _team;
        readonly Func<IEnumerable<Entity>> _sentries;
        readonly int _every = (int)math.round(EverySeconds / SimTime.TickSeconds);

        int _samples, _armySamples, _foodSamples, _crowded;
        int _strategicMax, _frontMax, _frontSpotMax, _squadsMax, _noCartMax, _starvingMax;
        long _strategicSum, _frontSum, _sentrySum, _squadsSum, _noCartSum, _starvingSum;
        double _waitSum, _directSum, _otherSum, _foodSum, _foodMin = double.NaN;

        /// <param name="sentries">지금 본진 파수인 유닛들 (<see cref="TeamAi.SentryUnits"/>).</param>
        public SupplyWatch(Battlefield field, byte team, Func<IEnumerable<Entity>> sentries) { _field = field; _team = team; _sentries = sentries; }

        /// <summary>매 틱 뒤에 부른다. tick = 지금까지 돈 틱 수.</summary>
        public void Observe(int tick)
        {
            if (tick % _every == 0) Sample();
        }

        public void Sample()
        {
            _samples++;
            var sentries = new HashSet<Entity>(_sentries());
            var strategic = _field.Strategic?.Points.Select(p => p.Position).ToList() ?? new List<float2>();
            var sources = _field.SupplySourcesOf(_team);
            var roster = _field.SquadsOf(_team);
            var carts = new HashSet<int>();
            foreach (var c in _field.SupplyCartsOf(_team)) if (_field.CartSquad(c) is int s) carts.Add(s);

            int army = 0, onPoint = 0, onSentry = 0, front = 0, wait = 0, direct = 0, other = 0, noCart = 0, starving = 0;
            var spots = new Dictionary<float2, int>();
            var directBySquad = new Dictionary<int, int>();
            var outSquads = new HashSet<int>();
            foreach (var u in _field.Units().Where(u => u.Team == _team))
            {
                if (u.Stats.IsScout || TeamAi.IsWorker(u)) continue;
                army++;
                if (u.Strategy.Starving) starving++;
                if (sentries.Contains(u.Entity)) { onSentry++; continue; }
                if (u.Strategy.HasGarrison)
                {
                    var at = u.Strategy.GarrisonPoint;
                    if (strategic.Any(p => math.distancesq(p, at) < 0.01f)) onPoint++;
                    else { front++; spots.TryGetValue(at, out int n); spots[at] = n + 1; }
                    continue;
                }
                if (!u.Strategy.OutOfSupply) continue;
                int? squad = roster.SquadOf(u.Entity);
                if (squad is int q) outSquads.Add(q);
                if (!(squad is int c) || !carts.Contains(c)) noCart++;
                float gap = float.MaxValue;
                foreach (var s in sources) gap = math.min(gap, math.distance(s.Position, u.Position) - s.Radius);
                if (gap <= WaitReach) wait++;
                else if (!u.Order.Retreating && !u.Order.Returning && (u.Order.Kind == OrderKind.AttackMove || u.Combat.Target != Entity.Null))
                {
                    direct++;
                    if (squad is int d) { directBySquad.TryGetValue(d, out int n); directBySquad[d] = n + 1; }
                }
                else other++;
            }

            int spot = spots.Count == 0 ? 0 : spots.Values.Max();
            int attacking = directBySquad.Values.Count(n => n >= MinSquad);
            _strategicMax = math.max(_strategicMax, onPoint);
            _frontMax = math.max(_frontMax, front);
            _frontSpotMax = math.max(_frontSpotMax, spot);
            if (spot > 12) _crowded++;
            _squadsMax = math.max(_squadsMax, attacking);
            _noCartMax = math.max(_noCartMax, noCart);
            _starvingMax = math.max(_starvingMax, starving);
            _starvingSum += starving;
            if (army > 0)
            {
                _armySamples++;
                _strategicSum += onPoint;
                _frontSum += front;
                _sentrySum += onSentry;
                _squadsSum += attacking;
                _noCartSum += noCart;
                _waitSum += 100.0 * wait / army;
                _directSum += 100.0 * direct / army;
                _otherSum += 100.0 * other / army;
            }
            double food = 0, room = 0;
            foreach (int s in outSquads) { food += roster.Squads[s].Food; room += roster.Squads[s].FoodCapacity; }
            if (room > 0)
            {
                double share = 100.0 * food / room;
                _foodSamples++;
                _foodSum += share;
                if (!(share >= _foodMin)) _foodMin = share;   // NaN 이면 처음 값
            }
        }

        /// <param name="sentriesSent">파수로 보낸 유닛 수의 합 (<see cref="TeamAi.SentriesSent"/>).</param>
        public string Cells(int sentriesSent)
        {
            double n = Math.Max(1, _armySamples);
            string F(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
            return $" {F(_strategicSum / n)}/{_strategicMax} | {F(_frontSum / n)}/{_frontMax} | {_frontSpotMax} | {F(100.0 * _crowded / Math.Max(1, _samples), "0")} | {F(_sentrySum / n)}/{sentriesSent}"
                   + $" | {F(_waitSum / n, "0")}/{F(_directSum / n, "0")}/{F(_otherSum / n, "0")} | {F(_squadsSum / n)}/{_squadsMax} | {F(_noCartSum / n)}/{_noCartMax}"
                   + $" | {_starvingMax} | {F(_starvingSum * EverySeconds / 60.0)} | {(_foodSamples == 0 ? "-" : $"{F(_foodSum / _foodSamples, "0")}/{F(_foodMin, "0")}")} |";
        }
    }

    public class SupplyWatchTests
    {
        static readonly float2 Home = new float2(-150, 0);

        static Battlefield Field()
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, food: 50f);   // 수레가 나오지 않게 (본진 몫보다 적음)
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            return field;
        }

        static List<Entity> Add(Battlefield field, float2 at, int count, int? squad)
        {
            var added = new List<Entity>();
            for (int i = 0; i < count; i++)
            {
                var u = field.Spawn(UnitCatalog.Swordsman, 0, at + new float2(i % 4, i / 4) * 1.2f);
                if (squad is int s) field.SquadsOf(0).EnlistNew(u, q => q.Index == s);
                added.Add(u);
            }
            field.Stop(added);   // 부대로 걸어가는 합류 명령을 지운다
            return added;
        }

        static string[] Row(SupplyWatch watch, int sent = 0) => watch.Cells(sent).Trim().TrimEnd('|').Split('|').Select(c => c.Trim()).ToArray();

        [Test]
        public void 칸_수가_머리글과_맞고_빈_판도_적는다()
        {
            using var field = Field();
            var watch = new SupplyWatch(field, 0, () => Array.Empty<Entity>());
            watch.Sample();
            int columns = SupplyWatch.Header.Count(c => c == '|');
            Assert.That(Row(watch).Length, Is.EqualTo(columns));
            Assert.That(SupplyWatch.Rule.Count(c => c == '|'), Is.EqualTo(columns));
            Assert.That(Row(watch).Last(), Is.EqualTo("-"), "나간 부대가 없으면 식량은 빈칸");
        }

        [Test]
        public void 보급_밖_병력을_기다림과_곧장_공격으로_나누고_수레가_없으면_따로_센다()
        {
            using var field = Field();
            float edge = Home.x + BuildingCatalog.CommandCenter.SupplyRadius;
            Add(field, new float2(edge + 12f, 0), 8, squad: 0);
            var far = Add(field, new float2(edge + 90f, 0), 8, squad: 1);
            Add(field, Home + new float2(12, 0), 4, squad: null);   // 보급 안
            field.IssueAttackMove(far, new float2(150, 0));
            for (int i = 0; i < EconomyRules.SupplyIntervalTicks * 2; i++) field.Tick();
            var watch = new SupplyWatch(field, 0, () => Array.Empty<Entity>());
            watch.Sample();
            var row = Row(watch);
            Assert.That(row[5], Is.EqualTo("40/40/0"), "20기 가운데 8기씩");
            Assert.That(row[6], Is.EqualTo("1.0/1"));
            Assert.That(row[7], Is.EqualTo("16.0/16"));
            Assert.That(row[10], Is.Not.EqualTo("-"));
        }

        [Test]
        public void 주둔을_요충지와_전선_저장소와_파수로_나눈다()
        {
            using var field = Field();
            var point = new float2(0, 60);
            field.Strategic = new StrategicPoints(new[] { new StrategicPoint(0, StrategicKind.HighGround, point, 2) });
            var store = Home + new float2(60, 0);
            foreach (var u in Add(field, point, 5, squad: null)) field.SetGarrison(u, point);
            foreach (var u in Add(field, store, 13, squad: null)) field.SetGarrison(u, store);
            var sentry = Add(field, Home + new float2(0, 100), 1, squad: null);
            field.SetGarrison(sentry[0], field.PositionOf(sentry[0]));
            var watch = new SupplyWatch(field, 0, () => sentry);
            watch.Sample();
            var row = Row(watch, sent: 3);
            Assert.That(row.Take(5), Is.EqualTo(new[] { "5.0/5", "13.0/13", "13", "100", "1.0/3" }));
            Assert.That(row[5], Is.EqualTo("0/0/0"), "주둔·파수는 보급 밖으로 세지 않는다");
        }
    }
}
