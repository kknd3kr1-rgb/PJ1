using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 한 번의 맞음과 때린 쪽 (<see cref="Battlefield.HitsThisTick"/>). 화면의 무기별 타격 효과(칼 궤적·창 선·흙먼지)를 고르는 데만 쓴다.
    /// </summary>
    public struct UnitHit
    {
        /// <summary>맞은 유닛·건물.</summary>
        public Entity Target;

        /// <summary>때린 유닛의 병종 번호 (<see cref="UnitCatalog.All"/> 순서). 모르면 -1 (쏜 유닛이 이미 죽은 투사체 등).</summary>
        public int AttackerType;

        /// <summary>때린 유닛의 그때 자리 (병종을 모르면 0).</summary>
        public float2 AttackerPosition;
    }
}
