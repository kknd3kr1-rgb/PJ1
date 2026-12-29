using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 공성 병기의 수치·규칙 (사용자 결정 2026-12-23, docs/game-design.md 13-11). 수치는 임시값, 밸런스 때 조정.
    /// 보급 수레처럼 병종 목록(<see cref="UnitCatalog"/>)에 들지 않고 일반 부대에 편입되지 않는다. 특수 병종 작은 부대(<see cref="ScoutTeam"/>)로 묶여 움직인다.
    /// · 충차: 건물만 친다. 화살에 강하고 근접에 약하다. 산 <see cref="RamMaxClimb"/>단계보다 높이 오르지 못한다.
    /// · 투석기: 건물을 먼저, 없으면 유닛을 쏜다. 멈춰서 <see cref="SetupSeconds"/>초 세운 뒤에 쏘고, 돌이 떨어진 자리 둘레의 적 유닛도 다친다.
    /// 두 병기 모두 방어구 상성(둔기는 중장갑에 ×1.6 등)을 받지 않는다: 건물 피해는 <see cref="BuildingMultiplier"/> 하나로만 정한다.
    /// </summary>
    public static class SiegeRules
    {
        /// <summary>병종 번호 (수레 -2 다음).</summary>
        public const int RamTypeId = -3, CatapultTypeId = -4;

        /// <summary>훈련 대기열 번호 (수레 900 다음).</summary>
        public const int RamQueueId = 901, CatapultQueueId = 902;

        /// <summary>팀당 최대 대수 (두 종류 합, 만드는 중인 것 포함).</summary>
        public const int MaxPerTeam = 10;

        /// <summary>건물에 주는 피해 배율.</summary>
        public const float BuildingMultiplier = 4f;

        /// <summary>
        /// 완성된 산성·평야 성채가 공성 병기 아닌 유닛에게 받는 피해 배율 (설계 13-11, 측정 docs/balance-log.md 2026-12-24).
        /// 목책은 충차·투석기로 부순다: 보병만으로는 오래 걸린다. 다른 건물은 그대로 받는다.
        /// </summary>
        public const float FortTakenFromUnits = 0.1f;

        /// <summary>
        /// 완성된 사령부가 공성 병기 아닌 유닛에게 받는 피해 배율 (사용자 결정 2026-12-29 "사령부 체력도 1만으로 늘리고 피해도 3분에1로 줄여",
        /// 공성 병기·짓는 중은 그대로 — 성과 같은 방식). 체력 10,000 과 함께 검병 20기로 약 3분 (unity/Logs/hq-hp.md 어림).
        /// </summary>
        public const float CommandCenterTaken = 1f / 3f;

        /// <summary>이 공격자가 이 건물을 칠 때의 피해 배율.</summary>
        public static float AgainstBuilding(in UnitStats attacker, in Building building)
            => attacker.Siege != SiegeKind.None ? BuildingMultiplier
             : !building.Complete ? 1f
             : EconomyRules.IsFort(building.Kind) ? FortTakenFromUnits
             : building.Kind == BuildingKind.CommandCenter ? CommandCenterTaken : 1f;

        /// <summary>충차가 받는 피해 배율: 원거리, 근접.</summary>
        public const float RamRangedTaken = 0.3f, RamMeleeTaken = 1.3f;

        /// <summary>충차가 오를 수 있는 산 단계.</summary>
        public const int RamMaxClimb = 1;

        /// <summary>투석기: 쏘기 전에 멈춰서 세우는 시간 (초), 최소 사거리 (m), 돌이 다치게 하는 반경 (m), 그 안 적 유닛의 피해.</summary>
        public const float SetupSeconds = 3f, MinRange = 8f, SplashRadius = 3f, SplashDamage = 20f;

        public static readonly Cost RamPrice = new Cost(50f, 150f, 50f);
        public static readonly Cost CatapultPrice = new Cost(50f, 200f, 100f);

        public static readonly UnitStats Ram = MakeRam();
        public static readonly UnitStats Catapult = MakeCatapult();

        static UnitStats MakeRam()
        {
            var s = UnitStats.Base(UnitClass.Infantry, WeaponKind.Hammer, ArmorType.Medium, 500, 2.5f, 60f, DamageType.Blunt, 1f, 2.5f);
            s.Siege = SiegeKind.Ram;
            s.Radius = 0.75f;
            s.RangedDefense = RamRangedTaken;
            return s;
        }

        static UnitStats MakeCatapult()
        {
            var s = UnitStats.Base(UnitClass.Archer, WeaponKind.Bow, ArmorType.Medium, 200, 2f, 60f, DamageType.Blunt, 30f, 6f);
            s.Siege = SiegeKind.Catapult;
            s.Radius = 0.75f;
            s.SightRange = 20f;   // 사거리보다 짧다: 정찰 수단이 되지 않게. 건물은 사거리 끝까지 노린다 (TargetRange)
            s.ProjectileSpeed = 18f;
            s.HighGroundRangeBonus = 0f;
            return s;
        }

        public static bool IsSiege(int typeId) => typeId == RamTypeId || typeId == CatapultTypeId;
        public static bool IsQueued(int queued) => queued == RamQueueId || queued == CatapultQueueId;

        public static UnitStats StatsOf(SiegeKind kind) => kind == SiegeKind.Ram ? Ram : Catapult;
        public static Cost PriceOf(SiegeKind kind) => kind == SiegeKind.Ram ? RamPrice : CatapultPrice;
        public static float SecondsOf(SiegeKind kind) => kind == SiegeKind.Ram ? 25f : 35f;
        public static string NameOf(SiegeKind kind) => kind == SiegeKind.Ram ? Lang.T("충차") : Lang.T("투석기");
        public static int TypeIdOf(SiegeKind kind) => kind == SiegeKind.Ram ? RamTypeId : CatapultTypeId;
        public static int QueueIdOf(SiegeKind kind) => kind == SiegeKind.Ram ? RamQueueId : CatapultQueueId;
        public static SiegeKind KindOfQueue(int queued) => queued == RamQueueId ? SiegeKind.Ram : SiegeKind.Catapult;

        /// <summary>이 병기가 노릴 수 있는 대상인지 (충차는 건물만).</summary>
        public static bool CanTarget(SiegeKind kind, bool building) => building || kind != SiegeKind.Ram;

        /// <summary>건물을 스스로 노리는 거리: 시야와 사거리 중 긴 쪽.</summary>
        public static float TargetRange(in UnitStats s, float sight) => math.max(sight, s.AttackRange + s.Radius + 0.5f);

        /// <summary>몸 가장자리 사이 거리가 최소 사거리보다 가까운지 (투석기만).</summary>
        public static bool TooClose(in UnitStats s, float2 from, float2 target, float targetRadius)
            => s.Siege == SiegeKind.Catapult && math.distance(from, target) - s.Radius - targetRadius < MinRange;

        /// <summary>충차가 더 높은 비탈로 올라서려 하는지. 이미 높은 곳에 있으면 내려올 수는 있다.</summary>
        public static bool TooSteep(in UnitStats s, in TerrainGrid terrain, float2 from, float2 to)
        {
            if (s.Siege != SiegeKind.Ram) return false;
            int level = terrain.InfoAt(to).Elevation;
            return level > RamMaxClimb && level > terrain.InfoAt(from).Elevation;
        }
    }

    public sealed partial class Battlefield
    {
        /// <summary>공성 병기의 종류 (아니면 None).</summary>
        public SiegeKind SiegeOf(Entity unit) => IsAlive(unit) ? EntityManager.GetComponentData<UnitCore>(unit).Stats.Siege : SiegeKind.None;

        public bool IsSiege(Entity unit) => SiegeOf(unit) != SiegeKind.None;

        /// <summary>팀의 공성 병기 (만든 순서).</summary>
        public List<Entity> SiegeUnitsOf(byte team) => UnitsOf(team).Where(IsSiege).ToList();

        /// <summary>공성 병기를 놓고 특수 병종 작은 부대에 넣는다 (13-18).</summary>
        public Entity SpawnSiege(SiegeKind kind, byte team, float2 position, float2? facing = null)
        {
            var unit = Spawn(SiegeRules.StatsOf(kind), SiegeRules.TypeIdOf(kind), team, position, facing);
            ScoutsOf(team).Enlist(unit);
            return unit;
        }

        /// <summary>팀의 공성 병기 수 (만드는 중·대기 중 포함).</summary>
        public int SiegeCount(byte team)
        {
            int n = SiegeUnitsOf(team).Count;
            foreach (var e in BuildingsOf(team))
            {
                if (SiegeRules.IsQueued(BuildingOf(e).Training)) n++;
                if (_trainQueues.TryGetValue(e, out var q)) n += q.Count(SiegeRules.IsQueued);
            }
            return n;
        }

        /// <summary>병영에서 공성 병기를 만든다 (비용 선불, 대기열은 병력과 함께 쓴다).</summary>
        public TrainResult TrainSiege(Entity building, SiegeKind kind)
        {
            if (!IsBuilding(building)) return TrainResult.NotABuilding;
            var b = BuildingOf(building);
            if (!b.Complete) return TrainResult.NotComplete;
            if (b.Kind != BuildingKind.Barracks || kind == SiegeKind.None) return TrainResult.WrongBuilding;
            byte team = TeamOf(building);
            if (QueueLength(building) >= EconomyRules.MaxQueue || SiegeCount(team) >= SiegeRules.MaxPerTeam) return TrainResult.QueueFull;
            var economy = EconomyOf(team);
            if (economy == null) return TrainResult.NotEnoughFood;
            if (!HasSpecialRoom(team, SiegeRules.TypeIdOf(kind), SiegeRules.QueueIdOf(kind))) return TrainResult.SpecialFull;
            var price = SiegeRules.PriceOf(kind);
            switch (economy.Lacks(price))
            {
                case Shortage.Food: return TrainResult.NotEnoughFood;
                case Shortage.Wood: return TrainResult.NotEnoughWood;
                case Shortage.Stone: return TrainResult.NotEnoughStone;
            }
            economy.Pay(price);
            if (!_trainQueues.TryGetValue(building, out var queue)) _trainQueues[building] = queue = new Queue<int>();
            queue.Enqueue(SiegeRules.QueueIdOf(kind));
            return TrainResult.Ok;
        }
    }
}
