using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>유닛 위치 (지면 2D, m).</summary>
    public struct Position : IComponentData
    {
        public float2 Value;
    }

    /// <summary>이동 목표와 속도. HasTarget 이 false 면 서 있다.</summary>
    public struct MoveOrder : IComponentData
    {
        public float2 Target;
        public float Speed;
        public bool HasTarget;
    }

    /// <summary>이동 계산 (순수 함수, Burst 호환). 규칙 계산은 이렇게 분리해 테스트한다.</summary>
    public static class MoveRules
    {
        /// <summary>도착으로 보는 거리 (m).</summary>
        public const float ArriveDistance = 0.05f;

        /// <summary>한 틱 이동. 목표를 지나치지 않는다. 도착하면 arrived = true.</summary>
        public static float2 Step(float2 position, float2 target, float speed, float dt, out bool arrived)
        {
            float2 delta = target - position;
            float distance = math.length(delta);
            float step = speed * dt;
            if (distance <= math.max(step, ArriveDistance))
            {
                arrived = true;
                return target;
            }
            arrived = false;
            return position + delta / distance * step;
        }
    }
}
