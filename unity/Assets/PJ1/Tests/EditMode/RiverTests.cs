using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>강 건너기 (설계 13-12): 물줄기 판정·여울, 느림·취약·돌격 불가, 다리 놓기·부수기.</summary>
    public class RiverTests
    {
        /// <summary>100×100칸 들판에 y 45~54 (폭 10칸 = 20m) 가로 강.</summary>
        static TerrainMap River()
        {
            var map = new TerrainMap(100, 100, 2f);
            map.Fill(0, 45, 99, 54, TerrainType.Valley);
            Waterways.Mark(map);
            return map;
        }

        static int2 StreamCell(TerrainMap map)
        {
            for (int x = 0; x < map.Width; x++) if (map.WaterAt(x, 50) == WaterKind.Stream) return new int2(x, 50);
            throw new System.Exception("물줄기 없음");
        }

        [Test]
        public void 강가_5m_안쪽만_물줄기고_여울이_두세_곳_있다()
        {
            var map = River();
            int x = StreamCell(map).x;
            Assert.That(Enumerable.Range(40, 20).Where(y => map.WaterAt(x, y) == WaterKind.Stream), Is.EqualTo(new[] { 47, 48, 49, 50, 51, 52 }),
                "가장자리에서 칸 중심이 5m 이상 들어간 칸");
            int fords = Enumerable.Range(1, 99).Count(i => map.WaterAt(i, 50) == WaterKind.Ford && map.WaterAt(i - 1, 50) != WaterKind.Ford);
            Assert.That(fords, Is.InRange(2, 3));
            foreach (int i in Enumerable.Range(0, 100).Where(i => map.WaterAt(i, 50) == WaterKind.Ford))
                Assert.That(Enumerable.Range(45, 10).All(y => map.WaterAt(i, y) != WaterKind.Stream), $"여울 x={i} 는 강을 끝까지 가로지름");
        }

        [Test]
        public void 만든_맵은_강이_있으면_여울이_있고_같은_시드면_같은_자리다()
        {
            for (int seed = 1; seed <= 8; seed += seed == 1 ? 3 : 4)   // 1·4·8: 강이 넓은 시드
            {
                TerrainMap Make() => MapGenerator.Generate(new MapGenOptions { Seed = seed, Width = 512, Height = 512, CellSize = 2f });
                TerrainMap a = Make(), b = Make();
                int stream = 0, ford = 0;
                for (int y = 0; y < a.Height; y++)
                    for (int x = 0; x < a.Width; x++)
                    {
                        Assert.That(b.WaterAt(x, y), Is.EqualTo(a.WaterAt(x, y)));
                        if (a.WaterAt(x, y) == WaterKind.Stream) stream++;
                        if (a.WaterAt(x, y) == WaterKind.Ford) ford++;
                    }
                Assert.That(stream, Is.GreaterThan(100), $"시드 {seed}: 강이 있어야 하는 맵");
                Assert.That(ford, Is.GreaterThan(0), $"시드 {seed}: 물줄기 {stream}칸인데 여울 없음");
            }
        }

        [Test]
        public void 물줄기는_느리고_취약하며_돌격할_수_없고_여울은_그대로다()
        {
            var map = River();
            var s = StreamCell(map);
            var stream = map.InfoAt(s.x, s.y);
            Assert.That((stream.InfantrySpeed, stream.CavalrySpeed, stream.DamageTaken, stream.AllowCharge), Is.EqualTo((0.4f, 0.5f, 1.15f, false)));
            int fx = Enumerable.Range(0, 100).First(x => map.WaterAt(x, 50) == WaterKind.Ford);
            var ford = map.InfoAt(fx, 50);
            Assert.That((ford.InfantrySpeed, ford.CavalrySpeed, ford.DamageTaken, ford.AllowCharge), Is.EqualTo((0.9f, 0.9f, 1f, true)));

            var sword = UnitCatalog.Swordsman.Stats;
            float wet = CombatRules.ComputeDamage(sword, sword, stream, stream, false), dry = CombatRules.ComputeDamage(sword, sword, ford, ford, false);
            Assert.That(wet, Is.EqualTo(dry * 1.15f).Within(1e-3f));

            using var grid = TerrainGrid.From(map, Unity.Collections.Allocator.Temp);
            for (int i = 0; i < 100; i++)
                Assert.That(grid.InfoAt(new int2(i, 50)).InfantrySpeed, Is.EqualTo(map.InfoAt(i, 50).InfantrySpeed), "잡용 사본도 같은 값");
        }

        [Test]
        public void 다리는_물줄기를_가로질러_놓고_다_지으면_빨라지고_부서지면_물줄기로_돌아간다()
        {
            var map = River();
            var s = StreamCell(map);
            using var field = new Battlefield(map);
            var center = map.CenterOf(s.x, s.y);
            field.Spawn(UnitCatalog.Worker, 0, center);
            var economy = field.StartEconomy(0, food: 1000, wood: 1000, stone: 1000);
            float wood = economy.Wood;

            Assert.That(field.CanPlaceBridge(0, center + new float2(-4, -30), center + new float2(4, -30), out _), Is.EqualTo(PlaceResult.NothingToBuild), "땅 위");
            Assert.That(field.CanPlaceRoad(0, TerrainType.DirtRoad, center, center, out _), Is.EqualTo(PlaceResult.BadTerrain), "물줄기에는 길을 못 깖");
            var from = map.CenterOf(s.x, 44);
            var to = map.CenterOf(s.x, 55);
            Assert.That(field.PlaceBridge(0, from, to, out var bridges), Is.EqualTo(PlaceResult.Ok));
            Assert.That(bridges.Count, Is.EqualTo(10), "강 폭 10칸");
            Assert.That(wood - economy.Wood, Is.EqualTo(BuildingCatalog.Bridge.WoodCost * 10).Within(1e-3f));
            Assert.That(field.CanPlaceBridge(0, from, to, out _), Is.EqualTo(PlaceResult.NothingToBuild), "이미 놓은 자리");

            var middle = bridges.OrderBy(b => math.distance(field.PositionOf(b), center)).First();
            Assert.That(map.WaterAt(s.x, s.y), Is.EqualTo(WaterKind.Stream), "짓는 중에는 아직 물줄기");
            Assert.That(bridges.Count(field.IsBeingBuilt), Is.EqualTo(1), "다리 하나 = 공사 하나, 칸은 차례로");
            field.Run(BuildingCatalog.Bridge.BuildSeconds * bridges.Count + 2f);
            Assert.That(field.BuildingOf(middle).Complete, Is.True);
            Assert.That(map.WaterAt(s.x, s.y), Is.EqualTo(WaterKind.Bridge));
            Assert.That((map.InfoAt(s.x, s.y).InfantrySpeed, map.InfoAt(s.x, s.y).DamageTaken), Is.EqualTo((1f, 1f)));
            Assert.That(map.CostGrid(false)[s.y * map.Width + s.x], Is.EqualTo(1f), "길찾기 비용도 바뀜");

            field.EntityManager.SetComponentData(middle, new Health { Value = 0f });
            field.Tick();
            Assert.That(map.WaterAt(s.x, s.y), Is.EqualTo(WaterKind.Stream), "부서지면 다시 물줄기");
        }

        [Test]
        public void 저장하고_불러와도_물줄기_여울_다리가_같다()
        {
            using var session = new PlaySession(new PlaySession.Options { Seed = 1, MapCells = 512, UnitsPerTeam = 0 });
            var map = session.Map;
            var s = new int2(-1, -1);
            for (int i = 0; i < map.Width * map.Height && s.x < 0; i++)
                if (map.WaterAt(i % map.Width, i / map.Width) == WaterKind.Stream) s = new int2(i % map.Width, i / map.Width);
            session.Battlefield.SpawnBuilding(BuildingKind.Bridge, 0, map.CenterOf(s.x, s.y));
            Assert.That(map.WaterAt(s.x, s.y), Is.EqualTo(WaterKind.Bridge));
            using var loaded = SaveGame.Load(SaveGame.Save(session));
            Assert.That(loaded.Map.BridgeVersion, Is.EqualTo(map.BridgeVersion));
            for (int i = 0; i < map.Width * map.Height; i++)
                if (loaded.Map.WaterAt(i % map.Width, i / map.Width) != map.WaterAt(i % map.Width, i / map.Width)) Assert.Fail($"칸 {i} 의 물 종류가 다름");
        }

        [Test]
        public void 완성된_다리_칸만_걷는_높이가_바닥까지_오른다()
        {
            var map = River();
            var s = StreamCell(map);
            map.SetBridge(s.x, s.y, true);
            using var corners = new Unity.Collections.NativeArray<float>(101 * 101, Unity.Collections.Allocator.Temp);
            var c = corners;
            for (int i = 0; i < c.Length; i++) c[i] = -1.2f;
            TerrainRenderer.RaiseBridges(map, c);
            Assert.That(c[s.y * 101 + s.x], Is.EqualTo(TerrainRenderer.BridgeDeckHeight));
            Assert.That(c[(s.y + 1) * 101 + s.x + 1], Is.EqualTo(TerrainRenderer.BridgeDeckHeight));
            Assert.That(c.Count(v => v > -1f), Is.EqualTo(4), "다리 한 칸의 모서리 넷만");
        }

        [Test]
        public void 걷는_유닛은_물줄기에서_느리다()
        {
            var map = River();
            var s = StreamCell(map);
            var stats = UnitCatalog.Swordsman.Stats;
            using var grid = TerrainGrid.From(map, Unity.Collections.Allocator.Temp);
            float wet = UnitMovement.StepLength(stats, grid, map.CenterOf(s.x, s.y), 1f, 0f), dry = UnitMovement.StepLength(stats, grid, map.CenterOf(s.x, 30), 1f, 0f);
            Assert.That(wet / dry, Is.EqualTo(0.4f).Within(1e-3f));
        }
    }
}
