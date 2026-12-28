using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>미니맵 그림: 좌표 변환·지형 색·안개·점 (화면 없이).</summary>
    public class MinimapTests
    {
        [Test]
        public void 지면과_미니맵_픽셀은_서로_맞는다()
        {
            var map = new TerrainMap(100, 50, 2f);   // 200m × 100m
            Assert.That(MinimapImage.PixelOf(map, 100, new float2(-100, -50)), Is.EqualTo(new int2(0, 0)));
            Assert.That(MinimapImage.PixelOf(map, 100, new float2(99.9f, 49.9f)), Is.EqualTo(new int2(99, 99)));
            Assert.That(MinimapImage.PixelOf(map, 100, new float2(500, -500)), Is.EqualTo(new int2(99, 0)));   // 맵 밖은 가장자리
            var g = MinimapImage.GroundOf(map, new float2(0.75f, 0.25f));
            Assert.That(g.x, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(g.y, Is.EqualTo(-25f).Within(1e-4f));
        }

        [Test]
        public void 바탕은_지형_색이고_안개는_미탐색_검정_탐색됨_어둡게()
        {
            var map = new TerrainMap(64, 64, 2f);
            map.Fill(0, 0, 31, 63, TerrainType.Forest);   // 왼쪽 절반 숲
            const int size = 64;
            var basePixels = new Color32[size * size];
            MinimapImage.BuildBase(map, size, basePixels);
            Assert.That(basePixels[10 * size + 5], Is.EqualTo(MinimapImage.TerrainColor(TerrainType.Forest, 0)));
            Assert.That(basePixels[10 * size + 50], Is.EqualTo(MinimapImage.TerrainColor(TerrainType.Field, 0)));

            using var field = new Battlefield(map);
            var unit = field.Spawn(UnitCatalog.Swordsman, 0, new float2(20, 0));
            var vision = field.VisionOf(0);
            var output = new Color32[size * size];
            MinimapImage.ApplyFog(map, size, basePixels, vision, output);
            var here = MinimapImage.PixelOf(map, size, new float2(20, 0));
            Assert.That(output[here.y * size + here.x], Is.EqualTo(basePixels[here.y * size + here.x]));   // 보임
            Assert.That(output[0], Is.EqualTo(MinimapImage.Unexplored));                                   // 미탐색

            field.IssueMove(new[] { unit }, new float2(-50, 50));
            field.Run(20f);
            MinimapImage.ApplyFog(map, size, basePixels, vision, output);
            var b = basePixels[here.y * size + here.x];
            Assert.That(output[here.y * size + here.x], Is.EqualTo(new Color32((byte)(b.r / 2), (byte)(b.g / 2), (byte)(b.b / 2), 255)));   // 탐색됨
        }

        [Test]
        public void 유닛_점과_건물_네모를_찍는다()
        {
            var map = new TerrainMap(64, 64, 2f);
            const int size = 64;
            var pixels = new Color32[size * size];
            var red = new Color32(255, 0, 0, 255);
            ushort[] work = null;
            MinimapImage.Units(pixels, size, map, new List<(float2, byte)> { (new float2(10, 10), 0) }, new[] { red }, ref work, new List<int>());
            var p = MinimapImage.PixelOf(map, size, new float2(10, 10));
            Assert.That(pixels[p.y * size + p.x], Is.EqualTo(red));
            MinimapImage.Square(pixels, size, new int2(0, 0), 2, red);
            Assert.That(pixels[2 * size + 2], Is.EqualTo(red));
            Assert.That(pixels[3 * size + 3], Is.Not.EqualTo(red));
        }

        [Test]
        public void 어느_화면_크기에서도_유닛_한_기가_보인다()
        {
            var map = new TerrainMap(512, 512, 2f);
            var red = new Color32(255, 0, 0, 255);
            ushort[] work = null;
            foreach (int size in new[] { 147, 220, 293, 440 })
                foreach (float at in new[] { -511.9f, -300.3f, 0f, 77.7f, 511.9f })
                {
                    var pixels = new Color32[size * size];
                    MinimapImage.Units(pixels, size, map, new List<(float2, byte)> { (new float2(at, -at), 0) }, new[] { red }, ref work, new List<int>());
                    Assert.That(pixels.Count(c => c.Equals(red)), Is.EqualTo(4 * MinimapImage.Unit(size) * MinimapImage.Unit(size)), $"{size}픽셀, {at}");
                }
        }

        [Test]
        public void 겹친_점은_많은_팀의_색이고_찍는_차례와_상관없다()
        {
            var map = new TerrainMap(64, 64, 2f);
            const int size = 64;
            var colors = new[] { new Color32(0, 0, 255, 255), new Color32(255, 0, 0, 255) };
            var units = new List<(float2, byte)> { (float2.zero, 0), (float2.zero, 0), (float2.zero, 0), (float2.zero, 1) };
            ushort[] work = null;
            for (int k = 0; k < 2; k++, units.Reverse())
            {
                var pixels = new Color32[size * size];
                MinimapImage.Units(pixels, size, map, units, colors, ref work, new List<int>());
                Assert.IsTrue(pixels.Contains(colors[0]) && !pixels.Contains(colors[1]));
            }
        }

        [Test]
        public void 한_칸짜리_길도_끊기지_않는다()
        {
            var map = new TerrainMap(512, 512, 2f);
            map.Fill(101, 0, 101, 511, TerrainType.DirtRoad);
            const int size = 220;
            var pixels = new Color32[size * size];
            MinimapImage.BuildBase(map, size, pixels);
            var road = MinimapImage.TerrainColor(TerrainType.DirtRoad, 0);
            for (int y = 0; y < size; y++) Assert.IsTrue(Enumerable.Range(0, size).Any(x => pixels[y * size + x].Equals(road)), $"줄 {y}");
        }

        [Test]
        public void 바뀐_칸만_다시_칠해도_전체를_칠한_것과_같다()
        {
            var map = new TerrainMap(512, 512, 2f);
            map.Fill(200, 200, 300, 260, TerrainType.Forest);
            map.Fill(240, 300, 260, 400, TerrainType.Mountain);
            foreach (int size in new[] { 147, 220, 440 })
            {
                byte[] cells = null;
                Color32[] part = new Color32[size * size], whole = new Color32[size * size];
                MinimapImage.UpdateBase(map, size, part, ref cells);
                map.Fill(210, 205, 210, 330, map[210, 205] == TerrainType.DirtRoad ? TerrainType.Field : TerrainType.DirtRoad);
                map.Fill(0, 511, 3, 511, map[0, 511] == TerrainType.Forest ? TerrainType.Field : TerrainType.Forest);
                MinimapImage.UpdateBase(map, size, part, ref cells);
                MinimapImage.BuildBase(map, size, whole);
                Assert.IsTrue(part.SequenceEqual(whole), $"{size}픽셀");
            }
        }

        [Test]
        public void 이어진_보급_범위는_바깥_선만_그린다()
        {
            var map = new TerrainMap(512, 512, 2f);
            const int size = 220;
            var line = new List<int>();
            MinimapImage.SupplyOutline(map, size, new[] { (new float2(-40, 0), 60f), (new float2(40, 0), 60f) }, line);
            var middle = MinimapImage.PixelOf(map, size, float2.zero);
            Assert.IsNotEmpty(line);
            Assert.IsFalse(line.Any(i => i / size == middle.y && math.abs(i % size - middle.x) < 5), "두 원이 겹친 안쪽에는 선이 없다");
            MinimapImage.SupplyOutline(map, size, new (float2, float)[0], line);
            Assert.IsEmpty(line);
        }

        [Test]
        public void 카메라_선은_미니맵_안으로_잘린다()
        {
            float2 a = new float2(-1f, 0.5f), b = new float2(3f, 0.5f);
            Assert.IsTrue(MinimapImage.Clip(ref a, ref b));
            Assert.That(math.distance(a, new float2(0f, 0.5f)) + math.distance(b, new float2(1f, 0.5f)), Is.LessThan(1e-4f));
            a = new float2(-1f, 1.5f); b = new float2(2f, 1.2f);
            Assert.IsFalse(MinimapImage.Clip(ref a, ref b));
        }

        [Test]
        public void 결과_문구는_모두_한국어로_있다()
        {
            foreach (PlaceResult r in System.Enum.GetValues(typeof(PlaceResult)))
                if (r != PlaceResult.NotARoad) Assert.That(GameHud.PlaceText(r), Is.Not.EqualTo(r.ToString()), r.ToString());
            foreach (TrainResult r in System.Enum.GetValues(typeof(TrainResult)))
                if (r != TrainResult.Ok && r != TrainResult.NotABuilding) Assert.That(GameHud.TrainText(r), Is.Not.EqualTo(r.ToString()), r.ToString());
        }
    }
}
