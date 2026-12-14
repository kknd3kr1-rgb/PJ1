using System.Text.Json;

namespace PJ1.Core;

/// <summary>프리셋의 한 칸: 병종(<see cref="UnitStats.Key"/>)과 수.</summary>
public readonly record struct SquadSlot(string UnitKey, int Count);

/// <summary>
/// 부대 프리셋: 부대에 받을 병종 조합 (예: 검병 100 + 궁병 100). 합계는 <see cref="SquadRoster.MaxSquadSize"/> 이하.
/// </summary>
public sealed record SquadPreset(string Name, IReadOnlyList<SquadSlot> Slots)
{
    public int Total => Slots.Sum(s => s.Count);

    /// <summary>이 병종을 몇 기까지 받는지.</summary>
    public int CountFor(string unitKey)
    {
        int n = 0;
        foreach (var s in Slots) if (s.UnitKey == unitKey) n += s.Count;
        return n;
    }

    /// <summary>문제가 없으면 null, 있으면 이유.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "이름이 비어 있음";
        if (Slots.Any(s => s.Count < 0)) return "수가 음수인 칸이 있음";
        if (Slots.Any(s => UnitCatalog.All.All(u => u.Key != s.UnitKey))) return "모르는 병종이 있음";
        if (Total <= 0) return "병력이 0기";
        if (Total > SquadRoster.MaxSquadSize) return $"합계 {Total}기가 최대 {SquadRoster.MaxSquadSize}기를 넘음";
        return null;
    }

    /// <summary>칸 구성으로 이름을 만든다 (예: "검병100+궁병100").</summary>
    public static string NameFor(IEnumerable<SquadSlot> slots)
        => string.Join("+", slots.Where(s => s.Count > 0)
            .Select(s => $"{UnitCatalog.All.FirstOrDefault(u => u.Key == s.UnitKey)?.Name ?? s.UnitKey}{s.Count}"));

    /// <summary>칸 구성으로 이름까지 붙여 만든다.</summary>
    public static SquadPreset Of(params SquadSlot[] slots) => new(NameFor(slots), slots);
}

/// <summary>부대 하나 (카드 한 장). 프리셋에 맞는 병종만 받는다.</summary>
public sealed class Squad
{
    internal readonly List<int> Members = new();
    internal readonly Dictionary<string, int> KeyCounts = new();   // 병종별 부대원 수 (빈자리 확인을 부대원 수와 무관하게)

    internal Squad(int index) => Index = index;

    /// <summary>0 부터 (화면의 F1 이 0).</summary>
    public int Index { get; }

    public SquadPreset? Preset { get; internal set; }

    public IReadOnlyList<int> UnitIds => Members;

    public int Count => Members.Count;
}

/// <summary>
/// 한 팀의 부대 목록. 부대마다 프리셋이 있고, 생산되거나 주어진 유닛은 앞 부대부터 프리셋 빈자리에 편입된다.
/// 어느 부대에도 들지 못한 유닛은 "미지정". 부대원이 죽어 자리가 나면 미지정 유닛으로 다시 채운다.
/// 비용은 팀 유닛 수에 비례 (부대 하나는 최대 200기라 부대 안 검사는 작다).
/// </summary>
public sealed class SquadRoster
{
    /// <summary>부대 하나의 최대 인원.</summary>
    public const int MaxSquadSize = 200;

    /// <summary>기본 부대 수 (F1~F9).</summary>
    public const int DefaultSquadCount = 9;

    private readonly GameWorld _world;
    private readonly Squad[] _squads;
    private readonly Dictionary<int, int> _squadOf = new();   // 유닛 번호 → 부대 번호
    private readonly Dictionary<int, string> _keyOf = new();  // 부대원 번호 → 병종 (죽어 월드에서 빠진 뒤에도 수를 고칠 수 있게)

    public SquadRoster(GameWorld world, int team, int squadCount = DefaultSquadCount)
    {
        _world = world;
        Team = team;
        _squads = Enumerable.Range(0, squadCount).Select(i => new Squad(i)).ToArray();
    }

    public int Team { get; }

    public IReadOnlyList<Squad> Squads => _squads;

    /// <summary>유닛이 든 부대 번호. 미지정이면 null.</summary>
    public int? SquadOf(int unitId) => _squadOf.TryGetValue(unitId, out int s) ? s : null;

    /// <summary>미지정 유닛 (살아 있는 팀 유닛 중 어느 부대에도 없는 것, 생성 순서).</summary>
    public IEnumerable<int> Unassigned
        => _world.Units.Where(u => u.Team == Team && !u.IsDead && !_squadOf.ContainsKey(u.Id)).Select(u => u.Id);

    public int UnassignedCount => Unassigned.Count();

