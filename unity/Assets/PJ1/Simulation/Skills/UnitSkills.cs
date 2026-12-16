using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>병종 스킬 종류. 스킬은 Q·W·E·R 네 칸(<see cref="UnitSkills.SlotCount"/>)에 놓인다.</summary>
    public enum SkillKind : byte
    {
        None = 0,
        /// <summary>순찰 (정찰병·정찰 기병): 지금 자리와 찍은 곳 사이를 공격 이동으로 오간다. 자동 사용 = 자동 정찰.</summary>
        Patrol = 1,
    }

    /// <summary>스킬 한 칸의 정의.</summary>
    public readonly struct SkillInfo
    {
        public readonly SkillKind Kind;
        public readonly string Name;
        /// <summary>땅을 찍어야 쓰는 스킬인지 (아니면 누르는 즉시 쓴다).</summary>
        public readonly bool NeedsTarget;
        /// <summary>버튼 우클릭으로 자동 사용을 켜고 끌 수 있는지.</summary>
        public readonly bool HasAuto;

        public SkillInfo(SkillKind kind, string name, bool needsTarget, bool hasAuto)
        {
            Kind = kind; Name = name; NeedsTarget = needsTarget; HasAuto = hasAuto;
        }
    }

    /// <summary>병종마다 어떤 스킬을 어느 칸(Q·W·E·R)에 갖는지.</summary>
    public static class UnitSkills
    {
        public const int SlotCount = 4;
        public static readonly string[] SlotKeys = { "Q", "W", "E", "R" };

        public static readonly SkillInfo Patrol = new(SkillKind.Patrol, "순찰", needsTarget: true, hasAuto: true);

        static readonly SkillInfo[] None = new SkillInfo[SlotCount];
        static readonly SkillInfo[] ScoutSkills = { Patrol, default, default, default };

        /// <summary>이 병종의 네 칸 (빈 칸은 Kind == None).</summary>
        public static SkillInfo[] For(in UnitStats stats) => stats.IsScout ? ScoutSkills : None;

        public static bool Has(in UnitStats stats, SkillKind kind) => kind != SkillKind.None && For(stats).Any(s => s.Kind == kind);

        /// <summary>
        /// 여러 유닛을 골랐을 때의 네 칸: 칸마다 고른 유닛 중 하나라도 가진 스킬을 보여 준다 (먼저 나온 병종 우선).
        /// </summary>
        public static SkillInfo[] ForGroup(IEnumerable<UnitStats> stats)
        {
            var slots = new SkillInfo[SlotCount];
            foreach (var s in stats)
            {
                var own = For(s);
                for (int i = 0; i < SlotCount; i++)
                    if (slots[i].Kind == SkillKind.None && own[i].Kind != SkillKind.None) slots[i] = own[i];
            }
            return slots;
        }
    }

    public sealed partial class Battlefield
    {
        /// <summary>
        /// 스킬을 쓴다. 이 스킬을 가진 유닛만 따르고, 돌려주는 값은 따른 유닛 수.
        /// 순찰: 지금 자리와 target 사이를 오가며, 손으로 쓰면 자동 정찰은 꺼진다.
        /// </summary>
        public int UseSkill(IEnumerable<Entity> units, SkillKind kind, float2 target)
        {
            var users = units.Where(u => IsAlive(u) && UnitSkills.Has(EntityManager.GetComponentData<UnitCore>(u).Stats, kind)).ToList();
            if (users.Count == 0) return 0;
            switch (kind)
            {
                case SkillKind.Patrol:
                    foreach (var u in users) SetAutoExplore(u, false);
                    IssuePatrol(users, target);
                    break;
            }
            return users.Count;
        }

        /// <summary>스킬 자동 사용을 켜고 끈다 (그 스킬을 가진 유닛만). 순찰의 자동 사용은 자동 정찰.</summary>
        public void SetSkillAuto(IEnumerable<Entity> units, SkillKind kind, bool on)
        {
            foreach (var u in units)
            {
                if (!IsAlive(u) || !UnitSkills.Has(EntityManager.GetComponentData<UnitCore>(u).Stats, kind)) continue;
                if (kind == SkillKind.Patrol) SetAutoExplore(u, on);
            }
        }

        /// <summary>이 스킬을 가진 유닛 중 하나라도 자동 사용이 켜져 있는지 (버튼의 켜짐 표시).</summary>
        public bool IsSkillAuto(IEnumerable<Entity> units, SkillKind kind)
        {
            foreach (var u in units)
            {
                if (!IsAlive(u) || !UnitSkills.Has(EntityManager.GetComponentData<UnitCore>(u).Stats, kind)) continue;
                if (kind == SkillKind.Patrol && StrategyOf(u).AutoExplore) return true;
            }
            return false;
        }
    }
}
