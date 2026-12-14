using System.Numerics;
using PJ1.Core;

namespace PJ1.Core.Tests;

/// <summary>정찰 시스템: 요충지 찾기·발견·주둔, 적 마지막 목격, AI 정찰 운용·적 정찰대 사냥.</summary>
public class ScoutingTests
{
    /// <summary>
    /// 240m × 240m 맵: 왼쪽 위에 3단계 산(고지), 가운데 가로로 2단계 산줄기와 폭 6칸 틈(협로),
    /// 오른쪽 위에 협곡 띠.
    /// </summary>
    private static TerrainMap StrategicMap()
    {
        var map = new TerrainMap(120, 120, 2f);
        for (int y = 15; y <= 40; y++)
            for (int x = 15; x <= 40; x++)
                Mountain(map, x, y, 3);
        for (int y = 80; y <= 86; y++)
            for (int x = 0; x < 120; x++)
                if (x < 58 || x > 63) Mountain(map, x, y, 2);
        map.Fill(90, 20, 115, 24, TerrainType.Canyon);
        return map;
    }

    /// <summary>정찰을 계속시킬 만큼의 본대 (<see cref="TeamAi.RecallArmySize"/> 기).</summary>
    private static void Army(GameWorld world, int team, Vector2 at)
    {
        for (int i = 0; i < TeamAi.RecallArmySize; i++)
            world.Spawn(UnitCatalog.Swordsman, team, at + new Vector2(i % 5 * 1.5f, i / 5 * 1.5f));
    }

    private static void Mountain(TerrainMap map, int x, int y, int level)
    {
        map[x, y] = TerrainType.Mountain;
        map.SetMountainLevel(x, y, level);
    }

    [Fact]
    public void 고지_협로_협곡을_찾는다()
    {
        var map = StrategicMap();
        var points = StrategicPoints.Find(map).Points;

        var high = points.Where(p => p.Kind == StrategicKind.HighGround).MaxBy(p => p.Value)!;   // 산줄기 양쪽도 2단계 고지로 잡힌다
        Assert.Equal(3, high.Value);
        Assert.True(Vector2.Distance(high.Position, map.CenterOf(28, 28)) < 6f, $"고지 위치 {high.Position}");

        var pass = Assert.Single(points, p => p.Kind == StrategicKind.Pass);
        var (px, py) = map.CellOf(pass.Position);
        Assert.InRange(px, 58, 63);
        Assert.InRange(py, 80, 86);
        Assert.InRange(pass.Value, 10, 14);   // 6칸 × 2m

        var canyon = Assert.Single(points, p => p.Kind == StrategicKind.Canyon);
        var (cx, cy) = map.CellOf(canyon.Position);
        Assert.InRange(cx, 90, 115);
        Assert.InRange(cy, 20, 24);
    }

    [Fact]
    public void 평지만_있으면_요충지가_없다()
    {
        Assert.Empty(StrategicPoints.Find(new TerrainMap(100, 100, 2f)).Points);
    }

    [Fact]
    public void 본_적_있는_요충지만_발견한_것으로_친다()
    {
        var map = StrategicMap();
        var world = new GameWorld(map);
        var strategic = StrategicPoints.Find(map);
        var high = strategic.Points.Where(p => p.Kind == StrategicKind.HighGround).MaxBy(p => p.Value)!;
        world.Spawn(UnitCatalog.Scout, 0, high.Position + new Vector2(10, 0));

        var vision = world.VisionOf(0);
        Assert.True(StrategicPoints.IsDiscovered(vision, high));
        Assert.Equal(1, strategic.DiscoveredCount(vision));
    }

    [Fact]
    public void 요충지에_충분히_모인_팀이_주둔한_것으로_나온다()
    {
        var map = StrategicMap();
        var world = new GameWorld(map);
        var strategic = StrategicPoints.Find(map);
        var high = strategic.Points.Where(p => p.Kind == StrategicKind.HighGround).MaxBy(p => p.Value)!;
        var pass = strategic.Points.Single(p => p.Kind == StrategicKind.Pass);
        for (int i = 0; i < 6; i++) world.Spawn(UnitCatalog.Spearman, 1, high.Position + new Vector2(i * 1.5f, 0));
        for (int i = 0; i < 3; i++) world.Spawn(UnitCatalog.Spearman, 0, pass.Position + new Vector2(i * 1.5f, 0));

        var holders = strategic.Holders(world.Units);
        Assert.Equal(1, holders[high.Index]);
        Assert.Equal(-1, holders[pass.Index]);   // 3기는 주둔으로 치지 않음
    }

