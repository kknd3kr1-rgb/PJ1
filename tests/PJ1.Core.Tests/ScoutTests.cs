using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>정찰대 (보병 정찰병·기병 정찰대) 규칙.</summary>
public class ScoutTests
{
    private static IEnumerable<UnitStats> Of(UnitClass c) => UnitCatalog.All.Where(s => s.Class == c);

    [Fact]
    public void 정찰병은_보병_중_가장_빠르고_어떤_기병보다도_느리다()
    {
        var otherInfantry = Of(UnitClass.Infantry).Where(s => !s.IsScout);
        Assert.All(otherInfantry, s => Assert.True(UnitCatalog.Scout.MoveSpeed > s.MoveSpeed, $"{s.Name} 보다 빨라야 함"));
        Assert.All(Of(UnitClass.Cavalry), s => Assert.True(UnitCatalog.Scout.MoveSpeed < s.MoveSpeed, $"{s.Name} 보다 느려야 함"));
    }

    [Fact]
    public void 기병_정찰대는_모든_병종_중_가장_빠르다()
    {
        Assert.All(UnitCatalog.All.Where(s => s != UnitCatalog.ScoutCavalry),
            s => Assert.True(UnitCatalog.ScoutCavalry.MoveSpeed > s.MoveSpeed, $"{s.Name} 보다 빨라야 함"));
    }

    [Fact]
    public void 정찰대의_시야가_가장_넓다()
    {
        float bestOther = UnitCatalog.All.Where(s => !s.IsScout).Max(s => s.SightRange);
        Assert.True(UnitCatalog.Scout.SightRange > bestOther);
        Assert.True(UnitCatalog.ScoutCavalry.SightRange > UnitCatalog.Scout.SightRange);
    }

    [Fact]
    public void 정찰대끼리는_피해가_1_5배()
    {
        var field = TerrainInfo.Of(TerrainType.Field);
        float vsScout = CombatRules.ComputeDamage(UnitCatalog.Scout, UnitCatalog.Scout, field, field, false);
        float vsDagger = CombatRules.ComputeDamage(UnitCatalog.Scout, UnitCatalog.Dagger, field, field, false);
        Assert.Equal(vsDagger * CombatRules.ScoutVsScoutBonus, vsScout, 3);   // 둘 다 경갑
    }

    [Fact]
    public void 정찰병은_숲에서_일반_보병보다_덜_느려진다()
    {
        float Crossed(UnitStats stats)
        {
            var map = new TerrainMap(40, 40, 2f, TerrainType.Forest);
            var world = new GameWorld(map);
            var u = world.Spawn(stats, 0, new Vector2(-20, 0));
            world.IssueMove(new[] { u.Id }, new Vector2(20, 0));
            for (int i = 0; i < 60; i++) world.Tick(1f / 60f);
            return u.Position.X + 20;
        }
        float scout = Crossed(UnitCatalog.Scout), dagger = Crossed(UnitCatalog.Dagger);
        Assert.InRange(scout, UnitCatalog.Scout.MoveSpeed * 0.85f - 0.05f, UnitCatalog.Scout.MoveSpeed * 0.85f + 0.05f);
        float daggerExpected = UnitCatalog.Dagger.MoveSpeed * TerrainInfo.Of(TerrainType.Forest).InfantrySpeed;
        Assert.InRange(dagger, daggerExpected - 0.05f, daggerExpected + 0.05f);
    }

    [Fact]
    public void 정찰대는_가까운_일반_병사보다_적_정찰대를_먼저_노린다()
    {
        var world = new GameWorld(new TerrainMap(60, 60, 2f));
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, Vector2.Zero);
        var nearSoldier = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(5, 0));
        var farScout = world.Spawn(UnitCatalog.Scout, 1, new Vector2(-20, 0));
        world.Tick(1f / 60f);
        Assert.Equal(farScout.Id, scout.AttackTargetId);
        Assert.NotEqual(nearSoldier.Id, scout.AttackTargetId);
    }
}
