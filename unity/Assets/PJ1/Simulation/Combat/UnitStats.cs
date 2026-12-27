using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>공성 병기 종류 (설계 13-11).</summary>
    public enum SiegeKind : byte { None, Ram, Catapult }

    /// <summary>병종 대분류.</summary>
    public enum UnitClass : byte { Infantry, Archer, Cavalry }

    /// <summary>방어구 등급.</summary>
    public enum ArmorType : byte { Light, Medium, Heavy }

    /// <summary>공격 피해 종류. 방어구 등급과의 상성은 <see cref="CombatRules.ArmorMultiplier"/> 참고.</summary>
    public enum DamageType : byte { Slash, Pierce, Blunt, Bolt }

    /// <summary>들고 있는 무기 (화면 표현용).</summary>
    public enum WeaponKind : byte { Spear, Sword, Dagger, Hammer, Bow, Longbow, Crossbow }

    /// <summary>
    /// 병종 능력치 (Burst·컴포넌트에서 쓸 수 있게 문자열 없는 값 묶음, core/UnitStats.cs 명세).
    /// 이름·설명은 <see cref="UnitType"/>, 실제 수치는 <see cref="UnitCatalog"/>.
    /// </summary>
    public struct UnitStats
    {
        /// <summary>공성 병기 종류 (<see cref="SiegeRules"/>). 보통 유닛은 None.</summary>
        public SiegeKind Siege;

        public UnitClass Class;
        public WeaponKind Weapon;
        public ArmorType Armor;
        public bool Mounted;
        public bool HasShield;

        public int MaxHp;

        /// <summary>이동 속도 (m/초, 들판 기준).</summary>
        public float MoveSpeed;

        /// <summary>충돌 반경 (m).</summary>
        public float Radius;

        /// <summary>1회 공격 기본 피해.</summary>
        public float Damage;
        public DamageType DamageType;

        /// <summary>공격 사거리 (몸 가장자리 사이 거리, m).</summary>
        public float AttackRange;

        /// <summary>공격 간격 (초).</summary>
        public float AttackCooldown;

        /// <summary>이 거리 안의 적을 자동으로 공격한다 (m).</summary>
        public float SightRange;

        /// <summary>투사체 속도 (m/초). 0 이면 근접 유닛.</summary>
        public float ProjectileSpeed;

        /// <summary>돌격 배율: 일정 거리 이상 달린 뒤 첫 근접 타격에 적용.</summary>
        public float ChargeMultiplier;

        /// <summary>받는 원거리 피해 배율 (방패 등).</summary>
        public float RangedDefense;

        /// <summary>고지대에서 쏠 때 높이 1단계당 추가 사거리 (m).</summary>
        public float HighGroundRangeBonus;

        /// <summary>true 면 적의 돌격 배율을 무효화한다 (창 버팀).</summary>
        public bool BracesAgainstCharge;

        /// <summary>숲에서 공격할 때 피해 배율 (매복).</summary>
        public float ForestDamageBonus;

        /// <summary>정찰대인지. 정찰대끼리는 서로 먼저 노리고 피해가 커진다 (<see cref="CombatRules.ScoutVsScoutBonus"/>).</summary>
        public bool IsScout;

        /// <summary>숲 이동 속도 배율을 병종이 따로 정할 때 (0 이면 지형 기본값).</summary>
        public float ForestSpeed;

        /// <summary>대상 병종별 추가 피해 배율 (x 보병, y 궁병, z 기병).</summary>
        public float3 ClassBonus;

        /// <summary>대상 방어구 등급별 추가 피해 배율 (x 경갑, y 중갑, z 중장갑). 피해 종류×방어구 표에 더해 이 병종에만 적용.</summary>
        public float3 ArmorBonus;

        public bool IsRanged => ProjectileSpeed > 0f;

        public float ClassBonusAgainst(UnitClass target) => ClassBonus[(int)target];

        public float ArmorBonusAgainst(ArmorType target) => ArmorBonus[(int)target];

        /// <summary>기본값이 채워진 능력치 (core 의 기본값과 같음). 병종마다 필요한 값만 바꾼다.</summary>
        public static UnitStats Base(UnitClass unitClass, WeaponKind weapon, ArmorType armor, int maxHp, float moveSpeed,
            float damage, DamageType damageType, float attackRange, float attackCooldown)
            => new UnitStats
            {
                Class = unitClass,
                Weapon = weapon,
                Armor = armor,
                MaxHp = maxHp,
                MoveSpeed = moveSpeed,
                Radius = 0.225f,
                Damage = damage,
                DamageType = damageType,
                AttackRange = attackRange,
                AttackCooldown = attackCooldown,
                SightRange = 14f,
                ChargeMultiplier = 1f,
                RangedDefense = 1f,
                HighGroundRangeBonus = 2f,
                ForestDamageBonus = 1f,
                ClassBonus = 1f,
                ArmorBonus = 1f,
            };
    }

    /// <summary>병종 하나: 번호·키·표시 문구와 능력치. 번호는 <see cref="UnitCatalog.All"/> 안의 순서다.</summary>
    public sealed class UnitType
    {
        public readonly int Id;
        public readonly string Key;
        public string Name => Lang.T(_name);
        /// <summary>훈련 단추의 이름: 영어에서 긴 이름은 짧은 말로 (장궁병 → Longbow).</summary>
        public string ButtonName => Lang.T(_name, "button");
        public readonly UnitStats Stats;

        /// <summary>표시용 강점·약점 설명.</summary>
        public string Strength => Lang.T(_strength);
        public string Weakness => Lang.T(_weakness);
        private readonly string _name, _strength, _weakness;

        public UnitType(int id, string key, string name, UnitStats stats, string strength, string weakness)
        {
            Id = id;
            Key = key;
            _name = name;
            Stats = stats;
            _strength = strength;
            _weakness = weakness;
        }

        public override string ToString() => Name;
    }
}
