using Unity.Collections;

namespace PJ1.Simulation
{
    /// <summary>측정용 지형 효과별 피해 합 (<see cref="TerrainEdge"/>). 판을 불러오면 0 부터 다시 센다 (저장하지 않음).</summary>
    public sealed partial class Battlefield
    {
        NativeArray<float> _terrainDamage;

        /// <summary>이 팀이 지금까지 주고받은 유닛 피해 (종류별). 팀 번호가 <see cref="TerrainEdge.MaxTeams"/> 이상이면 모두 0.</summary>
        public TerrainDamage TerrainDamageOf(byte team)
        {
            var dealt = new float[TerrainEdge.Kinds];
            var taken = new float[TerrainEdge.Kinds];
            if (team < TerrainEdge.MaxTeams)
                for (int k = 0; k < TerrainEdge.Kinds; k++)
                {
                    dealt[k] = _terrainDamage[team * TerrainEdge.PerTeam + k];
                    taken[k] = _terrainDamage[team * TerrainEdge.PerTeam + TerrainEdge.Kinds + k];
                }
            return new TerrainDamage(dealt, taken);
        }
    }
}
