namespace PJ1.Core;

/// <summary>피해·사거리 계산 규칙. 모든 상성 수치가 여기 모여 있다.</summary>
public static class CombatRules
{
    /// <summary>돌격으로 인정되는 최소 달린 거리 (m).</summary>
    public const float ChargeDistance = 6f;

    /// <summary>고지대에서 공격할 때 피해 배율.</summary>
    public const float HighGroundBonus = 1.25f;

    /// <summary>저지대에서 위로 근접 공격할 때 피해 배율.</summary>
    public const float LowGroundMeleePenalty = 0.8f;

    /// <summary>저지대에서 위로 쏠 때 피해 배율.</summary>
    public const float LowGroundRangedPenalty = 0.75f;

    /// <summary>피해 종류 × 방어구 등급 배율.</summary>
    public static float ArmorMultiplier(DamageType damage, ArmorType armor) => (damage, armor) switch
    {
        (DamageType.Slash, ArmorType.Light) => 1.2f,
        (DamageType.Slash, ArmorType.Medium) => 1.0f,
        (DamageType.Slash, ArmorType.Heavy) => 0.6f,
        (DamageType.Pierce, ArmorType.Light) => 1.0f,
        (DamageType.Pierce, ArmorType.Medium) => 0.9f,
        (DamageType.Pierce, ArmorType.Heavy) => 0.7f,
        (DamageType.Blunt, ArmorType.Light) => 0.8f,
        (DamageType.Blunt, ArmorType.Medium) => 1.0f,
        (DamageType.Blunt, ArmorType.Heavy) => 1.6f,
        (DamageType.Bolt, ArmorType.Light) => 1.0f,
        (DamageType.Bolt, ArmorType.Medium) => 1.1f,
        (DamageType.Bolt, ArmorType.Heavy) => 1.4f,
        _ => 1f,
    };

    /// <summary>공격 1회의 최종 피해.</summary>
    public static float ComputeDamage(
        UnitStats attacker, UnitStats defender,
        TerrainInfo attackerTerrain, TerrainInfo defenderTerrain,
        bool charging)
    {
        float damage = attacker.Damage * ArmorMultiplier(attacker.DamageType, defender.Armor);

        if (attacker.ClassBonus.TryGetValue(defender.Class, out float bonus))
            damage *= bonus;

        if (attacker.IsRanged)
            damage *= defender.RangedDefense * defenderTerrain.RangedDamageTaken;

        int heightDiff = attackerTerrain.Elevation - defenderTerrain.Elevation;
        if (heightDiff > 0) damage *= HighGroundBonus;
        else if (heightDiff < 0) damage *= attacker.IsRanged ? LowGroundRangedPenalty : LowGroundMeleePenalty;

        if (attackerTerrain.Type == TerrainType.Forest)
            damage *= attacker.ForestDamageBonus;

        if (charging && !attacker.IsRanged && attacker.ChargeMultiplier > 1f
            && attackerTerrain.AllowCharge && !defender.BracesAgainstCharge)
            damage *= attacker.ChargeMultiplier;

        return damage;
    }

    /// <summary>높이 1단계당 시야 증가율.</summary>
    public const float SightBonusPerLevel = 0.1f;

    /// <summary>지형을 반영한 시야. 높은 곳(산)에서는 단계당 +10%.</summary>
    public static float EffectiveSight(UnitStats unit, TerrainInfo terrain)
        => unit.SightRange * (1f + SightBonusPerLevel * Math.Max(0, terrain.Elevation));

    /// <summary>지형을 반영한 사거리. 원거리 유닛은 높은 곳에서 더 멀리 쏜다.</summary>
    public static float EffectiveRange(UnitStats attacker, TerrainInfo attackerTerrain, TerrainInfo defenderTerrain)
    {
        float range = attacker.AttackRange;
        int heightDiff = attackerTerrain.Elevation - defenderTerrain.Elevation;
        if (attacker.IsRanged && heightDiff > 0)
            range += attacker.HighGroundRangeBonus * heightDiff;
        return range;
    }
}
