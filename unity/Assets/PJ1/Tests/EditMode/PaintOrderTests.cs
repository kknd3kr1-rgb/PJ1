using System.IO;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>땅을 유닛 뒤에 그리기 (2026-12-29): 순서가 어긋나면 느려지거나, 언덕에 가려진 유닛이 비치지 않는다.</summary>
    public class PaintOrderTests
    {
        [Test]
        public void 땅은_유닛보다_나중_실루엣보다_먼저()
        {
            var unit = Resources.Load<Shader>("PJ1/UnitModel");
            Assert.That(TerrainRenderer.GroundQueue, Is.GreaterThan(unit.renderQueue));
            Assert.That(TerrainRenderer.GroundQueue, Is.LessThan(UnitRenderer.SilhouetteQueue));
        }

        [Test]
        public void 땅이_덮은_픽셀은_보이는_유닛_표시를_지운다()
        {
            string shader = File.ReadAllText(Path.Combine(Application.dataPath, "PJ1/Presentation/Resources/PJ1/Terrain.shader"));
            StringAssert.Contains("Stencil { Ref 0 WriteMask 8 Comp Always Pass Replace }", shader);
        }
    }
}
