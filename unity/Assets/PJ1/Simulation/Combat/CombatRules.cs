using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 피해·사거리·시야 계산 규칙 (core/CombatRules.cs 명세). 모든 상성 수치가 여기 모여 있다.
    /// Unity.Mathematics 만 쓰는 정적 함수라 Burst 잡에서 그대로 부르고, EditMode 테스트로 확인한다.
    /// </summary>
    public static class CombatRules
    {
        /// <summary>돌격으로 인정되는 최소 달린 거리 (m).</summary>
        public const float ChargeDistance = 6f;

        /// <summary>높은 곳에서 공격할 때 높이 차 1단계당 피해 증가율 (최대 <see cref="MaxHeightLevels"/> 단계 = +50%).</summary>
        public const float HighGroundBonusPerLevel = 0.10f;

        /// <summary>낮은 곳에서 위로 공격할 때 높이 차 1단계당 피해 감소율 (최대 5단계 = -40%). 근접·원거리 같음.</summary>
        public const float LowGroundPenaltyPerLevel = 0.08f;

        /// <summary>피해 보정에 반영하는 높이 차 상한 (단계).</summary>
        public const int MaxHeightLevels = 5;

        /// <summary>원거리 사거리 보너스에 반영하는 높이 차 상한 (단계). 보통 +2m×4 = +8m, 장궁 +3m×4 = +12m.</summary>
        public const int MaxRangeBonusLevels = 4;

        /// <summary>정찰대가 정찰대를 공격할 때 피해 배율.</summary>
        public const float ScoutVsScoutBonus = 1.5f;

        /// <summary>높이 1단계당 시야 증가율.</summary>
        public const float SightBonusPerLevel = 0.1f;

        /// <summary>높이 차(공격자 − 방어자, 단계)에 따른 피해 배율.</summary>
        public static float HeightMultiplier(int heightDiff)
        {
            int levels = math.min(math.abs(heightDiff), MaxHeightLevels);
            if (heightDiff > 0) return 1f + HighGroundBonusPerLevel * levels;
            if (heightDiff < 0) return 1f - LowGroundPenaltyPerLevel * levels;
            return 1f;
        }

        /// <summary>피해 종류 × 방어구 등급 배율.</summary>
        public static float ArmorMultiplier(DamageType damage, ArmorType armor)
        {
            switch (damage)
            {
                case DamageType.Slash: return armor == ArmorType.Light ? 1.2f : armor == ArmorType.Medium ? 1.0f : 0.6f;
                case DamageType.Pierce: return armor == ArmorType.Light ? 1.0f : armor == ArmorType.Medium ? 0.9f : 0.7f;
                case DamageType.Blunt: return armor == ArmorType.Light ? 0.8f : armor == ArmorType.Medium ? 1.0f : 1.6f;
                case DamageType.Bolt: return armor == ArmorType.Light ? 1.0f : armor == ArmorType.Medium ? 1.1f : 1.4f;
                default: return 1f;
            }
        }

        /// <summary>공격 1회의 최종 피해.</summary>
        public static float ComputeDamage(in UnitStats attacker, in UnitStats defender,
            in TerrainInfo attackerTerrain, in TerrainInfo defenderTerrain, bool charging)
        {
            float damage = attacker.Damage * ArmorMultiplier(attacker.DamageType, defender.Armor);
            damage *= attacker.ClassBonusAgainst(defender.Class);
            damage *= attacker.ArmorBonusAgainst(defender.Armor);

            if (attacker.IsScout && defender.IsScout)
                damage *= ScoutVsScoutBonus;

            if (attacker.IsRanged)
                damage *= defender.RangedDefense * defenderTerrain.RangedDamageTaken;

            damage *= HeightMultiplier(attackerTerrain.Elevation - defenderTerrain.Elevation);

            if (attackerTerrain.Type == TerrainType.Forest)
                damage *= attacker.ForestDamageBonus;

            if (charging && !attacker.IsRanged && attacker.ChargeMultiplier > 1f
                && attackerTerrain.AllowCharge && !defender.BracesAgainstCharge)
                damage *= attacker.ChargeMultiplier;

            return damage;
        }

        /// <summary>지형을 반영한 시야. 높은 곳(산)에서는 단계당 +10%.</summary>
        public static float EffectiveSight(in UnitStats unit, in TerrainInfo terrain)
            => unit.SightRange * (1f + SightBonusPerLevel * math.max(0, terrain.Elevation));

        /// <summary>유닛의 실제 시야: 지형 높이 보정 × 요충지(고지) 주둔 보너스 (주둔하지 않으면 0).</summary>
        public static float UnitSight(in UnitStats unit, in TerrainInfo terrain, float heldPointSightBonus)
            => EffectiveSight(unit, terrain) * (1f + heldPointSightBonus);

        /// <summary>지형을 반영한 사거리. 원거리 유닛은 높은 곳에서 더 멀리 쏜다 (최대 4단계분).</summary>
        public static float EffectiveRange(in UnitStats attacker, in TerrainInfo attackerTerrain, in TerrainInfo defenderTerrain)
        {
            float range = attacker.AttackRange;
            int heightDiff = attackerTerrain.Elevation - defenderTerrain.Elevation;
            if (attacker.IsRanged && heightDiff > 0)
                range += attacker.HighGroundRangeBonus * math.min(heightDiff, MaxRangeBonusLevels);
            return range;
        }
    }
}
