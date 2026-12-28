using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>그래픽 품질 단계: 높음은 예전 값 그대로, 낮을수록 가볍고, 바꾸면 바로 쓰인다.</summary>
    public class GraphicsLevelTests
    {
        static readonly GraphicsLevel[] Levels = { GraphicsLevel.Low, GraphicsLevel.Medium, GraphicsLevel.High };

        [Test]
        public void 높음은_예전_모습과_같은_값()
        {
            var h = GraphicsLevel.Of(2);
            Assert.AreEqual(UnitRenderer.Lod0MaxUnits, h.Lod0MaxUnits);
            Assert.AreEqual(UnitRenderer.Lod1MaxUnits, h.Lod1MaxUnits);
            Assert.AreEqual(1f, h.UnitPixelsScale);
            Assert.AreEqual(1f, h.RenderScale);
            Assert.AreEqual(FxEffects.MaxSpawnPerTick, h.EffectsPerTick);
            Assert.AreEqual(SoftParticles.MaxParticles, h.Particles);
            Assert.IsTrue(!h.SimpleTerrain && h.ForestBushes && h.SmallProps);
            Assert.AreEqual(0, h.NatureLod(1, 21.9f));
            Assert.AreEqual(1, h.NatureLod(1, 24f));
            Assert.AreEqual(0, h.NatureLod(0, 26f));
            Assert.AreEqual(1, h.NatureLod(0, 26.1f));
        }

        [Test]
        public void 단계가_낮을수록_자세한_것을_덜_그린다()
        {
            for (int i = 1; i < Levels.Length; i++)
            {
                GraphicsLevel low = Levels[i - 1], high = Levels[i];
                Assert.Less(low.EffectsPerTick, high.EffectsPerTick);
                Assert.Less(low.Particles, high.Particles);
                Assert.Less(low.RenderScale, high.RenderScale);
                Assert.LessOrEqual(low.NatureLod0Below, high.NatureLod0Below);
                foreach (float pixels in new[] { 10f, 15f, 18f, 27f, 45f, 60f, 90f })
                    foreach (int count in new[] { 50, 200, 300, 1000, 2000, 6000 })
                        Assert.GreaterOrEqual(UnitRenderer.ChooseLod(pixels, count, 0, low), UnitRenderer.ChooseLod(pixels, count, 0, high), $"{pixels}px {count}기");
            }
            Assert.AreEqual(1, GraphicsLevel.Low.NatureLod(0, 5f), "낮음은 줌인해도 간단한 나무");
        }

        [Test]
        public void 품질을_바꾸면_지형_셰이더가_바로_바뀐다()
        {
            int before = GraphicsOptions.Quality;
            try
            {
                GraphicsOptions.UseForNow(0);
                Assert.AreSame(GraphicsLevel.Low, GraphicsOptions.Level);
                Assert.IsTrue(Shader.IsKeywordEnabled(GraphicsLevel.SimpleTerrainKeyword));
                GraphicsOptions.UseForNow(2);
                Assert.AreSame(GraphicsLevel.High, GraphicsOptions.Level);
                Assert.IsFalse(Shader.IsKeywordEnabled(GraphicsLevel.SimpleTerrainKeyword));
            }
            finally { GraphicsOptions.UseForNow(before); }
        }
    }
}
