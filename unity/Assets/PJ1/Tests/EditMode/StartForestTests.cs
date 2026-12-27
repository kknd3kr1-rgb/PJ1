using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>시작 자리 숲 보장 (사용자 결정 2026-12-24): 사령부 60m 안에 숲이 있어 시작 나무로 밭·병영을 지을 수 있다.</summary>
    public class StartForestTests
    {
        /// <summary>테스트 세션 조사(start-scan)에서 한쪽 자리 150m 안에 나무가 없던 시드.</summary>
        static readonly int[] NoForestSeeds = { 7, 12, 17, 27, 51, 54, 62, 66, 71, 4000 };   // 7: 평지 바로 바깥이 모두 산·길이라 안쪽 띠에 심는 시드

        static int ForestCellsNear(TerrainMap map, float2 p, float reach)
        {
            int n = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map[x, y] == TerrainType.Forest && math.distance(map.CenterOf(x, y), p) <= reach) n++;
            return n;
        }

        [Test]
        public void 숲이_없던_시드도_사령부_60m_안에_숲이_있다([ValueSource(nameof(NoForestSeeds))] int seed, [Values(2, 4)] int teams)
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = seed, Teams = teams, UnitsPerTeam = 0, PlayerAi = true, RealGame = true, Economy = true });
            var field = session.Battlefield;
            Assert.That(MapGenerator.LastStartForestShortZones, Is.EqualTo(0), $"시드 {seed}: 숲을 못 심은 시작 자리");
            for (byte team = 0; team < teams; team++)
            {
                var hq = field.BuildingsOf(team).First(b => field.BuildingOf(b).Kind == BuildingKind.CommandCenter);
                int forest = ForestCellsNear(session.Map, field.PositionOf(hq), 60f);
                Assert.That(forest, Is.GreaterThanOrEqualTo(MapGenerator.StartForestMinCells), $"시드 {seed} 팀 {team}: 사령부 60m 안 숲 칸");
            }
        }

        /// <summary>실제 지형 맵(숲을 무작위로 뿌림)도 시작 평지 가까이 숲을 보장한다.</summary>
        [Test]
        public void 실제_지형_숲_뿌리기도_시작_자리_숲을_보장한다()
        {
            var map = new TerrainMap(100, 100, 2f, TerrainType.Field);
            var keep = new[] { (new float2(-40f, 40f), 30f), (new float2(40f, -40f), 30f) };
            int changed = MapGenerator.ScatterForest(map, 7, keep, forestLevel: 2f);   // 무작위 숲은 하나도 안 생기게
            Assert.That(changed, Is.EqualTo((MapGenerator.StartForestPlantCells + MapGenerator.StartStonePlantCells) * keep.Length), "자리마다 숲 무리 하나와 돌 무리 하나");
            foreach (var (center, radius) in keep)
            {
                Assert.That(ForestCellsNear(map, center, MapGenerator.StartForestReach), Is.EqualTo(MapGenerator.StartForestPlantCells));
                Assert.That(ForestCellsNear(map, center, radius), Is.EqualTo(0), "시작 평지 안은 비운다");
            }
            Assert.That(MapGenerator.EnsureStartForests(map, keep), Is.EqualTo(0), "이미 있으면 더 심지 않는다");
        }

        /// <summary>숲이 이미 가까운 자리는 한 칸도 바뀌지 않고, 바뀐 칸은 모두 시작 평지 둘레의 들판 → 숲이다.</summary>
        [Test]
        public void 숲이_가까운_자리는_맵이_바뀌지_않는다()
        {
            var zones = new[] { (new float2(-153.6f, 153.6f), PlaySession.StartFlatRadius), (new float2(153.6f, -153.6f), PlaySession.StartFlatRadius) };
            int untouchedSeeds = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                MapGenOptions Options(bool ensure) => new MapGenOptions { Width = 512, Height = 512, Seed = seed, MountainStepCells = 3, FlatZones = zones, EnsureStartForest = ensure };
                var plain = MapGenerator.Generate(Options(false));
                var ensured = MapGenerator.Generate(Options(true));
                bool allNear = zones.All(z => ForestCellsNear(plain, z.Item1, MapGenerator.StartForestReach) >= MapGenerator.StartForestMinCells);
                int changed = 0;
                for (int y = 0; y < plain.Height; y++)
                    for (int x = 0; x < plain.Width; x++)
                    {
                        if (plain[x, y] == ensured[x, y]) continue;
                        changed++;
                        Assert.That(plain[x, y], Is.EqualTo(TerrainType.Field), $"시드 {seed} ({x},{y}): 들판만 숲으로 바꾼다");
                        Assert.That(ensured[x, y], Is.EqualTo(TerrainType.Forest));
                        var c = plain.CenterOf(x, y);
                        Assert.That(zones.Any(z => math.distance(c, z.Item1) <= MapGenerator.StartForestReach + 7f),
                            $"시드 {seed} ({x},{y}): 시작 자리 가까이에만 심는다");
                    }
                if (allNear)
                {
                    Assert.That(changed, Is.EqualTo(0), $"시드 {seed}: 숲이 이미 가까우면 맵이 그대로");
                    untouchedSeeds++;
                }
                else Assert.That(changed, Is.InRange(1, MapGenerator.StartForestPlantCells * zones.Length), $"시드 {seed}: 숲 무리만 심는다");
            }
            Assert.That(untouchedSeeds, Is.GreaterThan(0), "숲이 이미 가까운 시드가 하나는 있어야 이 시험이 뜻이 있다");
        }
    }
}
