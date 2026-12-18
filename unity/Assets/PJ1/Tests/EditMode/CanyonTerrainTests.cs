using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>협곡 화면 높이 (그래픽 세션에게서 받은 "협곡 각짐", 2026-12-18): 계단처럼 이어진 협곡 칸이 끊기지 않는 한 줄 홈으로 파인다.</summary>
    public class CanyonTerrainTests
    {
        static TerrainRenderer Build(TerrainMap map, out GameObject go)
        {
            go = new GameObject("시험 지형");
            var t = go.AddComponent<TerrainRenderer>();
            t.Build(map);
            return t;
        }

        [Test]
        public void StairCanyonInMountainIsOneContinuousTrench()
        {
            // 산(3단계) 안에 대각선 계단 협곡: (i, i) 와 (i+1, i) 칸 — 대각선 사이 칸 (i, i+1) 은 산으로 남는다
            var map = new TerrainMap(40, 40, 2f, TerrainType.Mountain);
            for (int i = 8; i < 32; i++)
            {
                map[i, i] = TerrainType.Canyon;
                map[i + 1, i] = TerrainType.Canyon;
            }
            var t = Build(map, out var go);
            try
            {
                float top = t.HeightAt(map.CenterOf(5, 30));
                for (int i = 12; i < 28; i++)
                {
                    float floor = t.HeightAt(map.CenterOf(i, i));
                    // 협곡 칸 둘 사이 꼭짓점(대각선으로만 닿는 자리)도 깊어야 홈이 이어진다
                    var between = (map.CenterOf(i, i) + map.CenterOf(i + 1, i + 1)) * 0.5f;
                    float gap = t.HeightAt(between);
                    Assert.Less(floor, top - 1f, $"협곡 칸 ({i},{i}) 이 둘레 산보다 깊다");
                    Assert.Less(gap, top - 1f, $"대각선 사이 ({i}.5,{i}.5) 에서 홈이 끊기지 않는다 (산 {top:F2}, 사이 {gap:F2})");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CanyonCellCentersHaveNoPits()
        {
            // 지형 메시는 칸마다 중심 정점이 하나 더 있다. 협곡 둘레에서 중심이 네 모서리 평균보다 낮으면 피라미드 구덩이가 생긴다
            var map = new TerrainMap(40, 40, 2f, TerrainType.Mountain);
            for (int i = 8; i < 32; i++) { map[i, i] = TerrainType.Canyon; map[i + 1, i] = TerrainType.Canyon; }
            var t = Build(map, out var go);
            try
            {
                float cs = map.CellSize, hw = map.Width * cs * 0.5f, hh = map.Height * cs * 0.5f;
                int checkedCenters = 0;
                foreach (var f in go.GetComponentsInChildren<MeshFilter>())
                    foreach (var v in f.sharedMesh.vertices)
                    {
                        float fx = (v.x + hw) / cs - 0.5f, fz = (v.z + hh) / cs - 0.5f;
                        int x = Mathf.RoundToInt(fx), z = Mathf.RoundToInt(fz);
                        if (math.abs(fx - x) > 1e-3f || math.abs(fz - z) > 1e-3f || !map.InBounds(x, z)) continue;   // 칸 중심 정점만
                        bool near = false;
                        for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                            near |= map.InBounds(x + dx, z + dz) && map[x + dx, z + dz] == TerrainType.Canyon;
                        if (!near) continue;
                        float corners = 0;
                        for (int k = 0; k < 4; k++) corners += t.HeightAt(new float2((x + (k & 1)) * cs - hw, (z + (k >> 1)) * cs - hh));
                        Assert.AreEqual(corners / 4f, v.y, 0.05f, $"칸 ({x},{z}) 중심 정점이 모서리 평균과 같은 높이");
                        checkedCenters++;
                    }
                Assert.Greater(checkedCenters, 40, "협곡 둘레 칸 중심 정점을 찾았다");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CanyonWallsSlopeWithoutSteps()
        {
            // 협곡을 가로지르는 단면: 바닥에서 벽 위로 갈수록 높이가 줄지 않는다 (지그재그·구덩이 없음)
            var map = new TerrainMap(40, 40, 2f, TerrainType.Mountain);
            for (int y = 0; y < 40; y++) { map[19, y] = TerrainType.Canyon; map[20, y] = TerrainType.Canyon; }
            var t = Build(map, out var go);
            try
            {
                float2 a = map.CenterOf(20, 20);
                float prev = float.MinValue;
                for (float d = 0; d <= 10f; d += 0.5f)
                {
                    float h = t.HeightAt(a + new float2(d, 0));
                    Assert.GreaterOrEqual(h, prev - 1e-3f, $"바닥에서 {d}m: {h:F2} (앞 {prev:F2})");
                    prev = h;
                }
                Assert.Less(t.HeightAt(a), -0.5f, "협곡 바닥은 땅보다 낮다");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
