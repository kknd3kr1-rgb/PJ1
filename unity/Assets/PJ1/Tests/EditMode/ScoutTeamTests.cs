using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>정찰대 편성·"정찰 훈련" 연구·본 게임 시작 구성 (사용자 결정 2026-12-17, docs/game-design.md 7장).</summary>
    public class ScoutTeamTests
    {
        static void Run(Battlefield field, float seconds) => ScoutHelpers.Run(field, seconds);

        [Test]
        public void 정찰병은_같은_종류_팀에_상한까지_차례로_들고_넘치면_새_팀이_된다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var roster = field.ScoutsOf(0);
            Assert.That(roster.Cap, Is.EqualTo(3));

            var foot = Enumerable.Range(0, 4).Select(i => field.Spawn(UnitCatalog.Scout, 0, new float2(i * 2, 0))).ToList();
            var horse = field.Spawn(UnitCatalog.ScoutCavalry, 0, new float2(0, 10));
            foreach (var u in foot) roster.Enlist(u);
            roster.Enlist(horse);

            var teams = roster.Teams.ToList();
            Assert.That(teams.Select(t => (t.Index, t.TypeId, t.Count)), Is.EqualTo(new[]
            {
                (0, UnitCatalog.Scout.Id, 3), (1, UnitCatalog.Scout.Id, 1), (2, UnitCatalog.ScoutCavalry.Id, 1),
            }), "보병 3명 → 1-1부대, 넷째는 1-2부대, 기병은 따로 1-3부대");
            Assert.That(roster.TeamOf(foot[3]).Name, Is.EqualTo("1-2부대"));

            // 정찰 병종이 아니면 들지 않고, 일반 부대에는 정찰 병종이 들지 않는다
            var sword = field.Spawn(UnitCatalog.Swordsman, 0, new float2(10, 10));
            Assert.That(roster.Enlist(sword), Is.Null);
            Assert.That(field.SquadsOf(0).EnlistNew(foot[0], _ => true), Is.Null);
            Assert.That(field.SquadsOf(0).Unassigned, Has.No.Member(foot[0]));
        }

        [Test]
        public void 공성_병기도_특수_병종_작은_부대에_종류별로_든다()
        {
            using var field = new Battlefield(new TerrainMap(60, 60, 2f));
            var scout = field.Spawn(UnitCatalog.Scout, 0, new float2(0, 10));
            var roster = field.ScoutsOf(0);
            roster.Enlist(scout);
            var rams = Enumerable.Range(0, ScoutRules.SiegeTeamCap + 1).Select(i => field.SpawnSiege(SiegeKind.Ram, 0, new float2(i * 3 - 9, 0))).ToList();
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, new float2(0, -10));

            Assert.That(roster.AllTeams.Select(t => (t.Name, t.TypeName, t.Count)), Is.EqualTo(new[]
            {
                ("1-1부대", "정찰병", 1), ("1-2부대", "충차", ScoutRules.SiegeTeamCap), ("1-3부대", "충차", 1), ("1-4부대", "투석기", 1),
            }));
            Assert.That(roster.Teams.Select(t => t.Index), Is.EqualTo(new[] { 0 }), "정찰 AI 는 공성 병기를 보지 않는다");
            Assert.That(field.SquadsOf(0).Unassigned, Has.No.Member(catapult));
            Assert.That(roster.TeamOf(rams[0]).Units, Is.EquivalentTo(rams.Take(ScoutRules.SiegeTeamCap)));
        }

        [Test]
        public void 정찰대는_9팀까지이고_빈_팀_번호는_다시_쓴다()
        {
            using var field = new Battlefield(new TerrainMap(80, 80, 2f));
            var roster = field.ScoutsOf(0);
            var units = Enumerable.Range(0, 28).Select(i => field.Spawn(UnitCatalog.Scout, 0, new float2(i % 10 * 2, i / 10 * 2))).ToList();
            foreach (var u in units) roster.Enlist(u);
            Assert.That(roster.Teams.Count(), Is.EqualTo(ScoutRules.MaxTeams));
            Assert.That(roster.TeamOf(units[27]), Is.Null, "9팀 × 3명 = 27명이 넘으면 팀에 못 듦");
        }

        [Test]
        public void 정찰병은_기마병영에서_뽑아_팀에_들고_자리가_없으면_식량을_쓰지_않는다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var economy = field.StartEconomy(0, food: 400f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-30, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(30, 0));
            var roster = field.ScoutsOf(0);
            for (int i = 0; i < ScoutRules.MaxTeams * roster.Cap - 1; i++)   // 한 자리만 남김
                roster.Enlist(field.Spawn(UnitCatalog.Scout, 0, new float2(i % 10 * 2 - 10, i / 10 * 2 + 20)));
            Assert.That(field.Train(barracks, UnitCatalog.ScoutCavalry), Is.EqualTo(TrainResult.SpecialFull), "남은 자리는 보병 정찰대 것");
            Assert.That(field.Train(barracks, UnitCatalog.Scout), Is.EqualTo(TrainResult.Ok));
            float food = economy.Food;
            Assert.That(field.Train(barracks, UnitCatalog.Scout), Is.EqualTo(TrainResult.SpecialFull), "대기열의 한 명이 마지막 자리");
            Assert.That(economy.Food, Is.EqualTo(food));
            ScoutHelpers.Run(field, EconomyRules.UnitCost(UnitCatalog.Scout).Seconds + 2f);
            Assert.That(roster.Teams.Sum(t => t.Count), Is.EqualTo(ScoutRules.MaxTeams * roster.Cap));
        }

        [Test]
        public void 정찰_훈련_연구는_사령부_대기열에서_한_번에_하나씩_상한을_올린다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            var cc = field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-30, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(30, 0));
            Assert.That(field.ResearchScoutTraining(barracks), Is.EqualTo(TrainResult.WrongBuilding));

            float food = field.EconomyOf(0).Food;
            Assert.That(field.ResearchScoutTraining(cc), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.EconomyOf(0).Food, Is.EqualTo(food - ScoutRules.TrainingCost(1).Food).Within(0.01f));
            Assert.That(field.ResearchScoutTraining(cc), Is.EqualTo(TrainResult.AlreadyResearched), "진영 전체에 한 번에 하나");
            Assert.That(field.QueuedName(0, Battlefield.ScoutTrainingResearchId), Is.EqualTo("정찰 훈련 1단계"));

            Run(field, ScoutRules.TrainingSeconds(1) + 1f);
            var roster = field.ScoutsOf(0);
            Assert.That(roster.TrainingLevel, Is.EqualTo(1));
            Assert.That(roster.Cap, Is.EqualTo(5));

            Assert.That(field.ResearchScoutTraining(cc), Is.EqualTo(TrainResult.Ok));
            Run(field, ScoutRules.TrainingSeconds(2) + 1f);
            Assert.That(field.ResearchScoutTraining(cc), Is.EqualTo(TrainResult.Ok));
            Run(field, ScoutRules.TrainingSeconds(3) + 1f);
            Assert.That(roster.Cap, Is.EqualTo(10));
            Assert.That(field.ResearchScoutTraining(cc), Is.EqualTo(TrainResult.AlreadyResearched), "최고 단계");
        }

        [Test]
        public void 훈련한_정찰병은_부대가_아니라_정찰대로_간다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-20, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 0));
            var stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(0, 24));
            Assert.That(field.Train(stable, UnitCatalog.Scout), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.Train(barracks, UnitCatalog.Swordsman), Is.EqualTo(TrainResult.Ok));
            Run(field, EconomyRules.UnitCost(UnitCatalog.Scout).Seconds + EconomyRules.UnitCost(UnitCatalog.Swordsman).Seconds + 2f);

            var scout = field.UnitsOf(0).Single(field.IsScoutUnit);
            var swords = field.UnitsOf(0).Where(u => field.TypeOf(u).Id == UnitCatalog.Swordsman.Id).ToList();
            Assert.That(swords.Count, Is.EqualTo(EconomyRules.BatchSize), "검병은 4기 묶음, 정찰병은 한 기");
            var sword = swords[0];
            Assert.That(field.ScoutsOf(0).TeamOf(scout)?.Index, Is.EqualTo(0));
            Assert.That(field.SquadsOf(0).SquadOf(scout), Is.Null);
            Assert.That(field.SquadsOf(0).SquadOf(sword), Is.Not.Null);
        }

        [Test]
        public void 본_게임은_사령부_일꾼_숙소_정찰대_2팀으로_시작하고_AI_는_정찰대를_팀째로_보낸다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 3, Teams = 2, MapCells = 200 });
            var field = session.Battlefield;
            for (byte t = 0; t < 2; t++)
            {
                var units = field.UnitsOf(t);
                Assert.That(field.CountBuildings(t, BuildingKind.Lodge, completeOnly: true), Is.EqualTo(EconomySetup.StartLodges));
                Assert.That(units.Count(u => field.TypeOf(u).Id == UnitCatalog.Scout.Id), Is.EqualTo(3));
                Assert.That(units.Count(u => field.TypeOf(u).Id == UnitCatalog.ScoutCavalry.Id), Is.EqualTo(3));
                Assert.That(units.Count, Is.EqualTo(6), "정찰대뿐 (일꾼·전투 병력 없음)");
                Assert.That(field.BuildingsOf(t).Count(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter), Is.EqualTo(1));
                var teams = field.ScoutsOf(t).Teams.ToList();
                Assert.That(teams.Select(x => (x.Mounted, x.Count)), Is.EqualTo(new[] { (false, 3), (true, 3) }));
                Assert.That(field.SquadsOf(t).Squads.All(s => s.Count == 0));
            }

            for (int i = 0; i < 60 * 3; i++) session.Tick();
            var ai = field.ScoutsOf(1).Teams.ToList();
            Assert.That(ai.All(team => team.Units.All(u => field.StrategyOf(u).AutoExplore)), "AI 는 정찰대를 팀째로 자동 탐색 (본대가 없어도)");
            var horse = ai.Single(x => x.Mounted).Units.Select(field.PositionOf).ToList();
            float spread = horse.Max(a => horse.Max(b => math.distance(a, b)));
            Assert.That(spread, Is.LessThan(15f), "같은 정찰대는 함께 움직임");
        }
    }
}
