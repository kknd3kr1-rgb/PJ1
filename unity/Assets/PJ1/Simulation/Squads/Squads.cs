using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using UnityEngine;

namespace PJ1.Simulation
{
    /// <summary>프리셋의 한 칸: 병종(<see cref="UnitType.Key"/>)과 수.</summary>
    [Serializable]
    public struct SquadSlot : IEquatable<SquadSlot>
    {
        public string UnitKey;
        public int Count;

        public SquadSlot(string unitKey, int count)
        {
            UnitKey = unitKey;
            Count = count;
        }

        public bool Equals(SquadSlot other) => UnitKey == other.UnitKey && Count == other.Count;
        public override bool Equals(object obj) => obj is SquadSlot s && Equals(s);
        public override int GetHashCode() => (UnitKey?.GetHashCode() ?? 0) * 31 + Count;
    }

    /// <summary>
    /// 부대 프리셋: 부대에 받을 병종 조합 (예: 검병 100 + 궁병 100). 합계는 <see cref="SquadRoster.MaxSquadSize"/> 이하.
    /// (core SquadPreset 과 같은 규칙)
    /// </summary>
    public sealed class SquadPreset
    {
        public SquadPreset(string name, IReadOnlyList<SquadSlot> slots)
        {
            Name = name;
            Slots = slots ?? Array.Empty<SquadSlot>();
        }

        public string Name { get; }
        public IReadOnlyList<SquadSlot> Slots { get; }

        public int Total => Slots.Sum(s => s.Count);

        /// <summary>이 병종을 몇 기까지 받는지.</summary>
        public int CountFor(string unitKey)
        {
            int n = 0;
            foreach (var s in Slots) if (s.UnitKey == unitKey) n += s.Count;
            return n;
        }

