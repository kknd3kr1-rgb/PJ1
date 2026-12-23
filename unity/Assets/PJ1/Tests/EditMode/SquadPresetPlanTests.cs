using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>게임 시작 전 부대 프리셋 지정 (사용자 요청 2026-12-14).</summary>
    public class SquadPresetPlanTests
    {
        [Test]
        public void 수를_바꾸면_0기와_200기_사이에_머물고_다_빼면_없어진다()
        {
            var p = SquadPresetPlan.Change(null, "archer", 10);
            Assert.That(p.Name, Is.EqualTo("궁병10"));
            p = SquadPresetPlan.Change(p, "swordsman", 500);
            Assert.That(p.CountFor("swordsman"), Is.EqualTo(190));
            Assert.That(p.Total, Is.EqualTo(SquadRoster.MaxSquadSize));
            Assert.That(p.Validate(), Is.Null);
            p = SquadPresetPlan.Change(p, "swordsman", -500);
            Assert.That(p.Name, Is.EqualTo("궁병10"));
            Assert.That(SquadPresetPlan.Change(p, "archer", -10), Is.Null);
            Assert.That(SquadPresetPlan.Change(null, "archer", -1), Is.Null);
        }

        [Test]
        public void 정찰_병종과_일꾼은_고를_수_없다()
        {
            Assert.That(SquadPresetPlan.Types, Does.Contain(UnitCatalog.Swordsman));
            Assert.That(SquadPresetPlan.Types, Has.None.EqualTo(UnitCatalog.Worker));
            Assert.That(SquadPresetPlan.Types.Any(t => t.Stats.IsScout), Is.False);
        }

        [Test]
        public void 부대_번호와_함께_저장하고_잘못된_칸은_건너뛴다()
        {
            var plan = SquadPresetPlan.Empty();
            plan[0] = SquadPresetPlan.Change(null, "spearman", 50);
            plan[4] = SquadPresetPlan.Change(null, "spearman", 50);   // 같은 구성을 두 부대에
            var back = SquadPresetPlan.FromJson(SquadPresetPlan.ToJson(plan));
            Assert.That(back.Select(p => p?.Name), Is.EqualTo(plan.Select(p => p?.Name)));

            var bad = SquadPresetPlan.FromJson("{\"Squads\":[{\"Squad\":99,\"Name\":\"가\",\"Slots\":[{\"UnitKey\":\"archer\",\"Count\":1}]},{\"Squad\":1,\"Name\":\"나\",\"Slots\":[{\"UnitKey\":\"archer\",\"Count\":900}]}]}");
            Assert.That(bad, Has.All.Null);
            Assert.That(SquadPresetPlan.FromJson(""), Has.All.Null);
        }

        [Test]
        public void 본_게임에서_내_부대에만_걸린다()
        {
            var plan = SquadPresetPlan.Empty();
            plan[1] = SquadPresetPlan.Change(null, "archer", 30);
            using var game = new PlaySession(new PlaySession.Options { MapCells = 200, UnitsPerTeam = 0, SquadPresets = plan });
            Assert.That(game.Battlefield.SquadsOf(0).Squads[1].Preset?.Name, Is.EqualTo("궁병30"));
            Assert.That(game.Battlefield.SquadsOf(0).Squads[0].Preset, Is.Null);
            Assert.That(game.Battlefield.SquadsOf(1).Squads[1].Preset, Is.Null);
        }
    }
}
