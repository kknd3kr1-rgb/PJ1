namespace PJ1.Core;

/// <summary>유닛 종류별 능력치와 특성. 실제 수치는 <see cref="UnitCatalog"/> 에 있다.</summary>
public sealed record UnitStats
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required UnitClass Class { get; init; }
    public required WeaponKind Weapon { get; init; }
    public required ArmorType Armor { get; init; }
    public bool Mounted { get; init; }
    public bool HasShield { get; init; }

    public required int MaxHp { get; init; }

    /// <summary>이동 속도 (m/초, 들판 기준).</summary>
    public required float MoveSpeed { get; init; }

    /// <summary>충돌 반경 (m).</summary>
    public float Radius { get; init; } = 0.225f;

    /// <summary>1회 공격 기본 피해.</summary>
    public required float Damage { get; init; }
    public required DamageType DamageType { get; init; }

    /// <summary>공격 사거리 (몸 가장자리 사이 거리, m).</summary>
    public required float AttackRange { get; init; }

    /// <summary>공격 간격 (초).</summary>
    public required float AttackCooldown { get; init; }

    /// <summary>이 거리 안의 적을 자동으로 공격한다 (m).</summary>
    public float SightRange { get; init; } = 14f;

    /// <summary>투사체 속도 (m/초). 0 이면 근접 유닛.</summary>
    public float ProjectileSpeed { get; init; }

    public bool IsRanged => ProjectileSpeed > 0;

    /// <summary>돌격 배율: 일정 거리 이상 달린 뒤 첫 근접 타격에 적용.</summary>
    public float ChargeMultiplier { get; init; } = 1f;

    /// <summary>받는 원거리 피해 배율 (방패 등).</summary>
    public float RangedDefense { get; init; } = 1f;

    /// <summary>고지대에서 쏠 때 높이 1단계당 추가 사거리 (m).</summary>
    public float HighGroundRangeBonus { get; init; } = 2f;

    /// <summary>true 면 적의 돌격 배율을 무효화한다 (창 버팀).</summary>
    public bool BracesAgainstCharge { get; init; }

    /// <summary>숲에서 공격할 때 피해 배율 (매복).</summary>
    public float ForestDamageBonus { get; init; } = 1f;

    /// <summary>정찰대인지. 정찰대끼리는 서로 먼저 노리고 피해가 커진다 (<see cref="CombatRules.ScoutVsScoutBonus"/>).</summary>
    public bool IsScout { get; init; }

    /// <summary>숲 이동 속도 배율을 병종이 따로 정할 때 (null 이면 지형 기본값).</summary>
    public float? ForestSpeed { get; init; }

    /// <summary>대상 병종별 추가 피해 배율.</summary>
    public IReadOnlyDictionary<UnitClass, float> ClassBonus { get; init; } = new Dictionary<UnitClass, float>();

    /// <summary>대상 방어구 등급별 추가 피해 배율 (피해 종류×방어구 표에 더해 이 병종에만 적용).</summary>
    public IReadOnlyDictionary<ArmorType, float> ArmorBonus { get; init; } = new Dictionary<ArmorType, float>();

    /// <summary>표시용 강점 설명.</summary>
    public string Strength { get; init; } = "";

    /// <summary>표시용 약점 설명.</summary>
    public string Weakness { get; init; } = "";
}
