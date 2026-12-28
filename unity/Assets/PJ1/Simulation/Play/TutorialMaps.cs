using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 연습 미션의 지도 (docs/tutorial-missions.md): 384칸 고정 시드, 건물·표시한 곳·적의 자리, 그 자리가 쓸 만한지 보는 규칙.
    /// 자리는 시작 지점에서 맵 가운데 쪽으로 앞 몇 m, 그 왼쪽(+)·오른쪽(-)으로 몇 m 인지로 적는다.
    /// 맵만 보는 계산이라 전장(<see cref="Battlefield"/>) 없이 돈다. 맵 만들기가 바뀌면 같은 시드도 땅이 달라지므로 시험(TutorialSeedTests)이 다시 확인한다.
    /// </summary>
    public static class TutorialMaps
    {
        public const int Count = 4, Cells = 384;

        /// <summary>시작 지점: 384칸 맵에서 <see cref="PlaySession.StartOf"/> 의 0번 팀 자리와 같다.</summary>
        public static readonly float2 Start = new float2(-115.2f, 115.2f);
        static readonly float2 Forward = math.normalize(-Start), Left = new float2(-Forward.y, Forward.x);
        public static float2 At(float ahead, float left = 0f) => Start + Forward * ahead + Left * left;

        /// <summary>미션마다 고른 시드 (미션 1 부터). 고르는 조건은 <see cref="Problem"/>, 다시 고르기는 PJ1_TUTORIAL_SEEDS=1.</summary>
        public static readonly int[] Seeds = { 2, 3, 1, 5 };

        /// <summary>미션 4 의 산성: 산성과 시작 지점의 거리, 투석기가 서는 거리(사거리 30 + 산성 10 + 몸 1), 병사가 모이는 고리.</summary>
        public const float FortMin = 120f, FortMax = 200f, CatapultStand = 41f, EscortStand = 45f, EscortRadius = 12f;

        sealed class Plan
        {
            public TerrainStyle Style;
            public float FlatLength, FlatRadius;   // 시작 지점에서 앞으로 평지로 만드는 길
            public (BuildingKind Kind, float Ahead, float Left)[] Buildings = Array.Empty<(BuildingKind, float, float)>();
            public (float Ahead, float Left, float Radius)[] Spots = Array.Empty<(float, float, float)>();   // 표시한 곳과 적이 서는 곳
        }

        static readonly Plan[] Plans =
        {
            new Plan   // 1. 첫걸음
            {
                Style = TerrainStyle.Plains, FlatLength = 200f, FlatRadius = 45f,
                Spots = new[] { (0f, 0f, 8f), (40f, 0f, 10f), (80f, 0f, 10f), (100f, 30f, 10f), (125f, 0f, 10f), (100f, -30f, 10f), (190f, 0f, 10f) },
            },
            new Plan   // 2. 부대 만들기: 집결 지점은 병영 앞 25m
            {
                Style = TerrainStyle.Plains, FlatLength = 150f, FlatRadius = 45f,
                Buildings = new[] { (BuildingKind.CommandCenter, 0f, 0f), (BuildingKind.Barracks, 10f, 25f) },
                Spots = new[] { (25f, -5f, 8f), (35f, 25f, 10f), (140f, 0f, 10f) },
            },
            new Plan   // 3. 보급선: 앞의 두 저장소는 플레이어가 짓는 자리, 230m 는 습격대가 나오는 곳
            {
                Style = TerrainStyle.Balanced, FlatLength = 140f, FlatRadius = 40f,
                Buildings = new[]
                {
                    (BuildingKind.CommandCenter, 0f, 0f), (BuildingKind.Lodge, 0f, 13f), (BuildingKind.Farm, -14f, 8f), (BuildingKind.Farm, -14f, -8f),
                    (BuildingKind.Storehouse, 60f, 0f), (BuildingKind.Storehouse, 115f, 0f),
                },
                Spots = new[] { (20f, 0f, 8f), (125f, 0f, 10f), (230f, 0f, 6f) },
            },
            new Plan { Style = TerrainStyle.Mountains, FlatLength = 0f, FlatRadius = PlaySession.StartFlatRadius, Spots = new[] { (0f, 0f, 12f) } },   // 4. 산성 공격
        };

        /// <summary>미션(1~4)의 완성된 채로 놓거나 플레이어가 지을 건물 자리.</summary>
        public static IEnumerable<(BuildingKind Kind, float2 At)> BuildingsOf(int mission) => Plans[mission - 1].Buildings.Select(b => (b.Kind, At(b.Ahead, b.Left)));

        /// <summary>
        /// 미션의 맵. 길은 평지 자리를 이어서 만들고, 평지마다 숲·돌을 붙이는 보장은 끈다 (길가가 온통 숲·산이 되지 않게).
        /// </summary>
        public static TerrainMap Create(int mission, int seed)
        {
            var plan = Plans[mission - 1];
            var zones = new List<(float2, float)>();
            for (float d = 0f; d <= plan.FlatLength; d += 20f) zones.Add((At(d), plan.FlatRadius));
            return MapGenerator.Generate(GameSetup.Apply(plan.Style, new MapGenOptions
            {
                Width = Cells, Height = Cells, Seed = seed, MountainStepCells = 3, FlatZones = zones.ToArray(), EnsureStartForest = false, EnsureStartStone = false, EnsureStartLinks = false,
            }));
        }

        /// <summary>이 맵을 이 미션에 쓸 수 없는 까닭 (쓸 수 있으면 null).</summary>
        public static string Problem(int mission, TerrainMap map)
        {
            var plan = Plans[mission - 1];
            foreach (var (kind, at) in BuildingsOf(mission))
                if (!Covered(map, at, BuildingCatalog.Of(kind).Radius).All(c => EconomyRules.Buildable(map[c.x, c.y]))) return $"{kind} 자리에 지을 수 없음";
            foreach (var (ahead, left, radius) in plan.Spots)
            {
                var at = At(ahead, left);
                if (!Covered(map, at, radius).All(c => map.IsPassable(c.x, c.y))) return $"앞 {ahead}m 자리에 못 서는 칸이 있음";
                if (ahead > 0f && Detour(map, Start, at) > 1.25f) return $"앞 {ahead}m 까지 많이 돌아가야 함";
            }
            if (mission < Count)   // 길가가 허허벌판이거나 온통 숲이면 보기에 밋밋하고 답답하다
            {
                float share = Scenery(map, plan.FlatLength, plan.FlatRadius);
                return share < 0.1f || share > 0.5f ? $"길가의 숲·산 {share:P0}" : null;
            }
            return FindFort(map) == null ? "산성 자리가 없음" : null;
        }

        /// <summary>길 양옆 40m 띠에서 숲·산 칸의 비율.</summary>
        static float Scenery(TerrainMap map, float length, float radius)
        {
            int n = 0, wild = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var d = map.CenterOf(x, y) - Start;
                    float ahead = math.dot(d, Forward), off = math.abs(math.dot(d, Left));
                    if (ahead < 0f || ahead > length || off <= radius || off > radius + 40f) continue;
                    n++;
                    if (map[x, y] == TerrainType.Forest || map[x, y] == TerrainType.Mountain) wild++;
                }
            return n == 0 ? 0f : (float)wild / n;
        }

        /// <summary>
        /// 미션 4 의 산성 자리(가장 가까운 것)와 거기로 가는 길 위의 투석기·병사 자리. 없으면 null.
        /// 산성은 한가운데 3단계·둘레 2단계 이상 산. 길은 병사 자리까지 낮고(1단계 이하) 곧고, 병사가 모이는 고리는 대부분 트인 땅이다.
        /// </summary>
        public static (float2 Fort, float2 Catapult, float2 Escort)? FindFort(TerrainMap map)
        {
            var type = BuildingCatalog.Fortress;
            var candidates = new List<(float D, float2 P)>();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map.MountainLevelAt(x, y) < type.MinMountainLevel) continue;
                    var p = map.CenterOf(x, y);
                    float d = math.distance(p, Start);
                    if (d >= FortMin && d <= FortMax) candidates.Add((d, p));
                }
            int paths = 0;
            foreach (var (d, fort) in candidates.OrderBy(c => c.D).ThenBy(c => c.P.x).ThenBy(c => c.P.y))
            {
                if (!Covered(map, fort, type.Radius).All(c => EconomyRules.MountainBuildable(map.MountainLevelAt(c.x, c.y), type.MinMountainLevel, c.Equals(map.CellOf(fort))))) continue;
                if (++paths > 40) return null;   // 산 하나에 후보가 수백 칸이라 가까운 것만 길을 찾아 본다
                if (Approach(map, fort) is var (catapult, escort)) return (fort, catapult, escort);
            }
            return null;
        }

        static (float2 Catapult, float2 Escort)? Approach(TerrainMap map, float2 fort)
        {
            var path = Pathfinder.FindPath(map, Start, fort, mounted: false);
            if (path.Count == 0) return null;
            float2? escort = null;
            float walked = 0f;
            var from = Start;
            foreach (var to in path)
            {
                float length = math.distance(from, to);
                for (float t = 0f; t < length; t += 1f)
                {
                    var p = math.lerp(from, to, t / length);
                    if (map.InfoAt(p).Elevation > SiegeRules.RamMaxClimb || !map.IsPassable(p)) return null;
                    float d = math.distance(p, fort);
                    if (escort == null && d <= EscortStand)
                    {
                        if (walked + t > 1.25f * math.distance(Start, p) || !Open(map, p)) return null;
                        escort = p;
                    }
                    if (d <= CatapultStand) return escort is float2 e ? (p, e) : ((float2, float2)?)null;
                }
                walked += length;
                from = to;
            }
            return null;
        }

        static bool Open(TerrainMap map, float2 p)
        {
            int n = 0, open = 0;
            foreach (var c in Covered(map, p, EscortRadius))
            {
                if (!map.IsPassable(c.x, c.y) || map.ElevationAt(c.x, c.y) > SiegeRules.RamMaxClimb) return false;
                n++;
                if (EconomyRules.Buildable(map[c.x, c.y])) open++;
            }
            return open >= n * 0.7f;
        }

        /// <summary>걷는 길이 ÷ 곧은 거리 (갈 수 없으면 무한대).</summary>
        static float Detour(TerrainMap map, float2 from, float2 to)
        {
            var path = Pathfinder.FindPath(map, from, to, mounted: false);
            if (path.Count == 0) return float.PositiveInfinity;
            float walked = 0f;
            var p = from;
            foreach (var q in path) { walked += math.distance(p, q); p = q; }
            return walked / math.distance(from, to);
        }

        /// <summary>원이 닿는 칸 (건물 자리 판정 <see cref="Battlefield.CanPlace"/> 과 같은 셈).</summary>
        static IEnumerable<int2> Covered(TerrainMap map, float2 p, float radius)
        {
            var lo = map.CellOf(p - radius);
            var hi = map.CellOf(p + radius);
            for (int y = lo.y; y <= hi.y; y++)
                for (int x = lo.x; x <= hi.x; x++)
                {
                    var c = map.CenterOf(x, y);
                    if (math.distance(math.clamp(p, c - map.CellSize / 2f, c + map.CellSize / 2f), p) <= radius) yield return new int2(x, y);
                }
        }

        /// <summary>first 부터 차례로 돌려 처음 맞는 시드 (count 개 안에 없으면 null). skip 은 다른 미션이 이미 쓰는 시드.</summary>
        public static int? FindSeed(int mission, int first, int count, ICollection<int> skip, Action<int, string> report = null)
        {
            for (int seed = first; seed < first + count; seed++)
            {
                if (skip.Contains(seed)) continue;
                string problem = Problem(mission, Create(mission, seed));
                report?.Invoke(seed, problem);
                if (problem == null) return seed;
            }
            return null;
        }
    }
}