        /// <summary>문제가 없으면 null, 있으면 이유.</summary>
        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(Name)) return Lang.T("이름이 비어 있음");
            if (Slots.Any(s => s.Count < 0)) return Lang.T("수가 음수인 칸이 있음");
            if (Slots.Any(s => UnitCatalog.All.All(u => u.Key != s.UnitKey))) return Lang.T("모르는 병종이 있음");
            if (Total <= 0) return Lang.T("병력이 0기");
            if (Total > SquadRoster.MaxSquadSize) return Lang.F($"합계 {Total}기가 최대 {SquadRoster.MaxSquadSize}기를 넘음");
            return null;
        }

        /// <summary>칸 구성으로 이름을 만든다 (예: "검병100+궁병100").</summary>
        public static string NameFor(IEnumerable<SquadSlot> slots)
            => string.Join("+", slots.Where(s => s.Count > 0)
                .Select(s => $"{UnitCatalog.All.FirstOrDefault(u => u.Key == s.UnitKey)?.Name ?? s.UnitKey}{(Lang.IsEnglish ? " " : "")}{s.Count}"));

        /// <summary>칸 구성으로 이름까지 붙여 만든다.</summary>
        public static SquadPreset Of(params SquadSlot[] slots) => new SquadPreset(NameFor(slots), slots);
    }

    /// <summary>부대 운용 규칙 수치 (사용자 결정 2026-12-16 부대 단위 운용, 수치는 임시값).</summary>
    public static class SquadRules
    {
        /// <summary>우리 성을 쏘는 투석기를 잡으러 성에서 나가는 유닛인지 (전투 병력만: 일꾼·보급 수레·정찰대·공성 병기는 남는다).</summary>
        public static bool CanSally(in UnitCore core)
            => core.TypeId != WorkerTypeId && core.TypeId != SupplyCartRules.TypeId && !core.Stats.IsScout && core.Stats.Siege == SiegeKind.None;

        /// <summary>일꾼의 병종 번호 (<see cref="UnitCatalog.Worker"/>. Burst 안에서는 병종 목록을 읽을 수 없어 상수로 둔다, 시험이 같은지 본다).</summary>
        public const int WorkerTypeId = 13;

        /// <summary>사령부 근처로 보는 거리 (<see cref="Battlefield.NearHome"/>, AI 판단용). 편입은 부대 위치를 따지지 않는다 (사용자 결정 2026-12-26).</summary>
        public const float HomeRadius = 40f;

        /// <summary>
        /// 합류 (사용자 결정 2026-12-26, 임시값): 편입된 병력은 부대 중심에서 이 거리 안에 닿으면 부대 명령을 따른다.
        /// 목적지는 부대가 이 거리나 남은 거리의 <see cref="JoinRefreshShare"/> 보다 멀리 옮겨 갔을 때만 다시 잡고,
        /// 흐름장은 0.5초에 <see cref="JoinFlowsPerUpdate"/> 개까지만 만든다 (한 틱에 몰리지 않게).
        /// </summary>
        public const float JoinRadius = 12f, JoinRefreshShare = 0.25f;
        public const int JoinFlowsPerUpdate = 2;

        /// <summary>
        /// 후퇴 (사용자 결정 2026-12-23, docs/game-design.md 13-16 A, 임시값): 반격 없이 가장 가까운 보급원으로 이동 속도 ×<see cref="RetreatSpeed"/>,
        /// 시작한 뒤 <see cref="RetreatLockSeconds"/> 초 동안 새 명령을 받지 않고, 부대마다 쿨타임 <see cref="RetreatCooldownSeconds"/> 초.
        /// 보급원(건물) 중심에서 <see cref="RetreatStandOff"/> m 앞(부대 쪽)에 선다.
        /// </summary>
        public const float RetreatSpeed = 1.2f, RetreatLockSeconds = 5f, RetreatCooldownSeconds = 30f, RetreatStandOff = 12f;

        /// <summary>AI 는 부대 인원이 가장 많던 때의 이 비율 아래로 줄면 후퇴한다 (쉬움 난이도는 하지 않음).</summary>
        public const float AiRetreatFraction = 0.3f;

        /// <summary>AI: 처음부터 이보다 작은 부대는 후퇴하지 않고, 후퇴한 부대는 이만큼(초) 쉬었다가 다시 싸운다.</summary>
        public const int AiRetreatMinPeak = 10;
        public const float AiRetreatRestSeconds = 60f;

        /// <summary>정확히 30% 는 후퇴하지 않는다 (0.3 의 소수 오차로 6/20 이 걸리지 않게 조금 뺀다).</summary>
        public static bool AiShouldRetreat(int count, int peak) => count > 0 && peak >= AiRetreatMinPeak && count < peak * AiRetreatFraction - 1e-3f;

        /// <summary>초를 틱 수로 (올림).</summary>
        public static int Ticks(float seconds) => (int)Unity.Mathematics.math.ceil(seconds / SimTime.TickSeconds - 1e-4f);

        /// <summary>부대원 한 명이 지니는 식량 (보급 밖 소비 5분치).</summary>
        public const float FoodPerMember = EconomyRules.SupplyFoodPerSecond * 300f;

        /// <summary>산성 목책 밖으로 이 거리까지 주둔하면 산성 창고에서 부대 식량을 채운다.</summary>
        public const float FortressReach = 10f;

        /// <summary>산성 창고는 팀 식량에서 초당 이만큼 옮겨 채운다. 목책 밖 <see cref="SiegeReach"/> 안에 적이 있으면 (포위) 끊긴다.</summary>
        public const float FortressRefillPerSecond = 2f;
        public const float SiegeReach = 20f;

        /// <summary>
        /// 교전 중 부대 앞 돌리기 (사용자 지시 2026-12-22): 부대원들이 싸우는 적 쪽으로 부대 앞을 초당 이만큼(도)까지 돌린다.
        /// 천천히 돌아서므로 뒤·옆을 친 쪽은 몇 초 동안 후방·옆 공격 효과를 본다 (정 뒤에서 치면 약 7초 동안 후방).
        /// </summary>
        public const float FrontTurnDegreesPerSecond = 20f;

        /// <summary>
        /// 부대 숙련 (사용자 결정 2026-12-22, docs/game-design.md 13-6 A): 부대 처치 수가 부대 인원 × 이 값 이상이면 1·2·3 단계.
        /// 단계는 내려가지 않는다 (부대원이 늘면 다음 단계 요구치만 늘어남).
        /// </summary>
        public static readonly float[] VeterancyKillsPerMember = { 0.5f, 1.5f, 3f };
        public const int MaxVeterancy = 3;

        /// <summary>처치 수·인원으로 정한 숙련 단계 (지금 단계보다 내려가지 않음).</summary>
        public static int VeterancyLevel(int kills, int members, int current)
        {
            int level = current;
            if (members <= 0) return level;
            for (int i = level; i < MaxVeterancy; i++)
                if (kills >= members * VeterancyKillsPerMember[i]) level = i + 1;
                else break;
            return level;
        }

        /// <summary>다음 단계까지 필요한 처치 수 (최고 단계면 0).</summary>
        public static int NextVeterancyKills(int level, int members)
            => level >= MaxVeterancy ? 0 : (int)Math.Ceiling(Math.Max(1, members) * VeterancyKillsPerMember[level]);

        /// <summary>
        /// 함께 싸우기 (사용자 결정 2026-12-24): 부대원 하나라도 싸우면, 명령 없이 서 있는 같은 부대원은 시야의 이 배수 안에서 적을 찾는다.
        /// 요충지 주둔 병력, 자기 성 안의 병력(성을 비우지 않게), 숨은 정찰대, 이동 명령 중인 유닛은 그대로.
        /// </summary>
        public const float AlertSightScale = 2f;

        /// <summary>
        /// 멀리서 알아채기 (사용자 결정 2026-12-26, m): 명령 없이 서 있는 부대원은 싸움이 나기 전에도 이 거리 안의 적 병력을 알아채고 나선다.
        /// 근접 병력의 시야(14m)만 보면 대열(26m)의 일부만 먼저 붙어 같은 수의 공격을 막지 못했다. 시야가 더 넓은 유닛은 자기 시야 그대로.
        /// 적 정찰대·건물에는 나서지 않는다. 빼는 병력은 <see cref="AlertSightScale"/> 와 같다.
        /// </summary>
        public const float NoticeRange = 28f;

        /// <summary>
        /// 제자리로 돌아오기 (사용자 결정 2026-12-26, m): 명령 없이 싸우다 원래 자리(<see cref="UnitOrder.Post"/>)에서 이보다 멀어진 유닛은
        /// 싸울 적이 없어지면 돌아온다.
        /// </summary>
        public const float ReturnDistance = 40f;

        /// <summary>1° 보다 작은 차이는 돌리지 않는다.</summary>
        public const float FrontTurnDeadZoneRadians = 0.0175f;

        /// <summary>
        /// 부대 앞 front 를 desired 쪽으로 최대 maxRadians 만큼 돌린 방향 (단위 벡터). desired 가 0 이거나 차이가 아주 작으면 front 그대로.
        /// </summary>
        public static Unity.Mathematics.float2 TurnFront(Unity.Mathematics.float2 front, Unity.Mathematics.float2 desired, float maxRadians)
        {
            if (Unity.Mathematics.math.lengthsq(desired) < 1e-6f) return front;
            desired = Unity.Mathematics.math.normalize(desired);
            float angle = Unity.Mathematics.math.atan2(front.x * desired.y - front.y * desired.x, Unity.Mathematics.math.dot(front, desired));
            if (Unity.Mathematics.math.abs(angle) < FrontTurnDeadZoneRadians) return front;
            if (Unity.Mathematics.math.abs(angle) <= maxRadians) return desired;
            float a = angle > 0f ? maxRadians : -maxRadians;
            Unity.Mathematics.math.sincos(a, out float sn, out float cs);
            return Unity.Mathematics.math.normalize(new Unity.Mathematics.float2(front.x * cs - front.y * sn, front.x * sn + front.y * cs));
        }
    }

    /// <summary>부대 하나 (카드 한 장). 프리셋이 있으면 맞는 병종만, 없으면 아무 병종이나 <see cref="SquadRoster.MaxSquadSize"/> 까지 받는다 (자동 편입).</summary>
    public sealed class Squad
    {
        internal readonly List<Entity> Members = new List<Entity>();
        internal readonly Dictionary<string, int> KeyCounts = new Dictionary<string, int>();   // 병종별 부대원 수

        internal Squad(int index) => Index = index;

        /// <summary>0 부터 (화면의 F1 이 0).</summary>
        public int Index { get; }

        public SquadPreset Preset { get; internal set; }

        public IReadOnlyList<Entity> Units => Members;

        public int Count => Members.Count;

        /// <summary>부대가 지닌 식량 (부대원 수 × <see cref="SquadRules.FoodPerMember"/> 까지). 보급 밖에서 줄고, 사령부·저장소·산성 근처에서 채운다.</summary>
        public float Food { get; internal set; }

        public float FoodCapacity => Count * SquadRules.FoodPerMember;

        /// <summary>부대 식량을 정한다 (판 시작 설정·시험용, 0~최대로 자름).</summary>
        public void SetFood(float food) => Food = Math.Max(0f, Math.Min(FoodCapacity, food));

        /// <summary>지난 보급 판정 때 식량이 떨어져 굶주렸는지.</summary>
        public bool Starving { get; internal set; }

        /// <summary>굶주림이 이어진 시간(초)과 단계 0·1·2 (<see cref="EconomyRules.StarvationStage"/>, 부대 카드·깃발 표시용).</summary>
        public float StarvingSeconds { get; internal set; }
        public byte StarvationStage { get; internal set; }

        /// <summary>부대 앞 방향 (마지막 이동·진형 명령, 후방 공격 판정). 아직 없으면 null — 새 부대원은 사령부 → 맵 가운데 방향을 받는다.</summary>
        public Unity.Mathematics.float2? Front { get; internal set; }

        /// <summary>부대원 배치 진형 (부대만 골라 이동할 때 쓴다, 기본 방진).</summary>
        public FormationKind Formation { get; set; } = FormationKind.Box;

        /// <summary>부대가 죽인 적 수와 숙련 단계 0~3 (부대원이 바뀌어도 부대에 남는다, 13-6 A).</summary>
        public int Kills { get; internal set; }
        public int Veterancy { get; internal set; }

        /// <summary>병종 키별 부대원 수 (부대 카드 표시용).</summary>
        public IReadOnlyDictionary<string, int> CountsByType => KeyCounts;

        /// <summary>이 틱부터 다시 후퇴할 수 있다 (<see cref="SquadRules.RetreatCooldownSeconds"/>).</summary>
        public int RetreatReadyTick { get; internal set; }

        /// <summary>가장 많던 부대원 수 (AI 후퇴 판단용, 후퇴를 마치고 다시 채우면 지금 인원으로 다시 잡는다).</summary>
        public int PeakCount { get; internal set; }

        /// <summary>지난 보급 판정 때 부대원 절반 넘게 보급 범위(산성 창고 포함) 밖이었는지. 자동 보급 수레가 본다 (13-18).</summary>
        public bool BeyondSupply { get; internal set; }

        /// <summary>플레이어가 정한 보급 경로의 경유지 (비면 자동, <see cref="Battlefield.SetSupplyWaypoints"/>).</summary>
        public List<Unity.Mathematics.float2> SupplyWaypoints { get; } = new List<Unity.Mathematics.float2>();

        /// <summary>지금 나가 있는 수레 수와, 새 수레가 생길 수 있는 틱 (잃은 뒤 기다림).</summary>
        internal int CartsOut, CartReadyTick;
    }

    /// <summary>
    /// 한 팀의 부대 목록 (core SquadRoster 와 같은 규칙). 부대마다 프리셋이 있고, 생산되거나 주어진 유닛은 앞 부대부터 프리셋 빈자리에 편입된다.
    /// 어느 부대에도 들지 못한 유닛은 "미지정". 부대원이 죽어 자리가 나면 미지정 유닛으로 다시 채운다.
    /// </summary>
    public sealed partial class SquadRoster
    {
        /// <summary>부대 하나의 최대 인원.</summary>
        public const int MaxSquadSize = 200;

        /// <summary>기본 부대 수 (F1~F9).</summary>
        public const int DefaultSquadCount = 9;

        readonly Battlefield _field;
        readonly Squad[] _squads;
        readonly Dictionary<Entity, int> _squadOf = new Dictionary<Entity, int>();
        readonly Dictionary<Entity, string> _keyOf = new Dictionary<Entity, string>();   // 죽어 사라진 뒤에도 수를 고칠 수 있게

        public SquadRoster(Battlefield field, byte team, int squadCount = DefaultSquadCount)
        {
            _field = field;
            Team = team;
            _squads = Enumerable.Range(0, squadCount).Select(i => new Squad(i)).ToArray();
        }

        public byte Team { get; }

        public IReadOnlyList<Squad> Squads => _squads;

        /// <summary>여러 부대를 함께 움직일 때 부대 덩어리를 놓는 진형 (기본 횡진).</summary>
        public FormationKind ArmyFormation { get; set; } = FormationKind.Line;

        /// <summary>유닛이 든 부대 번호. 미지정이면 null.</summary>
        public int? SquadOf(Entity unit) => _squadOf.TryGetValue(unit, out int s) ? s : (int?)null;

        /// <summary>미지정 유닛 (살아 있는 팀 유닛 중 어느 부대에도 없는 것, 생성 순서). 정찰 병종은 정찰대에 들므로 뺀다.</summary>
        public IEnumerable<Entity> Unassigned => _field.UnitsOf(Team).Where(u => !_squadOf.ContainsKey(u) && !_field.IsScoutUnit(u) && !_field.IsSupplyCart(u) && !_field.IsSiege(u));

        public int UnassignedCount => Unassigned.Count();

        string KeyOf(Entity unit) => _field.TypeOf(unit)?.Key ?? "";

        /// <summary>유닛을 앞 부대부터 프리셋 빈자리에 넣는다. 자리가 없으면 미지정으로 둔다. 이미 부대에 있으면 그대로. 넣었으면 true.</summary>
        public bool Enlist(Entity unit)
        {
            if (_squadOf.ContainsKey(unit)) return true;
            if (!_field.IsAlive(unit) || _field.EntityManager.GetComponentData<Team>(unit).Value != Team || _field.IsScoutUnit(unit)) return false;
            string key = KeyOf(unit);
            foreach (var squad in _squads)
                if (HasRoom(squad, key))
                {
                    Add(squad, unit, key);
                    _field.StartJoining(unit, squad);
                    return true;
                }
            return false;
        }

        /// <summary>
        /// 부대의 프리셋을 바꾼다 (null = 해제). 새 프리셋에 자리가 없는 부대원은 다른 부대 빈자리나 미지정으로 옮기고,
        /// 생긴 빈자리는 미지정 유닛으로 채운다.
        /// </summary>
        public void SetPreset(int index, SquadPreset preset)
        {
            string error = preset?.Validate();
            if (error != null) throw new ArgumentException($"프리셋 '{preset.Name}': {error}", nameof(preset));
            var squad = _squads[index];
            squad.Preset = preset;

            // 병종별로 앞에서부터 새 자리 수만큼만 남긴다
            var kept = new Dictionary<string, int>();
            var released = new List<Entity>();
            foreach (var unit in squad.Members)
            {
                bool alive = _field.IsAlive(unit);
                string key = alive ? KeyOf(unit) : "";
                kept.TryGetValue(key, out int n);
                if (alive && preset != null && n < preset.CountFor(key)) kept[key] = n + 1;
                else released.Add(unit);
            }
            foreach (var unit in released) Remove(squad, unit);

            foreach (var unit in released) Enlist(unit);
            EnlistAllUnassigned();
        }

        /// <summary>죽은 부대원을 빼고, 자리가 났으면 미지정 유닛으로 채운다. 주기적으로 부른다.</summary>
        public void Prune()
        {
            bool freed = false;
            foreach (var squad in _squads)
            {
                var dead = squad.Members.Where(u => !_field.IsAlive(u)).ToList();
                if (dead.Count == 0) continue;
                foreach (var unit in dead) Remove(squad, unit);
                freed = true;
            }
            if (freed) EnlistAllUnassigned();
        }

        /// <summary>죽은 부대원만 뺀다 (미지정 채우기 없이, 자동 편입은 <see cref="Battlefield"/> 가 한다).</summary>
        internal void RemoveDead(Squad squad)
        {
            for (int i = squad.Members.Count - 1; i >= 0; i--)
                if (!_field.IsAlive(squad.Members[i])) Remove(squad, squad.Members[i]);
        }

        /// <summary>미지정 유닛을 모두 빈자리에 넣어 본다.</summary>
        public void EnlistAllUnassigned()
        {
            if (!_squads.Any(s => s.Preset != null && s.Count < s.Preset.Total)) return;   // 빈자리가 없으면 훑지 않는다
            foreach (var unit in Unassigned.ToList()) Enlist(unit);
        }

        /// <summary>
        /// 새 병력 자동 편입 (부대 단위 운용): eligible 인 부대 중 preferred(병영이 지정한 부대) → 프리셋 빈자리가 있는 앞 부대 →
        /// 프리셋 없는 부대(빈 부대 포함, 아무 병종이나 최대 인원까지) 순으로 넣는다. 넣은 부대, 없으면 null.
        /// </summary>
        public Squad EnlistNew(Entity unit, Func<Squad, bool> eligible, int? preferred = null)
        {
            if (_squadOf.TryGetValue(unit, out int already)) return _squads[already];
            if (!_field.IsAlive(unit) || _field.EntityManager.GetComponentData<Team>(unit).Value != Team || _field.IsScoutUnit(unit)) return null;
            string key = KeyOf(unit);
            bool Free(Squad s) => s.Preset == null && s.Count < MaxSquadSize;
            Squad pick = null;
            if (preferred is int p && p >= 0 && p < _squads.Length && (HasRoom(_squads[p], key) || Free(_squads[p])) && eligible(_squads[p])) pick = _squads[p];
            // 자리 검사(싸다)를 먼저 — eligible 은 부대 중심·사령부 거리를 계산해 비싸다
            pick ??= _squads.FirstOrDefault(s => HasRoom(s, key) && eligible(s));
            pick ??= _squads.FirstOrDefault(s => Free(s) && eligible(s));
            if (pick == null) return null;
            Add(pick, unit, key);
            return pick;
        }

        bool HasRoom(Squad squad, string unitKey)
        {
            if (squad.Preset == null || squad.Count >= MaxSquadSize) return false;
            squad.KeyCounts.TryGetValue(unitKey, out int n);
            return n < squad.Preset.CountFor(unitKey);
        }

        void Add(Squad squad, Entity unit, string unitKey)
        {
            squad.Members.Add(unit);
            squad.KeyCounts.TryGetValue(unitKey, out int n);
            squad.KeyCounts[unitKey] = n + 1;
            _squadOf[unit] = squad.Index;
            _keyOf[unit] = unitKey;
            squad.Food = Math.Min(squad.FoodCapacity, squad.Food + SquadRules.FoodPerMember);   // 새 부대원은 제 몫을 지니고 온다
            squad.Front ??= _field.DefaultSquadFront(Team);   // 부대에도 적어 두어야 명령받은 적 없는 부대도 교전 중 앞을 돌린다 (UpdateSquadFronts)
            _field.SetFrontOfMember(unit, squad.Front, squad.Formation, (byte)squad.Veterancy);   // 후방 공격 판정: 부대 앞 방향을 물려받는다
        }

        void Remove(Squad squad, Entity unit)
        {
            squad.Members.Remove(unit);
            if (_keyOf.TryGetValue(unit, out var key))
            {
                _keyOf.Remove(unit);
                squad.KeyCounts[key]--;
            }
            _squadOf.Remove(unit);
            squad.Food = Math.Min(squad.Food, squad.FoodCapacity);
            _field.SetFrontOfMember(unit, null);   // 부대를 떠나면 후방 판정 없음
            _field.SetJoining(unit, false);
        }
    }

    /// <summary>
    /// 저장해 두는 프리셋 목록. 글(JSON)로 저장·불러오기 하며, 파일 읽기·쓰기는 화면 쪽이 맡는다.
    /// JSON 은 {"Presets":[{"Name":…,"Slots":[{"UnitKey":…,"Count":…}]}]} 이고, core 가 쓰던 맨 배열 형식도 읽는다.
    /// </summary>
    public sealed class SquadPresetLibrary
    {
        readonly List<SquadPreset> _presets = new List<SquadPreset>();

        public IReadOnlyList<SquadPreset> Presets => _presets;

        /// <summary>처음 실행할 때 쓰는 기본 프리셋.</summary>
        public static SquadPresetLibrary CreateDefault()
        {
            var lib = new SquadPresetLibrary();
            lib.Save(SquadPreset.Of(new SquadSlot("swordsman", 100), new SquadSlot("archer", 100)));
            lib.Save(SquadPreset.Of(new SquadSlot("spearman", 200)));
            lib.Save(SquadPreset.Of(new SquadSlot("spearman", 100), new SquadSlot("longbow", 100)));
            lib.Save(SquadPreset.Of(new SquadSlot("sword_cav", 100), new SquadSlot("lancer", 100)));
            return lib;
        }

        /// <summary>프리셋을 더한다. 같은 이름이 있으면 바꾼다.</summary>
        public void Save(SquadPreset preset)
        {
            string error = preset.Validate();
            if (error != null) throw new ArgumentException($"프리셋 '{preset.Name}': {error}", nameof(preset));
            int i = _presets.FindIndex(p => p.Name == preset.Name);
            if (i >= 0) _presets[i] = preset;
            else _presets.Add(preset);
        }

        public bool Remove(string name) => _presets.RemoveAll(p => p.Name == name) > 0;

        [Serializable]
        class Stored
        {
            public string Name;
            public List<SquadSlot> Slots;
        }

        [Serializable]
        class StoredList
        {
            public List<Stored> Presets = new List<Stored>();
        }

        public string ToJson()
        {
            var list = new StoredList();
            foreach (var p in _presets) list.Presets.Add(new Stored { Name = p.Name, Slots = p.Slots.ToList() });
            return JsonUtility.ToJson(list, true);
        }

        /// <summary>JSON 에서 읽는다. 잘못된 프리셋은 건너뛴다.</summary>
        public static SquadPresetLibrary FromJson(string json)
        {
            var lib = new SquadPresetLibrary();
            json = json?.Trim() ?? "";
            if (json.StartsWith("[")) json = "{\"Presets\":" + json + "}";   // core 형식 (맨 배열)
            var list = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<StoredList>(json);
            foreach (var s in list?.Presets ?? new List<Stored>())
            {
                var preset = new SquadPreset(s.Name, s.Slots ?? new List<SquadSlot>());
                if (preset.Validate() == null) lib.Save(preset);
            }
            return lib;
        }
    }
}
