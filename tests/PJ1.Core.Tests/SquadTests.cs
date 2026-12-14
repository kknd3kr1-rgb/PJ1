using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>부대 카드: 프리셋·편입·미지정·최대 200기.</summary>
public class SquadTests
{
    private static (GameWorld World, SquadRoster Roster) Setup()
    {
        var world = new GameWorld(new TerrainMap(80, 80, 2f));
        return (world, new SquadRoster(world, 0));
    }

    private static List<Unit> SpawnMany(GameWorld world, UnitStats stats, int count, int team = 0)
        => Enumerable.Range(0, count).Select(i => world.Spawn(stats, team, new Vector2(i % 20 - 10, i / 20 - 30))).ToList();

    private static readonly SquadPreset SwordArcher = SquadPreset.Of(new SquadSlot("swordsman", 100), new SquadSlot("archer", 100));

    [Fact]
    public void 프리셋이_없으면_모두_미지정()
    {
        var (world, roster) = Setup();
        var units = SpawnMany(world, UnitCatalog.Swordsman, 5);
        foreach (var u in units) Assert.False(roster.Enlist(u.Id));

        Assert.Equal(5, roster.UnassignedCount);
        Assert.All(roster.Squads, s => Assert.Equal(0, s.Count));
    }

    [Fact]
    public void 프리셋을_불러오면_미지정_유닛이_병종별_수만큼_편입된다()
    {
        var (world, roster) = Setup();
        SpawnMany(world, UnitCatalog.Swordsman, 130);
        SpawnMany(world, UnitCatalog.Archer, 40);
        SpawnMany(world, UnitCatalog.Spearman, 10);

        roster.SetPreset(0, SwordArcher);

        var squad = roster.Squads[0];
        Assert.Equal(140, squad.Count);   // 검병 100 + 궁병 40
        Assert.Equal(100, squad.UnitIds.Count(id => world.Find(id)!.Stats == UnitCatalog.Swordsman));
        Assert.Equal(40, roster.UnassignedCount);   // 남은 검병 30 + 창병 10
    }

    [Fact]
    public void 새로_생긴_유닛은_앞_부대부터_빈자리에_들어가고_넘치면_미지정()
    {
        var (world, roster) = Setup();
        roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 2)));
        roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 1), new SquadSlot("archer", 1)));

        var swords = SpawnMany(world, UnitCatalog.Swordsman, 4);
        var results = swords.Select(u => roster.Enlist(u.Id)).ToList();

        Assert.Equal(new[] { true, true, true, false }, results);
        Assert.Equal(0, roster.SquadOf(swords[0].Id));
        Assert.Equal(0, roster.SquadOf(swords[1].Id));
        Assert.Equal(1, roster.SquadOf(swords[2].Id));
        Assert.Null(roster.SquadOf(swords[3].Id));
    }

    [Fact]
    public void 부대는_최대_200기를_넘지_않는다()
    {
        Assert.NotNull(SquadPreset.Of(new SquadSlot("swordsman", 150), new SquadSlot("archer", 51)).Validate());
        Assert.Null(SquadPreset.Of(new SquadSlot("swordsman", 200)).Validate());

        var (world, roster) = Setup();
        SpawnMany(world, UnitCatalog.Swordsman, 250);
        roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 200)));
        Assert.Equal(200, roster.Squads[0].Count);
        Assert.Throws<ArgumentException>(() => roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 201))));
    }

    [Fact]
    public void 프리셋을_바꾸면_자리가_없는_부대원은_다른_부대나_미지정으로_간다()
    {
        var (world, roster) = Setup();
        SpawnMany(world, UnitCatalog.Swordsman, 10);
        roster.SetPreset(1, SquadPreset.Of(new SquadSlot("swordsman", 3)));
        roster.SetPreset(0, SquadPreset.Of(new SquadSlot("swordsman", 5)));
        Assert.Equal(3, roster.Squads[1].Count);
        Assert.Equal(5, roster.Squads[0].Count);

        roster.SetPreset(1, null);   // 해제

        Assert.Equal(0, roster.Squads[1].Count);
        Assert.Equal(5, roster.Squads[0].Count);
        Assert.Equal(5, roster.UnassignedCount);
    }

    [Fact]
    public void 부대원이_죽으면_미지정_유닛으로_자리를_채운다()
    {
        var (world, roster) = Setup();
        var member = world.Spawn(UnitCatalog.Scout, 0, new Vector2(40, 40));   // 혼자 떨어진 부대원
        var spare = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-60, -60));  // 미지정으로 남을 유닛
        roster.SetPreset(0, SquadPreset.Of(new SquadSlot("scout", 1)));
        Assert.Equal(new[] { member.Id }, roster.Squads[0].UnitIds);

        // 적 중갑기병 여럿이 부대원을 죽인다
        var enemies = Enumerable.Range(0, 6).Select(i => world.Spawn(UnitCatalog.HeavyCavalry, 1, member.Position + new Vector2(2 + i, 1)).Id).ToList();
        world.IssueAttack(enemies, member.Id);
        for (int i = 0; i < 60 * 60 && !member.IsDead; i++) world.Tick(1f / 60f);
        Assert.True(member.IsDead);

        roster.Prune();

        Assert.Equal(new[] { spare.Id }, roster.Squads[0].UnitIds);
        Assert.Equal(0, roster.UnassignedCount);
    }

    [Fact]
    public void 프리셋_목록은_JSON_으로_저장하고_다시_읽는다()
    {
        var lib = SquadPresetLibrary.CreateDefault();
        lib.Save(new SquadPreset("내 부대", new[] { new SquadSlot("dagger", 50), new SquadSlot("crossbow", 150) }));

        var back = SquadPresetLibrary.FromJson(lib.ToJson());

        Assert.Equal(lib.Presets.Select(p => p.Name), back.Presets.Select(p => p.Name));
        Assert.Equal(150, back.Presets.Single(p => p.Name == "내 부대").CountFor("crossbow"));
        Assert.Equal("검병100+궁병100", SwordArcher.Name);
    }

    [Fact]
    public void 잘못된_프리셋은_불러올_때_건너뛴다()
    {
        var back = SquadPresetLibrary.FromJson("""[{"Name":"너무 많음","Slots":[{"UnitKey":"swordsman","Count":500}]},{"Name":"정상","Slots":[{"UnitKey":"archer","Count":10}]}]""");
        Assert.Equal(new[] { "정상" }, back.Presets.Select(p => p.Name));
    }
}
