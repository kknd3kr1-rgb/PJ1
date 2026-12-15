namespace PJ1.Simulation
{
    /// <summary>테스트용 맵. 모든 지형 요소를 한 장에 배치한다 (core/TestMaps.cs 와 같음).</summary>
    public static class TestMaps
    {
        /// <summary>
        /// 100m × 100m (2m 칸 50×50).
        /// 가운데 동서 포장도로, 남북 흙도로 두 줄, 서쪽 숲, 북동쪽 산(남쪽 면은 절벽),
        /// 남쪽 절벽 능선과 그 사이를 지나는 협곡, 능선 남쪽의 넓은 계곡.
        /// </summary>
        public static TerrainMap Skirmish()
        {
            var map = new TerrainMap(50, 50, 2f, TerrainType.Field);

            // 도로
            map.Fill(0, 24, 49, 25, TerrainType.PavedRoad);
            map.Fill(12, 0, 12, 23, TerrainType.DirtRoad);
            map.Fill(37, 26, 37, 49, TerrainType.DirtRoad);

            // 숲 (서남쪽)
            map.Fill(2, 30, 10, 44, TerrainType.Forest);
            map.Fill(14, 4, 19, 9, TerrainType.Forest);

            // 산 (북동쪽): 남쪽 면은 절벽, 서쪽·북쪽은 경사로 오를 수 있음
            map.Fill(32, 3, 45, 14, TerrainType.Mountain);
            map.Fill(32, 15, 45, 15, TerrainType.Cliff);

            // 절벽 능선과 협곡 (남쪽)
            map.Fill(16, 34, 32, 39, TerrainType.Cliff);
            map.Fill(23, 34, 25, 39, TerrainType.Canyon);

            // 계곡 (능선 남쪽, 넓은 저지대)
            map.Fill(14, 40, 34, 49, TerrainType.Valley);

            return map;
        }
    }
}