    /// <summary>
    /// 유닛을 앞 부대부터 프리셋 빈자리에 넣는다. 자리가 없으면 미지정으로 둔다.
    /// 이미 부대에 있으면 그대로. 넣었으면 true.
    /// </summary>
    public bool Enlist(int unitId)
    {
        if (_squadOf.ContainsKey(unitId)) return true;
        var unit = _world.Find(unitId);
        if (unit is null || unit.IsDead || unit.Team != Team) return false;
        foreach (var squad in _squads)
            if (HasRoom(squad, unit.Stats.Key))
            {
                Add(squad, unitId, unit.Stats.Key);
                return true;
            }
        return false;
    }

    /// <summary>
    /// 부대의 프리셋을 바꾼다 (null = 해제). 새 프리셋에 자리가 없는 부대원은 다른 부대 빈자리나 미지정으로 옮기고,
    /// 생긴 빈자리는 미지정 유닛으로 채운다.
    /// </summary>
    public void SetPreset(int index, SquadPreset? preset)
    {
        if (preset?.Validate() is { } error) throw new ArgumentException($"프리셋 '{preset.Name}': {error}", nameof(preset));
        var squad = _squads[index];
        squad.Preset = preset;

        // 병종별로 앞에서부터 새 자리 수만큼만 남긴다
        var kept = new Dictionary<string, int>();
        var released = new List<int>();
        foreach (int id in squad.Members)
        {
            var unit = _world.Find(id);
            string key = unit?.Stats.Key ?? "";
            int n = kept.GetValueOrDefault(key);
            if (unit is not null && !unit.IsDead && preset is not null && n < preset.CountFor(key)) kept[key] = n + 1;
            else released.Add(id);
        }
        foreach (int id in released) Remove(squad, id);

        foreach (int id in released) Enlist(id);
        EnlistAllUnassigned();
    }

    /// <summary>죽은 부대원을 빼고, 자리가 났으면 미지정 유닛으로 채운다. 주기적으로 부른다.</summary>
    public void Prune()
    {
        bool freed = false;
        foreach (var squad in _squads)
        {
            List<int>? dead = null;
            foreach (int id in squad.Members)
                if (_world.Find(id) is not { IsDead: false }) (dead ??= new()).Add(id);
            if (dead is null) continue;
            foreach (int id in dead) Remove(squad, id);
            freed = true;
        }
        if (freed) EnlistAllUnassigned();
    }

    /// <summary>미지정 유닛을 모두 빈자리에 넣어 본다.</summary>
    public void EnlistAllUnassigned()
    {
        if (!_squads.Any(s => s.Preset is not null && s.Count < s.Preset.Total)) return;   // 빈자리가 없으면 훑지 않는다
        foreach (int id in Unassigned.ToList()) Enlist(id);
    }

    private bool HasRoom(Squad squad, string unitKey)
        => squad.Preset is not null && squad.Count < MaxSquadSize
           && squad.KeyCounts.GetValueOrDefault(unitKey) < squad.Preset.CountFor(unitKey);

    private void Add(Squad squad, int unitId, string unitKey)
    {
        squad.Members.Add(unitId);
        squad.KeyCounts[unitKey] = squad.KeyCounts.GetValueOrDefault(unitKey) + 1;
        _squadOf[unitId] = squad.Index;
        _keyOf[unitId] = unitKey;
    }

    private void Remove(Squad squad, int unitId)
    {
        squad.Members.Remove(unitId);
        if (_keyOf.Remove(unitId, out var key)) squad.KeyCounts[key]--;
        _squadOf.Remove(unitId);
    }
}

/// <summary>저장해 두는 프리셋 목록. 글(JSON)로 저장·불러오기 하며, 파일 읽기·쓰기는 엔진 쪽이 맡는다.</summary>
public sealed class SquadPresetLibrary
{
    private readonly List<SquadPreset> _presets = new();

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
        if (preset.Validate() is { } error) throw new ArgumentException($"프리셋 '{preset.Name}': {error}", nameof(preset));
        int i = _presets.FindIndex(p => p.Name == preset.Name);
        if (i >= 0) _presets[i] = preset;
        else _presets.Add(preset);
    }

    public bool Remove(string name) => _presets.RemoveAll(p => p.Name == name) > 0;

    private sealed record Stored(string Name, List<SquadSlot> Slots);

    public string ToJson()
        => JsonSerializer.Serialize(_presets.Select(p => new Stored(p.Name, p.Slots.ToList())).ToList(),
            new JsonSerializerOptions { WriteIndented = true });

    /// <summary>JSON 에서 읽는다. 잘못된 프리셋은 건너뛴다.</summary>
    public static SquadPresetLibrary FromJson(string json)
    {
        var lib = new SquadPresetLibrary();
        foreach (var s in JsonSerializer.Deserialize<List<Stored>>(json) ?? new())
        {
            var preset = new SquadPreset(s.Name, s.Slots ?? new());
            if (preset.Validate() is null) lib.Save(preset);
        }
        return lib;
    }
}
