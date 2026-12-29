using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    // 한 틱의 순서 (Battlefield.Tick 이 이 순서로 부른다, core GameWorld.Tick 과 같은 흐름):
    //  ① 틱 시작 기록 → ② 대상 찾기 격자 → ③ 유닛 판단·이동·공격 → ④ 투사체 → ⑤ 피해 적용·반격·아군 반응
    //  → ⑥ 밀어내기 → ⑦ 죽은 유닛 제거

    /// <summary>① 틱 시작: 이동 여부를 지우고 틱 시작 위치를 기록하고, 공격 대기 시간을 줄인다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitBeginTickSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new BeginJob { Dt = SimTime.TickSeconds }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct BeginJob : IJobEntity
        {
            public float Dt;

            void Execute(ref UnitMotion motion, ref TickStart start, ref UnitCombat combat, in Position position)
            {
                motion.IsMoving = false;
                start.Value = position.Value;
                combat.Cooldown -= Dt;
                combat.TimeSinceAttack += Dt;
                combat.TimeSinceHit += Dt;
            }
        }
    }

    /// <summary>② 대상 찾기 격자(8m): 살아 있는 유닛을 틱 시작 위치로 담는다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitGridSystem : ISystem
    {
        /// <summary><see cref="BattleContext.GridUnitCounts"/> 에서 전체 유닛 수를 담는 자리 (0~255 는 팀 번호).</summary>
        public const int TotalSlot = 256;

        EntityQuery _units, _buildings;

        public void OnCreate(ref SystemState state)
        {
            _units = SystemAPI.QueryBuilder().WithAll<TickStart, UnitCore, Team, Health, IncomingDamage, UnitStealth>().Build();
            _buildings = SystemAPI.QueryBuilder().WithAll<Building, TickStart, Team, Health, IncomingDamage>().Build();
            state.RequireForUpdate<BattleContext>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            var grid = context.Grid;
            grid.Clear();
            int count = _units.CalculateEntityCount() + _buildings.CalculateEntityCount();
            if (grid.Capacity < count) grid.Capacity = count;
            state.Dependency = new BuildJob { Grid = grid.AsParallelWriter(), Info = context.GridInfo }.ScheduleParallel(_units, state.Dependency);
            state.Dependency = new BuildingJob { Grid = grid.AsParallelWriter(), Info = context.GridInfo }.ScheduleParallel(_buildings, state.Dependency);
            // 팀별 유닛 수: 적 유닛이 하나도 없으면 대상 찾기가 온 맵 격자를 돌지 않게 한다
            var counts = context.GridUnitCounts;
            for (int i = 0; i < counts.Length; i++) counts[i] = 0;
            state.Dependency = new CountJob { Counts = counts }.Schedule(_units, state.Dependency);
            state.Dependency.Complete();   // 다음 단계들이 격자를 읽는다
        }

        /// <summary>한 스레드에서 팀별로 센다 (유닛 수천 기라 짧다).</summary>
        [BurstCompile]
        partial struct CountJob : IJobEntity
        {
            public NativeArray<int> Counts;

            void Execute(in Team team, in Health health)
            {
                if (health.Value <= 0f) return;
                Counts[team.Value]++;
                Counts[TotalSlot]++;
            }
        }

        [BurstCompile]
        partial struct BuildJob : IJobEntity
        {
            public NativeParallelMultiHashMap<int, TargetGridEntry>.ParallelWriter Grid;
            public UnitGridInfo Info;

            void Execute(Entity entity, in TickStart start, in UnitCore core, in Team team, in Health health, in IncomingDamage incoming,
                         in UnitStealth stealth)
            {
                if (health.Value <= 0f) return;
                Grid.Add(Info.Key(Info.CellOf(start.Value)), new TargetGridEntry
                {
                    Entity = entity, Position = start.Value, Radius = core.Stats.Radius, Team = team.Value,
                    TeamIndex = core.TeamIndex, IsScout = core.Stats.IsScout, Hp = health.Value, Incoming = incoming.Value,
                    HiddenFrom = stealth.HiddenMask(team.Value),
                });
            }
        }

        /// <summary>건물도 같은 격자에 넣는다 (유닛이 없을 때 노릴 대상).</summary>
        [BurstCompile]
        partial struct BuildingJob : IJobEntity
        {
            public NativeParallelMultiHashMap<int, TargetGridEntry>.ParallelWriter Grid;
            public UnitGridInfo Info;

            void Execute(Entity entity, in Building building, in TickStart start, in Team team, in Health health, in IncomingDamage incoming)
            {
                if (health.Value <= 0f) return;
                Grid.Add(Info.Key(Info.CellOf(start.Value)), new TargetGridEntry
                {
                    Entity = entity, Position = start.Value, Radius = building.Radius, Team = team.Value,
                    TeamIndex = building.Id, Hp = health.Value, Incoming = incoming.Value, IsBuilding = true,
                });
            }
        }
    }

    /// <summary>④ 투사체: 대상을 따라 날아가 닿으면 피해 목록에 넣는다. 대상이 사라지면 빗나간 것으로 지운다.</summary>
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
                Cores = SystemAPI.GetComponentLookup<UnitCore>(true),
                Buildings = SystemAPI.GetComponentLookup<Building>(true),
                Grid = context.Grid,
                GridInfo = context.GridInfo,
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
            [ReadOnly] public ComponentLookup<UnitCore> Cores;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
            public UnitGridInfo GridInfo;
            public NativeList<DamageEvent> Damage;
            public EntityCommandBuffer Commands;
            public float Dt;

            /// <summary>투석기 돌: 정한 자리로 날아가 떨어진다. 대상 건물과 반경 안의 적 유닛이 다친다 (아군은 다치지 않는다).</summary>
            void FlyStone(Entity entity, ref Projectile p)
            {
                var toTarget = p.TargetPosition - p.Position;
                float distance = math.length(toTarget), step = p.Speed * Dt;
                if (distance > step)
                {
                    p.Position += toTarget / distance * step;
                    return;
                }
                p.Position = p.TargetPosition;
                var hit = new DamageEvent { Attacker = p.Owner, AttackerTeam = p.OwnerTeam, AttackerTeamIndex = p.OwnerTeamIndex };
                if (Buildings.HasComponent(p.Target))
                {
                    hit.Target = p.Target;
                    hit.Amount = p.Damage;
                    Damage.Add(hit);
                }
                float reach = p.Splash + 1f;   // 유닛 반경 몫
                int2 c0 = GridInfo.CellOf(p.Position - reach), c1 = GridInfo.CellOf(p.Position + reach);
                for (int y = c0.y; y <= c1.y; y++)
                    for (int x = c0.x; x <= c1.x; x++)
                    {
                        if (!Grid.TryGetFirstValue(GridInfo.Key(new int2(x, y)), out var e, out var it)) continue;
                        do
                        {
                            if (e.IsBuilding || e.Team == p.OwnerTeam || math.distance(e.Position, p.Position) - e.Radius > p.Splash) continue;
                            if (!Cores.TryGetComponent(e.Entity, out var core)) continue;
                            hit.Target = e.Entity;
                            hit.Amount = SiegeRules.SplashDamage * core.Stats.RangedDefense;
                            Damage.Add(hit);
                        } while (Grid.TryGetNextValue(out e, ref it));
                    }
                Commands.DestroyEntity(entity);
            }

            void Execute(Entity entity, ref Projectile p)
            {
                if (p.Splash > 0f)
                {
                    FlyStone(entity, ref p);
                    return;
                }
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
                        Attacker = p.Owner, AttackerTeam = p.OwnerTeam, AttackerTeamIndex = p.OwnerTeamIndex, Rear = p.Rear, Edge = p.Edge,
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
    /// ⑤ 피해 적용 (core ResolveDamage): ① 모인 피해를 정해진 순서(대상 → 공격자 팀·순번 → 피해량)로 정렬해 뺀다
    /// ② 맞은 유닛마다 반응할 공격자 하나를 순서와 무관하게 고른다 (사거리 안 → 가까운 순 → 팀 안 순번) ③ 반격
    /// ④ 근처(10m)에서 쉬던 아군은 가장 가까이에서 맞은 아군의 공격자에게 반응한다.
    /// 같은 틱에 서로 때린 두 유닛은 둘 다 피해를 받는다. 체력이 0 이하가 되면 죽은 것으로 보고 ⑦ 에서 지운다.
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct DamageSystem : ISystem
    {
        public const float AllyAlertRadius = 10f;

        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            state.Dependency = new ApplyJob
            {
                Damage = context.Damage,
                TerrainDamage = context.TerrainDamage,
                Grid = context.Grid,
                GridInfo = context.GridInfo,
                Terrain = context.Terrain,
                Healths = SystemAPI.GetComponentLookup<Health>(),
                Combats = SystemAPI.GetComponentLookup<UnitCombat>(),
                Stealths = SystemAPI.GetComponentLookup<UnitStealth>(),
                Orders = SystemAPI.GetComponentLookup<UnitOrder>(true),
                Positions = SystemAPI.GetComponentLookup<Position>(true),
                Starts = SystemAPI.GetComponentLookup<TickStart>(true),
                Cores = SystemAPI.GetComponentLookup<UnitCore>(true),
                Teams = SystemAPI.GetComponentLookup<Team>(true),
                Buildings = SystemAPI.GetComponentLookup<Building>(true),
            }.Schedule(state.Dependency);
            state.Dependency.Complete();
        }

        public struct DamageOrder : IComparer<DamageEvent>
        {
            public int Compare(DamageEvent a, DamageEvent b)
            {
                if (a.TargetOrder != b.TargetOrder) return a.TargetOrder.CompareTo(b.TargetOrder);
                if (a.AttackerTeam != b.AttackerTeam) return a.AttackerTeam.CompareTo(b.AttackerTeam);
                if (a.AttackerTeamIndex != b.AttackerTeamIndex) return a.AttackerTeamIndex.CompareTo(b.AttackerTeamIndex);
                return a.Amount.CompareTo(b.Amount);
            }
        }

        [BurstCompile]
        struct ApplyJob : IJob
        {
            public NativeList<DamageEvent> Damage;
            [NativeDisableContainerSafetyRestriction] public NativeArray<float> TerrainDamage;   // 측정용, 비어 있을 수 있다
            [ReadOnly] public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
            public UnitGridInfo GridInfo;
            [ReadOnly] public TerrainGrid Terrain;
            public ComponentLookup<Health> Healths;
            public ComponentLookup<UnitCombat> Combats;
            public ComponentLookup<UnitStealth> Stealths;
            [ReadOnly] public ComponentLookup<UnitOrder> Orders;
            [ReadOnly] public ComponentLookup<Position> Positions;
            [ReadOnly] public ComponentLookup<TickStart> Starts;
            [ReadOnly] public ComponentLookup<UnitCore> Cores;
            [ReadOnly] public ComponentLookup<Team> Teams;
            [ReadOnly] public ComponentLookup<Building> Buildings;

            public void Execute()
            {
                if (Damage.Length == 0) return;
                for (int i = 0; i < Damage.Length; i++)   // 엔티티 번호는 불러온 판에서 달라지므로 유닛·건물 Id 순으로
                {
                    var d = Damage[i];
                    d.TargetOrder = Cores.TryGetComponent(d.Target, out var core) ? core.Id
                        : Buildings.TryGetComponent(d.Target, out var building) ? -1 - building.Id : int.MaxValue;   // 이미 사라진 대상 (건너뜀)
                    Damage[i] = d;
                }
                Damage.Sort(new DamageOrder());

                // ① 체력 차감 (협로·협곡 주둔 보너스는 공격할 때 피해에 이미 곱함)
                for (int i = 0; i < Damage.Length; i++)
                {
                    var d = Damage[i];
                    if (!Healths.HasComponent(d.Target)) continue;
                    var h = Healths[d.Target];
                    bool wasAlive = h.Value > 0f;
                    if (wasAlive && Cores.HasComponent(d.Target))   // 측정용: 유닛에게 실제로 들어간 피해만 (넘친 몫 뺌)
                        TerrainEdge.Add(TerrainDamage, d.AttackerTeam, Teams[d.Target].Value, d.Edge, math.min(d.Amount, h.Value));
                    h.Value -= d.Amount;
                    Healths[d.Target] = h;
                    if (Combats.HasComponent(d.Target))
                    {
                        var c = Combats[d.Target];
                        c.HasEngaged = true;
                        c.TimeSinceHit = 0f;
                        if (wasAlive && h.Value <= 0f) c.LastAttacker = d.Attacker;   // 죽인 타격 (부대 숙련 처치 집계, 피해는 정렬돼 있어 순서가 정해짐)
                        Combats[d.Target] = c;
                    }
                    if (Stealths.HasComponent(d.Target))
                    {
                        var st = Stealths[d.Target];   // 맞으면 바로 숨은 상태가 풀린다
                        st.Concealed = false;
                        st.StillInForest = 0f;
                        Stealths[d.Target] = st;
                    }
                }

                // ② 맞은 유닛마다 반응할 공격자 하나
                var victims = new NativeList<Entity>(Damage.Length, Allocator.Temp);
                var chosen = new NativeHashMap<Entity, Entity>(Damage.Length, Allocator.Temp);
                for (int i = 0; i < Damage.Length; i++)
                {
                    var d = Damage[i];
                    if (!Alive(d.Target) || !Alive(d.Attacker) || !Combats.HasComponent(d.Target)) continue;
                    if (chosen.TryGetValue(d.Target, out var current))
                    {
                        if (PreferAttacker(d.Target, d.Attacker, current)) chosen[d.Target] = d.Attacker;
                    }
                    else
                    {
                        chosen.Add(d.Target, d.Attacker);
                        victims.Add(d.Target);
                    }
                }

                // ③ 반격
                for (int i = 0; i < victims.Length; i++)
                    React(victims[i], chosen[victims[i]]);

                // ④ 근처에서 쉬고 있는 아군은 가장 가까이에서 맞은 아군의 공격자에게 반응한다
                var alertVictim = new NativeHashMap<Entity, Entity>(16, Allocator.Temp);
                var alertDistance = new NativeHashMap<Entity, float>(16, Allocator.Temp);
                var allies = new NativeList<Entity>(16, Allocator.Temp);
                for (int i = 0; i < victims.Length; i++)
                {
                    var victim = victims[i];
                    var attacker = chosen[victim];
                    var victimPos = Positions[victim].Value;
                    byte victimTeam = Teams[victim].Value;
                    int victimIndex = Cores[victim].TeamIndex;
                    float r = AllyAlertRadius + 2f;
                    var c0 = GridInfo.CellOf(victimPos - r);
                    var c1 = GridInfo.CellOf(victimPos + r);
                    for (int y = c0.y; y <= c1.y; y++)
                        for (int x = c0.x; x <= c1.x; x++)
                        {
                            if (!Grid.TryGetFirstValue(GridInfo.Key(new int2(x, y)), out var e, out var it)) continue;
                            do
                            {
                                var ally = e.Entity;
                                if (e.IsBuilding) continue;
                                if (ally == victim || e.Team != victimTeam || !Alive(ally)) continue;
                                if (Orders[ally].Kind == OrderKind.Move || Orders[ally].Hold || Cores[ally].Stats.Siege != SiegeKind.None) continue;   // 자리 지키기는 동료를 도우러 나서지 않는다

                                var allyCombat = Combats[ally];
                                if (allyCombat.Target != Entity.Null) continue;
                                if (allyCombat.Ignored.Contains(attacker)) continue;
                                float d = math.distance(Positions[ally].Value, victimPos);
                                if (d > AllyAlertRadius) continue;
                                if (alertDistance.TryGetValue(ally, out float best))
                                {
                                    int bestIndex = Cores[alertVictim[ally]].TeamIndex;
                                    if (d > best || (d == best && victimIndex >= bestIndex)) continue;
                                    alertDistance[ally] = d;
                                    alertVictim[ally] = victim;
                                }
                                else
                                {
                                    alertDistance.Add(ally, d);
                                    alertVictim.Add(ally, victim);
                                    allies.Add(ally);
                                }
                            } while (Grid.TryGetNextValue(out e, ref it));
                        }
                }
                for (int i = 0; i < allies.Length; i++)
                {
                    var ally = allies[i];
                    var c = Combats[ally];
                    c.HasEngaged = true;
                    UnitCombatRules.SetAutoTarget(ref c, chosen[alertVictim[ally]]);
                    Combats[ally] = c;
                }

                allies.Dispose();
                alertDistance.Dispose();
                alertVictim.Dispose();
                chosen.Dispose();
                victims.Dispose();
                Damage.Clear();
            }

            bool Alive(Entity e) => Healths.HasComponent(e) && Healths[e].Value > 0f;

            bool InRange(Entity unit, Entity target)
                => UnitTargeting.InRange(Terrain, Starts[unit].Value, Cores[unit].Stats, Starts[target].Value, RadiusOf(target));

            /// <summary>대상 반경: 유닛은 병종 반경, 건물(공격 중인 대상이 건물일 수 있음)은 공격이 닿는 반경.</summary>
            float RadiusOf(Entity target)
                => Cores.HasComponent(target) ? Cores[target].Stats.Radius : Buildings.HasComponent(target) ? EconomyRules.AttackRadius(Buildings[target], Terrain.CellSize) : 0f;

            /// <summary>맞은 유닛이 반응할 공격자로 candidate 가 current 보다 나은지.</summary>
            bool PreferAttacker(Entity victim, Entity candidate, Entity current)
            {
                bool candidateInRange = InRange(victim, candidate);
                bool currentInRange = InRange(victim, current);
                if (candidateInRange != currentInRange) return candidateInRange;
                var v = Starts[victim].Value;
                float dc = math.distance(v, Starts[candidate].Value);
                float du = math.distance(v, Starts[current].Value);
                if (dc != du) return dc < du;
                return Cores[candidate].TeamIndex < Cores[current].TeamIndex;
            }

            /// <summary>
            /// 맞은 유닛의 반격. 이동 명령 중이면 무시하고, 대상이 없으면 공격자를 노린다.
            /// 지정 대상이 사거리 밖인데 공격자가 사거리 안이면 공격자부터 처리한다.
            /// </summary>
            void React(Entity unit, Entity attacker)
            {
                if (Orders[unit].Kind == OrderKind.Move || Cores[unit].Stats.Siege != SiegeKind.None) return;   // 공성 병기는 맞아도 하던 일을 한다
                if (Orders[unit].Hold && !InRange(unit, attacker)) return;   // 자리 지키기: 닿지 않는 공격자에게는 움직이지 않는다
                var c = Combats[unit];
                if (c.Ignored.Contains(attacker)) return;   // 닿을 수 없어 포기한 적에게 다시 끌려가지 않는다

                if (!Alive(c.Target))
                    UnitCombatRules.SetAutoTarget(ref c, attacker);
                else if (c.Target != attacker && !InRange(unit, c.Target) && InRange(unit, attacker))
                    UnitCombatRules.SetAutoTarget(ref c, attacker);
                Combats[unit] = c;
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

        /// <summary>
        /// 칸 번호 → 키 (±32768 칸 안에서 겹치지 않음. 해시 충돌로 같은 유닛을 두 번 세지 않게).
        /// 해시 맵은 키의 낮은 비트로 버킷을 고르므로 y*65536+x 를 그대로 쓰면 같은 x 열의 칸이 모두 같은 버킷에 몰린다.
        /// 서로 다른 칸이 같은 키가 되지 않는 섞기(가역 정수 해시)를 거쳐 버킷에 고르게 흩는다.
        /// </summary>
        public static int CellKey(int2 c) => (int)Mix((uint)(c.y * 65536 + (c.x + 32768)));

        /// <summary>가역 32비트 정수 섞기 (lowbias32). 서로 다른 입력은 항상 서로 다른 출력.</summary>
        static uint Mix(uint k)
        {
            k ^= k >> 16;
            k *= 0x7feb352du;
            k ^= k >> 15;
            k *= 0x846ca68bu;
            k ^= k >> 16;
            return k;
        }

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
                            // 완전히 겹치면 자기 진행 방향의 반대로 물러난다 (팀 간 대칭).
                            // 같은 팀끼리는 같은 방향을 보고 겹쳐 나오는 일이 많아(같은 자리에서 훈련) 둘이 같이 밀려 영영 안 떨어지므로,
                            // 팀 안 순번으로 한쪽은 왼쪽, 다른 쪽은 오른쪽으로 비켜선다.
                            var normal = -facing.Value;
                            if (distance > 1e-4f) normal = away / distance;
                            else if (other.Team == team.Value)
                                normal = new float2(-facing.Value.y, facing.Value.x) * (core.TeamIndex < other.TeamIndex ? 1f : -1f);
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
                if (Terrain.IsPassable(moved, core.Stats.Mounted) && !SiegeRules.TooSteep(core.Stats, Terrain, self, moved) && (Terrain.GateLets(moved, team.Value) || !Terrain.GateLets(self, team.Value)))
                    position.Value = moved;   // 닫힌 산성 성문으로 밀려 들어가지 않는다
            }
        }
    }

    /// <summary>⑦ 죽은 유닛(체력 0 이하)을 지운다.</summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitCleanupSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new RemoveJob { Commands = commands.AsParallelWriter(), Dead = context.Dead.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            commands.Playback(state.EntityManager);
            commands.Dispose();
        }

        [BurstCompile]
        partial struct RemoveJob : IJobEntity
        {
            public EntityCommandBuffer.ParallelWriter Commands;
            public NativeQueue<DeadUnit>.ParallelWriter Dead;

            void Execute(Entity entity, [ChunkIndexInQuery] int chunkIndex, in Health health, in UnitCore core,
                         in Position position, in Facing facing, in Team team, in UnitCombat combat, in UnitStrategy strategy)
            {
                if (health.Value > 0f) return;
                Commands.DestroyEntity(chunkIndex, entity);
                Dead.Enqueue(new DeadUnit
                {
                    Entity = entity, Id = core.Id, TypeId = core.TypeId, Team = team.Value,
                    Position = position.Value, Facing = facing.Value, Killer = combat.LastAttacker, CartLoad = strategy.CartLoad,
                });
            }
        }
    }
}
