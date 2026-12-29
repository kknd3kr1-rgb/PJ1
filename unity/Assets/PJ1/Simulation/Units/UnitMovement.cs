using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 유닛 이동 규칙 (core GameWorld 의 FollowOrder·MoveToward·StepLength·PushShare). Burst 잡에서 부른다.
    /// </summary>
    public static class UnitMovement
    {
        /// <summary>직선으로 가도 되는지 다시 확인하는 간격 (초).</summary>
        public const float OrderCheckInterval = 0.5f;

        /// <summary>슬롯 근처(반경×2 + 1.5m)에서 이 시간 동안 더 가까워지지 못하면 도착으로 본다 (아군·지형에 막힘).</summary>
        public const float NearStallTime = 1f;

        /// <summary>슬롯과 멀어도 이 시간 동안 전혀 가까워지지 못하면 그 자리에서 멈춘다.</summary>
        public const float FarStallTime = 8f;

        /// <summary>슬롯까지 이보다 멀면 직선 확인 없이 흐름장을 따른다 (긴 직선 검사 비용 절약).</summary>
        public const float OrderDirectCheckRange = 40f;

        /// <summary>슬롯에서 이보다 멀고 흐름장을 따라 돌아가는 중이면 진척을 흐름장 남은 비용으로 잰다 (큰 우회도 멈추지 않게).</summary>
        public const float FlowProgressMinDistance = 12f;

        /// <summary>주기 작업 첫 시점을 팀 안 순번으로 흩는다 (수천 기가 한 틱에 몰리지 않게, 팀 간 대칭 유지).</summary>
        public static float SpreadDelay(int teamIndex) => (teamIndex % 30) / 60f;

        /// <summary>한 틱 이동 거리: 자기 속도(그룹 속도 상한) × 지금 칸 지형 배율 × dt.</summary>
        public static float StepLength(in UnitStats stats, in TerrainGrid terrain, float2 position, float dt, float groupSpeed, float speedScale = 1f)
        {
            float speed = stats.MoveSpeed;
            if (groupSpeed > 0f) speed = math.min(speed, groupSpeed);
            var info = terrain.InfoAt(position);
            float factor = info.Type == TerrainType.Forest && stats.ForestSpeed > 0f ? stats.ForestSpeed : info.SpeedFor(stats.Mounted);
            // 기병이 밀려서 못 가는 칸(높은 산)에 들어가 있으면 빠져나올 수 있게 산 1단계 속도로 움직인다
            if (factor <= 0f) factor = TerrainTable.Mountain(1).SpeedFor(stats.Mounted);
            return speed * speedScale * factor * dt;
        }

        /// <summary>한 지점을 향해 이동. 다음 위치가 통행 불가면 방향만 돌리고 멈춘다.</summary>
        public static void MoveToward(ref float2 position, ref float2 facing, ref UnitMotion motion, in UnitStats stats,
                                      in TerrainGrid terrain, float2 point, float dt, float groupSpeed, byte team, float speedScale = 1f)
        {
            var toPoint = point - position;
            float distance = math.length(toPoint);
            if (distance < 1e-6f) return;

            float step = math.min(StepLength(stats, terrain, position, dt, groupSpeed, speedScale), distance);
            var direction = toPoint / distance;
            var next = step >= distance ? point : position + direction * step;
            facing = direction;
            if (!terrain.IsPassable(next, stats.Mounted)) return;
            // 닫힌 산성 성문: 다른 팀은 못 들어간다 (이미 성문 칸에 있으면 빠져나올 수 있게 막지 않는다)
            if (!terrain.GateLets(next, team) && terrain.GateLets(position, team)) return;

            if (SiegeRules.TooSteep(stats, terrain, position, next)) return;   // 충차는 가파른 산에 못 오른다

            position = next;
            motion.IsMoving = true;
            motion.DistanceTravelled += step;
            motion.RunDistance += step;
        }

        /// <summary>
        /// 명령 목표(슬롯)로 이동. 직선으로 가도 되면 직선, 아니면 흐름장을 따른다. 도착하면 true.
        /// 슬롯이 통행 불가 칸 옆이거나 멈춘 아군에 막히면 영원히 못 닿으므로, 진척이 없으면 도착으로 처리한다.
        /// </summary>
        public static bool FollowOrder(ref UnitOrder order, ref float2 position, ref float2 facing, ref UnitMotion motion,
                                       in UnitStats stats, in TerrainGrid terrain, in FlowFieldSet flows, float dt, byte team, float speedScale = 1f)
        {
            var slot = order.Slot;
            bool hasFlow = flows.IsReady(order.FlowSlot);

            order.CheckTimer -= dt;
            if (order.CheckTimer <= 0f)
            {
                order.CheckTimer = OrderCheckInterval;
                if (!hasFlow) order.Direct = true;
                else if (math.distancesq(position, slot) > OrderDirectCheckRange * OrderDirectCheckRange) order.Direct = false;
                else order.Direct = terrain.IsDirectRouteOk(position, slot, stats.Mounted);
            }

            var waypoint = order.Direct || !hasFlow ? slot : flows.NextWaypoint(order.FlowSlot, terrain, position);
            // 흐름장이 그룹 목표 칸에 닿으면 각자 슬롯으로
            if (hasFlow && math.all(waypoint == flows.Goal(order.FlowSlot))) waypoint = slot;

            MoveToward(ref position, ref facing, ref motion, stats, terrain, waypoint, dt, order.GroupSpeed, team, speedScale);

            float distance = math.distance(position, slot);
            if (distance < 1e-3f) return true;

            // 흐름장을 따라 돌아가는 중이면 직선 거리 대신 흐름장의 남은 비용으로 진척을 본다
            // (슬롯에서 멀어지는 큰 우회도 길을 따라 나아가는 중이면 멈춘 것으로 보지 않는다).
            float progress = distance;
            bool byFlow = false;
            // 슬롯 가까이(무리가 서로 밀치는 곳)에서는 칸 단위 비용이 흔들려 멈춤 판정이 늦어지므로 직선 거리로 잰다.
            if (hasFlow && !order.Direct && !math.all(waypoint == slot) && distance > FlowProgressMinDistance)
            {
                float remaining = flows.CostAt(order.FlowSlot, terrain, position);
                if (!float.IsPositiveInfinity(remaining))
                {
                    progress = remaining;
                    byFlow = true;
                }
            }
            // 잣대가 바뀌면 기준값만 다시 잡는다 (멈춘 시간은 이어서 센다)
            if (byFlow != order.ProgressByFlow)
            {
                order.ProgressByFlow = byFlow;
                order.BestDistance = progress;
            }

            if (progress < order.BestDistance - 0.1f)
            {
                order.BestDistance = progress;
                order.StallTime = 0f;
            }
            else order.StallTime += dt;

            bool near = distance <= stats.Radius * 2f + 1.5f;
            return (near && order.StallTime >= NearStallTime) || order.StallTime >= FarStallTime;
        }

        /// <summary>명령을 지운다 (서 있는 상태).</summary>
        public static void Clear(ref UnitOrder order)
        {
            order.Kind = OrderKind.None;
            order.FlowSlot = -1;
            order.GroupSpeed = 0f;
            order.Retreating = false;
            order.Joining = false;
            order.Sally = false;
            order.HasPost = false;
            order.Returning = false;
            order.Hold = false;   // 자리 지키기는 새 명령에 풀린다 (예약한 지키기는 도착 때 부른 쪽이 다시 켠다)
            order.HoldOnArrival = false;
        }


        /// <summary>겹침 해소에서 자기가 떠안는 몫. 정지한 유닛이 길을 비켜준다.</summary>
        public static float PushShare(bool selfMoving, bool otherMoving)
        {
            if (selfMoving && !otherMoving) return 0.2f;
            if (!selfMoving && otherMoving) return 0.8f;
            return 0.5f;
        }

        /// <summary>
        /// 밀어내기 합산 순서 키: 같은 팀 먼저, 그다음 (팀, 팀 안 순번). 이 순서로 더해 소수점 반올림까지 팀 간 대칭이 되게 한다.
        /// </summary>
        public static long PushOrderKey(byte selfTeam, byte otherTeam, int otherTeamIndex)
            => (otherTeam == selfTeam ? 0L : 1L << 40) + ((long)otherTeam << 32) + otherTeamIndex;
    }
}
