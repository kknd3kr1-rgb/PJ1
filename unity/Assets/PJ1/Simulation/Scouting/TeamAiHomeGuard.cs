using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 본진에 한 부대 남기기 (2026-12-28 기획 결정). 병력 46기 가운데 34기가 요충지·전선 저장소로 나간 사이 적 12기에 사령부를 잃은 판이 있었다
    /// (시드 4004 바꿈, unity/Logs/finish-known-enemy.md). 요충지와 전선 저장소로 새 병력을 보낼 때 본진 가까이에서 쉬는
    /// <see cref="HomeGuardSize"/>기를 먼저 빼 둔다. 부대는 쪼개지 않으므로 조금 넘을 수 있다.
    /// 이미 지키고 있는 병력을 불러들이지 않고, 공격은 막지 않는다. 쉬움은 하지 않는다.
    /// 판단마다 지금 자리로 새로 골라서 저장할 것이 없다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>시험용: false 면 전처럼 본진 병력도 모두 주둔에 쓴다. 게임에서는 늘 true.</summary>
        public static bool KeepsHomeGuard = true;

        /// <summary>주둔에 쓰지 않고 남길 수 (첫 공격 부대와 같은 크기, 임시값).</summary>
        public const int HomeGuardSize = 12;

        /// <summary>사령부에서 이 거리 안에서 쉬는 병력만 본진 몫으로 센다 (사령부 시야와 같다).</summary>
        public const float HomeGuardRadius = 80f;

        /// <summary>본진 몫을 idle 에서 빼내 돌려준다. 주둔을 다 정한 뒤 <see cref="ReturnHomeGuard"/> 로 되돌린다.</summary>
        List<UnitView> TakeHomeGuard(List<UnitView> idle)
        {
            if (!KeepsHomeGuard || Economy == null || _difficulty == AiDifficulty.Easy || _homes.Count == 0 || idle.Count == 0) return null;
            float HomeDistance(in UnitView u)
            {
                float best = float.MaxValue;
                foreach (var h in _homes) best = math.min(best, math.distancesq(h, u.Position));
                return best;
            }
            var near = idle.Where(u => !u.Stats.IsScout && !u.Strategy.HasGarrison)
                           .Select(u => (Unit: u, Distance: HomeDistance(u)))
                           .Where(c => c.Distance <= HomeGuardRadius * HomeGuardRadius)
                           .OrderBy(c => c.Distance).ThenBy(c => c.Unit.Id).Select(c => c.Unit).ToList();
            if (near.Count == 0) return null;
            var idleSet = new HashSet<Entity>(idle.Select(u => u.Entity));
            var guard = TakeWholeSquads(near, HomeGuardSize, idleSet, idle, split: true);   // 큰 부대에서는 필요한 수만
            idle.RemoveAll(u => !idleSet.Contains(u.Entity));
            return guard;
        }

        /// <summary>본진 몫을 idle 로 되돌린다. 요충지·저장소가 본진 곁이라 이미 그곳 수비대로 센 병력은 되돌리지 않는다.</summary>
        static void ReturnHomeGuard(List<UnitView> guard, List<UnitView> idle, Dictionary<Entity, float2> garrison)
        {
            if (guard == null) return;
            foreach (var u in guard)
                if (!garrison.ContainsKey(u.Entity)) idle.Add(u);
        }
    }
}
