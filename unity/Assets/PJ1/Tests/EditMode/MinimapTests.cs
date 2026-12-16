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
            MinimapImage.Dots(pixels, size, map, new[] { (new float2(10, 10), red) });
            var p = MinimapImage.PixelOf(map, size, new float2(10, 10));
            Assert.That(pixels[p.y * size + p.x], Is.EqualTo(red));
            MinimapImage.Square(pixels, size, new int2(0, 0), 2, red);
            Assert.That(pixels[2 * size + 2], Is.EqualTo(red));
            Assert.That(pixels[3 * size + 3], Is.Not.EqualTo(red));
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
