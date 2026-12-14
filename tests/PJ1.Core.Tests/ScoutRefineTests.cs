using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>정찰 다듬기: 요충지 주둔 보너스, AI 안개 모드·요충지 확보, 숲 은신, 자동 탐색의 미탐색 우선·적 본대 회피.</summary>
public class ScoutRefineTests
{
    private static void Run(GameWorld world, float seconds, Action? each = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            each?.Invoke();
            world.Tick(1f / 60f);
        }
    }

    /// <summary>240m 맵, 왼쪽 위 3단계 고지 하나.</summary>
    private static (GameWorld World, StrategicPoint High) HighGroundWorld()
    {
        var map = new TerrainMap(120, 120, 2f);
        for (int y = 15; y <= 40; y++)
            for (int x = 15; x <= 40; x++)
            {
                map[x, y] = TerrainType.Mountain;
                map.SetMountainLevel(x, y, 3);
            }
        var world = new GameWorld(map) { Strategic = StrategicPoints.Find(map) };
        return (world, world.Strategic!.Points.Single(p => p.Kind == StrategicKind.HighGround));
    }

    // ── 1. 주둔 보너스 ─────────────────────────────────────

    [Fact]
    public void 고지에_주둔하면_시야가_늘고_표시_문구에_능력치가_나온다()
    {
        var (world, high) = HighGroundWorld();
        var units = Enumerable.Range(0, StrategicPoints.HoldMinUnits)
            .Select(i => world.Spawn(UnitCatalog.Spearman, 0, high.Position + new Vector2(i * 1.5f, 0))).ToList();
        world.Stop(units.Select(u => u.Id));

        Run(world, 1f);

        Assert.All(units, u => Assert.Equal(high, u.HeldPoint));
        Assert.Equal(0, world.StrategicHolders[high.Index]);
        var terrain = world.Terrain.InfoAt(units[0].Position);
        Assert.Equal(CombatRules.EffectiveSight(units[0].Stats, terrain) * (1f + StrategicPoints.HighGroundSightBonus),
            CombatRules.UnitSight(units[0], terrain), 3);
        Assert.Equal("주둔 시 시야 +15%", high.BonusLabel);
    }

    [Fact]
    public void 주둔_인원이_모자라면_보너스가_없다()
    {
        var (world, high) = HighGroundWorld();
        var units = Enumerable.Range(0, StrategicPoints.HoldMinUnits - 1)
            .Select(i => world.Spawn(UnitCatalog.Spearman, 0, high.Position + new Vector2(i * 1.5f, 0))).ToList();
        world.Stop(units.Select(u => u.Id));

        Run(world, 1f);

        Assert.All(units, u => Assert.Null(u.HeldPoint));
    }

    [Fact]
    public void 협로에_주둔하면_받는_피해가_줄어든다()
    {
        var pass = new StrategicPoint(0, StrategicKind.Pass, Vector2.Zero, 12);
        Assert.Equal(1f - StrategicPoints.PassDamageReduction, pass.DamageTakenMultiplier, 3);
        Assert.Equal("주둔 시 받는 피해 -10%", pass.BonusLabel);

        // 같은 공격을 주둔한 쪽과 안 한 쪽이 받아 비교
        static float DamageTaken(bool held)
        {
            var map = new TerrainMap(60, 60, 2f);
            var world = new GameWorld(map);
            if (held) world.Strategic = new StrategicPoints(map, new[] { new StrategicPoint(0, StrategicKind.Pass, Vector2.Zero, 12) });
            var garrison = Enumerable.Range(0, StrategicPoints.HoldMinUnits).Select(i => world.Spawn(UnitCatalog.Spearman, 0, new Vector2(0, i * 1.5f))).ToList();
            world.Stop(garrison.Select(u => u.Id));
            for (int i = 0; i < 60; i++) world.Tick(1f / 60f);   // 주둔 판정
            var victim = garrison[0];
            Assert.Equal(held, victim.HeldPoint is not null);
            var attacker = world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(-1.5f, 0));
            world.IssueAttack(new[] { attacker.Id }, victim.Id);
            float before = victim.Hp;
            for (int i = 0; i < 120 && victim.Hp == before; i++) world.Tick(1f / 60f);
            return before - victim.Hp;
        }
        float normal = DamageTaken(false), reduced = DamageTaken(true);
        Assert.True(normal > 0f);
        Assert.Equal(normal * (1f - StrategicPoints.PassDamageReduction), reduced, 2);
    }

    // ── 2·3. AI 안개 모드·요충지 확보 ─────────────────────────

    [Fact]
    public void 안개_모드_AI_는_못_본_적을_공격하지_않는다()
    {
        var world = new GameWorld(new TerrainMap(150, 150, 2f));
        for (int i = 0; i < TeamAi.RecallArmySize; i++) world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-120 + i % 5 * 1.5f, -120 + i / 5 * 1.5f));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(120, 120));
        var fogAi = new TeamAi(world, 0) { UseFog = true };
        fogAi.Think();
        Assert.Equal(0, fogAi.UnitsOrdered);
        Assert.Equal(0, fogAi.KnownEnemyGroups);

        var seeAll = new TeamAi(world, 0);   // 시뮬레이터 AI 는 맵 전체를 안다
        seeAll.Think();
        Assert.Equal(TeamAi.RecallArmySize, seeAll.UnitsOrdered);
    }

    [Fact]
    public void 안개_모드_AI_는_정찰로_본_적의_마지막_위치로_간다()
    {
        var world = new GameWorld(new TerrainMap(150, 150, 2f));
        var army = Enumerable.Range(0, TeamAi.RecallArmySize).Select(i => world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(-120 + i % 5 * 1.5f, -120 + i / 5 * 1.5f))).ToList();
        var enemy = world.Spawn(UnitCatalog.Archer, 1, new Vector2(100, 100));
        world.Stop(new[] { enemy.Id });
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(75, 100));   // 궁병 시야 밖, 정찰대 시야 안
        var ai = new TeamAi(world, 0) { UseFog = true };
        world.Stop(army.Select(u => u.Id));
        ai.Sightings!.Refresh();   // 정찰대가 봤다
        world.IssueMove(new[] { scout.Id }, new Vector2(-100, 100));   // 떠난다
        for (int i = 0; i < 300; i++) { ai.Sightings.Update(1f / 60f); world.Tick(1f / 60f); }

        ai.Think();

        Assert.Equal(1, ai.KnownEnemyGroups);
        Assert.Contains(army, u => u.MoveTarget is { } t && Vector2.Distance(t, enemy.Position) < 40f);
    }

    [Fact]
    public void 실제_게임_AI_는_아는_요충지에_주둔_병력을_보내고_그_자리_병력은_남긴다()
    {
        var (world, high) = HighGroundWorld();
        var army = Enumerable.Range(0, 60).Select(i => world.Spawn(UnitCatalog.Spearman, 0, new Vector2(60 + i % 10 * 1.5f, 60 + i / 10 * 1.5f))).ToList();
        world.Spawn(UnitCatalog.ScoutCavalry, 0, high.Position + new Vector2(20, 0));   // 고지를 본 정찰대
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(-100, 110));
        var ai = new TeamAi(world, 0) { UseFog = true, SeizeStrategicPoints = true };
        Assert.True(StrategicPoints.IsDiscovered(world.VisionOf(0), high));

        ai.Think();

        Assert.Equal(TeamAi.GarrisonSize, ai.GarrisonUnitsSent);
        var sent = army.Where(u => u.MoveTarget is { } t && Vector2.Distance(t, high.Position) < StrategicPoints.HoldRadius).ToList();
        Assert.Equal(TeamAi.GarrisonSize, sent.Count);
        Assert.All(sent, u => Assert.Equal(high.Position, u.GarrisonPoint));   // 주둔 병력 표시 (싸운 뒤에도 멀리 쫓지 않음)

        // 도착해 대기하면 그 자리에 남고, 더 보내지 않는다
        Run(world, 90f);
        ai.Think();
        Assert.Equal(TeamAi.GarrisonSize, ai.GarrisonUnitsSent);
        Assert.True(sent.Count(u => Vector2.Distance(u.Position, high.Position) <= StrategicPoints.HoldRadius) >= StrategicPoints.HoldMinUnits);
    }

    [Fact]
    public void 시뮬레이터_AI_는_요충지를_확보하지_않는다()
    {
        var (world, _) = HighGroundWorld();
        for (int i = 0; i < 60; i++) world.Spawn(UnitCatalog.Spearman, 0, new Vector2(60 + i % 10 * 1.5f, 60 + i / 10 * 1.5f));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(-100, 110));
        var ai = new TeamAi(world, 0);
        ai.Think();
        Assert.Equal(0, ai.GarrisonUnitsSent);
    }

    // ── 4. 숲 은신 ─────────────────────────────────────────

    private static GameWorld ForestWorld()
    {
        var map = new TerrainMap(80, 80, 2f);
        map.Fill(30, 30, 50, 50, TerrainType.Forest);   // 가운데 숲 (-20~20m)
        return new GameWorld(map);
    }

    [Fact]
    public void 숲에서_멈춘_정찰대는_숨고_멀리_있는_적은_보지도_공격하지도_못한다()
    {
        // 정찰대가 먼저 숲에 숨은 뒤 궁병(사거리 14, 시야 16)이 12m 에 온다
        var world2 = ForestWorld();
        var hidden = world2.Spawn(UnitCatalog.Scout, 0, new Vector2(0, 0));
        world2.Stop(new[] { hidden.Id });
        Run(world2, 3f);
        Assert.True(hidden.Concealed);

        var watcher = world2.Spawn(UnitCatalog.Archer, 1, new Vector2(12, 0));
        world2.Stop(new[] { watcher.Id });
        Run(world2, 3f);
        Assert.True(hidden.IsHiddenFrom(1));
        Assert.Null(watcher.AttackTargetId);
        Assert.Equal(hidden.Stats.MaxHp, hidden.Hp);
        var ai = new TeamAi(world2, 1) { UseFog = true };
        Assert.False(ai.Knows(hidden));
        Assert.False(hidden.IsHiddenFrom(0));   // 아군에게는 보인다
    }

    [Fact]
    public void 숨은_정찰대도_적이_가까이_오면_보인다()
    {
        var world = ForestWorld();
        var hidden = world.Spawn(UnitCatalog.Scout, 0, new Vector2(0, 0));
        world.Stop(new[] { hidden.Id });
        Run(world, 3f);
        var close = world.Spawn(UnitCatalog.Spearman, 1, new Vector2(ForestStealth.RevealRange - 1.5f, 0));
        world.Stop(new[] { close.Id });

        Run(world, 0.5f);

        Assert.False(hidden.IsHiddenFrom(1));
    }

    [Fact]
    public void 숨은_정찰대도_공격하면_바로_드러난다()
    {
        var world = ForestWorld();
        var hidden = world.Spawn(UnitCatalog.Scout, 0, new Vector2(0, 0));
        world.Stop(new[] { hidden.Id });
        Run(world, 3f);
        Assert.True(hidden.Concealed);
        var enemy = world.Spawn(UnitCatalog.Spearman, 1, new Vector2(1.2f, 0));
        world.Stop(new[] { enemy.Id });
        world.IssueAttack(new[] { hidden.Id }, enemy.Id);

        for (int i = 0; i < 30 && hidden.Concealed; i++) world.Tick(1f / 60f);

        Assert.False(hidden.Concealed);
    }

    [Fact]
    public void 숲_밖이거나_움직이는_정찰대와_다른_병종은_숨지_않는다()
    {
        var world = ForestWorld();
        var outside = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-60, -60));
        var spear = world.Spawn(UnitCatalog.Spearman, 0, new Vector2(5, 5));
        var moving = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-15, 0));
        world.Stop(new[] { outside.Id, spear.Id });
        world.IssuePatrol(new[] { moving.Id }, new Vector2(15, 0));

        Run(world, 3f);

        Assert.False(outside.Concealed);
        Assert.False(spear.Concealed);
        Assert.False(moving.Concealed);
    }

    // ── 6. 자동 탐색 개선 ──────────────────────────────────

    [Fact]
    public void 자동_탐색은_적_본대가_보이는_구역을_피한다()
    {
        var world = new GameWorld(new TerrainMap(60, 60, 2f));   // 120m: 32m 구역 4×4
        var explorer = new ScoutExplorer(world, 0);
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(-45, -45));
        scout.AutoExplore = true;
        // 정찰대 바로 옆 구역에 적 본대 (보이는 곳)
        var enemies = Enumerable.Range(0, ScoutExplorer.DangerUnits).Select(i => world.Spawn(UnitCatalog.Spearman, 1, new Vector2(-20 + i * 1.5f, -45))).ToList();
        world.Stop(enemies.Select(e => e.Id));
        world.VisionOf(0);

        explorer.Update(0.01f);

        var target = explorer.TargetOf(scout.Id);
        Assert.NotNull(target);
        Assert.True(Vector2.Distance(target!.Value, enemies[0].Position) > 32f, $"목표 {target}");
    }

    [Fact]
    public void 자동_탐색은_팀이_이미_본_곳보다_미탐색_구역을_먼저_간다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));   // 200m
        var explorer = new ScoutExplorer(world, 0);
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-80, -80));
        scout.AutoExplore = true;
        // 바로 옆(오른쪽)은 본대가 보고 있다
        for (int i = 0; i < 5; i++) world.Spawn(UnitCatalog.Spearman, 0, new Vector2(-40 + i * 1.5f, -80));
        world.VisionOf(0);

        explorer.Update(0.01f);

        var target = explorer.TargetOf(scout.Id)!.Value;
        Assert.Equal(Visibility.Unexplored, world.VisionOf(0).At(target));
    }
}
