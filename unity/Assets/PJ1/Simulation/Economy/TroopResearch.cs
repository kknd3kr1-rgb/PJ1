using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 병영 연구 (docs/game-design.md 13-6 B, 수치는 임시값): 병종 무리(보병·기병·원거리)마다 무기·갑옷을 2단계까지 개량한다.
    /// 단계마다 공격 +10%, 받는 피해 −10%. 진영 전체에 적용되고 병영이 부서져도 남는다.
    /// </summary>
    public static class TroopResearch
    {
        public const int MaxLevel = 2;
        public const float Step = 0.1f;

        static readonly Cost[] Costs = { new Cost(150f, 100f, 100f), new Cost(250f, 200f, 200f) };
        static readonly float[] Times = { 60f, 90f };

        /// <summary>연구할 수 있는 병종 무리 (순서 = 연구 번호).</summary>
        public static readonly FormationRole[] Groups = { FormationRole.Melee, FormationRole.Cavalry, FormationRole.Ranged };

        public static float Attack(int level) => 1f + Step * level;
        public static float Taken(int level) => 1f - Step * level;

        /// <summary>level (1·2) 단계로 올리는 비용·시간.</summary>
        public static Cost CostOf(int level) => Costs[math.clamp(level, 1, MaxLevel) - 1];
        public static float SecondsOf(int level) => Times[math.clamp(level, 1, MaxLevel) - 1];

        public static string Name(FormationRole group) => group switch
        {
            FormationRole.Melee => "보병",
            FormationRole.Cavalry => "기병",
            FormationRole.Ranged => "궁병",
            _ => "지원",
        };
    }

    public sealed partial class TeamEconomy
    {
        /// <summary>병종 무리별 연구 단계 (무리마다 4비트, <see cref="TroopResearch"/>). 저장할 때 이 값 하나면 된다.</summary>
        public int ResearchBits { get; internal set; }

        /// <summary>무리의 연구 단계 0~2 (일꾼 등 연구가 없는 무리는 0).</summary>
        public int ResearchOf(FormationRole group) => group == FormationRole.Support ? 0 : (ResearchBits >> ((int)group * 4)) & 15;

        internal void SetResearch(FormationRole group, int level)
        {
            int shift = (int)group * 4;
            ResearchBits = (ResearchBits & ~(15 << shift)) | (level << shift);
        }
    }

    public sealed partial class Battlefield
    {
        /// <summary>대기열에서 병종 무리 연구를 나타내는 번호: 이 값 + 무리 번호 (<see cref="ScoutTrainingResearchId"/> 와 겹치지 않게).</summary>
        public const int TroopResearchId = 1100;

        static bool IsTroopResearch(int queued) => queued >= TroopResearchId;

        /// <summary>무리의 연구 단계 (경제가 없는 팀은 0).</summary>
        public int ResearchLevel(byte team, FormationRole group) => _economies.TryGetValue(team, out var e) ? e.ResearchOf(group) : 0;

        /// <summary>이 무리의 연구가 대기열에 있거나 진행 중인지 (진영 전체에 한 번에 하나).</summary>
        public bool ResearchPending(byte team, FormationRole group)
        {
            int id = TroopResearchId + (int)group;
            foreach (var b in BuildingsOf(team))
            {
                if (BuildingOf(b).Training == id) return true;
                if (_trainQueues.TryGetValue(b, out var q) && q.Contains(id)) return true;
            }
            return false;
        }

        /// <summary>병종 무리의 다음 연구 단계를 병영 대기열에 넣는다 (비용 선불).</summary>
        public TrainResult ResearchTroops(Entity barracks, FormationRole group)
        {
            if (!IsBuilding(barracks)) return TrainResult.NotABuilding;
            var b = BuildingOf(barracks);
            if (b.Kind != BuildingKind.Barracks || !TroopResearch.Groups.Contains(group)) return TrainResult.WrongBuilding;
            if (!b.Complete) return TrainResult.NotComplete;
            byte team = TeamOf(barracks);
            var economy = EconomyOf(team);
            if (economy == null) return TrainResult.NotEnoughFood;
            int level = economy.ResearchOf(group);
            if (level >= TroopResearch.MaxLevel || ResearchPending(team, group)) return TrainResult.AlreadyResearched;
            if (QueueLength(barracks) >= EconomyRules.MaxQueue) return TrainResult.QueueFull;
            var cost = TroopResearch.CostOf(level + 1);
            switch (economy.Lacks(cost))
            {
                case Shortage.Food: return TrainResult.NotEnoughFood;
                case Shortage.Wood: return TrainResult.NotEnoughWood;
                case Shortage.Stone: return TrainResult.NotEnoughStone;
            }
            economy.Pay(cost);
            if (!_trainQueues.TryGetValue(barracks, out var queue)) _trainQueues[barracks] = queue = new Queue<int>();
            queue.Enqueue(TroopResearchId + (int)group);
            return TrainResult.Ok;
        }

        /// <summary>연구가 끝남: 단계를 올리고 이미 있는 그 무리 유닛에도 한 번에 적용한다.</summary>
        void CompleteTroopResearch(byte team, FormationRole group)
        {
            var economy = EconomyOf(team);
            if (economy == null) return;
            int level = math.min(economy.ResearchOf(group) + 1, TroopResearch.MaxLevel);
            economy.SetResearch(group, level);
            foreach (var u in UnitsOf(team)) ApplyResearch(u, team);
            Changed();
        }

        /// <summary>유닛에 진영의 연구 단계를 적는다 (만들 때와 연구가 끝날 때).</summary>
        void ApplyResearch(Entity unit, byte team)
        {
            var core = EntityManager.GetComponentData<UnitCore>(unit);
            var s = EntityManager.GetComponentData<UnitStrategy>(unit);
            s.Research = (byte)ResearchLevel(team, Formation.RoleOf(core.Stats, core.TypeId));
            EntityManager.SetComponentData(unit, s);
        }
    }

    public sealed partial class TeamAi
    {
        /// <summary>AI 는 전투 병력이 이만큼 있고 식량이 비용 + 이만큼 남을 때만 연구한다.</summary>
        public const int ResearchArmySize = 24;
        public const float ResearchFoodReserve = 100f;

        public int ResearchStarted { get; private set; }

        /// <summary>빈 병영에서 병력이 가장 많은 무리부터 연구한다 (건물 몫 나무·돌은 남김, 한 번에 하나만).</summary>
        void TryResearch(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float woodKept, float stoneKept)
        {
            var barracks = buildings.Where(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete && _world.QueueLength(b.Entity) == 0)
                .Select(b => b.Entity).FirstOrDefault();
            if (barracks == Entity.Null || TroopResearch.Groups.Any(g => _world.ResearchPending(Team, g))) return;
            var counts = new int[4];
            foreach (var u in _world.UnitsOf(Team))
                if (_world.TypeOf(u) is UnitType t && !t.Stats.IsScout) counts[(int)Formation.RoleOf(t.Stats, t.Id)]++;
            if (TroopResearch.Groups.Sum(g => counts[(int)g]) < ResearchArmySize) return;
            foreach (var g in TroopResearch.Groups.Where(g => economy.ResearchOf(g) < TroopResearch.MaxLevel && counts[(int)g] > 0)
                         .OrderByDescending(g => counts[(int)g]).ThenBy(g => (int)g))
            {
                var cost = TroopResearch.CostOf(economy.ResearchOf(g) + 1);
                if (economy.Food < cost.Food + ResearchFoodReserve || economy.Wood < cost.Wood + woodKept || economy.Stone < cost.Stone + stoneKept) continue;
                if (_world.ResearchTroops(barracks, g) == TrainResult.Ok) ResearchStarted++;
                return;
            }
        }
    }
}
