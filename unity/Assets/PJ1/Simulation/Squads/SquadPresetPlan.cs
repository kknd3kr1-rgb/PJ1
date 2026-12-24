using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PJ1.Simulation
{
    /// <summary>
    /// 부대 번호(F1~F9)마다 하나씩 정해 둔 프리셋 (사용자 요청 2026-12-14, 게임 시작 전 지정). null 칸 = 프리셋 없음(아무 병종이나 받음).
    /// 편집 규칙과 글(JSON) 변환만 맡고, 파일은 화면 쪽이 다룬다.
    /// </summary>
    public static class SquadPresetPlan
    {
        /// <summary>프리셋에 넣을 수 있는 병종: 병영·기마병영에서 만들고 부대에 드는 것 (정찰 병종·일꾼 제외).</summary>
        public static readonly IReadOnlyList<UnitType> Types =
            UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id && !t.Stats.IsScout && BuildingCatalog.All.Any(b => b.CanTrain(t))).ToArray();

        public static SquadPreset[] Empty() => new SquadPreset[SquadRoster.DefaultSquadCount];

        /// <summary>병종 수를 delta 만큼 바꾼 새 프리셋. 0기 아래·부대 최대 인원 위로는 가지 않고, 모두 0기가 되면 null.</summary>
        public static SquadPreset Change(SquadPreset preset, string unitKey, int delta)
        {
            int now = preset?.CountFor(unitKey) ?? 0;
            int others = (preset?.Total ?? 0) - now;
            int count = Math.Max(0, Math.Min(SquadRoster.MaxSquadSize - others, now + delta));
            var slots = new List<SquadSlot>();
            foreach (var type in Types)   // 늘 병종 순서로 놓아 이름이 고른 순서와 상관없이 같다
            {
                int n = type.Key == unitKey ? count : preset?.CountFor(type.Key) ?? 0;
                if (n > 0) slots.Add(new SquadSlot(type.Key, n));
            }
            return slots.Count == 0 ? null : SquadPreset.Of(slots.ToArray());
        }

        /// <summary>새 판의 부대에 프리셋을 건다 (null 칸은 그대로 둔다).</summary>
        public static void Apply(SquadRoster roster, IReadOnlyList<SquadPreset> plan)
        {
            if (plan == null) return;
            for (int i = 0; i < Math.Min(plan.Count, roster.Squads.Count); i++)
                if (plan[i] != null) roster.SetPreset(i, plan[i]);
        }

        [Serializable]
        class Stored
        {
            public int Squad;
            public string Name;
            public List<SquadSlot> Slots;
        }

        [Serializable]
        class StoredPlan
        {
            public List<Stored> Squads = new List<Stored>();
        }

        public static string ToJson(IReadOnlyList<SquadPreset> plan)
        {
            var stored = new StoredPlan();
            for (int i = 0; i < plan.Count; i++)
                if (plan[i] != null) stored.Squads.Add(new Stored { Squad = i, Name = plan[i].Name, Slots = plan[i].Slots.ToList() });
            return JsonUtility.ToJson(stored, true);
        }

        /// <summary>JSON 에서 읽는다. 잘못된 칸은 건너뛴다.</summary>
        public static SquadPreset[] FromJson(string json)
        {
            var plan = Empty();
            var stored = string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<StoredPlan>(json);
            foreach (var s in stored?.Squads ?? new List<Stored>())
            {
                if (s.Squad < 0 || s.Squad >= plan.Length) continue;
                var preset = new SquadPreset(s.Name, s.Slots ?? new List<SquadSlot>());
                if (preset.Validate() == null) plan[s.Squad] = preset;
            }
            return plan;
        }
    }
}
