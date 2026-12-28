using System.Collections.Generic;
using System.Linq;
using Unity.Entities;

namespace PJ1.Simulation
{
    /// <summary>노는 생산 건물의 까닭.</summary>
    public enum IdleProduction
    {
        /// <summary>훈련 대기열이 비었다.</summary>
        Empty,
        /// <summary>훈련은 하는데 편입 부대에 이 건물 병종이 들어갈 자리가 없다 (새 병력이 다른 부대로 간다).</summary>
        SquadFull,
    }

    /// <summary>
    /// 노는 생산 건물 알림 (2026-12-27 기획 결정 "노는 생산 건물 알림", 흔한 RTS 편의 기능): 화면이 읽기만 하는 질의.
    /// 규칙·수치는 바꾸지 않는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>알림 대상인 생산 건물: 병영·기마병영 (사령부의 일꾼·정찰 연구는 빼고).</summary>
        public static bool IsProducer(BuildingKind kind) => kind == BuildingKind.Barracks || kind == BuildingKind.Stable;

        /// <summary>
        /// 팀의 노는 생산 건물: 완성된 병영·기마병영 가운데 대기열이 빈 것, 또는 편입 부대가 다 찬 것. 엔티티 번호 순 (차례로 돌 때 늘 같은 차례).
        /// </summary>
        public List<(Entity Building, IdleProduction Reason)> IdleProducers(byte team)
        {
            var list = new List<(Entity, IdleProduction)>();
            SquadRoster roster = null;
            foreach (var b in BuildingsOf(team).OrderBy(e => e.Index).ThenBy(e => e.Version))
            {
                var info = BuildingOf(b);
                if (!IsProducer(info.Kind) || !info.Complete) continue;
                if (QueueLength(b) == 0) list.Add((b, IdleProduction.Empty));
                else if (RallySquadOf(b) is int squad && !(roster ??= SquadsOf(team)).HasRoomFor(squad, info.Kind)) list.Add((b, IdleProduction.SquadFull));
            }
            return list;
        }
    }

    public sealed partial class SquadRoster
    {
        /// <summary>이 부대에 kind 건물이 만드는 전투 병종이 하나라도 더 들어갈 자리가 있는지 (편입 규칙 <see cref="EnlistNew"/> 와 같은 셈).</summary>
        public bool HasRoomFor(int index, BuildingKind kind)
        {
            if (index < 0 || index >= _squads.Length) return true;
            var squad = _squads[index];
            if (squad.Preset == null) return squad.Count < MaxSquadSize;
            var type = BuildingCatalog.Of(kind);
            foreach (var u in UnitCatalog.All)
                if (!u.Stats.IsScout && type.CanTrain(u) && HasRoom(squad, u.Key)) return true;
            return false;
        }
    }
}
