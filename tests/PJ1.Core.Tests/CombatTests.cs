using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

public class CombatTests
{
    private static readonly TerrainInfo Field = TerrainInfo.Of(TerrainType.Field);
    private static readonly TerrainInfo Forest = TerrainInfo.Of(TerrainType.Forest);
    private static readonly TerrainInfo Mountain = TerrainInfo.Of(TerrainType.Mountain);

    /// <summary>들판에서 1:1 로 싸워 이긴 쪽의 이름을 돌려준다.</summary>
    private static string Duel(UnitStats a, UnitStats b, float distance = 3f)
    {
        var world = new GameWorld(new TerrainMap(40, 40, 2f));
        var ua = world.Spawn(a, 0, new Vector2(-distance / 2, 0));
        var ub = world.Spawn(b, 1, new Vector2(distance / 2, 0));
        world.IssueAttack(new[] { ua.Id }, ub.Id);
        world.IssueAttack(new[] { ub.Id }, ua.Id);

        for (int i = 0; i < 120 * 60 && !ua.IsDead && !ub.IsDead; i++)
            world.Tick(1f / 60f);

        Assert.True(ua.IsDead || ub.IsDead, "120초 안에 승부가 나지 않음");
        return ua.IsDead ? b.Name : a.Name;
    }

    public static TheoryData<string, string, string, float> Matchups => new()
    {
        // 공격자 키, 상대 키, 기대 승자 키, 시작 거리
        { "spearman", "lancer", "spearman", 3f },
        { "spearman", "horse_archer", "spearman", 3f },   // ×2.2 이후 기병(검)과는 1:1 에서 진다 (2026-12-12 사용자 결정)
        { "swordsman", "spearman", "swordsman", 3f },
        { "hammer", "heavy_cav", "hammer", 3f },
        { "heavy_cav", "swordsman", "heavy_cav", 3f },
        { "heavy_cav", "dagger", "heavy_cav", 3f },
        { "dagger", "archer", "dagger", 12f },
        { "sword_cav", "archer", "sword_cav", 12f },
        { "sword_cav", "longbow", "sword_cav", 18f },
    };

    [Theory]
    [MemberData(nameof(Matchups))]
    public void 상성대로_승패가_난다(string a, string b, string expected, float distance)
    {
        UnitStats Get(string key) => UnitCatalog.All.Single(s => s.Key == key);
        Assert.Equal(Get(expected).Name, Duel(Get(a), Get(b), distance));
    }

    [Fact]
    public void 돌격은_들판에서_3배_숲에서는_무효()
    {
        var lancer = UnitCatalog.Lancer;
        var target = UnitCatalog.Swordsman;
        float normal = CombatRules.ComputeDamage(lancer, target, Field, Field, charging: false);
        float charge = CombatRules.ComputeDamage(lancer, target, Field, Field, charging: true);
        float forestCharge = CombatRules.ComputeDamage(lancer, target, Forest, Field, charging: true);

        Assert.Equal(normal * 3f, charge, 3);
        Assert.Equal(normal, forestCharge, 3);
    }

    [Fact]
    public void 창병은_돌격을_무효화한다()
    {
        float normal = CombatRules.ComputeDamage(UnitCatalog.Lancer, UnitCatalog.Spearman, Field, Field, false);
        float charge = CombatRules.ComputeDamage(UnitCatalog.Lancer, UnitCatalog.Spearman, Field, Field, true);
        Assert.Equal(normal, charge, 3);
    }

