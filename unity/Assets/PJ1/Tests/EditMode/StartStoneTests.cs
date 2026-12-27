using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 시작 자리 돌 보장 (사용자 결정 2026-12-24, 기획·밸런스 요청): 사령부 60m 안에 돌(산) 칸이 있어 병영·건물 몇 채를 지을 돌을 캘 수 있다.
    /// 돌 보장 전에는 시드 1~100(4팀, 시작 자리 400곳) 가운데 여러 곳이 60m 안에 산이 없었다 (유니티 밖 측정 2026-12-24: 2·4팀 606곳 중 177곳).
    /// </summary>
    public class StartStoneTests
    {
        static int CellsNear(TerrainMap map, float2 p, float reach, TerrainType type)
        {
            int n = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map[x, y] == type && math.distance(map.CenterOf(x, y), p) <= reach) n++;
            return n;
        }

        /// <summary>
        /// 보장 전에 돌이 모자랐던 시드 가운데 고른 것 (유니티 밖 측정 2026-12-24, 4팀 기준 100개 중 81개 시드가 모자람):
        /// 3·30·41 = 네 자리 중 세 곳이 모자람, 72·86·92 = 돌이 조금 있지만 기준 미만, 67 = 둘레가 숲뿐인 자리, 7 = 숲 보장이 띠 하나로는 실패하던 시드.
        /// </summary>
        static readonly int[] SampleSeeds = { 3, 7, 30, 41, 67, 72, 86, 92 };

        /// <summary>
        /// 시드 × 4팀: 모든 시작 자리의 사령부 60m 안에 돌 칸이 있고, 숲 보장도 그대로다.
        /// 보통은 고른 시드 8개만 돌고(몇 초), 환경 변수 PJ1_FULL_MAP_SCAN=1 이면 시드 1~100 전체를 돈다(약 1분).
        /// </summary>
        [Test]
        public void 시드_100개_모든_시작_자리에_돌이_있다()
        {
            bool full = System.Environment.GetEnvironmentVariable("PJ1_FULL_MAP_SCAN") == "1";
            var seeds = full ? Enumerable.Range(1, 100).ToArray() : SampleSeeds;
            const float o = 153.6f;
            var zones = new[] { new float2(-o, o), new float2(o, -o), new float2(o, o), new float2(-o, -o) }.Select(c => (c, PlaySession.StartFlatRadius)).ToArray();
            var missing = new System.Collections.Generic.List<string>();
            foreach (int seed in seeds)
            {
                var map = MapGenerator.Generate(new MapGenOptions { Width = 512, Height = 512, Seed = seed, MountainStepCells = 3, FlatZones = zones });
                Assert.That(MapGenerator.LastStartStoneShortZones, Is.EqualTo(0), $"시드 {seed}: 돌을 못 심은 시작 자리");
                foreach (var (center, radius) in zones)
                {
                    var hq = center + math.normalize(center) * 8f;   // 사령부는 평지 중심에서 최대 8m 뒤
                    int stone = CellsNear(map, hq, 60f, TerrainType.Mountain);
                    if (stone < MapGenerator.StartStoneMinCells) missing.Add($"시드 {seed} 자리 {center}: 돌 {stone}칸");
                    Assert.That(CellsNear(map, hq, 60f, TerrainType.Forest), Is.GreaterThanOrEqualTo(MapGenerator.StartForestMinCells), $"시드 {seed} 자리 {center}: 숲");
                }
            }
            Assert.That(missing, Is.Empty, "사령부 60m 안에 돌이 모자란 자리");
        }

        /// <summary>돌 무리는 시작 평지 밖 높이 1 산이고, 이미 돌이 가까우면 더 심지 않으며, 같은 맵이면 늘 같은 자리다.</summary>
        [Test]
        public void 돌_무리는_평지_밖_높이_1_산이다()
        {
            var keep = new[] { (new float2(-40f, 40f), 30f), (new float2(40f, -40f), 30f) };
            TerrainMap Make()
            {
                var m = new TerrainMap(100, 100, 2f, TerrainType.Field);
                Assert.That(MapGenerator.EnsureStartStones(m, keep), Is.EqualTo(MapGenerator.StartStonePlantCells * keep.Length), "자리마다 돌 무리 하나");
                return m;
            }
            var map = Make();
            foreach (var (center, radius) in keep)
            {
                Assert.That(CellsNear(map, center, MapGenerator.StartForestReach, TerrainType.Mountain), Is.EqualTo(MapGenerator.StartStonePlantCells));
                Assert.That(CellsNear(map, center, radius, TerrainType.Mountain), Is.EqualTo(0), "시작 평지 안은 비운다");
            }
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map[x, y] == TerrainType.Mountain)
                    {
                        Assert.That(map.MountainLevelAt(x, y), Is.EqualTo(1), $"({x},{y}) 높이");
                        Assert.That(map.IsPassable(x, y), Is.True, $"({x},{y}) 걸어서 지나갈 수 있다");
                    }
            Assert.That(MapGenerator.EnsureStartStones(map, keep), Is.EqualTo(0), "이미 있으면 더 심지 않는다");

            var again = Make();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    Assert.That(again[x, y], Is.EqualTo(map[x, y]), $"({x},{y}) 같은 맵이면 같은 자리");
        }

        /// <summary>시작 평지 둘레가 온통 숲이면 숲 칸에 돌을 심고, 숲 보장은 그대로 지켜진다 (시드 67 같은 자리).</summary>
        [Test]
        public void 둘레가_숲뿐이면_숲_칸에_심는다()
        {
            var map = new TerrainMap(100, 100, 2f, TerrainType.Forest);
            var keep = new[] { (new float2(0f, 0f), 30f) };
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (math.distance(map.CenterOf(x, y), keep[0].Item1) <= keep[0].Item2) map[x, y] = TerrainType.Field;
            Assert.That(MapGenerator.EnsureStartStones(map, keep), Is.EqualTo(MapGenerator.StartStonePlantCells));
            Assert.That(MapGenerator.LastStartStoneShortZones, Is.EqualTo(0));
            Assert.That(CellsNear(map, keep[0].Item1, keep[0].Item2, TerrainType.Mountain), Is.EqualTo(0), "시작 평지 안은 비운다");
        }
    }
}
