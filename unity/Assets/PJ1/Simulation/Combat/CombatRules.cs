using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 피해·사거리·시야 계산 규칙 (core/CombatRules.cs 명세). 모든 상성 수치가 여기 모여 있다.
    /// Unity.Mathematics 만 쓰는 정적 함수라 Burst 잡에서 그대로 부르고, EditMode 테스트로 확인한다.
    /// </summary>
    public static class CombatRules
    {
        /// <summary>
        /// 후방 공격 (사용자 결정 2026-12-18): 부대 앞 방향(마지막 이동·진형 명령 방향) 기준 뒤쪽 90°(정 뒤 ±45°)에서 들어온 공격은 받는 피해 ×1.43
        /// (= 방어 ×0.7 의 정반대). 병사 개인이 바라보는 방향이 아니라 부대 방향으로 본다.
        /// </summary>
        public const float RearDamageMultiplier = 1.43f;
        public const float RearHalfAngleCos = 0.70710678f;   // cos 45°

        /// <summary>attacker 가 victim 의 뒤쪽 90° 안에 있는지 (front = 부대 앞 방향 단위 벡터). 상수 시간.</summary>
        public static bool IsRear(float2 attacker, float2 victim, float2 front)
        {
            var d = attacker - victim;
            float len = math.length(d);
            return len > 1e-4f && math.dot(d, front) <= -RearHalfAngleCos * len;
        }

        /// <summary>
        /// 진형별 전투 효과 (사용자 결정 2026-12-22, docs/game-design.md 13-3): 부대 앞 방향 기준 방향별로 받는 피해 배율과 후방 여부.
        /// 앞 = 정면 ±45°, 뒤 = 정 뒤 ±45° (<see cref="IsRear"/> 와 같음), 그 사이 = 옆.
        /// 방진: 옆 ×<see cref="BoxSideDamageTaken"/>. 어린진: 앞 ×<see cref="FishScaleFrontDamageTaken"/>.
        /// 원진: 뒤가 없어 후방 배율 없음. 나머지 진형: 뒤 ×<see cref="RearDamageMultiplier"/> 만. 상수 시간 (Burst).
        /// </summary>
        public static float FacingDamageTaken(FormationKind formation, float2 attacker, float2 victim, float2 front, out bool rear)
        {
            rear = false;
            var d = attacker - victim;
            float len = math.length(d);
            if (len <= 1e-4f) return 1f;
            float c = math.dot(d, front);
            if (c <= -RearHalfAngleCos * len)
            {
                if (formation == FormationKind.Circle) return 1f;
                rear = true;
                return RearDamageMultiplier;
            }
            if (c >= RearHalfAngleCos * len) return formation == FormationKind.FishScale ? FishScaleFrontDamageTaken : 1f;
            return formation == FormationKind.Box ? BoxSideDamageTaken : 1f;
        }

        /// <summary>방진: 옆(정면에서 45°~135°)에서 받는 피해 배율.</summary>
        public const float BoxSideDamageTaken = 0.85f;
        /// <summary>어린진: 앞(정면 ±45°)에서 받는 피해 배율.</summary>
        public const float FishScaleFrontDamageTaken = 0.9f;
        /// <summary>원진: 이동 속도 배율 (뒤가 없는 대신 느리다).</summary>
        public const float CircleMoveSpeed = 0.9f;
        /// <summary>추행진: 돌격으로 인정된 근접 타격 피해 배율 (병종 돌격 배율에 곱함, 보병도 받음).</summary>
        public const float WedgeChargeDamage = 1.15f;

        /// <summary>진형에 따른 이동 속도 배율 (부대 밖이면 1).</summary>
        public static float FormationMoveSpeed(bool inSquad, FormationKind formation)
            => inSquad && formation == FormationKind.Circle ? CircleMoveSpeed : 1f;

        /// <summary>
        /// 진형에 따른 근접 타격 배율: 추행진 부대원이 돌격(달린 거리 ≥ <see cref="ChargeDistance"/>)으로 친 첫 타 ×<see cref="WedgeChargeDamage"/>.
        /// 돌격이 통하지 않으면(<see cref="ChargeLands"/>) 없음.
        /// </summary>
        public static float FormationChargeMultiplier(bool inSquad, FormationKind formation, bool charging, in UnitStats attacker,
            in UnitStats defender, in TerrainInfo attackerTerrain, in TerrainInfo defenderTerrain)
            => inSquad && formation == FormationKind.Wedge && charging && !attacker.IsRanged
               && ChargeLands(defender, attackerTerrain, defenderTerrain) ? WedgeChargeDamage : 1f;

        /// <summary>
        /// 돌격이 통하는지 (병종 돌격 배율과 추행진이 함께 쓴다): 치는 쪽 땅에서 돌격할 수 있고, 맞는 쪽이 숲·산에 있지 않고(사용자 결정 2026-12-29),
        /// 창병처럼 돌격을 막는 적이 아니어야 한다. 물에 든 적에게는 통한다.
        /// </summary>
        public static bool ChargeLands(in UnitStats defender, in TerrainInfo attackerTerrain, in TerrainInfo defenderTerrain)
            => attackerTerrain.AllowCharge && !defenderTerrain.SheltersFromCharge && !defender.BracesAgainstCharge;

        /// <summary>부대 숙련 (사용자 결정 2026-12-22, docs/game-design.md 13-6 A): 단계마다 공격 +5%, 받는 피해 −5%.</summary>
        public const float VeterancyStep = 0.05f;
        public static float VeterancyAttack(int level) => 1f + VeterancyStep * level;
        public static float VeterancyTaken(int level) => 1f - VeterancyStep * level;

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
            float damage = attacker.Damage;
            if (attacker.Siege == SiegeKind.None) damage *= ArmorMultiplier(attacker.DamageType, defender.Armor);   // 공성 병기는 방어구 상성 없음 (13-11)
            if (defender.Siege == SiegeKind.Ram && !attacker.IsRanged) damage *= SiegeRules.RamMeleeTaken;
            damage *= attacker.ClassBonusAgainst(defender.Class);
            damage *= attacker.ArmorBonusAgainst(defender.Armor);

            if (attacker.IsScout && defender.IsScout)
                damage *= ScoutVsScoutBonus;

            if (attacker.IsRanged)
                damage *= defender.RangedDefense * defenderTerrain.RangedDamageTaken;

            damage *= HeightMultiplier(attackerTerrain.Elevation - defenderTerrain.Elevation);
            damage *= defenderTerrain.DamageTaken;   // 물줄기 안은 취약 (설계 13-12)

            if (attackerTerrain.Type == TerrainType.Forest)
                damage *= attacker.ForestDamageBonus;

            if (charging && !attacker.IsRanged && attacker.ChargeMultiplier > 1f
                && ChargeLands(defender, attackerTerrain, defenderTerrain))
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
