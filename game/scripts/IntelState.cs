using PJ1.Core;

namespace PJ1.Game;

/// <summary>
/// 플레이어 팀의 정찰 정보 (화면·미니맵 표시용): 요충지와 그 주둔 팀, 적 마지막 목격.
/// · 요충지는 안개가 켜져 있으면 한 번이라도 본 곳만 알려 준다.
/// · 주둔 팀은 지금 보이는 요충지만 새로 알고, 안 보이는 곳은 마지막으로 본 주둔 팀을 보여 준다.
/// 규칙 계산은 core(<see cref="StrategicPoints"/>, <see cref="EnemySightings"/>)에 있고 여기선 표시용으로 묶기만 한다.
/// </summary>
public sealed class IntelState
{
    private const double RefreshInterval = 0.5;

    private readonly GameWorld _world;
    private readonly int[] _lastHolder;
    private double _timer;

    public IntelState(GameWorld world, StrategicPoints strategic, EnemySightings sightings, PlayerSight sight)
    {
        _world = world;
        Strategic = strategic;
        Sightings = sightings;
        Sight = sight;
        _lastHolder = new int[strategic.Points.Count];
        Array.Fill(_lastHolder, -1);
    }

    public StrategicPoints Strategic { get; }
    public EnemySightings Sightings { get; }
    public PlayerSight Sight { get; }

    /// <summary>플레이어가 이 요충지를 아는지.</summary>
    public bool Knows(StrategicPoint p) => !Sight.FogEnabled || StrategicPoints.IsDiscovered(Sight.Vision, p);

    /// <summary>플레이어에게 보여 줄 주둔 팀 (-1 = 없음·모름).</summary>
    public int HolderOf(StrategicPoint p) => _lastHolder[p.Index];

    /// <summary>플레이어가 아는 요충지 수.</summary>
    public int KnownCount => Strategic.Points.Count(Knows);

    /// <summary>표시할 마지막 목격 (지금 보이는 적은 유닛 자체가 보이므로 제외). 안개가 꺼져 있으면 없다.</summary>
    public IEnumerable<Sighting> StaleSightings => Sight.FogEnabled ? Sightings.All.Where(Sightings.IsStale) : Enumerable.Empty<Sighting>();

    public void Refresh(double delta)
    {
        _timer -= delta;
        if (_timer > 0) return;
        _timer = RefreshInterval;
        // 주둔 판정은 GameWorld 가 보너스와 함께 주기적으로 한다 (없으면 여기서 계산)
        var holders = _world.StrategicHolders.Length == Strategic.Points.Count ? _world.StrategicHolders : Strategic.Holders(_world.Units);
        foreach (var p in Strategic.Points)
            if (Sight.IsShown(p.Position)) _lastHolder[p.Index] = holders[p.Index];
    }
}
