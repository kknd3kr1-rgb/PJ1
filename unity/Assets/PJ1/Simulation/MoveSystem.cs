using Unity.Burst;
using Unity.Entities;

namespace PJ1.Simulation
{
    /// <summary>이동 명령을 받은 유닛을 한 틱 움직인다 (Burst, 병렬 Job).</summary>
    [BurstCompile]
    public partial struct MoveSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            new MoveJob { Dt = SimTime.TickSeconds }.ScheduleParallel();
        }

        [BurstCompile]
        partial struct MoveJob : IJobEntity
        {
            public float Dt;

            void Execute(ref Position position, ref MoveOrder order)
            {
                if (!order.HasTarget) return;
                position.Value = MoveRules.Step(position.Value, order.Target, order.Speed, Dt, out bool arrived);
                if (arrived) order.HasTarget = false;
            }
        }
    }
}
