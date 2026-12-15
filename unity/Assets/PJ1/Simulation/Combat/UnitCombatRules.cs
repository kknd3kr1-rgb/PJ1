using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>교전 상태 바꾸기 규칙 (core GameWorld 의 SetAutoTarget·GiveUpTarget·ClearOrders·StartMove).</summary>
    public static class UnitCombatRules
    {
        public const float RepathInterval = 0.5f;
        public const float RetargetInterval = 0.5f;
        public const float SearchInterval = 0.5f;

        /// <summary>추격 중 이 시간 동안 대상에 더 가까워지지 못하면 그 적을 포기하고 다른 적을 고른다.</summary>
        public const float ChaseGiveUpTime = 5f;

        /// <summary>포기한 적을 다시 고르지 않는 시간 (초).</summary>
        public const float IgnoreDuration = 10f;

        /// <summary>추격 흐름장 유효 시간 (틱). 지나면 다시 만든다.</summary>
        public const int ChaseFieldLifetimeTicks = 240;

        /// <summary>틱당 새로 만드는 추격 흐름장 수. 넘치면 다음 틱으로 미룬다.</summary>
        public const int ChaseFieldBuildsPerTick = 1;

        /// <summary>보관하는 추격 흐름장 최대 수.</summary>
        public const int MaxChaseFields = 48;

        /// <summary>넓힌 추격 흐름장을 다시 만들 수 있는 최소 간격 (틱).</summary>
        public const int WidenIntervalTicks = 6;

        public static void SetAutoTarget(ref UnitCombat c, Entity target)
        {
            c.Target = target;
            c.TargetIsManual = false;
            c.RepathTimer = 0f;
            c.RetargetTimer = RetargetInterval;
            c.SearchTimer = 0f;
        }

        /// <summary>닿을 수 없는 적을 포기하고 잠시 무시한다. 다음 틱에 다른 적을 찾는다.</summary>
        public static void GiveUpTarget(ref UnitCombat c, Entity target)
        {
            c.IgnoredTarget = target;
            c.IgnoreTimer = IgnoreDuration;
            c.Target = Entity.Null;
            c.TargetIsManual = false;
            c.ChaseTarget = Entity.Null;
            c.ChaseKey = -1;
            c.SearchTimer = 0f;
        }

        /// <summary>명령을 모두 지운다 (대상은 그대로).</summary>
        public static void ClearOrders(ref UnitOrder order, ref UnitCombat c)
        {
            UnitMovement.Clear(ref order);
            order.Patrolling = false;
            order.PatrolFlow = -1;
            c.TargetIsManual = false;
        }

        /// <summary>새 이동·공격 이동을 시작한다: 명령·대상·교전 기록을 지우고 슬롯과 흐름장을 정한다.</summary>
        public static void StartMove(ref UnitOrder order, ref UnitCombat c, int teamIndex, float2 slot, int flowSlot, float groupSpeed, OrderKind kind)
        {
            ClearOrders(ref order, ref c);
            c.Target = Entity.Null;
            c.HasEngaged = false;
            order.Kind = kind;
            order.Slot = slot;
            order.FlowSlot = flowSlot;
            order.GroupSpeed = groupSpeed;
            // 첫 직선 확인 시점을 팀 안 순번으로 흩는다. 그 전까지(흐름장이 붙기 전에는 계속) 슬롯을 향해 직선으로 간다.
            order.Direct = false;
            order.CheckTimer = UnitMovement.SpreadDelay(teamIndex);
            order.BestDistance = float.MaxValue;
            order.StallTime = 0f;
        }
    }
}
