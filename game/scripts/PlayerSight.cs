using PJ1.Core;
using NVec2 = System.Numerics.Vector2;

namespace PJ1.Game;

/// <summary>
/// 플레이어 화면에 무엇을 보여 줄지 (전장의 안개).
/// 실제 게임: 플레이어 팀 시야 밖의 적은 숨기고, 지형은 미탐색(검정)·탐색됨(회색)·보임으로 나눈다.
/// 시뮬레이터(자동 테스트·--reveal): 모두 보여 준다.
/// </summary>
public sealed class PlayerSight
{
    public PlayerSight(VisionMap vision, int playerTeam, bool fogEnabled)
    {
        Vision = vision;
        PlayerTeam = playerTeam;
        FogEnabled = fogEnabled;
    }

    public VisionMap Vision { get; }
    public int PlayerTeam { get; }

    /// <summary>false 면 시뮬레이터 모드 (모두 보임).</summary>
    public bool FogEnabled { get; }

    /// <summary>이 유닛을 화면·미니맵에 그려도 되는지. 아군은 항상, 적은 지금 시야 안이고 숲에 숨지 않았을 때만 (시뮬레이터는 모두).</summary>
    public bool IsShown(Unit unit) => !FogEnabled || unit.Team == PlayerTeam || Vision.IsVisible(unit.Position) && !unit.IsHiddenFrom(PlayerTeam);

    /// <summary>이 지점이 지금 보이는지 (투사체 등).</summary>
    public bool IsShown(NVec2 point) => !FogEnabled || Vision.IsVisible(point);
}
