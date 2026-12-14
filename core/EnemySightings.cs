using System.Numerics;

namespace PJ1.Core;

/// <summary>적 무리를 마지막으로 본 기록 하나.</summary>
/// <param name="Count">그때 본 수.</param>
/// <param name="SeenAt">마지막으로 본 게임 시각 (초).</param>
public readonly record struct Sighting(int Team, Vector2 Position, int Count, float SeenAt);

/// <summary>
/// 한 팀의 "적 마지막 목격" 기록. 시야 안의 적을 큰 칸(<see cref="CellSize"/>)·팀별로 묶어 위치·수·시각을 남기고,
/// 그 적이 시야에서 사라져도 기록은 남는다 → 화면에는 시간이 지날수록 흐려지는 표시로 그린다.
/// · 기록한 자리가 다시 보이는데 적이 없으면 지운다 (떠난 것을 확인).
/// · <see cref="MaxAge"/> 초가 지나면 지운다.
/// 정찰병을 잃으면 새 정보가 안 들어와 기록이 그대로 낡는다 — 정찰과 정찰 차단의 가치가 여기서 드러난다.
/// 비용은 갱신마다 유닛 수에 비례.
/// </summary>
public sealed class EnemySightings
{
    /// <summary>묶는 칸 크기 (m).</summary>
    public const float CellSize = 24f;

    /// <summary>갱신 주기 (게임 초).</summary>
    public const float UpdateInterval = 0.5f;

    /// <summary>이보다 오래된 기록은 지운다 (초).</summary>
    public const float MaxAge = 180f;

    private readonly GameWorld _world;
    private readonly VisionMap _vision;
    private readonly int _cols, _rows;
    private readonly Dictionary<long, Sighting> _records = new();
    private readonly Dictionary<long, (Vector2 Sum, int Count)> _now = new();
    private float _timer;

    public EnemySightings(GameWorld world, VisionMap vision)
    {
        _world = world;
        _vision = vision;
        _cols = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfWidth / CellSize));
        _rows = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfHeight / CellSize));
    }

    public int Team => _vision.Team;

    /// <summary>지금 게임 시각 (이 기록이 센 시간, 초).</summary>
    public float Time { get; private set; }

    /// <summary>현재 기록들 (지금 보이는 적 포함).</summary>
    public IEnumerable<Sighting> All => _records.Values;

    public int Count => _records.Count;

    /// <summary>마지막 갱신 시각 (초).</summary>
    public float LastRefresh { get; private set; }

    /// <summary>지금은 안 보이는(마지막 목격만 남은) 기록인지.</summary>
    public bool IsStale(Sighting s) => s.SeenAt < LastRefresh;

    /// <summary>지금은 안 보이는(마지막 목격만 남은) 기록 수.</summary>
    public int StaleCount => _records.Values.Count(IsStale);

    /// <summary>기록이 얼마나 오래됐는지 (초). 0 이면 지금 보이는 중.</summary>
    public float AgeOf(Sighting s) => Time - s.SeenAt;

    public void Update(float dt)
    {
        Time += dt;
        _timer -= dt;
        if (_timer > 0f) return;
        _timer += UpdateInterval;
        Refresh();
    }

    /// <summary>바로 한 번 갱신한다.</summary>
    public void Refresh()
    {
        LastRefresh = Time;
        _now.Clear();
        foreach (var u in _world.Units)
        {
            if (u.IsDead || u.Team == Team || u.IsHiddenFrom(Team) || !_vision.IsVisible(u.Position)) continue;
            long key = KeyOf(u.Position, u.Team);
            var e = _now.GetValueOrDefault(key);
            _now[key] = (e.Sum + u.Position, e.Count + 1);
        }

        // 지금 보이는 적으로 덮어쓴다
        foreach (var (key, e) in _now)
            _records[key] = new Sighting((int)(key & 0xFF), e.Sum / e.Count, e.Count, Time);

        // 다시 봤는데 없거나, 너무 오래된 기록은 지운다
        List<long>? gone = null;
        foreach (var (key, r) in _records)
        {
            if (_now.ContainsKey(key)) continue;
            if (Time - r.SeenAt > MaxAge || _vision.IsVisible(r.Position))
                (gone ??= new List<long>()).Add(key);
        }
        if (gone is not null) foreach (long key in gone) _records.Remove(key);
    }

    private long KeyOf(Vector2 p, int team)
    {
        int cx = Math.Clamp((int)((p.X + _world.Terrain.HalfWidth) / CellSize), 0, _cols - 1);
        int cy = Math.Clamp((int)((p.Y + _world.Terrain.HalfHeight) / CellSize), 0, _rows - 1);
        return ((long)(cy * _cols + cx) << 8) | (uint)(team & 0xFF);
    }
}
