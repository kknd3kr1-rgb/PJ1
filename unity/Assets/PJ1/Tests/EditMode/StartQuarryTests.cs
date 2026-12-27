using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 시작 자리의 지을 땅 보장 (사용자 결정 2026-12-26): 시작 평지 36m, 사령부 80m 안에 채석장 자리가 없으면 돌 곁 숲을 튼다.
    /// AI 는 자리가 없는 건물을 건너뛰고 다음 건물을 짓는다. 근거: docs/balance-log.md "시작 자리에 지을 땅이 모자란 문제".
    /// </summary>
    public class StartQuarryTests
    {
        const float Offset = 153.6f;   // 1024m 맵의 시작 위치 (PlaySession)

        static bool Fits(TerrainMap map, float2 p, float radius)
        {
            var lo = map.CellOf(p - radius);
            var hi = map.CellOf(p + radius);
            for (int y = lo.y; y <= hi.y; y++)
                for (int x = lo.x; x <= hi.x; x++)
                {
                    var c = map.CenterOf(x, y);
                    if (math.distance(math.clamp(p, c - map.CellSize / 2f, c + map.CellSize / 2f), p) > radius) continue;
                    if (!map.InBounds(x, y) || !EconomyRules.Buildable(map[x, y])) return false;
                }
            return true;
        }

        static bool Near(TerrainMap map, TerrainType type, float2 p, float reach)
        {
            var c = map.CellOf(p);
            int n = (int)math.ceil(reach / map.CellSize);
            for (int y = c.y - n; y <= c.y + n; y++)
                for (int x = c.x - n; x <= c.x + n; x++)
                    if (map.InBounds(x, y) && map[x, y] == type && math.distance(map.CenterOf(x, y), p) <= reach) return true;
            return false;
        }

        static IEnumerable<float2> Ring(float2 home, float r, int n, float turn)
        {
            for (int i = 0; i < n; i++)
            {
                float a = i * math.PI * 2f / n + turn;
                yield return home + new float2(math.cos(a), math.sin(a)) * r;
            }
        }

        /// <summary>AI 가 짓는 차례대로 (TeamAiEconomy 와 같은 후보 자리) 놓아 보고 놓지 못한 건물을 돌려준다.</summary>
        static List<BuildingKind> Missing(TerrainMap map, float2 start)
        {
            var home = EconomySetup.HomeBehind(map, start, -start, 8f);
            var forward = -math.normalize(start);
            var placed = new List<(float2 Pos, float Radius)>
            {
                (home, BuildingCatalog.CommandCenter.Radius),
                (home + new float2(-forward.y, forward.x) * (BuildingCatalog.CommandCenter.Radius + BuildingCatalog.Lodge.Radius + 2f), BuildingCatalog.Lodge.Radius),
            };
            bool Free(float2 p, float r) => placed.All(b => math.distance(b.Pos, p) >= b.Radius + r + 1f) && Fits(map, p, r);
            var order = new[]
            {
                BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.LumberCamp, BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Barracks,
                BuildingKind.Farm, BuildingKind.Farm, BuildingKind.Quarry, BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Lodge, BuildingKind.Lodge,
                BuildingKind.Barracks, BuildingKind.Storehouse, BuildingKind.Storehouse, BuildingKind.Stable, BuildingKind.Farm, BuildingKind.Farm, BuildingKind.Farm,
                BuildingKind.Barracks, BuildingKind.Quarry,
            };
            var missing = new List<BuildingKind>();
            foreach (var kind in order)
            {
                var type = BuildingCatalog.Of(kind);
                float2? at = null, beside = null;
                if (type.Needs is ResourceKind need)
                {
                    var wanted = need == ResourceKind.Wood ? TerrainType.Forest : TerrainType.Mountain;
                    for (float r = 12f; r <= 80f && at == null; r += 5f)   // 사령부 시야 80m 안
                        foreach (var p in Ring(home, r, math.max(16, (int)(r * math.PI * 2f / 8f)), 0f))
                            if (Near(map, wanted, p, type.Radius + EconomyRules.ResourceReach) && Free(p, type.Radius)) { at = p; break; }
                }
                else
                {
                    float keep = type.Radius + BuildingCatalog.Quarry.Radius + EconomyRules.ResourceReach;
                    for (float r = 14f; r <= 44f && at == null; r += 6f)
                        foreach (var p in Ring(home, r, 16, r * 0.1f))
                        {
                            if (!Free(p, type.Radius)) continue;
                            if (!Near(map, TerrainType.Forest, p, keep) && !Near(map, TerrainType.Mountain, p, keep)) { at = p; break; }
                            beside ??= p;
                        }
                    at ??= beside;
                }
                if (at is float2 q) placed.Add((q, type.Radius));
                else missing.Add(kind);
            }
            return missing;
        }

        /// <summary>
        /// 시작 자리마다 건물을 3채 이상 못 놓거나 기마병영·채석장을 못 짓는 곳이 없다. 보통은 예전에 모자랐던 지도만,
        /// 환경 변수 PJ1_FULL_MAP_SCAN=1 이면 지도 80개(자리 160곳)를 모두 본다 (약 1~2분).
        /// </summary>
        [Test]
        public void 시작_자리마다_건물_지을_땅이_있다()
        {
            bool full = Environment.GetEnvironmentVariable("PJ1_FULL_MAP_SCAN") == "1";
            var maps = full
                ? Enumerable.Range(4000, 40).Select(s => (s, TerrainStyle.Balanced)).Concat(Enumerable.Range(4000, 20).Select(s => (s, TerrainStyle.Mountains)))
                    .Concat(Enumerable.Range(4000, 20).Select(s => (s, TerrainStyle.Plains))).ToArray()
                : new[] { (4001, TerrainStyle.Balanced), (4034, TerrainStyle.Balanced), (4001, TerrainStyle.Mountains), (4006, TerrainStyle.Plains) };
            var starts = new[] { new float2(-Offset, Offset), new float2(Offset, -Offset) };
            var bad = new List<string>();
            foreach (var (seed, style) in maps)
            {
                var map = MapGenerator.Generate(GameSetup.Apply(style, new MapGenOptions
                {
                    Width = 512, Height = 512, Seed = seed, MountainStepCells = 3, FlatZones = starts.Select(s => (s, PlaySession.StartFlatRadius)).ToArray(),
                }));
                Assert.That(MapGenerator.LastStartQuarryShortZones, Is.EqualTo(0), $"{style} 시드 {seed}: 채석장 자리를 못 낸 시작 자리");
                foreach (var start in starts)
                {
                    var missing = Missing(map, start);
                    if (missing.Count >= 3 || missing.Contains(BuildingKind.Stable) || missing.Count(k => k == BuildingKind.Quarry) == 2)
                        bad.Add($"{style} 시드 {seed} 자리 {start}: {string.Join(", ", missing)}");
                }
            }
            Assert.That(bad, Is.Empty, "지을 땅이 모자란 시작 자리");
        }

        static TerrainMap ForestAround(float flat)
        {
            var map = new TerrainMap(100, 100, 2f, TerrainType.Forest);
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (math.length(map.CenterOf(x, y)) <= flat) map[x, y] = TerrainType.Field;
            return map;
        }

        [Test]
        public void 둘레가_숲뿐이면_돌_곁_숲을_튼다()
        {
            var zones = new[] { (float2.zero, 36f) };
            TerrainMap Make()
            {
                // 돌을 숲 깊숙이 둔다: 평지 곁의 돌은 평지에서 닿아(채석장은 돌에서 11m 안) 틀 일이 없다
                var m = ForestAround(36f);
                var at = m.CellOf(new float2(56f, 0f));
                for (int y = at.y - 1; y <= at.y + 1; y++)
                    for (int x = at.x - 1; x <= at.x + 1; x++)
                    {
                        m[x, y] = TerrainType.Mountain;
                        m.SetMountainLevel(x, y, 1);
                    }
                return m;
            }
            var before = Make();
            var map = Make();
            Assert.That(MapGenerator.EnsureStartQuarrySites(map, zones), Is.GreaterThan(0));
            Assert.That(MapGenerator.LastStartQuarryShortZones, Is.EqualTo(0));
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    if (map[x, y] == before[x, y]) continue;
                    Assert.That(before[x, y], Is.EqualTo(TerrainType.Forest), $"({x},{y}) 숲만 바꾼다");
                    Assert.That(map[x, y], Is.EqualTo(TerrainType.Field));
                    Assert.That(Near(before, TerrainType.Mountain, map.CenterOf(x, y), MapGenerator.StartQuarryClearRadius), $"({x},{y}) 돌 곁만 튼다");
                }
            Assert.That(MapGenerator.EnsureStartQuarrySites(map, zones), Is.EqualTo(0), "이미 자리가 있으면 더 트지 않는다");
        }

        /// <summary>밭은 들어가고 병영은 못 들어가는 좁은 들판: 병영 차례에서 멈추지 않고 밭을 더 짓는다.</summary>
        [Test]
        public void AI_는_놓을_자리가_없는_건물을_건너뛴다()
        {
            using var field = new Battlefield(ForestAround(NarrowField));
            field.StartEconomy(0, food: 450f, wood: 400f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, float2.zero);
            // 병영 앞 차례(밭 2·벌목장 3)는 다 지은 것으로, 들판을 차지하지 않게 멀리
            field.SpawnBuilding(BuildingKind.Lodge, 0, new float2(-80f, -80f));
            for (int i = 0; i < 2; i++) field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-60f + i * 12f, -80f));
            for (int i = 0; i < 3; i++) field.SpawnBuilding(BuildingKind.LumberCamp, 0, new float2(-30f + i * 12f, -80f));
            var ai = new TeamAi(field, 0);
            ai.Think();
            Assert.That(field.CountBuildings(0, BuildingKind.Barracks), Is.EqualTo(0), "이 들판에는 병영이 들어가지 않는다");
            Assert.That(field.CountBuildings(0, BuildingKind.Farm), Is.EqualTo(3), "병영을 건너뛰고 다음 차례인 밭을 짓는다");
        }

        const float NarrowField = 18.5f;
    }
}
