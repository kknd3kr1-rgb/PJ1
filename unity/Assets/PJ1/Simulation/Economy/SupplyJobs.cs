using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    // 보급 판정(Battlefield.UpdateSupply)의 유닛별 계산. 유닛끼리 영향을 주지 않는 부분만 Burst 로 나눠 돌리고, 식량 나누기는 관리 코드가 순서대로 한다.

    /// <summary>보급 판정에 쓰는 산성·평야 성채 하나.</summary>
    struct SupplyFort
    {
        public float2 Position;
        public float ReachSq;   // 창고에서 식량을 받는 거리²
        public float SiegeSq;   // 적이 이 안에 있으면 포위 (거리²)
        public byte Team;
    }

    /// <summary>유닛마다 보급 범위 밖인지, 어느 우리 성 곁인지. 적이 가까운 성은 포위로 적는다.</summary>
    [BurstCompile]
    struct SupplyScanJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Position> Positions;
        [ReadOnly] public NativeArray<Team> Teams;
        [ReadOnly] public NativeArray<UnitStrategy> Strategies;

        /// <summary>팀 순으로 이어 붙인 보급원 (위치, 반경)과 팀별 (시작, 수). 경제가 없는 팀은 시작이 -1.</summary>
        [ReadOnly] public NativeArray<float3> Sources;
        [ReadOnly] public NativeArray<int2> SourcesOf;
        [ReadOnly] public NativeArray<SupplyFort> Forts;

        public NativeArray<bool> Out;
        public NativeArray<int> FortOf;   // 곁에 있는 우리 성 (-1 = 없음)

        /// <summary>여러 유닛이 같은 칸에 true 만 쓴다 (순서와 상관없이 결과가 같다).</summary>
        [NativeDisableParallelForRestriction, WriteOnly] public NativeArray<bool> Besieged;

        public void Execute(int i)
        {
            byte team = Teams[i].Value;
            var p = Positions[i].Value;
            Out[i] = false;
            FortOf[i] = -1;
            var range = SourcesOf[team];
            for (int f = 0; f < Forts.Length; f++)
            {
                var fort = Forts[f];
                float d = math.distancesq(p, fort.Position);
                if (fort.Team != team)
                {
                    if (d <= fort.SiegeSq) Besieged[f] = true;
                }
                else if (range.x >= 0 && FortOf[i] < 0 && d <= fort.ReachSq) FortOf[i] = f;
            }
            if (range.x < 0 || Strategies[i].HeldPoint >= 0 || Strategies[i].IsCart) return;   // 보급 수레는 식량을 먹지 않는다
            for (int k = range.x; k < range.x + range.y; k++)
                if (math.distancesq(p, Sources[k].xy) <= Sources[k].z * Sources[k].z) return;
            Out[i] = true;
        }
    }

    /// <summary>판정 결과(보급 밖·굶주림 단계)를 유닛에 적는다.</summary>
    [BurstCompile]
    struct SupplyApplyJob : IJobParallelFor
    {
        public NativeArray<UnitStrategy> Strategies;
        [ReadOnly] public NativeArray<bool> Out;

        /// <summary>유닛이 따르는 굶주림 상태의 번호: 0~255 = 팀 식량, 그 뒤 = 부대.</summary>
        [ReadOnly] public NativeArray<int> StateOf;
        [ReadOnly] public NativeArray<bool> Starving;
        [ReadOnly] public NativeArray<byte> Stage;

        public void Execute(int i)
        {
            var s = Strategies[i];
            s.OutOfSupply = Out[i];
            s.Starving = Out[i] && Starving[StateOf[i]];
            s.StarvationStage = s.Starving ? Stage[StateOf[i]] : (byte)0;
            Strategies[i] = s;
        }
    }

    /// <summary>회복할 수 있는 유닛의 번호를 유닛 Id 순으로 모은다 (식량을 나누는 순서가 늘 같게).</summary>
    [BurstCompile]
    struct RecoverScanJob : IJob
    {
        [ReadOnly] public NativeArray<UnitCore> Cores;
        [ReadOnly] public NativeArray<UnitCombat> Combats;
        [ReadOnly] public NativeArray<Health> Healths;
        [ReadOnly] public NativeArray<bool> Out;
        public NativeList<int> Found;

        public void Execute()
        {
            for (int i = 0; i < Healths.Length; i++)
                if (EconomyRules.CanRecover(Healths[i].Value, Cores[i].Stats.MaxHp, !Out[i], Combats[i].TimeSinceAttack, Combats[i].TimeSinceHit))
                    Found.Add(i);
            Found.Sort(new ById { Cores = Cores });
        }

        struct ById : IComparer<int>
        {
            public NativeArray<UnitCore> Cores;
            public int Compare(int a, int b) => Cores[a].Id.CompareTo(Cores[b].Id);
        }
    }
}
