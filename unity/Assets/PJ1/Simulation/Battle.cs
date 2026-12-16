using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>소속 팀 (0~3).</summary>
    public struct Team : IComponentData
    {
        public byte Value;
    }

    public struct Health : IComponentData
    {
        public float Value;
    }

    /// <summary>싸우는 능력치 (성능 시험용 최소 묶음. 병종·지형 보정은 core 명세를 옮길 때 넣는다).</summary>
    public struct Fighter : IComponentData
    {
        public float Damage;
        public float Range;
        public float Cooldown;
        public float CooldownLeft;
        public float Sight;
        public float Speed;
    }

    /// <summary>지금 노리는 적과 그 위치 (없으면 Entity.Null).</summary>
    public struct AttackTarget : IComponentData
    {
        public Entity Value;
        public float2 Position;
    }

    /// <summary>공간 격자 한 칸에 담는 유닛 정보.</summary>
    public struct GridEntry
    {
        public Entity Entity;
        public float2 Position;
        public byte Team;
    }

    /// <summary>
    /// 전투 한 틱 (성능 시험용 1차 구현). 모든 쌍을 비교하지 않고 공간 격자로 주변 칸만 본다.
    /// 순서: 격자 만들기 → 대상 찾기(10틱에 한 번씩 나눠서) → 이동·공격 → 피해 적용 → 죽은 유닛 제거.
    /// 전체 규칙(흐름장·밀어내기·투사체 등, 피해 합산 순서 고정)은 <see cref="Battlefield"/> 에 있다. 이 시스템은 성능 비교용 최소 전투로만 남긴다.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    public partial struct BattleSystem : ISystem
    {
        public const float CellSize = 8f;
        public const int RetargetTicks = 10;

        NativeParallelMultiHashMap<int, GridEntry> _grid;
        NativeQueue<DamageEvent> _damage;
        EntityQuery _units;
        uint _tick;

        public struct DamageEvent
        {
            public Entity Target;
            public float Amount;
        }

        public void OnCreate(ref SystemState state)
        {
            _grid = new NativeParallelMultiHashMap<int, GridEntry>(1024, Allocator.Persistent);
            _damage = new NativeQueue<DamageEvent>(Allocator.Persistent);
            _units = SystemAPI.QueryBuilder().WithAll<Position, Team, Health, Fighter, AttackTarget>().Build();
            state.RequireForUpdate(_units);
        }

        public void OnDestroy(ref SystemState state)
        {
            _grid.Dispose();
            _damage.Dispose();
        }

        public static int CellKey(int2 cell) => (cell.x * 73856093) ^ (cell.y * 19349663);
        public static int2 CellOf(float2 p) => (int2)math.floor(p / CellSize);

        [BurstCompile(CompileSynchronously = true)]
        public void OnUpdate(ref SystemState state)
        {
            int count = _units.CalculateEntityCount();
            _grid.Clear();
            if (_grid.Capacity < count) _grid.Capacity = count;
            _tick++;

            state.Dependency = new BuildGridJob { Grid = _grid.AsParallelWriter() }.ScheduleParallel(_units, state.Dependency);
            state.Dependency = new FindTargetJob
            {
                Grid = _grid,
                Positions = SystemAPI.GetComponentLookup<Position>(true),
                Healths = SystemAPI.GetComponentLookup<Health>(true),
                Tick = _tick,
            }.ScheduleParallel(_units, state.Dependency);
            state.Dependency = new ActJob { Dt = SimTime.TickSeconds, Damage = _damage.AsParallelWriter() }.ScheduleParallel(_units, state.Dependency);
            state.Dependency = new ApplyDamageJob { Damage = _damage, Healths = SystemAPI.GetComponentLookup<Health>() }.Schedule(state.Dependency);

            var ecb = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new RemoveDeadJob { Commands = ecb.AsParallelWriter() }.ScheduleParallel(_units, state.Dependency);
            state.Dependency.Complete();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }

        [BurstCompile(CompileSynchronously = true)]
        partial struct BuildGridJob : IJobEntity
        {
            public NativeParallelMultiHashMap<int, GridEntry>.ParallelWriter Grid;

            void Execute(Entity entity, in Position position, in Team team)
            {
                Grid.Add(CellKey(CellOf(position.Value)), new GridEntry { Entity = entity, Position = position.Value, Team = team.Value });
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        partial struct FindTargetJob : IJobEntity
        {
            [ReadOnly] public NativeParallelMultiHashMap<int, GridEntry> Grid;
            [ReadOnly] public ComponentLookup<Position> Positions;
            [ReadOnly] public ComponentLookup<Health> Healths;
            public uint Tick;

            void Execute(Entity entity, in Position position, in Team team, in Fighter fighter, ref AttackTarget target)
            {
                bool alive = target.Value != Entity.Null && Healths.TryGetComponent(target.Value, out var h) && h.Value > 0f;
                if (alive)
                    target.Position = Positions[target.Value].Value;

                // 대상 찾기는 10틱에 한 번 (유닛마다 다른 틱으로 나눔). 대상이 죽었으면 다음 찾는 틱까지 멈춘다.
                if ((uint)(entity.Index + Tick) % RetargetTicks != 0)
                {
                    if (!alive) target.Value = Entity.Null;
                    return;
                }

                float bestSq = fighter.Sight * fighter.Sight;
                Entity best = Entity.Null;
                float2 bestPos = default;
                int r = (int)math.ceil(fighter.Sight / CellSize);
                int2 c0 = CellOf(position.Value);
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (!Grid.TryGetFirstValue(CellKey(c0 + new int2(dx, dy)), out var e, out var it)) continue;
                        do
                        {
                            if (e.Team == team.Value) continue;
                            float d = math.distancesq(e.Position, position.Value);
                            // 동점이면 엔티티 번호가 작은 쪽 (탐색 순서와 무관한 결과)
                            if (d < bestSq || (d == bestSq && best != Entity.Null && e.Entity.Index < best.Index))
                            {
                                bestSq = d;
                                best = e.Entity;
                                bestPos = e.Position;
                            }
                        } while (Grid.TryGetNextValue(out e, ref it));
                    }

                if (best != Entity.Null)
                {
                    target.Value = best;
                    target.Position = bestPos;
                }
                else if (!alive)
                {
                    target.Value = Entity.Null;
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        partial struct ActJob : IJobEntity
        {
            public float Dt;
            public NativeQueue<DamageEvent>.ParallelWriter Damage;

            void Execute(ref Position position, ref Fighter fighter, in AttackTarget target)
            {
                fighter.CooldownLeft = math.max(0f, fighter.CooldownLeft - Dt);
                if (target.Value == Entity.Null) return;
                float distance = math.distance(position.Value, target.Position);
                if (distance > fighter.Range)
                {
                    position.Value = MoveRules.Step(position.Value, target.Position, fighter.Speed, Dt, out _);
                    return;
                }
                if (fighter.CooldownLeft > 0f) return;
                fighter.CooldownLeft = fighter.Cooldown;
                Damage.Enqueue(new DamageEvent { Target = target.Value, Amount = fighter.Damage });
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct ApplyDamageJob : IJob
        {
            public NativeQueue<DamageEvent> Damage;
            public ComponentLookup<Health> Healths;

            public void Execute()
            {
                while (Damage.TryDequeue(out var d))
                    if (Healths.HasComponent(d.Target))
                    {
                        var h = Healths[d.Target];
                        h.Value -= d.Amount;
                        Healths[d.Target] = h;
                    }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        partial struct RemoveDeadJob : IJobEntity
        {
            public EntityCommandBuffer.ParallelWriter Commands;

            void Execute(Entity entity, [ChunkIndexInQuery] int chunkIndex, in Health health)
            {
                if (health.Value <= 0f) Commands.DestroyEntity(chunkIndex, entity);
            }
        }
    }
}
