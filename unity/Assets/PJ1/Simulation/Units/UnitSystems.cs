using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    // 한 틱의 순서 (Battlefield.Tick 이 이 순서로 부른다, core GameWorld.Tick 과 같은 흐름):
    //  ① 틱 시작 기록 → ② 명령 이동 → ③ 투사체 → ④ 피해 적용 → ⑤ 밀어내기 → ⑥ 죽은 유닛 제거
    // 전투 판단(대상 찾기·추격·공격·반격)은 다음 묶음에서 ②와 ③ 사이에 들어간다.

    /// <summary>① 틱 시작: 이동 여부를 지우고 틱 시작 위치를 기록한다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitBeginTickSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new BeginJob().ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct BeginJob : IJobEntity
        {
            void Execute(ref UnitMotion motion, in Position position, in UnitCore core)
            {
                motion.IsMoving = false;
                motion.TickStart = position.Value;
            }
        }
    }

    /// <summary>② 명령 이동: 이동 명령을 받은 유닛이 슬롯으로 간다 (직선 또는 흐름장). 도착하면 명령을 지운다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitMoveSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            state.Dependency = new MoveJob
            {
                Terrain = context.Terrain,
                Flows = context.Flows,
                Dt = SimTime.TickSeconds,
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct MoveJob : IJobEntity
        {
            [ReadOnly] public TerrainGrid Terrain;
            [ReadOnly] public FlowFieldSet Flows;
            public float Dt;

            void Execute(ref Position position, ref Facing facing, ref UnitMotion motion, ref UnitOrder order, in UnitCore core)
            {
                if (order.Kind != OrderKind.None)
                {
                    if (UnitMovement.FollowOrder(ref order, ref position.Value, ref facing.Value, ref motion, core.Stats, Terrain, Flows, Dt))
                        UnitMovement.Clear(ref order);
                }
                if (!motion.IsMoving) motion.RunDistance = 0f;
            }
        }
    }

    /// <summary>③ 투사체: 대상을 따라 날아가 닿으면 피해 목록에 넣는다. 대상이 사라지면 빗나간 것으로 지운다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct ProjectileSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new FlyJob
            {
                Positions = SystemAPI.GetComponentLookup<Position>(true),
                Incoming = SystemAPI.GetComponentLookup<IncomingDamage>(),
                Damage = context.Damage,
                Commands = commands,
                Dt = SimTime.TickSeconds,
            }.Schedule(state.Dependency);
            state.Dependency.Complete();   // 피해 목록을 다음 단계가 바로 쓴다
            commands.Playback(state.EntityManager);
            commands.Dispose();
        }

        /// <summary>한 스레드에서 차례로 (피해 목록에 넣는 순서를 고정).</summary>
        [BurstCompile]
        partial struct FlyJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<Position> Positions;
            public ComponentLookup<IncomingDamage> Incoming;
            public NativeList<DamageEvent> Damage;
            public EntityCommandBuffer Commands;
            public float Dt;

            void Execute(Entity entity, ref Projectile p)
            {
                if (!Positions.TryGetComponent(p.Target, out var target))
                {
                    Commands.DestroyEntity(entity);
                    return;
                }

                var targetPosition = target.Value;
                p.TargetPosition = targetPosition;
                var toTarget = targetPosition - p.Position;
                float distance = math.length(toTarget);
                float step = p.Speed * Dt;
                if (distance <= step)
                {
                    p.Position = targetPosition;
                    Damage.Add(new DamageEvent
                    {
                        Target = p.Target, Amount = p.Damage,
                        Attacker = p.Owner, AttackerTeam = p.OwnerTeam, AttackerTeamIndex = p.OwnerTeamIndex,
                    });
                    if (Incoming.HasComponent(p.Target))
                    {
                        var incoming = Incoming[p.Target];
                        incoming.Value = math.max(0f, incoming.Value - p.Damage);
                        Incoming[p.Target] = incoming;
                    }
                    Commands.DestroyEntity(entity);
                }
                else
                {
                    p.Position += toTarget / distance * step;
                }
            }
        }
    }

    /// <summary>
    /// ④ 피해 적용: 이번 틱에 모인 피해를 정해진 순서(대상 → 공격자 팀·순번 → 피해량)로 정렬해 한꺼번에 뺀다.
    /// 같은 틱에 서로 때린 두 유닛은 둘 다 피해를 받는다. 체력이 0 이하가 되면 죽은 것으로 보고 ⑥ 에서 지운다.
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct DamageSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            state.Dependency = new ApplyJob
            {
                Damage = context.Damage,
                Healths = SystemAPI.GetComponentLookup<Health>(),
            }.Schedule(state.Dependency);
            state.Dependency.Complete();
        }

        public struct DamageOrder : IComparer<DamageEvent>
        {
            public int Compare(DamageEvent a, DamageEvent b)
            {
                if (a.Target.Index != b.Target.Index) return a.Target.Index.CompareTo(b.Target.Index);
                if (a.Target.Version != b.Target.Version) return a.Target.Version.CompareTo(b.Target.Version);
                if (a.AttackerTeam != b.AttackerTeam) return a.AttackerTeam.CompareTo(b.AttackerTeam);
                if (a.AttackerTeamIndex != b.AttackerTeamIndex) return a.AttackerTeamIndex.CompareTo(b.AttackerTeamIndex);
                return a.Amount.CompareTo(b.Amount);
            }
        }

        [BurstCompile]
        struct ApplyJob : IJob
        {
            public NativeList<DamageEvent> Damage;
            public ComponentLookup<Health> Healths;

            public void Execute()
            {
                if (Damage.Length == 0) return;
                Damage.Sort(new DamageOrder());
                for (int i = 0; i < Damage.Length; i++)
                {
                    var d = Damage[i];
                    if (!Healths.HasComponent(d.Target)) continue;
                    var h = Healths[d.Target];
                    h.Value -= d.Amount;
                    Healths[d.Target] = h;
                }
                Damage.Clear();
            }
        }
    }

    /// <summary>밀어내기 격자 한 칸에 담는 유닛 정보 (틱 중간의 위치 사본).</summary>
    public struct SeparationEntry
    {
        public Entity Entity;
        public float2 Position;
        public float Radius;
        public byte Team;
        public int TeamIndex;
        public bool Moving;
    }

    /// <summary>
    /// ⑤ 밀어내기: 겹친 유닛끼리 서로 밀어낸다. 밀림량은 유닛마다 위치 사본으로 따로 계산해 동시에 적용하고,
    /// 더하는 순서도 (같은 팀 먼저, 팀, 팀 안 순번) 으로 고정해 병렬 처리 순서와 무관하게 같은 결과가 나온다.
    /// 밀린 자리가 통행 불가면 밀지 않는다. 격자 칸은 1m (가장 큰 유닛 지름 0.9m 이상) 라 3×3 칸만 본다.
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct SeparationSystem : ISystem
    {
        public const float CellSize = 1f;

        NativeParallelMultiHashMap<int, SeparationEntry> _grid;
        EntityQuery _units;

        public void OnCreate(ref SystemState state)
        {
            _grid = new NativeParallelMultiHashMap<int, SeparationEntry>(1024, Allocator.Persistent);
            _units = SystemAPI.QueryBuilder().WithAll<Position, UnitCore, Team, UnitMotion, Health>().Build();
            state.RequireForUpdate<BattleContext>();
        }

        public void OnDestroy(ref SystemState state) => _grid.Dispose();

        /// <summary>칸 번호 → 키 (±32768 칸 안에서 겹치지 않음. 해시 충돌로 같은 유닛을 두 번 세지 않게).</summary>
        public static int CellKey(int2 c) => c.y * 65536 + (c.x + 32768);

        public static int2 CellOf(float2 p) => (int2)math.floor(p / CellSize);

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            int count = _units.CalculateEntityCount();
            _grid.Clear();
            if (_grid.Capacity < count) _grid.Capacity = count;

            state.Dependency = new BuildJob { Grid = _grid.AsParallelWriter() }.ScheduleParallel(_units, state.Dependency);
            state.Dependency = new PushJob { Grid = _grid, Terrain = context.Terrain }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct BuildJob : IJobEntity
        {
            public NativeParallelMultiHashMap<int, SeparationEntry>.ParallelWriter Grid;

            void Execute(Entity entity, in Position position, in UnitCore core, in Team team, in UnitMotion motion, in Health health)
            {
                if (health.Value <= 0f) return;   // 이번 틱에 죽은 유닛은 밀지도 밀리지도 않는다
                Grid.Add(CellKey(CellOf(position.Value)), new SeparationEntry
                {
                    Entity = entity, Position = position.Value, Radius = core.Stats.Radius,
                    Team = team.Value, TeamIndex = core.TeamIndex, Moving = motion.IsMoving,
                });
            }
        }

        struct Contribution
        {
            public long Key;
            public float2 Push;
        }

        [BurstCompile]
        partial struct PushJob : IJobEntity
        {
            [ReadOnly] public NativeParallelMultiHashMap<int, SeparationEntry> Grid;
            [ReadOnly] public TerrainGrid Terrain;

            void Execute(Entity entity, ref Position position, in Facing facing, in UnitCore core, in Team team, in UnitMotion motion, in Health health)
            {
                if (health.Value <= 0f) return;
                var self = position.Value;
                float selfRadius = core.Stats.Radius;
                var contributions = new FixedList4096Bytes<Contribution>();

                var c = CellOf(self);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (!Grid.TryGetFirstValue(CellKey(c + new int2(dx, dy)), out var other, out var it)) continue;
                        do
                        {
                            if (other.Entity == entity) continue;
                            var away = self - other.Position;
                            float minDistance = selfRadius + other.Radius;
                            float distSq = math.lengthsq(away);
                            if (distSq >= minDistance * minDistance) continue;

                            float distance = math.sqrt(distSq);
                            // 완전히 겹치면 자기 진행 방향의 반대로 물러난다 (팀 간 대칭)
                            var normal = distance > 1e-4f ? away / distance : -facing.Value;
                            float overlap = minDistance - distance;
                            if (contributions.Length < contributions.Capacity)
                                contributions.Add(new Contribution
                                {
                                    Key = UnitMovement.PushOrderKey(team.Value, other.Team, other.TeamIndex),
                                    Push = normal * (overlap * UnitMovement.PushShare(motion.IsMoving, other.Moving)),
                                });
                        } while (Grid.TryGetNextValue(out other, ref it));
                    }

                if (contributions.Length == 0) return;
                // 키 순서로 정렬 (삽입 정렬, 보통 몇 개뿐)
                for (int i = 1; i < contributions.Length; i++)
                {
                    var item = contributions[i];
                    int j = i - 1;
                    while (j >= 0 && contributions[j].Key > item.Key)
                    {
                        contributions[j + 1] = contributions[j];
                        j--;
                    }
                    contributions[j + 1] = item;
                }
                var total = float2.zero;
                for (int i = 0; i < contributions.Length; i++) total += contributions[i].Push;
                if (math.all(total == float2.zero)) return;

                var moved = self + total;
                if (Terrain.IsPassable(moved, core.Stats.Mounted)) position.Value = moved;
            }
        }
    }

    /// <summary>⑥ 죽은 유닛(체력 0 이하)을 지운다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitCleanupSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new RemoveJob { Commands = commands.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            commands.Playback(state.EntityManager);
            commands.Dispose();
        }

        [BurstCompile]
        partial struct RemoveJob : IJobEntity
        {
            public EntityCommandBuffer.ParallelWriter Commands;

            void Execute(Entity entity, [ChunkIndexInQuery] int chunkIndex, in Health health, in UnitCore core)
            {
                if (health.Value <= 0f) Commands.DestroyEntity(chunkIndex, entity);
            }
        }
    }
}
