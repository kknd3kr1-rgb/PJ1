namespace PJ1.Core;

/// <summary>지형 종류별 효과. 밸런스 조정은 <see cref="Table"/> 에서 한다.</summary>
/// <param name="Elevation">높이 단계 (계곡 -1, 평지 0, 산 1~5). 높은 쪽이 공격하면 유리하고, 높을수록 시야가 넓다.</param>
/// <param name="InfantrySpeed">보병·궁병 이동 속도 배율.</param>
/// <param name="CavalrySpeed">기병 이동 속도 배율. 0 이면 기병 통행 불가.</param>
/// <param name="RangedDamageTaken">이 지형에 있는 유닛이 받는 원거리 피해 배율 (엄폐).</param>
/// <param name="AllowCharge">이 지형에서 출발한 돌격 배율 적용 여부.</param>
public sealed record TerrainInfo(
    TerrainType Type,
    string Name,
    bool Passable,
    int Elevation,
    float InfantrySpeed,
    float CavalrySpeed,
    float RangedDamageTaken,
    bool AllowCharge,
    string Description)
{
    public float SpeedFor(bool mounted) => mounted ? CavalrySpeed : InfantrySpeed;

    /// <summary>통행 가능 여부. 기병은 기병 속도가 0 인 지형(4단계 이상 산)에 못 들어간다.</summary>
    public bool PassableFor(bool mounted) => Passable && (!mounted || CavalrySpeed > 0f);

    /// <summary>기병이 오를 수 있는 산의 최고 단계. 이보다 높으면 통행 불가.</summary>
    public const int MaxCavalryMountainLevel = 3;

    /// <summary>산에서 기병 이동 속도 배율 (-50%).</summary>
    public const float MountainCavalrySpeed = 0.5f;

    private static readonly Dictionary<TerrainType, TerrainInfo> Table = new()
    {
        [TerrainType.Field] = new(TerrainType.Field, "들판", true, 0, 1.0f, 1.0f, 1.0f, true,
            "기준 지형. 기병 돌격 가능"),
        [TerrainType.DirtRoad] = new(TerrainType.DirtRoad, "흙도로", true, 0, 1.2f, 1.25f, 1.0f, true,
            "이동 속도 보병 +20%, 기병 +25%"),
        [TerrainType.PavedRoad] = new(TerrainType.PavedRoad, "포장도로", true, 0, 1.3f, 1.45f, 1.0f, true,
            "이동 속도 보병 +30%, 기병 +45%"),
        [TerrainType.Forest] = new(TerrainType.Forest, "숲", true, 0, 0.65f, 0.4f, 0.6f, false,
            "느림(보병 65%, 기병 40%), 원거리 피해 40% 감소, 돌격 불가, 단검병 매복 +30%"),
        [TerrainType.Mountain] = MakeMountain(1),
        [TerrainType.Cliff] = new(TerrainType.Cliff, "절벽", false, 6, 0f, 0f, 1.0f, false,
            "통행 불가"),
        [TerrainType.Valley] = new(TerrainType.Valley, "계곡", true, -1, 0.9f, 0.9f, 1.0f, true,
            "저지대: 위에서 오는 공격에 취약, 넓어서 돌격 가능"),
        [TerrainType.Canyon] = new(TerrainType.Canyon, "협곡", true, -1, 0.85f, 0.7f, 1.0f, false,
            "좁은 저지대 통로: 돌격 불가, 소수로 다수를 막기 좋음"),
    };

    private static readonly TerrainInfo[] Mountains =
        Enumerable.Range(0, TerrainMap.MaxMountainLevel + 1).Select(l => MakeMountain(Math.Max(1, l))).ToArray();

    /// <summary>지형 종류의 기본 효과. 산은 1단계 기준 (단계별은 <see cref="Mountain"/>).</summary>
    public static TerrainInfo Of(TerrainType type) => ByIndex[(int)type];

    /// <summary>지형 종류 번호로 바로 찾는 표 (칸마다 불리므로 사전 대신 배열).</summary>
    private static readonly TerrainInfo[] ByIndex = BuildIndex();

    private static TerrainInfo[] BuildIndex()
    {
        var table = new TerrainInfo[Table.Keys.Max(t => (int)t) + 1];
        foreach (var (type, info) in Table) table[(int)type] = info;
        return table;
    }

    /// <summary>높이 단계별 산 효과 (1~5).</summary>
    public static TerrainInfo Mountain(int level) => Mountains[Math.Clamp(level, 1, TerrainMap.MaxMountainLevel)];

    private static TerrainInfo MakeMountain(int level)
    {
        bool cavalryBlocked = level > MaxCavalryMountainLevel;
        string cavalry = cavalryBlocked ? "기병 통행 불가" : "기병 50%";
        return new(TerrainType.Mountain, $"산 {level}단계", true, level, 0.6f, cavalryBlocked ? 0f : MountainCavalrySpeed, 0.85f, false,
            $"고지대: 시야 +{level * 10}%, 아래로 공격 시 피해 +25%·원거리 사거리 증가, 보병 60%·{cavalry}, 돌격 불가");
    }
}
