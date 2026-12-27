using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (기획·밸런스 2026-12-27, 세션 5): AI 가 짓거나 뽑으려는데 나무·돌이 모자란 판단의 비율. AI 는 이것을 세지 않으므로
    /// 판단하기 바로 앞 틱에 <see cref="TeamAi"/> 의 다음 건물 고르기를 그대로 불러 같은 판단을 다시 해 본다 (읽기만 함).
    /// 비공개 함수를 이름으로 찾으므로, 이름이 바뀌면 만들 때 바로 오류가 난다.
    /// </summary>
    sealed class ShortageWatch
    {
        public const string Header = " 나무 모자람 % (짓기/뽑기) | 돌 모자람 % (짓기/뽑기) |";
        public const string Rule = "---|---|";
        public const string Note = "나무·돌 모자람 % = AI 판단(5초마다) 가운데 건물을 하나 더 지으려 했거나(짓기) 빈 병영·기마병영에서 뽑으려 한(뽑기) 판단에서 그 자원이 모자라던 비율. 괄호는 짓기·뽑기 각각의 비율. "
            + "짓기 = 동시 건설 자리가 남고 다음 건물이 정해졌는데 값보다 적음. 뽑기 = 식량은 되는데 다음 병종 값(못 지은 건물 몫을 남기고)보다 적음. 산성·성채·증설·연구·공성 병기·정찰병은 세지 않는다.\n";

        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        readonly Battlefield _field;
        readonly TeamAi _ai;
        readonly FieldInfo _timer = Field("_timer"), _barracksIndex = Field("_trainIndex"), _stableIndex = Field("_stableIndex");
        readonly UnitType[] _barracksOrder = (UnitType[])Field("TrainOrder").GetValue(null), _stableOrder = (UnitType[])Field("StableOrder").GetValue(null);
        readonly MethodInfo _next = Method("NextBuilding"), _front = Method("FrontStorehouseSpot"), _site = Method("FindResourceSite");
        readonly System.Collections.IDictionary _sites;

        int _judged, _builds, _trains;
        readonly int[] _short = new int[2], _buildShort = new int[2], _trainShort = new int[2];   // 0 = 나무, 1 = 돌

        public ShortageWatch(Battlefield field, TeamAi ai)
        {
            _field = field;
            _ai = ai;
            _sites = (System.Collections.IDictionary)Field("_resourceSites").GetValue(ai);
        }

        static FieldInfo Field(string name) => typeof(TeamAi).GetField(name, Hidden) ?? throw new MissingFieldException(nameof(TeamAi), name);
        static MethodInfo Method(string name) => typeof(TeamAi).GetMethod(name, Hidden) ?? throw new MissingMethodException(nameof(TeamAi), name);

        /// <summary>매 틱 바로 앞에 부른다: 이번 틱에 AI 가 판단하면 그 직전 상태로 센다.</summary>
        public void BeforeTick()
        {
            if ((float)_timer.GetValue(_ai) - SimTime.TickSeconds <= 0f) Sample();
        }

        public void Sample()
        {
            byte team = _ai.Team;
            var economy = _field.EconomyOf(team);
            if (economy == null) return;
            var buildings = _field.BuildingsOf(team).Select(b => (Entity: b, Info: _field.BuildingOf(b))).ToList();
            var center = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter && b.Info.Complete).Select(b => b.Entity).FirstOrDefault();
            if (center == Entity.Null) return;   // 사령부 재건은 세지 않는다
            var home = _field.PositionOf(center);
            bool building = false, training = false;
            var build = new bool[2];
            var train = new bool[2];
            float woodKept = 0f, stoneKept = 0f;

            if (buildings.Count(b => !b.Info.Complete || b.Info.Upgrading) < _field.BuildSlotsOf(team))
            {
                _sites.Clear();   // 한 판단 안에서만 쓰는 찾은 자리 (AI 도 판단을 시작할 때 비운다)
                bool lostLumber = buildings.Any(b => b.Info.Kind == BuildingKind.Barracks) && !buildings.Any(b => b.Info.Kind == BuildingKind.LumberCamp)
                    && _site.Invoke(_ai, new object[] { BuildingKind.LumberCamp, home }) != null;
                var next = !lostLumber && _front.Invoke(_ai, new object[] { buildings }) != null
                    ? BuildingKind.Storehouse : (BuildingKind?)_next.Invoke(_ai, new object[] { buildings, economy, home });
                _sites.Clear();
                if (next is BuildingKind kind)
                {
                    building = true;
                    var cost = BuildingCatalog.Of(kind).Cost;
                    build[0] = economy.Wood < cost.Wood;
                    build[1] = economy.Stone < cost.Stone;
                    if (!economy.CanAfford(cost)) { woodKept = cost.Wood; stoneKept = cost.Stone; }
                }
            }

            float food = economy.Food, wood = economy.Wood, stone = economy.Stone;
            bool Train(BuildingKind kind, UnitType[] order, int index)
            {
                foreach (var b in buildings)
                {
                    if (b.Info.Kind != kind || !b.Info.Complete || _field.QueueLength(b.Entity) > 0) continue;
                    var price = EconomyRules.BatchPrice(order[index++ % order.Length]);
                    if (food < price.Food + TeamAi.ArmyFoodReserve) return false;   // 식량을 모으는 중
                    training = true;
                    bool noWood = price.Wood > 0f && wood - price.Wood < woodKept, noStone = price.Stone > 0f && stone - price.Stone < stoneKept;
                    train[0] |= noWood;
                    train[1] |= noStone;
                    if (noWood || noStone) continue;
                    food -= price.Food;
                    wood -= price.Wood;
                    stone -= price.Stone;
                }
                return true;
            }
            if (Train(BuildingKind.Stable, _stableOrder, (int)_stableIndex.GetValue(_ai)))
                Train(BuildingKind.Barracks, _barracksOrder, (int)_barracksIndex.GetValue(_ai));

            if (!building && !training) return;
            _judged++;
            if (building) _builds++;
            if (training) _trains++;
            for (int i = 0; i < 2; i++)
            {
                if (build[i]) _buildShort[i]++;
                if (train[i]) _trainShort[i]++;
                if (build[i] || train[i]) _short[i]++;
            }
        }

        public string Cells()
        {
            string P(int n, int of) => of == 0 ? "-" : (100.0 * n / of).ToString("0", CultureInfo.InvariantCulture);
            string One(int i) => $"{P(_short[i], _judged)} ({P(_buildShort[i], _builds)}/{P(_trainShort[i], _trains)})";
            return $" {One(0)} | {One(1)} |";
        }
    }

    public class ShortageWatchTests
    {
        static readonly float2 Home = new float2(-100, 0);

        static (Battlefield Field, TeamAi Ai) Start(float wood, bool barracks)
        {
            var field = new Battlefield(new TerrainMap(200, 200, 2f));
            field.StartEconomy(0, food: 1000f, wood: wood, stone: 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            if (barracks) field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 30));
            return (field, new TeamAi(field, 0));
        }

        [Test]
        public void 다음_건물_값을_못_치르면_모자람으로_센다()
        {
            foreach (var (wood, expected) in new[] { (0f, "100 (100/-)"), (1000f, "0 (0/-)") })
            {
                var (field, ai) = Start(wood, barracks: false);
                using var f = field;
                var watch = new ShortageWatch(field, ai);
                watch.Sample();
                Assert.That(watch.Cells().Split('|')[0].Trim(), Is.EqualTo(expected), $"나무 {wood}");
            }
        }

        [Test]
        public void 빈_병영은_다음_병종_값도_본다()
        {
            var (field, ai) = Start(0f, barracks: true);
            using var f = field;
            var watch = new ShortageWatch(field, ai);
            watch.Sample();
            Assert.That(watch.Cells().Split('|')[0].Trim(), Is.EqualTo("100 (100/100)"));
        }

        [Test]
        public void 세어도_판이_달라지지_않고_판단마다_한_번_센다()
        {
            string Play(bool watched)
            {
                using var session = new PlaySession(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 160, PlayerAi = true });
                var field = session.Battlefield;
                var watches = session.Ais.Select(a => new ShortageWatch(field, a)).ToList();
                for (int i = 0; i < 90 * 60; i++)   // 90초
                {
                    if (watched) foreach (var w in watches) w.BeforeTick();
                    session.Tick();
                }
                if (watched) foreach (var w in watches) Assert.That(w.Cells(), Does.Not.StartWith(" -"), "판단을 하나는 셌다");
                return string.Join(" / ", new byte[] { 0, 1 }.Select(t => string.Join(",", field.EconomyOf(t).Food, field.EconomyOf(t).Wood, field.EconomyOf(t).Stone,
                    string.Join(";", field.BuildingsOf(t).Select(b => $"{field.BuildingOf(b).Kind}{field.PositionOf(b)}")), field.UnitsOf(t).Count)));
            }
            Assert.That(Play(true), Is.EqualTo(Play(false)));
        }
    }
}
