using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>언덕 지킴 보너스 (<see cref="HillGuardRules"/>): 0.25초마다 유닛의 <see cref="UnitStrategy.HillGuard"/> 를 갱신한다.</summary>
    public sealed partial class Battlefield
    {
        /// <summary>언덕 지킴 보너스를 쓰는지 (측정에서 앞뒤를 견줄 때만 끈다).</summary>
        public bool HillGuardOn { get; set; } = true;

        NativeArray<int> _hills;   // 칸마다 언덕 번호 (HillGuardRules.FindHills), 처음 쓸 때 계산
        EntityQuery _hillUnits, _hillForts;

        void UpdateHillGuard()
        {
            if (!HillGuardOn) return;
            var em = EntityManager;
            if (!_hills.IsCreated)
            {
                _hills = new NativeArray<int>(_grid.Width * _grid.Height, Allocator.Persistent);
                new FindHillsJob { Terrain = _grid, Hills = _hills }.Run();
                _hillUnits = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore), typeof(UnitOrder), typeof(UnitCombat), typeof(UnitMotion), typeof(UnitStrategy));
                _hillForts = em.CreateEntityQuery(typeof(Building), typeof(Position), typeof(Team));
            }
            if (_hillUnits.IsEmpty) return;
            // 완성된 성 안에서는 성 보정만 받는다 (판에 몇 개뿐)
            var forts = new NativeList<HillGuardFort>(8, Allocator.TempJob);
            using (var buildings = _hillForts.ToComponentDataArray<Building>(Allocator.Temp))
            using (var at = _hillForts.ToComponentDataArray<Position>(Allocator.Temp))
            using (var teams = _hillForts.ToComponentDataArray<Team>(Allocator.Temp))
                for (int i = 0; i < buildings.Length; i++)
                    if (buildings[i].Complete && EconomyRules.IsFort(buildings[i].Kind))
                        forts.Add(new HillGuardFort { Position = at[i].Value, Radius = buildings[i].Radius, Team = teams[i].Value });
            new HillGuardJob
            {
                Forts = forts.AsArray(),
                Teams = em.GetComponentTypeHandle<Team>(true),
                Positions = em.GetComponentTypeHandle<Position>(true),
                Cores = em.GetComponentTypeHandle<UnitCore>(true),
                Orders = em.GetComponentTypeHandle<UnitOrder>(true),
                Combats = em.GetComponentTypeHandle<UnitCombat>(true),
                Motions = em.GetComponentTypeHandle<UnitMotion>(true),
                Strategies = em.GetComponentTypeHandle<UnitStrategy>(false),
                Terrain = _grid, Hills = _hills,
            }.ScheduleParallel(_hillUnits, default).Complete();
            forts.Dispose();
            Changed();
        }

        void DisposeHillGuard()
        {
            if (_hills.IsCreated) _hills.Dispose();
        }
    }

    struct HillGuardFort
    {
        public float2 Position;
        public float Radius;
        public byte Team;
    }

    /// <summary>유닛마다 자기 상태만 읽고 쓰므로 순서와 상관없이 결과가 같다.</summary>
    [BurstCompile]
    struct HillGuardJob : IJobChunk
    {
        [ReadOnly] public NativeArray<HillGuardFort> Forts;
        [ReadOnly] public ComponentTypeHandle<Team> Teams;
        [ReadOnly] public ComponentTypeHandle<Position> Positions;
        [ReadOnly] public ComponentTypeHandle<UnitCore> Cores;
        [ReadOnly] public ComponentTypeHandle<UnitOrder> Orders;
        [ReadOnly] public ComponentTypeHandle<UnitCombat> Combats;
        [ReadOnly] public ComponentTypeHandle<UnitMotion> Motions;
        public ComponentTypeHandle<UnitStrategy> Strategies;
        [ReadOnly] public TerrainGrid Terrain;
        [ReadOnly] public NativeArray<int> Hills;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            var teams = chunk.GetNativeArray(ref Teams);
            var positions = chunk.GetNativeArray(ref Positions);
            var cores = chunk.GetNativeArray(ref Cores);
            var orders = chunk.GetNativeArray(ref Orders);
            var combats = chunk.GetNativeArray(ref Combats);
            var motions = chunk.GetNativeArray(ref Motions);
            var strategies = chunk.GetNativeArray(ref Strategies);
            for (int i = 0; i < chunk.Count; i++)
            {
                if (!HillGuardRules.CanGuard(cores[i].Stats, cores[i].TypeId)) continue;
                var s = strategies[i];
                var combat = combats[i];
                var cell = Terrain.CellOf(positions[i].Value);
                int near = Terrain.InBounds(cell) ? Hills[cell.y * Terrain.Width + cell.x] : 0;
                int standingOn = near != 0 && Terrain.InfoAt(cell).Elevation >= 1 ? near : 0;
                bool commanded = orders[i].Kind != OrderKind.None || orders[i].Joining || combat.TargetIsManual;
                bool settled = HillGuardRules.Settled(combat.Target != Entity.Null, motions[i].IsMoving, combat.TimeSinceAttack, combat.TimeSinceHit);
                int hill = HillGuardRules.NextHill(s.GuardedHill, commanded, settled, standingOn);
                bool guard = hill != 0 && hill == near && !InOwnFort(teams[i].Value, positions[i].Value);
                if (hill == s.GuardedHill && guard == s.HillGuard) continue;
                s.GuardedHill = hill;
                s.HillGuard = guard;
                strategies[i] = s;
            }
        }

        /// <summary>자기 팀의 완성된 성 안인지 (성의 받는 피해 ×0.7 과 겹치지 않게, 기획 결정 2026-12-26).</summary>
        bool InOwnFort(byte team, float2 at)
        {
            for (int f = 0; f < Forts.Length; f++)
                if (Forts[f].Team == team && math.distancesq(at, Forts[f].Position) <= Forts[f].Radius * Forts[f].Radius) return true;
            return false;
        }
    }
}
