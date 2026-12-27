using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>건물 짓는 중·손상 단계의 값 (<see cref="BuildingLook"/>).</summary>
    public class BuildingLookTests
    {
        [Test]
        public void 짓는_중에는_진행만큼_높아진다()
        {
            const float top = 6f;
            float last = 0f;
            for (float p = 0.15f; p < BuildingLook.RiseTo - 0.01f; p += 0.05f)
            {
                float h = BuildingLook.CutHeight(p, top);
                Assert.That(h, Is.GreaterThan(last).And.LessThan(top), $"진행 {p}");
                last = h;
            }
            Assert.That(BuildingLook.CutHeight(0.95f, top), Is.EqualTo(BuildingLook.NoCut), "마무리 때는 다 보인다");
            Assert.That(BuildingLook.ScaffoldLevels(0.1f, top, 3f), Is.EqualTo(1));
            Assert.That(BuildingLook.ScaffoldLevels(BuildingLook.NoCut, top, 3f), Is.EqualTo(4), "6m 건물 = 네 층");
            Assert.That(BuildingLook.ScaffoldLevels(BuildingLook.NoCut, 50f, 3f), Is.EqualTo(BuildingLook.MaxScaffoldLevels));
            Assert.That(BuildingLook.ScaffoldLevels(BuildingLook.NoCut, top, 5f), Is.EqualTo(BuildingLook.WideScaffoldLevels), "넓은 건물은 두 층만");
        }

        [Test]
        public void 손상_단계는_66퍼센트와_33퍼센트에서_바뀐다()
        {
            Assert.That(new[] { 1f, 0.67f, 0.65f, 0.34f, 0.32f, 0f }.Select(BuildingLook.Stage), Is.EqualTo(new[] { 0, 0, 1, 1, 2, 2 }));
            Assert.That(BuildingLook.Scorch(0.67f), Is.Zero);
            Assert.That(BuildingLook.Scorch(0.34f), Is.LessThan(BuildingLook.BrokenScorch), "셰이더 1단계");
            Assert.That(BuildingLook.Scorch(0.32f), Is.GreaterThan(BuildingLook.BrokenScorch), "셰이더 2단계");
            string shader = System.IO.File.ReadAllText(Application.dataPath + "/PJ1/Presentation/Resources/PJ1/Instanced.shader");
            Assert.That(shader, Does.Contain("#define PJ1_BROKEN 0.675"), "셰이더와 같은 값");
        }

        [Test]
        public void 무너진_성벽은_단계마다_늘고_되돌아오지_않는다()
        {
            var pieces = Enumerable.Range(0, 4).SelectMany(s => Enumerable.Range(0, 12).Select(i => s * 64 + i)).ToArray();
            int one = pieces.Count(i => BuildingLook.WallBroken(i, 1)), two = pieces.Count(i => BuildingLook.WallBroken(i, 2));
            Assert.That(pieces.Count(i => BuildingLook.WallBroken(i, 0)), Is.Zero);
            Assert.That(one, Is.InRange(5, 17), "48조각 중 1단계"); Assert.That(two, Is.InRange(16, 32), "48조각 중 2단계");
            Assert.That(pieces.Where(i => BuildingLook.WallBroken(i, 1)).All(i => BuildingLook.WallBroken(i, 2)));
        }

        [Test]
        public void 연기와_불티는_품질을_낮추면_줄어든다()
        {
            foreach (int stage in new[] { 1, 2 })
                for (int q = 0; q < 2; q++)
                    Assert.That(BuildingLook.SmokePuffs(stage, q), Is.GreaterThan(0).And.LessThan(BuildingLook.SmokePuffs(stage, q + 1)));
            Assert.That(BuildingLook.SmokePuffs(2, 2), Is.EqualTo(16), "높음의 기둥은 전과 같다");
            Assert.That(BuildingLook.Sparks(2, 0), Is.Zero);
            Assert.That(BuildingLook.Sparks(1, 2), Is.Zero, "불티는 33% 아래만");
        }
    }
}
