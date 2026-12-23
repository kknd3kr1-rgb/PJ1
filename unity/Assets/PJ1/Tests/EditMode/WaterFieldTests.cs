using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>R7 물가 (docs/graphics-rebuild.md 기법 7): 계곡 칸에서 만든 물 거리장이 가장자리 0, 안쪽 +, 바깥 − 이고, 길을 놓아 계곡이 바뀌면 다시 계산된다.</summary>
    public class WaterFieldTests
    {
        [Test]
        public void ChamferDistanceCountsCellsToNearestTarget()
        {
            // 5×1 줄: 가운데 한 칸만 안쪽
            var inside = new[] { false, false, true, false, false };
            var toInside = TerrainRenderer.ChamferDistance(inside, 5, 1, true);
            Assert.AreEqual(new[] { 2f, 1f, 0f, 1f, 2f }, toInside);
            var toOutside = TerrainRenderer.ChamferDistance(inside, 5, 1, false);
            Assert.AreEqual(1f, toOutside[2]);
            Assert.AreEqual(0f, toOutside[0]);
            // 대각선은 √2
            var diag = TerrainRenderer.ChamferDistance(new[] { true, false, false, false }, 2, 2, true);
            Assert.AreEqual(1.41421356f, diag[3], 1e-4f);
        }

        [Test]
        public void ValleyStripHasSignedShoreDistance()
        {
            // 들판 안 세로 계곡 띠 x = 10..21 (12칸 = 24m)
            var map = new TerrainMap(32, 16, 2f, TerrainType.Field);
            for (int y = 0; y < 16; y++)
                for (int x = 10; x < 22; x++) map[x, y] = TerrainType.Valley;
            var go = new GameObject("시험 지형");
            try
            {
                var t = go.AddComponent<TerrainRenderer>();
                t.Build(map);
                Assert.AreEqual(1f, t.WaterDistanceAt(10, 8), 1e-2f, "계곡 가장자리 칸 중심 = 반 칸 안쪽");
                Assert.AreEqual(-1f, t.WaterDistanceAt(9, 8), 1e-2f, "계곡 옆 들판 칸 중심 = 반 칸 바깥");
                Assert.AreEqual(11f, t.WaterDistanceAt(15, 8), 1e-2f, "가운데는 가장자리에서 5.5칸");
                Assert.AreEqual(-TerrainRenderer.WaterFieldRange, t.WaterDistanceAt(0, 8), 1e-2f, "먼 들판은 범위에서 자름");

                // 계곡 가운데에 흙길 두 줄을 놓으면 그 둘레 거리장이 다시 계산된다
                for (int y = 0; y < 16; y++) { map[15, y] = TerrainType.DirtRoad; map[16, y] = TerrainType.DirtRoad; }
                t.CheckChangesNow();
                Assert.Less(t.WaterDistanceAt(15, 8), 0f, "길이 된 칸은 계곡 밖");
                Assert.AreEqual(5f, t.WaterDistanceAt(12, 8), 1e-2f, "길 옆 계곡 칸까지 거리가 줄어듦");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