    [Fact]
    public void 숲은_원거리_피해를_줄이고_단검병은_숲에서_강해진다()
    {
        float open = CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Field, false);
        float covered = CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Forest, false);
        Assert.True(covered < open);

        float dagger = CombatRules.ComputeDamage(UnitCatalog.Dagger, UnitCatalog.Archer, Field, Field, false);
        float ambush = CombatRules.ComputeDamage(UnitCatalog.Dagger, UnitCatalog.Archer, Forest, Field, false);
        Assert.Equal(dagger * 1.3f, ambush, 3);
    }

    [Fact]
    public void 고지대는_피해와_원거리_사거리를_늘린다()
    {
        float flat = CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Spearman, Field, Field, false);
        float high = CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Spearman, Mountain, Field, false);
        Assert.Equal(flat * 1.1f, high, 3);   // 산 1단계 - 들판 = 1단계 차

        Assert.True(CombatRules.EffectiveRange(UnitCatalog.Longbowman, Mountain, Field) > UnitCatalog.Longbowman.AttackRange);
        Assert.Equal(UnitCatalog.Spearman.AttackRange, CombatRules.EffectiveRange(UnitCatalog.Spearman, Mountain, Field));
    }

    [Theory]
    [InlineData(1, 1.1f)]
    [InlineData(3, 1.3f)]
    [InlineData(5, 1.5f)]
    [InlineData(6, 1.5f)]    // 상한 5단계
    [InlineData(-1, 0.92f)]
    [InlineData(-5, 0.6f)]
    [InlineData(-6, 0.6f)]
    [InlineData(0, 1f)]
    public void 높이_차_1단계당_높은_쪽_10퍼센트_낮은_쪽_8퍼센트(int diff, float expected)
        => Assert.Equal(expected, CombatRules.HeightMultiplier(diff), 3);

    [Fact]
    public void 높은_산일수록_피해가_커지고_낮은_쪽은_근접_원거리_모두_줄어든다()
    {
        var level5 = TerrainInfo.Mountain(5);
        float flat = CombatRules.ComputeDamage(UnitCatalog.Swordsman, UnitCatalog.Swordsman, Field, Field, false);
        Assert.Equal(flat * 1.5f, CombatRules.ComputeDamage(UnitCatalog.Swordsman, UnitCatalog.Swordsman, level5, Field, false), 3);
        Assert.Equal(flat * 0.6f, CombatRules.ComputeDamage(UnitCatalog.Swordsman, UnitCatalog.Swordsman, Field, level5, false), 3);

        float shot = CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Swordsman, Field, Field, false);
        Assert.Equal(shot * 0.6f * level5.RangedDamageTaken, CombatRules.ComputeDamage(UnitCatalog.Archer, UnitCatalog.Swordsman, Field, level5, false), 3);   // 산은 원거리 피해도 줄인다
    }

    [Fact]
    public void 고지대_사거리_보너스는_4단계까지만_붙는다()
    {
        var level5 = TerrainInfo.Mountain(5);
        var level2 = TerrainInfo.Mountain(2);
        var archer = UnitCatalog.Archer;
        var longbow = UnitCatalog.Longbowman;
        Assert.Equal(archer.AttackRange + 4f, CombatRules.EffectiveRange(archer, level2, Field), 3);
        Assert.Equal(archer.AttackRange + 8f, CombatRules.EffectiveRange(archer, level5, Field), 3);
        Assert.Equal(longbow.AttackRange + 12f, CombatRules.EffectiveRange(longbow, level5, Field), 3);
        Assert.Equal(archer.AttackRange, CombatRules.EffectiveRange(archer, Field, level5), 3);   // 아래에서 위로는 보너스 없음
    }

    [Fact]
    public void 망치는_중갑에_강하고_베기는_중갑에_약하다()
    {
        Assert.True(CombatRules.ArmorMultiplier(DamageType.Blunt, ArmorType.Heavy) > 1f);
        Assert.True(CombatRules.ArmorMultiplier(DamageType.Slash, ArmorType.Heavy) < 1f);
        Assert.True(CombatRules.ArmorMultiplier(DamageType.Bolt, ArmorType.Heavy) > 1f);
    }

    [Fact]
    public void 정지한_유닛은_시야_안의_적을_자동으로_공격한다()
    {
        var world = new GameWorld(new TerrainMap(40, 40, 2f));
        var a = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        var b = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(8, 0));

        world.Tick(0.1f);

        Assert.Equal(b.Id, a.AttackTargetId);
        Assert.Equal(a.Id, b.AttackTargetId);
    }

    [Fact]
    public void 이동_명령_중에는_적을_무시한다()
    {
        var world = new GameWorld(new TerrainMap(40, 40, 2f));
        var a = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-10, 0));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(0, 5));

        world.IssueMove(new[] { a.Id }, new Vector2(10, 0));
        world.Tick(0.5f);

        Assert.Null(a.AttackTargetId);
        Assert.True(a.IsMoving);
    }
}
