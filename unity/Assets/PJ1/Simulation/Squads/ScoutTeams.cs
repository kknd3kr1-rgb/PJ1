using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 특수 병종 편성 규칙 (사용자 결정 2026-12-17 정찰대, 2026-12-24 공성 병기까지, docs/game-design.md 13-18). 수치는 임시값.
    /// 정찰병·기병 정찰대·충차·투석기는 일반 부대에 들지 않고 특수 칸의 1-1부대 ~ 1-9부대로 묶인다. 작은 부대마다 한 종류만.
    /// </summary>
    public static class ScoutRules
    {
        /// <summary>공성 병기 작은 부대의 대수 상한 (임시값).</summary>
        public const int SiegeTeamCap = 5;

        /// <summary>작은 부대 수 (1-1부대 ~ 1-9부대).</summary>
        public const int MaxTeams = 9;

        /// <summary>"정찰 훈련" 단계(0~3)별 팀당 인원 상한.</summary>
        public static readonly int[] TeamCaps = { 3, 5, 7, 10 };

        public static int MaxTrainingLevel => TeamCaps.Length - 1;

        /// <summary>단계별 팀당 인원 상한 (0 = 연구 전).</summary>
        public static int CapFor(int level) => TeamCaps[math.clamp(level, 0, MaxTrainingLevel)];

        /// <summary>이 단계(1~3)로 올리는 연구 비용 (식량/나무/돌, 임시값).</summary>
        public static Cost TrainingCost(int level) => level switch
        {
            1 => new Cost(150f, 50f, 0f),
            2 => new Cost(300f, 100f, 50f),
            _ => new Cost(500f, 150f, 100f),
        };

        /// <summary>이 단계(1~3)로 올리는 연구 시간 (초, 임시값).</summary>
        public static float TrainingSeconds(int level) => level switch { 1 => 60f, 2 => 90f, _ => 120f };

        /// <summary>정찰대에 드는 병종인지 (정찰병·기병 정찰대).</summary>
        public static bool IsScoutType(int typeId) => typeId == UnitCatalog.Scout.Id || typeId == UnitCatalog.ScoutCavalry.Id;

        /// <summary>특수 병종인지 (정찰 병종·공성 병기).</summary>
        public static bool IsSpecialType(int typeId) => IsScoutType(typeId) || SiegeRules.IsSiege(typeId);
    }

    /// <summary>특수 병종의 작은 부대 하나 (1-n부대). 한 종류(정찰병·기병 정찰대·충차·투석기)만 든다.</summary>
    public sealed class ScoutTeam
    {
        internal readonly List<Entity> Members = new List<Entity>();

        internal ScoutTeam(int index, int typeId)
        {
            Index = index;
            TypeId = typeId;
        }

        /// <summary>0 부터 (화면의 1-1부대가 0).</summary>
        public int Index { get; }

        /// <summary>이 팀의 병종 번호 (정찰 병종 또는 <see cref="SiegeRules"/> 의 충차·투석기 번호).</summary>
        public int TypeId { get; }

        /// <summary>정찰 병종 팀인지 (아니면 공성 병기).</summary>
        public bool IsScout => ScoutRules.IsScoutType(TypeId);

        /// <summary>병종 이름.</summary>
        public string TypeName => TypeId == SiegeRules.RamTypeId ? SiegeRules.NameOf(SiegeKind.Ram)
            : TypeId == SiegeRules.CatapultTypeId ? SiegeRules.NameOf(SiegeKind.Catapult) : UnitCatalog.All[TypeId].Name;

        public bool Mounted => TypeId == UnitCatalog.ScoutCavalry.Id;

        public IReadOnlyList<Entity> Units => Members;

        public int Count => Members.Count;

        /// <summary>"1-1부대" 처럼 (앞의 1 은 특수 칸).</summary>
        public string Name => Lang.F($"1-{Index + 1}부대");
    }

    /// <summary>한 진영의 특수 병종 목록. 새 특수 병종은 같은 종류 팀 빈자리에 차례로, 없으면 빈 번호에 새 팀을 만든다.</summary>
    public sealed partial class ScoutRoster
    {
        readonly Battlefield _field;
        readonly ScoutTeam[] _teams = new ScoutTeam[ScoutRules.MaxTeams];
        readonly Dictionary<Entity, int> _teamOf = new Dictionary<Entity, int>();

        internal ScoutRoster(Battlefield field, byte team)
        {
            _field = field;
            Team = team;
        }

        public byte Team { get; }

        /// <summary>"정찰 훈련" 연구 단계 (0~3). 내려가지 않는다 (사령부가 부서져도 남음).</summary>
        public int TrainingLevel { get; internal set; }

        /// <summary>지금 정찰 팀당 인원 상한.</summary>
        public int Cap => ScoutRules.CapFor(TrainingLevel);

        /// <summary>이 병종의 작은 부대 인원 상한.</summary>
        public int CapOf(int typeId) => ScoutRules.IsScoutType(typeId) ? Cap : ScoutRules.SiegeTeamCap;

        /// <summary>번호 순 정찰대만 (빈 번호·공성 병기는 빠짐). AI 정찰이 쓴다.</summary>
        public IEnumerable<ScoutTeam> Teams => _teams.Where(t => t != null && t.IsScout);

        /// <summary>번호 순 특수 병종 부대 전부 (빈 번호는 빠짐).</summary>
        public IEnumerable<ScoutTeam> AllTeams => _teams.Where(t => t != null);

        /// <summary>번호(0~8)의 정찰대, 없으면 null.</summary>
        public ScoutTeam this[int index] => index >= 0 && index < _teams.Length ? _teams[index] : null;

        /// <summary>유닛이 든 정찰대, 없으면 null.</summary>
        public ScoutTeam TeamOf(Entity unit) => _teamOf.TryGetValue(unit, out int i) ? _teams[i] : null;

        /// <summary>작은 부대에 들지 못한 특수 병종 (9팀이 모두 찼을 때).</summary>
        public IEnumerable<Entity> Unassigned
            => _field.UnitsOf(Team).Where(u => !_teamOf.ContainsKey(u) && ScoutRules.IsSpecialType(TypeIdOf(u)));

        int TypeIdOf(Entity unit) => _field.EntityManager.GetComponentData<UnitCore>(unit).TypeId;

        /// <summary>이 병종이 더 들어갈 수 있는 자리 수: 같은 종류 팀의 빈자리 + 빈 번호마다 새 팀 하나.</summary>
        public int RoomFor(int typeId)
            => _teams.Sum(t => t == null ? CapOf(typeId) : t.TypeId == typeId ? System.Math.Max(0, CapOf(typeId) - t.Count) : 0);

        /// <summary>특수 병종을 같은 종류 팀 빈자리(앞 번호부터)에, 없으면 빈 번호에 새 팀으로 넣는다. 넣은 팀, 못 넣으면 null.</summary>
        public ScoutTeam Enlist(Entity unit)
        {
            if (_teamOf.TryGetValue(unit, out int already)) return _teams[already];
            if (!_field.IsAlive(unit) || _field.TeamOf(unit) != Team ) return null;
            int type = TypeIdOf(unit);
            if (!ScoutRules.IsSpecialType(type)) return null;
            var pick = _teams.FirstOrDefault(t => t != null && t.TypeId == type && t.Count < CapOf(type));
            if (pick == null)
            {
                int free = System.Array.IndexOf(_teams, null);
                if (free < 0) return null;
                _teams[free] = pick = new ScoutTeam(free, type);
            }
            pick.Members.Add(unit);
            _teamOf[unit] = pick.Index;
            return pick;
        }

        /// <summary>죽은 팀원을 빼고, 빈 팀은 지운다 (번호는 다시 쓸 수 있게).</summary>
        internal void RemoveDead()
        {
            for (int i = 0; i < _teams.Length; i++)
            {
                var t = _teams[i];
                if (t == null) continue;
                for (int k = t.Members.Count - 1; k >= 0; k--)
                    if (!_field.IsAlive(t.Members[k]))
                    {
                        _teamOf.Remove(t.Members[k]);
                        t.Members.RemoveAt(k);
                    }
                if (t.Count == 0) _teams[i] = null;
            }
        }
    }

    /// <summary>정찰대 목록과 "정찰 훈련" 연구 (사령부 대기열에서).</summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, ScoutRoster> _scoutRosters = new Dictionary<byte, ScoutRoster>();

        /// <summary>훈련 대기열에서 "정찰 훈련" 연구를 나타내는 번호 (병종 번호와 겹치지 않게).</summary>
        public const int ScoutTrainingResearchId = 1000;

        /// <summary>대기열 번호가 연구인지.</summary>
        public static bool IsResearch(int queued) => queued >= ScoutTrainingResearchId;

        /// <summary>진영의 정찰대 목록 (처음 부르면 만든다).</summary>
        public ScoutRoster ScoutsOf(byte team)
        {
            if (!_scoutRosters.TryGetValue(team, out var roster)) _scoutRosters[team] = roster = new ScoutRoster(this, team);
            return roster;
        }

        /// <summary>정찰대에 드는 유닛인지 (정찰병·기병 정찰대).</summary>
        public bool IsScoutUnit(Entity unit) => TypeOf(unit) is UnitType t && ScoutRules.IsScoutType(t.Id);

        /// <summary>대기열에 들었거나 연구 중인 "정찰 훈련" 이 있는지 (진영 전체에 한 번만).</summary>
        public bool ScoutTrainingPending(byte team)
        {
            foreach (var b in BuildingsOf(team))
            {
                if (BuildingOf(b).Training == ScoutTrainingResearchId) return true;
                if (_trainQueues.TryGetValue(b, out var q) && q.Contains(ScoutTrainingResearchId)) return true;
            }
            return false;
        }

        /// <summary>특수 병종을 하나 더 훈련해도 들어갈 자리가 있는지 (대기열에 있는 같은 병종 수를 뺀다). queued = 대기열 번호.</summary>
        bool HasSpecialRoom(byte team, int typeId, int queued)
        {
            int waiting = 0;
            foreach (var b in BuildingsOf(team))
            {
                if (BuildingOf(b).Training == queued) waiting++;
                if (_trainQueues.TryGetValue(b, out var q)) waiting += q.Count(id => id == queued);
            }
            return ScoutsOf(team).RoomFor(typeId) > waiting;
        }

        /// <summary>"정찰 훈련" 다음 단계를 사령부 대기열에 넣는다 (비용 선불). 다 되면 팀당 상한이 오른다.</summary>
        public TrainResult ResearchScoutTraining(Entity commandCenter)
        {
            if (!IsBuilding(commandCenter)) return TrainResult.NotABuilding;
            var b = BuildingOf(commandCenter);
            if (b.Kind != BuildingKind.CommandCenter) return TrainResult.WrongBuilding;
            if (!b.Complete) return TrainResult.NotComplete;
            byte team = TeamOf(commandCenter);
            var roster = ScoutsOf(team);
            if (roster.TrainingLevel >= ScoutRules.MaxTrainingLevel || ScoutTrainingPending(team)) return TrainResult.AlreadyResearched;
            if (QueueLength(commandCenter) >= EconomyRules.MaxQueue) return TrainResult.QueueFull;
            var economy = EconomyOf(team);
            if (economy == null) return TrainResult.NotEnoughFood;
            var cost = ScoutRules.TrainingCost(roster.TrainingLevel + 1);
            switch (economy.Lacks(cost))
            {
                case Shortage.Food: return TrainResult.NotEnoughFood;
                case Shortage.Wood: return TrainResult.NotEnoughWood;
                case Shortage.Stone: return TrainResult.NotEnoughStone;
            }
            economy.Pay(cost);
            if (!_trainQueues.TryGetValue(commandCenter, out var queue)) _trainQueues[commandCenter] = queue = new Queue<int>();
            queue.Enqueue(ScoutTrainingResearchId);
            return TrainResult.Ok;
        }

        /// <summary>대기열 항목의 걸리는 시간 (병력 훈련 또는 연구).</summary>
        float QueuedSeconds(byte team, int queued)
            => SiegeRules.IsQueued(queued) ? SiegeRules.SecondsOf(SiegeRules.KindOfQueue(queued))
             : IsTroopResearch(queued) ? TroopResearch.SecondsOf(ResearchLevel(team, (FormationRole)(queued - TroopResearchId)) + 1)
             : IsResearch(queued) ? ScoutRules.TrainingSeconds(ScoutsOf(team).TrainingLevel + 1) : EconomyRules.UnitCost(UnitCatalog.All[queued]).Seconds;

        /// <summary>대기열 맨 앞 항목의 진행 0~1 (화면 표시용).</summary>
        public float TrainingProgress(Entity building)
        {
            var b = BuildingOf(building);
            return b.Training < 0 ? 0f : math.saturate(b.TrainElapsed / QueuedSeconds(TeamOf(building), b.Training));
        }

        /// <summary>대기열 항목의 이름 (병종 이름 또는 "정찰 훈련 n단계").</summary>
        public string QueuedName(byte team, int queued)
            => SiegeRules.IsQueued(queued) ? SiegeRules.NameOf(SiegeRules.KindOfQueue(queued))
             : IsTroopResearch(queued) ? Lang.F($"{TroopResearch.Name((FormationRole)(queued - TroopResearchId))} 연구 {ResearchLevel(team, (FormationRole)(queued - TroopResearchId)) + 1}단계")
             : IsResearch(queued) ? Lang.F($"정찰 훈련 {ScoutsOf(team).TrainingLevel + 1}단계") : UnitCatalog.All[queued].Name;

        /// <summary>정찰 팀원 정리와, 팀에 못 든 정찰 병종 편입 (보급 판정과 같은 주기).</summary>
        void UpdateScoutTeams()
        {
            foreach (var roster in _scoutRosters.Values)
            {
                roster.RemoveDead();
                foreach (var unit in roster.Unassigned.ToList()) roster.Enlist(unit);
            }
        }
    }
}
