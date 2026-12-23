using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>지형 셰이더가 바위로 칠할 깎아지른 칸 판정 (그래픽 재설계 R7).</summary>
    public class CragTests
    {
        [Test]
        public void 절벽과_급하게_솟은_산만_깎아지른_칸()
        {
            var map = new TerrainMap(12, 12, 2f);
            map.Fill(2, 2, 4, 4, TerrainType.Cliff);
            map.Fill(7, 7, 9, 9, TerrainType.Mountain);
            Assert.IsTrue(TerrainRenderer.IsCrag(map, 3, 3), "절벽 칸");
            Assert.IsFalse(TerrainRenderer.IsCrag(map, 0, 0), "들판");
            Assert.IsFalse(TerrainRenderer.IsCrag(map, 5, 3), "절벽 옆 들판은 아님");
            Assert.IsFalse(TerrainRenderer.IsCrag(map, 7, 8), "한 단짜리 산 가장자리는 완만함");
            Assert.IsFalse(TerrainRenderer.IsCrag(map, -1, 0), "맵 밖");
            map.SetMountainLevel(8, 8, 4);
            Assert.IsTrue(TerrainRenderer.IsCrag(map, 8, 8), "이웃보다 두 단 넘게 솟은 산");
        }
    }
}