    [Fact]
    public void 시야에서_사라진_적은_마지막_목격으로_남고_다시_봤을_때_없으면_지워진다()
    {
        var world = new GameWorld(new TerrainMap(150, 150, 2f));
        var scout = world.Spawn(UnitCatalog.ScoutCavalry, 0, new Vector2(0, 0));
        var enemies = Enumerable.Range(0, 4).Select(i => world.Spawn(UnitCatalog.Archer, 1, new Vector2(20 + i * 1.5f, 0))).ToList();
        world.Stop(enemies.Select(e => e.Id));
        var sightings = new EnemySightings(world, world.VisionOf(0));

        void Run(float seconds)
        {
            for (int i = 0; i < seconds * 60; i++)
            {
                sightings.Update(1f / 60f);
                world.Tick(1f / 60f);
            }
        }

        // 궁병 시야(16m) 밖, 정찰대 시야(32m) 안 — 서로 싸우지 않게 정찰대는 바로 이동 명령으로 떠난다
        sightings.Refresh();
        var seen = Assert.Single(sightings.All);
        Assert.Equal(1, seen.Team);
        Assert.Equal(4, seen.Count);
        Assert.Equal(0, sightings.StaleCount);

        // 정찰대가 멀리 떠나면 기록은 남고 낡는다
        world.IssueMove(new[] { scout.Id }, new Vector2(-130, -10));
        Run(20f);
        var stale = Assert.Single(sightings.All);
        Assert.Equal(1, sightings.StaleCount);
        Assert.True(sightings.AgeOf(stale) > 5f, $"기록 나이 {sightings.AgeOf(stale):F1}초");
        Assert.InRange(stale.Count, 1, 4);   // 떠나면서 마지막으로 본 수 (시야 끝에서 일부만 보였을 수 있음)

        // 적이 떠난 뒤 정찰대가 돌아와 그 자리를 보면 지운다
        world.IssueMove(enemies.Select(e => e.Id), new Vector2(130, 130));
        Run(40f);
        world.IssueMove(new[] { scout.Id }, new Vector2(5, 0));
        Run(25f);
        Assert.Empty(sightings.All);
    }

    [Fact]
    public void AI_는_대기_정찰대를_자동_탐색에_보낸다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50, -50));
        Army(world, 0, new Vector2(-60, -50));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(60, 60));
        var ai = new TeamAi(world, 0);

        ai.Think();

        Assert.True(scout.AutoExplore);
        Assert.Equal(1, ai.ScoutsSent);
        Assert.Equal(TeamAi.RecallArmySize, ai.UnitsOrdered);   // 본대만 공격 이동, 정찰대는 넣지 않는다
    }

    [Fact]
    public void AI_는_정찰대를_정해진_수까지만_탐색에_보내고_나머지는_싸우게_한다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        var scouts = Enumerable.Range(0, 10).Select(i => world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50 + i * 1.5f, -50))).ToList();
        Army(world, 0, new Vector2(-50, -60));
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(60, 60));
        var ai = new TeamAi(world, 0);

        ai.Think();

        Assert.Equal(TeamAi.MaxExplorers, scouts.Count(s => s.AutoExplore));
        Assert.Equal(10 - TeamAi.MaxExplorers + TeamAi.RecallArmySize, ai.UnitsOrdered);   // 남은 정찰대 + 본대
    }

    [Fact]
    public void AI_는_본대를_잃으면_정찰을_그만두고_정찰대도_싸우러_보낸다()
    {
        var world = new GameWorld(new TerrainMap(100, 100, 2f));
        var scout = world.Spawn(UnitCatalog.Scout, 0, new Vector2(-50, -50));
        scout.AutoExplore = true;
        world.Spawn(UnitCatalog.Swordsman, 1, new Vector2(60, 60));
        var ai = new TeamAi(world, 0);

        ai.Think();   // 본대가 없으므로 탐색을 끈다
        Assert.False(scout.AutoExplore);
        ai.Think();   // 이제 대기 유닛이라 적에게 보낸다
        Assert.Equal(1, ai.UnitsOrdered);
    }

    [Fact]
    public void AI_본대는_적_정찰대가_아니라_적_본대를_노린다()
    {
        var world = new GameWorld(new TerrainMap(150, 150, 2f));
        var sword = world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(0, 0));
        world.Spawn(UnitCatalog.ScoutCavalry, 1, new Vector2(60, 0));   // 가까운 적 정찰대
        world.Spawn(UnitCatalog.Spearman, 1, new Vector2(-120, 0));     // 먼 적 본대
        var ai = new TeamAi(world, 0);

        ai.Think();

        Assert.True(sword.MoveTarget!.Value.X < -100, $"목표 {sword.MoveTarget}");
    }

    [Fact]
    public void AI_는_자기_군대_근처의_적_정찰대에_가장_빠른_유닛을_붙인다()
    {
        var world = new GameWorld(new TerrainMap(150, 150, 2f));
        var army = Enumerable.Range(0, 6).Select(i => world.Spawn(UnitCatalog.Swordsman, 0, new Vector2(i * 2f, 0))).ToList();
        var cavalry = world.Spawn(UnitCatalog.SwordCavalry, 0, new Vector2(0, 8));
        var near = world.Spawn(UnitCatalog.Scout, 1, new Vector2(30, 0));
        var far = world.Spawn(UnitCatalog.Scout, 1, new Vector2(130, 130));
        var ai = new TeamAi(world, 0);

        ai.HuntScouts();

        Assert.Equal(TeamAi.HuntersPerScout, ai.HuntersSent);
        var hunters = world.Units.Where(u => u.Team == 0 && u.AttackTargetId == near.Id).ToList();
        Assert.Equal(TeamAi.HuntersPerScout, hunters.Count);
        Assert.Contains(cavalry, hunters);   // 기병이 가장 빨리 닿는다
        Assert.DoesNotContain(world.Units, u => u.AttackTargetId == far.Id);

        ai.HuntScouts();   // 이미 사냥 중인 정찰대에는 더 붙이지 않는다
        Assert.Equal(TeamAi.HuntersPerScout, ai.HuntersSent);
    }
}
