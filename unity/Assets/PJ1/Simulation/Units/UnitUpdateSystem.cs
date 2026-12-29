using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// ③ 유닛 판단 (core GameWorld.UpdateUnit): 이동 명령 중이면 슬롯으로 가고, 아니면 대상을 정리·탐색해 추격하거나 공격한다.
    /// 공격 이동은 대상이 없을 때 슬롯으로 가고, 순찰은 한쪽 끝에 닿으면 반대쪽 끝으로 이어 간다.
    ///
    /// 유닛마다 병렬로 처리하므로 다른 유닛은 틱 시작 사본(격자·TickStart)으로만 본다. 결과(근접 피해·쏠 투사체·추격 흐름장 요청)는
    /// 대기열에 모았다가 잡이 끝난 뒤 정해진 순서로 정리한다.
    /// core 와 다른 점: 같은 틱에 여러 궁병이 쏠 때 "날아가는 피해" 는 틱 시작 값으로 본다 (core 는 앞 유닛이 쏜 화살을 바로 반영).
    /// 추격 흐름장은 요청한 다음 틱에 만들어진다 (core 는 그 틱에 바로 만듦).
    /// </summary>
    [DisableAutoCreation]
    [BurstCompile]
    public partial struct UnitUpdateSystem : ISystem
    {
        /// <summary>측정용: true 면 성 목록을 만들지 않아 "성을 대신 치기"(<c>WallInstead</c>)가 꺼진다. 게임은 늘 false.</summary>
        public static bool FortRuleOff { get => FortRuleOffFlag.Data; set => FortRuleOffFlag.Data = value; }
        static readonly SharedStatic<bool> FortRuleOffFlag = SharedStatic<bool>.GetOrCreate<UnitUpdateSystem>();   // Burst 안에서 읽으려면 SharedStatic

        public void OnCreate(ref SystemState state) => state.RequireForUpdate<BattleContext>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var context = SystemAPI.GetSingleton<BattleContext>();
            var damage = new NativeQueue<DamageEvent>(Allocator.TempJob);
            var shots = new NativeQueue<ShotRequest>(Allocator.TempJob);
            var chase = new NativeQueue<ChaseRequest>(Allocator.TempJob);

            // 완성된 성 목록 (판에 몇 개뿐이라 틱마다 새로 모은다)
            var forts = new NativeList<FortInfo>(8, Allocator.TempJob);
            if (!FortRuleOffFlag.Data)
            foreach (var (building, position, team, entity) in SystemAPI.Query<RefRO<Building>, RefRO<Position>, RefRO<Team>>().WithEntityAccess())
                if (building.ValueRO.Complete && EconomyRules.IsFort(building.ValueRO.Kind))
                    forts.Add(new FortInfo { Entity = entity, Position = position.ValueRO.Value, Radius = building.ValueRO.Radius, Team = team.ValueRO.Value });
            if (forts.Length > 0) FindBesiegers(ref state, forts.AsArray(), context.Terrain);

            state.Dependency = new UpdateJob
            {
                Forts = forts.AsArray(),
                Terrain = context.Terrain,
                Flows = context.Flows,
                Grid = context.Grid,
                GridInfo = context.GridInfo,
                GridUnitCounts = context.GridUnitCounts,
                ChaseCache = context.ChaseCache,
                Starts = SystemAPI.GetComponentLookup<TickStart>(true),
                Cores = SystemAPI.GetComponentLookup<UnitCore>(true),
                Teams = SystemAPI.GetComponentLookup<Team>(true),
                Healths = SystemAPI.GetComponentLookup<Health>(true),
                Incoming = SystemAPI.GetComponentLookup<IncomingDamage>(true),
                Stealths = SystemAPI.GetComponentLookup<UnitStealth>(true),
                Strategies = SystemAPI.GetComponentLookup<UnitStrategy>(true),
                Buildings = SystemAPI.GetComponentLookup<Building>(true),
                Damage = damage.AsParallelWriter(),
                Shots = shots.AsParallelWriter(),
                ChaseRequests = chase.AsParallelWriter(),
                Dt = SimTime.TickSeconds,
                Tick = context.Tick,
            }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();

            // 근접 피해 → 피해 목록 (⑤ 에서 정렬해 적용하므로 넣는 순서는 상관없다). 공격하면 바로 숨은 상태가 풀린다
            var em = state.EntityManager;
            while (damage.TryDequeue(out var d))
            {
                context.Damage.Add(d);
                Reveal(em, d.Attacker);
            }

            // 투사체: (팀, 팀 안 순번) 순으로 만든다 (병렬 처리 순서와 무관하게)
            var shotList = shots.ToArray(Allocator.Temp);
            shotList.Sort(new ShotOrder());
            for (int i = 0; i < shotList.Length; i++)
            {
                var s = shotList[i];
                Reveal(em, s.Owner);
                var entity = em.CreateEntity();
                em.AddComponentData(entity, new Projectile
                {
                    Owner = s.Owner, OwnerTeam = s.OwnerTeam, OwnerTeamIndex = s.OwnerTeamIndex, Target = s.Target,
                    Start = s.Start, Position = s.Start, TargetPosition = s.TargetPosition, Speed = s.Speed, Damage = s.Damage, Rear = s.Rear, Edge = s.Edge, Splash = s.Splash,
                });
                if (s.Splash > 0f) continue;   // 돌은 자리에 떨어지므로 대상이 맞는다고 볼 수 없다
                var incoming = em.GetComponentData<IncomingDamage>(s.Target);
                incoming.Value += s.Damage;
                em.SetComponentData(s.Target, incoming);
            }
            shotList.Dispose();

            // 추격 흐름장 요청: 유닛 번호 순 (Battlefield 가 다음 틱 시작에 앞에서부터 틱당 하나씩 만든다)
            var requests = chase.ToArray(Allocator.Temp);
            requests.Sort(new ChaseOrder());
            context.ChaseRequests.AddRange(requests);
            requests.Dispose();

            damage.Dispose();
            shots.Dispose();
            chase.Dispose();
            forts.Dispose();
        }

        /// <summary>성 지키는 병력이 자기 시야 밖에서도 적을 알아채는 거리 (성 한가운데부터 m, 산성·평야 성채 망루 시야와 같은 값).</summary>
        const float FortWatchRange = 32f;

        /// <summary>완성된 성 하나 (목책 안에 주인 팀 유닛이 있으면 성문이 닫혀 있다).</summary>
        struct FortInfo
        {
            public Entity Entity;
            public float2 Position;
            public float Radius;
            public byte Team;

            /// <summary>이 성(또는 목책 안의 우리 건물)을 쏘고 있는 적 투석기 가운데 성에 가장 가까운 것. 없으면 Entity.Null.</summary>
            public Entity Besieger;
            public float BesiegerDistance;
        }

        /// <summary>성마다 자기를 쏘는 투석기를 찾는다 (성 지키는 병력이 나가 싸울 대상, 사용자 결정 2026-12-26).</summary>
        void FindBesiegers(ref SystemState state, NativeArray<FortInfo> forts, in TerrainGrid terrain)
        {
            foreach (var (core, combat, start, team, health, entity) in
                     SystemAPI.Query<RefRO<UnitCore>, RefRO<UnitCombat>, RefRO<TickStart>, RefRO<Team>, RefRO<Health>>().WithEntityAccess())
            {
                if (core.ValueRO.TypeId != SiegeRules.CatapultTypeId || !(health.ValueRO.Value > 0f)) continue;
                var target = combat.ValueRO.Target;
                if (target == Entity.Null || !SystemAPI.HasComponent<Building>(target) || !SystemAPI.HasComponent<TickStart>(target)) continue;
                var at = SystemAPI.GetComponent<TickStart>(target).Value;
                byte owner = SystemAPI.GetComponent<Team>(target).Value;
                float radius = EconomyRules.AttackRadius(SystemAPI.GetComponent<Building>(target), terrain.CellSize);
                if (owner == team.ValueRO.Value || !UnitTargeting.InRange(terrain, start.ValueRO.Value, core.ValueRO.Stats, at, radius)) continue;
                for (int i = 0; i < forts.Length; i++)
                {
                    var fort = forts[i];
                    if (fort.Team != owner || math.distance(at, fort.Position) > fort.Radius) continue;
                    float distance = math.distance(start.ValueRO.Value, fort.Position);
                    if (fort.Besieger != Entity.Null && distance >= fort.BesiegerDistance) continue;
                    fort.Besieger = entity;
                    fort.BesiegerDistance = distance;
                    forts[i] = fort;
                }
            }
        }

        static void Reveal(EntityManager em, Entity unit)
        {
            var stealth = em.GetComponentData<UnitStealth>(unit);
            if (!stealth.Concealed && stealth.StillInForest == 0f) return;
            stealth.Concealed = false;
            stealth.StillInForest = 0f;
            em.SetComponentData(unit, stealth);
        }

        struct ShotOrder : IComparer<ShotRequest>
        {
            public int Compare(ShotRequest a, ShotRequest b)
                => a.OwnerTeam != b.OwnerTeam ? a.OwnerTeam.CompareTo(b.OwnerTeam) : a.OwnerTeamIndex.CompareTo(b.OwnerTeamIndex);
        }

        struct ChaseOrder : IComparer<ChaseRequest>
        {
            public int Compare(ChaseRequest a, ChaseRequest b) => a.UnitId.CompareTo(b.UnitId);
        }

        [BurstCompile]
        partial struct UpdateJob : IJobEntity
        {
            [ReadOnly] public TerrainGrid Terrain;
            [ReadOnly] public NativeArray<FortInfo> Forts;
            [ReadOnly] public FlowFieldSet Flows;
            [ReadOnly] public NativeParallelMultiHashMap<int, TargetGridEntry> Grid;
            public UnitGridInfo GridInfo;
            [ReadOnly] public NativeArray<int> GridUnitCounts;
            [ReadOnly] public NativeParallelHashMap<long, ChaseEntry> ChaseCache;
            [ReadOnly] public ComponentLookup<TickStart> Starts;
            [ReadOnly] public ComponentLookup<UnitCore> Cores;
            [ReadOnly] public ComponentLookup<Team> Teams;
            [ReadOnly] public ComponentLookup<Health> Healths;
            [ReadOnly] public ComponentLookup<IncomingDamage> Incoming;
            [ReadOnly] public ComponentLookup<UnitStealth> Stealths;
            [ReadOnly] public ComponentLookup<UnitStrategy> Strategies;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            public NativeQueue<DamageEvent>.ParallelWriter Damage;
            public NativeQueue<ShotRequest>.ParallelWriter Shots;
            public NativeQueue<ChaseRequest>.ParallelWriter ChaseRequests;
            public float Dt;
            public int Tick;

            void Execute(Entity self, ref Position position, ref Facing facing, ref UnitMotion motion, ref UnitOrder order,
                         ref UnitCombat combat, in UnitCore baseCore, in Team team, in TickStart start)
            {
                // 보급이 끊겨 굶주리면 공격 속도가 줄어든다 (굶주림 단계, 이동 속도·피해는 그대로)
                var core = baseCore;
                byte hunger = Strategies[self].StarvationStage;
                if (hunger > 0) core.Stats.AttackCooldown /= EconomyRules.StarvingAttackSpeed(hunger);
                // 진형별 이동 속도 (원진 ×0.9, 무리 속도에 맞춘 뒤 곱해 진형이 흩어지지 않게)
                var strategy = Strategies[self];
                float speedScale = CombatRules.FormationMoveSpeed(strategy.HasFront, strategy.Formation);
                if (order.Retreating) speedScale *= SquadRules.RetreatSpeed;   // 후퇴 (설계 13-16)

                combat.Ignored.Tick(Dt);

                if (order.Kind == OrderKind.Move)
                {
                    if (UnitMovement.FollowOrder(ref order, ref position.Value, ref facing.Value, ref motion, core.Stats, Terrain, Flows, Dt, team.Value, speedScale))
                    {
                        bool holdNext = order.HoldOnArrival;
                        UnitCombatRules.ClearOrders(ref order, ref combat);
                        if (holdNext) order.Hold = true;   // 예약한 자리 지키기: 각자 제자리에 닿았을 때 켠다
                        else SetPost(ref order, position.Value);
                    }
                }
                else
                {
                    if (order.Kind == OrderKind.None && !order.Hold) UpdateSally(ref order, ref combat, core, team.Value, start.Value);   // 지키는 병력은 성에서 나가지 않는다
                    var target = WallInstead(ref combat, core, start.Value, CurrentTarget(self, ref combat, order, core, team.Value, start.Value));
                    bool holding = HoldsFort(order, core, team.Value, start.Value, out var fort) && !combat.TargetIsManual;
                    if (holding && target != Entity.Null) target = ReachFromFort(ref combat, core, team.Value, start.Value, fort, target);
                    if (order.Hold && target != Entity.Null && !InRangeNow(core, start.Value, target))
                    {
                        // 자리 지키기: 지금 자리에서 닿지 않는 적은 놓는다 (한 걸음도 따라가지 않는다)
                        combat.Target = Entity.Null;
                        combat.TargetIsManual = false;
                        combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                        target = Entity.Null;
                    }
                    if (order.Joining && target != Entity.Null && !CanFightWhileJoining(core, start.Value, target))
                    {
                        // 부대로 가는 길: 닿지 않는 적은 쫓지 않고 계속 간다
                        combat.Target = Entity.Null;
                        combat.TargetIsManual = false;
                        combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                        target = Entity.Null;
                    }
                    if (target != Entity.Null)
                    {
                        // 명령으로 선 자리가 없으면 싸움을 시작한 자리가 원래 자리 (직접 찍은 대상은 쫓아간 곳에 남는다)
                        if (order.Kind == OrderKind.None && !order.HasPost && !order.Hold && !combat.TargetIsManual && core.Stats.Siege == SiegeKind.None)
                            SetPost(ref order, start.Value);
                        var before = position.Value;
                        UpdateCombat(self, ref position.Value, ref facing.Value, ref motion, ref combat, core, team.Value, start.Value, target);
                        if (holding && math.distance(position.Value, fort.Position) > fort.Radius) position.Value = before;   // 쫓다가 목책을 넘지 않는다
                        // 싸우느라 슬롯에서 멀어졌을 수 있으니 진척 기준을 다시 잡는다
                        order.BestDistance = float.MaxValue;
                        order.StallTime = 0f;
                    }
                    else if (order.Kind == OrderKind.AttackMove
                             && UnitMovement.FollowOrder(ref order, ref position.Value, ref facing.Value, ref motion, core.Stats, Terrain, Flows, Dt, team.Value, speedScale))
                    {
                        if (order.Patrolling)
                        {
                            // 순찰: 한쪽 끝에 닿으면 반대쪽 끝으로 공격 이동을 이어 간다
                            var hereSlot = order.Slot;
                            int hereFlow = order.FlowSlot;
                            var other = order.PatrolSlot;
                            int otherFlow = order.PatrolFlow;
                            UnitCombatRules.StartMove(ref order, ref combat, core.TeamIndex, other, otherFlow, order.GroupSpeed, OrderKind.AttackMove);
                            order.Patrolling = true;
                            order.PatrolSlot = hereSlot;
                            order.PatrolFlow = hereFlow;
                        }
                        else
                        {
                            bool joining = order.Joining;   // 합류를 마쳤는지는 Battlefield.UpdateJoining 이 정한다
                            bool holdNext = order.HoldOnArrival;
                            UnitCombatRules.ClearOrders(ref order, ref combat);
                            order.Joining = joining;
                            if (holdNext) order.Hold = true;   // 예약한 자리 지키기: 각자 제자리에 닿았을 때 켠다
                            else SetPost(ref order, position.Value);
                        }
                    }
                }

                if (!motion.IsMoving) motion.RunDistance = 0f;
                else combat.Setup = 0f;   // 투석기는 움직이면 다시 세워야 한다
            }

            static void SetPost(ref UnitOrder order, float2 at)
            {
                order.HasPost = true;
                order.Post = at;
            }

            /// <summary>합류 중에 싸울 적: 지금 자리에서 바로 닿는 적 유닛만 (건물은 지나친다).</summary>
            bool CanFightWhileJoining(in UnitCore core, float2 start, Entity target)
                => Cores.HasComponent(target) && UnitTargeting.InRange(Terrain, start, core.Stats, Starts[target].Value, Cores[target].Stats.Radius);

            bool IsValidTarget(Entity target, byte myTeam)
                => target != Entity.Null && (Cores.HasComponent(target) || Buildings.HasComponent(target))
                   && Healths[target].Value > 0f && Teams[target].Value != myTeam
                   && !(Stealths.HasComponent(target) && Stealths[target].IsHiddenFrom(Teams[target].Value, myTeam));   // 숲에 숨으면 놓친다

            /// <summary>
            /// 스스로 고른 적이 닫힌 성 안에 있어 닿지 않으면 그 성(목책)을 대신 노린다 (설계 6장: 적은 성문 앞에서 막혀 목책을 쳐서 부순다).
            /// 안에 주인 팀 유닛이 있으면 성문은 닫혀 있으므로, 대상이 그 안에 있는 것만 보면 된다.
            /// 플레이어가 찍은 대상은 바꾸지 않고, 밖에서 쏠 수 있는 원거리 유닛과 정찰대는 하던 대로 한다.
            /// </summary>
            Entity WallInstead(ref UnitCombat combat, in UnitCore core, float2 start, Entity target)
            {
                if (Forts.Length == 0 || target == Entity.Null || combat.TargetIsManual) return target;
                if (core.Stats.IsRanged || core.Stats.IsScout || core.Stats.Siege != SiegeKind.None || !Cores.HasComponent(target)) return target;
                var at = Starts[target].Value;
                byte owner = Teams[target].Value;
                for (int i = 0; i < Forts.Length; i++)
                {
                    var fort = Forts[i];
                    if (fort.Team != owner || math.distance(at, fort.Position) > fort.Radius || math.distance(start, fort.Position) <= fort.Radius) continue;
                    if (combat.Ignored.Contains(fort.Entity) || !(Healths[fort.Entity].Value > 0f)
                        || UnitTargeting.InRange(Terrain, start, core.Stats, at, Cores[target].Stats.Radius)) return target;
                    UnitCombatRules.SetAutoTarget(ref combat, fort.Entity);
                    return fort.Entity;
                }
                return target;
            }

            /// <summary>
            /// 성 지키기 (사용자 결정 2026-12-24): 명령 없이 자기 팀의 완성된 성 안에 선 유닛은 성을 비우고 쫓아 나가지 않는다.
            /// 직접 찍은 대상·이동·공격 이동 명령은 그대로 따른다. 공성 병기는 대상 고르는 규칙이 따로 있어 뺀다.
            /// </summary>
            bool HoldsFort(in UnitOrder order, in UnitCore core, byte myTeam, float2 start, out FortInfo fort)
            {
                fort = default;
                if (order.Kind != OrderKind.None || order.Sally || order.Hold || core.Stats.Siege != SiegeKind.None) return false;   // 지키는 병력은 성 안에서도 움직이지 않는다
                return InOwnFort(myTeam, start, out fort);
            }

            /// <summary>
            /// 성 지키기의 예외 (사용자 결정 2026-12-26): 우리 성을 쏘는 투석기가 있으면 성 안의 전투 병력이 나가 싸운다.
            /// 목책에서 칠 수 있는 적과 싸우는 중이면 그 적부터 잡는다. 투석기가 없어지면 바로 닿는 적하고만 싸우고,
            /// 대상이 없어지면 <c>Battlefield.UpdateSallies</c> 가 나온 자리로 돌려보낸다.
            /// </summary>
            void UpdateSally(ref UnitOrder order, ref UnitCombat combat, in UnitCore core, byte myTeam, float2 start)
            {
                if (order.Sally)
                {
                    if (!InOwnFort(myTeam, order.Slot, out var home)) { order.Sally = false; return; }   // 성이 무너지거나 빼앗김: 여느 병력처럼 싸운다
                    if (!Besieged(home, combat) && IsValidTarget(combat.Target, myTeam) && !InRangeNow(core, start, combat.Target))
                    {
                        combat.Target = Entity.Null;
                        combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                    }
                    return;
                }
                if (combat.TargetIsManual || order.Joining || !SquadRules.CanSally(core) || !InOwnFort(myTeam, start, out var fort) || !Besieged(fort, combat)) return;
                if (IsValidTarget(combat.Target, myTeam) && CanReachFromFort(core.Stats, start, fort, combat.Target)) return;
                order.Sally = true;
                order.Slot = start;   // 돌아올 자리
                UnitCombatRules.SetAutoTarget(ref combat, fort.Besieger);
            }

            static bool Besieged(in FortInfo fort, in UnitCombat combat) => fort.Besieger != Entity.Null && !combat.Ignored.Contains(fort.Besieger);

            bool InRangeNow(in UnitCore core, float2 start, Entity target)
                => UnitTargeting.InRange(Terrain, start, core.Stats, Starts[target].Value, AttackRadius(target, TargetStats(target)));

            /// <summary>나가 싸우는 병력의 다음 적: 시야 안의 적 유닛(호위), 없으면 투석기. 투석기가 없으면 바로 닿는 적만.</summary>
            Entity SallyTarget(in UnitOrder order, in UnitCombat combat, in UnitCore core, byte myTeam, float2 start, float sight)
            {
                bool besieged = InOwnFort(myTeam, order.Slot, out var home) && Besieged(home, combat);
                var near = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, sight, TargetFilter.Enemy, myTeam, combat.Ignored, core.Stats);
                if (besieged) return near != Entity.Null ? near : home.Besieger;
                return near != Entity.Null && InRangeNow(core, start, near) ? near : Entity.Null;
            }

            bool InOwnFort(byte myTeam, float2 at, out FortInfo fort)
            {
                for (int i = 0; i < Forts.Length; i++)
                {
                    fort = Forts[i];
                    if (fort.Team == myTeam && math.distance(at, fort.Position) <= fort.Radius) return true;
                }
                fort = default;
                return false;
            }

            /// <summary>성 안에서 칠 수 있는 대상이면 그대로, 아니면 성에 가장 가까운 칠 수 있는 적, 그것도 없으면 없음.</summary>
            Entity ReachFromFort(ref UnitCombat combat, in UnitCore core, byte myTeam, float2 start, in FortInfo fort, Entity target)
            {
                if (CanReachFromFort(core.Stats, start, fort, target)) return target;
                var near = NearestToFort(combat, core.Stats, myTeam, start, fort);
                if (near != Entity.Null)
                {
                    UnitCombatRules.SetAutoTarget(ref combat, near);
                    return near;
                }
                combat.Target = Entity.Null;
                combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                return Entity.Null;
            }

            /// <summary>성 안 어딘가에 서면 칠 수 있는 적 가운데 성에 가장 가까운 것 (자기 시야 밖이어도: 망루가 본다).</summary>
            Entity NearestToFort(in UnitCombat combat, in UnitStats stats, byte myTeam, float2 start, in FortInfo fort)
            {
                float range = fort.Radius + stats.Radius + CombatRules.EffectiveRange(stats, Terrain.InfoAt(start), Terrain.InfoAt(start));
                var near = FindNearestEnemy(combat, stats, myTeam, fort.Position, math.min(range, FortWatchRange));
                return near != Entity.Null && CanReachFromFort(stats, start, fort, near) ? near : Entity.Null;
            }

            bool CanReachFromFort(in UnitStats stats, float2 start, in FortInfo fort, Entity target)
            {
                var at = Starts[target].Value;
                float gap = math.distance(at, fort.Position) - fort.Radius - stats.Radius - AttackRadius(target, TargetStats(target));
                return gap <= CombatRules.EffectiveRange(stats, Terrain.InfoAt(start), Terrain.InfoAt(at));
            }

            /// <summary>대상의 능력치 (건물이면 반경·중장갑만 있는 능력치).</summary>
            UnitStats TargetStats(Entity target)
                => Cores.TryGetComponent(target, out var c) ? c.Stats : EconomyRules.BuildingTargetStats(Buildings[target].Radius);

            /// <summary>공격이 닿는지 볼 때의 대상 반경 (성은 목책 바깥까지).</summary>
            float AttackRadius(Entity target, in UnitStats targetStats)
                => Buildings.TryGetComponent(target, out var b) ? EconomyRules.AttackRadius(b, Terrain.CellSize) : targetStats.Radius;

            /// <summary>대상이 받는 피해 배율 (협로·협곡 주둔 보너스, 부대 뒤쪽에서 치면 후방 공격, 진형별 방향 효과, 건물은 1).</summary>
            float TakenMultiplier(Entity target, float2 attacker, out bool rear)
            {
                rear = false;
                if (!Strategies.TryGetComponent(target, out var s)) return 1f;
                float facing = s.HasFront ? CombatRules.FacingDamageTaken(s.Formation, attacker, Starts[target].Value, s.Front, out rear) : 1f;
                return s.DamageTakenMultiplier * facing * CombatRules.VeterancyTaken(s.Veterancy) * TroopResearch.Taken(s.Research)   // 부대 숙련, 병영 연구
                       * HillGuardRules.Taken(s.HillGuard);   // 언덕 지킴
            }

            /// <summary>지형 높이와 요충지(고지) 주둔 보너스를 반영한 시야.</summary>
            float Sight(Entity self, in UnitStats stats, float2 start)
                => CombatRules.UnitSight(stats, Terrain.InfoAt(start), Strategies[self].SightBonus);

            /// <summary>함께 싸우기: 부대원이 싸우는 동안 명령 없이 서 있는 유닛이 적을 찾는 거리 배수 (<see cref="SquadRules.AlertSightScale"/>).</summary>
            float AlertScale(Entity self, in UnitOrder order, byte myTeam, float2 start)
                => Strategies[self].SquadFighting && StandsReady(self, order, myTeam, start) ? SquadRules.AlertSightScale : 1f;

            /// <summary>동료와 함께 나설 수 있는 유닛인지: 명령 없이 서 있고, 요충지 주둔·자기 성 안(비우고 나가지 않는다)·부대 합류 중이 아님.</summary>
            bool StandsReady(Entity self, in UnitOrder order, byte myTeam, float2 start)
                => order.Kind == OrderKind.None && !order.Joining && !order.Hold && !Strategies[self].HasGarrison && !InOwnFort(myTeam, start, out _);

            /// <summary>측정용: 숨어 있다 덮치는 중인지 (<see cref="UnitStealth.AmbushLeft"/>).</summary>
            bool Ambushing(Entity self) => Stealths.TryGetComponent(self, out var st) && st.AmbushLeft > 0;

            /// <summary>자리 지키기에서 적을 찾는 거리: 사거리 + 높은 곳 덤 최대 + 반경 몫. 실제로 닿는지는 Execute 가 거른다.</summary>
            static float HoldReach(in UnitStats stats)
                => stats.AttackRange + stats.HighGroundRangeBonus * CombatRules.MaxRangeBonusLevels + stats.Radius + 2f;

            /// <summary>공격 대상을 정리하고 돌려준다. 없으면 새로 찾고, 자동 대상이면 더 가까운 적으로 바꾼다.</summary>
            Entity CurrentTarget(Entity self, ref UnitCombat combat, in UnitOrder order, in UnitCore core, byte myTeam, float2 start)
            {
                if (core.TypeId == SupplyCartRules.TypeId) { combat.Target = Entity.Null; return Entity.Null; }   // 보급 수레는 싸우지 않는다
                if (core.Stats.Siege != SiegeKind.None) return SiegeTarget(self, ref combat, core, myTeam, start);
                var target = combat.Target;
                if (!IsValidTarget(target, myTeam))
                {
                    combat.Target = Entity.Null;
                    combat.TargetIsManual = false;

                    combat.SearchTimer -= Dt;
                    if (combat.SearchTimer > 0f) return Entity.Null;

                    if (Stealths[self].Concealed && order.Kind != OrderKind.AttackMove)
                    {
                        // 숲에 숨은 정찰대는 먼저 덤비지 않는다 (맞거나 명령받으면 움직임)
                        if (core.Stats.IsScout) return Entity.Null;
                        // 숲 매복 (hold-ambush-plan 2-3): 정찰대가 아닌 적이 12m 안에 오면 덮친다. 적 정찰대에게 들켜도 나서지 않는다.
                        // 부대가 이미 싸우기 시작했으면 아래 여느 규칙(거들기)으로 함께 나선다. 지키는 중이면 12m 안에서도 닿는 적만.
                        if (!Strategies[self].SquadFighting || order.Hold)
                        {
                            float reach = order.Hold ? math.min(ForestStealth.AmbushRange, HoldReach(core.Stats)) : ForestStealth.AmbushRange;
                            target = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, reach, TargetFilter.EnemyTroop, myTeam, combat.Ignored, core.Stats);
                            if (target != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, target);
                            else combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                            return target;
                        }
                    }

                    if (order.Hold)
                    {
                        // 자리 지키기: 사거리 몫만 찾는다 (알아채기·거들기 없음). 닿지 않으면 Execute 가 놓는다
                        target = FindNearestEnemy(combat, core.Stats, myTeam, start, HoldReach(core.Stats));
                        if (target != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, target);
                        else combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                        return target;
                    }


                    if (order.Sally && order.Kind == OrderKind.None)
                    {
                        target = SallyTarget(order, combat, core, myTeam, start, Sight(self, core.Stats, start));
                        if (target != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, target);
                        else combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                        return target;
                    }

                    // 공격 이동 중이면 시야 안만, 명령 없이 이미 싸운 유닛은 알아채는 거리(28m) 안의 다음 적까지 (사용자 결정 2026-12-26, 이전: 온 맵)
                    // 요충지 주둔 병력은 시야 안만 (멀리 쫓아가 요충지를 비우지 않게)
                    // 자기 성을 지키는 병력도 시야 안만 (시야에 없으면 성에서 닿는 적)
                    bool holding = HoldsFort(order, core, myTeam, start, out var fort);
                    float range = Sight(self, core.Stats, start) * AlertScale(self, order, myTeam, start);
                    if (combat.HasEngaged && !holding && StandsReady(self, order, myTeam, start)) range = math.max(range, SquadRules.NoticeRange);
                    target = FindNearestEnemy(combat, core.Stats, myTeam, start, range);
                    if (target == Entity.Null && holding) target = NearestToFort(combat, core.Stats, myTeam, start, fort);   // 반대편 목책을 치는 적도 막는다
                    // 부대(앞 방향이 있는 유닛)는 싸움이 나기 전에도 멀리서 다가오는 적 병력을 알아채고 나선다
                    if (target == Entity.Null && range < SquadRules.NoticeRange && Strategies[self].HasFront && !core.Stats.IsScout
                        && StandsReady(self, order, myTeam, start) && GridUnitCounts[UnitGridSystem.TotalSlot] > GridUnitCounts[myTeam])
                        target = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, SquadRules.NoticeRange, TargetFilter.EnemyTroop, myTeam, combat.Ignored, core.Stats);
                    // 부대가 함께 싸우기: 28m 안에 적이 없는 뒷줄은 동료가 치는 적들 둘레에서 찾아 거든다
                    if (target == Entity.Null && !holding && Strategies[self].SquadFighting && StandsReady(self, order, myTeam, start)
                        && GridUnitCounts[UnitGridSystem.TotalSlot] > GridUnitCounts[myTeam])
                        target = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, Strategies[self].SquadFightAt, SquadRules.NoticeRange, TargetFilter.Enemy, myTeam, combat.Ignored, core.Stats);
                    if (target != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, target);
                    else combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                    return target;
                }

                if (!combat.TargetIsManual)
                {
                    combat.RetargetTimer -= Dt;
                    if (combat.RetargetTimer <= 0f)
                    {
                        combat.RetargetTimer = UnitCombatRules.RetargetInterval;
                        var nearest = FindNearestEnemy(combat, core.Stats, myTeam, start, Sight(self, core.Stats, start));
                        if (order.Sally && Buildings.HasComponent(nearest)) nearest = Entity.Null;   // 투석기를 잡으러 가다 건물로 새지 않는다
                        // 더 가까운 적으로 바꾼다. 건물을 치던 중이면 적 유닛이 보이는 대로 그쪽으로
                        bool unitOverBuilding = Buildings.HasComponent(target) && !Buildings.HasComponent(nearest);
                        if (nearest != Entity.Null && nearest != target
                            && (unitOverBuilding || math.distance(start, Starts[nearest].Value) < math.distance(start, Starts[target].Value) - 1f))
                        {
                            UnitCombatRules.SetAutoTarget(ref combat, nearest);
                            target = nearest;
                        }
                    }
                }
                return target;
            }

            /// <summary>
            /// 공성 병기의 대상: 충차는 건물만, 투석기는 건물 먼저·없으면 유닛. 멀리 있는 적을 온 맵에서 찾지 않는다 (혼자 떠나지 않게).
            /// 투석기는 최소 사거리 안의 대상을 놓고 다른 대상을 고르고, 유닛을 쏘던 중에 건물이 닿으면 건물로 바꾼다.
            /// </summary>
            Entity SiegeTarget(Entity self, ref UnitCombat combat, in UnitCore core, byte myTeam, float2 start)
            {
                var stats = core.Stats;
                var target = combat.Target;
                bool building = Buildings.HasComponent(target);
                bool valid = IsValidTarget(target, myTeam) && SiegeRules.CanTarget(stats.Siege, building)
                             && !SiegeRules.TooClose(stats, start, Starts[target].Value, TargetStats(target).Radius);
                if (!valid)
                {
                    combat.Target = Entity.Null;
                    combat.TargetIsManual = false;
                    combat.SearchTimer -= Dt;
                    if (combat.SearchTimer > 0f) return Entity.Null;
                }
                else
                {
                    if (combat.TargetIsManual || building) return target;
                    combat.RetargetTimer -= Dt;
                    if (combat.RetargetTimer > 0f) return target;
                    combat.RetargetTimer = UnitCombatRules.RetargetInterval;
                }

                float sight = Sight(self, stats, start);
                float min = stats.Siege == SiegeKind.Catapult ? SiegeRules.MinRange + stats.Radius : 0f;
                var found = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, SiegeRules.TargetRange(stats, sight), TargetFilter.EnemyBuilding,
                    myTeam, combat.Ignored, stats, min);
                if (valid)
                {
                    if (found != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, found);
                    return combat.Target;
                }
                if (found == Entity.Null && SiegeRules.CanTarget(stats.Siege, false))
                    found = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, sight, TargetFilter.Enemy, myTeam, combat.Ignored, stats, min);
                if (found != Entity.Null) UnitCombatRules.SetAutoTarget(ref combat, found);
                else combat.SearchTimer = UnitCombatRules.NextSearchDelay(Tick, core.TeamIndex);
                return found;
            }

            Entity FindNearestEnemy(in UnitCombat combat, in UnitStats stats, byte myTeam, float2 start, float range)
            {
                // 격자에 적 유닛이 하나도 없으면 유닛 탐색을 건너뛴다 (없는 적을 찾느라 온 맵 칸을 돌지 않게)
                bool enemyUnits = GridUnitCounts[UnitGridSystem.TotalSlot] - GridUnitCounts[myTeam] > 0;
                // 정찰대는 시야 안에 적 정찰대가 있으면 그쪽을 먼저 노린다 (상대 정찰 차단)
                if (enemyUnits && stats.IsScout)
                {
                    var scout = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, range, TargetFilter.EnemyScout, myTeam, combat.Ignored, stats);
                    if (scout != Entity.Null) return scout;
                }
                if (enemyUnits)
                {
                    var unit = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, range, TargetFilter.Enemy, myTeam, combat.Ignored, stats);
                    if (unit != Entity.Null) return unit;
                }
                // 적 유닛이 없으면 적 건물
                return UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, range, TargetFilter.EnemyBuilding, myTeam, combat.Ignored, stats);
            }

            bool TryChaseSlot(long key, out int slot)
            {
                slot = -1;
                if (key < 0 || !ChaseCache.TryGetValue(key, out var entry) || !Flows.IsReady(entry.Slot)) return false;
                slot = entry.Slot;
                return true;
            }

            void UpdateCombat(Entity self, ref float2 position, ref float2 facing, ref UnitMotion motion, ref UnitCombat combat,
                              in UnitCore core, byte myTeam, float2 start, Entity target)
            {
                var stats = core.Stats;
                var targetStart = Starts[target].Value;
                var targetStats = TargetStats(target);
                if (UnitTargeting.InRange(Terrain, start, stats, targetStart, AttackRadius(target, targetStats)))
                {
                    var dir = targetStart - position;
                    if (math.lengthsq(dir) > 1e-6f) facing = math.normalize(dir);
                    if (stats.Siege == SiegeKind.Catapult)
                    {
                        combat.Setup = math.min(SiegeRules.SetupSeconds, combat.Setup + Dt);
                        if (combat.Setup < SiegeRules.SetupSeconds) return;
                    }
                    if (combat.Cooldown <= 0f) PerformAttack(self, position, ref motion, ref combat, core, myTeam, start, target);
                    return;
                }

                // 대상이 바뀌면 추격 기록을 새로 시작
                if (combat.ChaseTarget != target)
                {
                    combat.ChaseTarget = target;
                    combat.ChaseBestDistance = float.MaxValue;
                    combat.ChaseStallTime = 0f;
                    combat.ChaseKey = -1;
                    combat.ChaseDirect = true;
                    combat.RepathTimer = 0f;
                }

                // 오래 다가가지 못하면(막힘·높은 산 위 등) 그 적을 포기하고 다른 적을 고른다.
                // 흐름장을 따라 돌아가는 중이면 직선 거리 대신 흐름장의 남은 비용으로 진척을 본다.
                float distance = math.distance(start, targetStart);
                float progress = distance;
                if (!combat.ChaseDirect && TryChaseSlot(combat.ChaseKey, out int following))
                {
                    float remaining = Flows.CostAt(following, Terrain, start);
                    if (!float.IsPositiveInfinity(remaining)) progress = remaining;
                }
                if (progress < combat.ChaseBestDistance - 0.2f)
                {
                    combat.ChaseBestDistance = progress;
                    combat.ChaseStallTime = 0f;
                }
                else
                {
                    combat.ChaseStallTime += Dt;
                    if (combat.ChaseStallTime >= UnitCombatRules.ChaseGiveUpTime)
                    {
                        UnitCombatRules.GiveUpTarget(ref combat, target);
                        return;
                    }
                }

                // 추격 (자기 속도로): 통행만 되면 직선, 아니면 대상 구역의 공유 흐름장을 따른다
                combat.RepathTimer -= Dt;
                if (combat.RepathTimer <= 0f)
                {
                    combat.RepathTimer = UnitCombatRules.RepathInterval;
                    bool wasDirect = combat.ChaseDirect;
                    combat.ChaseDirect = Terrain.IsLinePassable(position, targetStart, stats.Mounted);
                    // 직선 ↔ 흐름장으로 바뀌면 진척을 재는 잣대가 바뀌므로 기준값만 다시 잡는다 (멈춘 시간은 이어서)
                    if (combat.ChaseDirect && !wasDirect) combat.ChaseBestDistance = distance;
                    if (!combat.ChaseDirect)
                    {
                        long key = UnitTargeting.ChaseKey(Terrain, targetStart, stats.Mounted);
                        bool cached = ChaseCache.TryGetValue(key, out var entry)
                                      && Tick - entry.BuiltTick < UnitCombatRules.ChaseFieldLifetimeTicks && Flows.IsReady(entry.Slot);
                        var request = new ChaseRequest
                        {
                            Unit = self, UnitId = Cores[self].Id, Key = key, TargetPosition = targetStart, Mounted = stats.Mounted,
                            RequesterDistance = distance, Requester = position,
                        };
                        if (!cached)
                        {
                            ChaseRequests.Enqueue(request);   // 다음 틱에 만들어진다
                            combat.RepathTimer = 0f;
                        }
                        else if (Flows.Reachable(entry.Slot, Terrain, position))
                        {
                            // 따르는 흐름장이 바뀌면 비용 기준도 바뀌므로 기준값만 새 흐름장으로 다시 잡는다.
                            // 멈춘 시간은 이어서 센다 (흐름장은 몇 초마다 새로 만들어지므로 0 으로 돌리면 영영 포기하지 않는다).
                            if (combat.ChaseKey != key || combat.ChaseBuiltTick != entry.BuiltTick || wasDirect)
                            {
                                float remaining = Flows.CostAt(entry.Slot, Terrain, position);
                                combat.ChaseBestDistance = float.IsPositiveInfinity(remaining) ? float.MaxValue : remaining;
                            }
                            combat.ChaseKey = key;
                            combat.ChaseBuiltTick = entry.BuiltTick;
                        }
                        else if (Flows.IsComplete(entry.Slot))
                        {
                            UnitCombatRules.GiveUpTarget(ref combat, target);   // 끝까지 계산했는데 닿지 않음 = 갈 수 없는 대상
                            return;
                        }
                        else
                        {
                            ChaseRequests.Enqueue(request);   // 가까운 유닛 기준으로 좁게 만든 흐름장: 넓혀 달라고 요청
                            combat.ChaseKey = -1;
                            combat.RepathTimer = 0f;
                        }
                    }
                }

                var waypoint = targetStart;
                if (!combat.ChaseDirect && TryChaseSlot(combat.ChaseKey, out int chase))
                {
                    var next = Flows.NextWaypoint(chase, Terrain, position);
                    if (!math.all(next == Flows.Goal(chase))) waypoint = next;
                }
                UnitMovement.MoveToward(ref position, ref facing, ref motion, stats, Terrain, waypoint, Dt, 0f, myTeam,
                    CombatRules.FormationMoveSpeed(Strategies[self].HasFront, Strategies[self].Formation));   // 원진은 쫓을 때도 느림
            }

            /// <summary>건물을 칠 때의 배율 (공성 병기 ×4, 성을 치는 다른 유닛은 줄어듦). 유닛을 칠 때는 1.</summary>
            float SiegeMultiplier(in UnitStats stats, Entity target)
                => Buildings.TryGetComponent(target, out var b) ? SiegeRules.AgainstBuilding(stats, b) : 1f;

            void PerformAttack(Entity self, float2 position, ref UnitMotion motion, ref UnitCombat combat, in UnitCore core,
                               byte myTeam, float2 start, Entity target)
            {
                var stats = core.Stats;
                combat.Cooldown = stats.AttackCooldown;
                combat.TimeSinceAttack = 0f;
                combat.HasEngaged = true;
                var myTerrain = Terrain.InfoAt(start);

                if (stats.IsRanged)
                {
                    // 날아가는 화살만으로 이미 죽을 대상이면 사거리 안의 다른 적을 쏜다 (낭비되는 화살 줄이기)
                    if (stats.Siege == SiegeKind.None && Incoming[target].Value >= Healths[target].Value)
                    {
                        float searchRange = stats.AttackRange + stats.HighGroundRangeBonus * CombatRules.MaxRangeBonusLevels + 1f;
                        var other = UnitTargeting.FindNearest(Grid, GridInfo, Terrain, start, searchRange, TargetFilter.Unreserved, myTeam, default, stats);
                        if (other != Entity.Null)
                        {
                            target = other;
                            if (!combat.TargetIsManual) UnitCombatRules.SetAutoTarget(ref combat, other);
                        }
                    }
                    var targetStart = Starts[target].Value;
                    var targetTerrain = Terrain.InfoAt(targetStart);
                    float damage = CombatRules.ComputeDamage(stats, TargetStats(target), myTerrain, targetTerrain, false)
                                   * CombatRules.VeterancyAttack(Strategies[self].Veterancy) * TroopResearch.Attack(Strategies[self].Research)   // 부대 숙련, 병영 연구
                                   * TakenMultiplier(target, start, out bool rear)   // 협로·협곡 주둔 보너스, 후방 공격 (쏜 자리 기준)
                                   * SiegeMultiplier(stats, target);
                    Shots.Enqueue(new ShotRequest
                    {
                        Owner = self, OwnerTeam = myTeam, OwnerTeamIndex = core.TeamIndex, Target = target,
                        Start = position, TargetPosition = targetStart, Speed = stats.ProjectileSpeed, Damage = damage, Rear = rear,
                        Edge = TerrainEdge.Of(stats, myTerrain, targetTerrain, false, Strategies.TryGetComponent(target, out var ts) && ts.HillGuard, Ambushing(self)),
                        Splash = stats.Siege == SiegeKind.Catapult ? SiegeRules.SplashRadius : 0f,
                    });
                }
                else
                {
                    bool charging = motion.RunDistance >= CombatRules.ChargeDistance;
                    var targetStats = TargetStats(target);
                    var me = Strategies[self];
                    var targetTerrain = Terrain.InfoAt(Starts[target].Value);
                    bool guarding = me.HillGuard && Cores.HasComponent(target);
                    float damage = CombatRules.ComputeDamage(stats, targetStats, myTerrain, targetTerrain, charging)
                                   * CombatRules.FormationChargeMultiplier(me.HasFront, me.Formation, charging, stats, targetStats, myTerrain, targetTerrain)   // 추행진 돌격
                                   * CombatRules.VeterancyAttack(me.Veterancy) * TroopResearch.Attack(me.Research)   // 부대 숙련, 병영 연구
                                   * HillGuardRules.Attack(guarding)   // 언덕 지킴 (유닛을 칠 때만)
                                   * TakenMultiplier(target, start, out bool rear)
                                   * SiegeMultiplier(stats, target);
                    Damage.Enqueue(new DamageEvent
                    {
                        Target = target, Amount = damage, Attacker = self, AttackerTeam = myTeam, AttackerTeamIndex = core.TeamIndex, Rear = rear,
                        Edge = TerrainEdge.Of(stats, myTerrain, targetTerrain, guarding, Strategies.TryGetComponent(target, out var ts) && ts.HillGuard, Ambushing(self)),
                    });
                }
                motion.RunDistance = 0f;
            }
        }
    }
}
