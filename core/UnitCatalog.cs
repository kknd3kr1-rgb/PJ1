namespace PJ1.Core;

/// <summary>
/// 전체 병종 목록과 수치. 밸런스 조정은 이 파일에서 한다.
/// 설계 의도는 docs/game-design.md 참고.
/// </summary>
public static class UnitCatalog
{
    private const float CavalryRadius = 0.45f;

    // ── 보병 ──────────────────────────────────────────────

    public static readonly UnitStats Spearman = new()
    {
        Key = "spearman", Name = "창병", Class = UnitClass.Infantry, Weapon = WeaponKind.Spear,
        Armor = ArmorType.Medium, MaxHp = 120, MoveSpeed = 3.6f,
        // 기본 피해를 올리고 기병 배율을 낮춰, 기병 상대 초당 피해는 이전(11×2.2/1.4초)과 같게 두고 보병전만 보강 (2026-12-13)
        Damage = 15, DamageType = DamageType.Pierce, AttackRange = 1.8f, AttackCooldown = 1.2f,
        ClassBonus = new Dictionary<UnitClass, float> { [UnitClass.Cavalry] = 1.4f },
        BracesAgainstCharge = true,
        Strength = "기병에 1.4배 피해, 돌격 무효, 경갑 보병에 강함", Weakness = "검병, 망치병, 궁병",
    };

    public static readonly UnitStats Swordsman = new()
    {
        Key = "swordsman", Name = "검병", Class = UnitClass.Infantry, Weapon = WeaponKind.Sword,
        Armor = ArmorType.Medium, HasShield = true, MaxHp = 130, MoveSpeed = 3.8f,
        Damage = 13, DamageType = DamageType.Slash, AttackRange = 1.2f, AttackCooldown = 1.1f,
        ClassBonus = new Dictionary<UnitClass, float> { [UnitClass.Infantry] = 1.25f },
        RangedDefense = 0.5f,
        Strength = "보병전에 강함, 방패로 원거리 피해 절반", Weakness = "중갑기병, 망치병",
    };

    public static readonly UnitStats Dagger = new()
    {
        Key = "dagger", Name = "단검병", Class = UnitClass.Infantry, Weapon = WeaponKind.Dagger,
        Armor = ArmorType.Light, MaxHp = 95, MoveSpeed = 5.0f,   // 95: 궁병 화살 7발 (궁병 피해 상향 후에도 궁병을 잡는 역할 유지)
        Damage = 8, DamageType = DamageType.Slash, AttackRange = 1.0f, AttackCooldown = 0.6f,
        ClassBonus = new Dictionary<UnitClass, float> { [UnitClass.Archer] = 1.8f },
        ForestDamageBonus = 1.3f,
        Strength = "빠름, 궁병에 1.8배, 숲에서 매복 +30%", Weakness = "기병, 중갑",
    };

    public static readonly UnitStats Hammerman = new()
    {
        Key = "hammer", Name = "망치병", Class = UnitClass.Infantry, Weapon = WeaponKind.Hammer,
        Armor = ArmorType.Medium, MaxHp = 125, MoveSpeed = 3.4f,
        Damage = 22, DamageType = DamageType.Blunt, AttackRange = 1.3f, AttackCooldown = 1.5f,
        ArmorBonus = new Dictionary<ArmorType, float> { [ArmorType.Light] = 0.75f },   // 무거운 망치는 날랜 경갑을 잘 못 맞힌다
        Strength = "둔기: 중장갑에 1.6배, 검병에 강함", Weakness = "궁병, 경갑(피해 75%)",
    };

    /// <summary>보병 정찰병: 보병 중 가장 빠르고(그래도 어떤 기병보다 느림) 시야가 넓다. 숲에서 덜 느려진다.</summary>
    public static readonly UnitStats Scout = new()
    {
        Key = "scout", Name = "정찰병", Class = UnitClass.Infantry, Weapon = WeaponKind.Dagger,
        Armor = ArmorType.Light, MaxHp = 60, MoveSpeed = 5.5f,
        Damage = 5, DamageType = DamageType.Slash, AttackRange = 1.0f, AttackCooldown = 1.0f,
        SightRange = 28f, IsScout = true, ForestSpeed = 0.85f,
        Strength = "보병 중 가장 빠름, 시야 28m, 숲에서 덜 느려짐, 정찰대에 1.5배", Weakness = "거의 모든 전투 병종",
    };

    // ── 궁병 ──────────────────────────────────────────────

    public static readonly UnitStats Archer = new()
    {
        Key = "archer", Name = "궁병", Class = UnitClass.Archer, Weapon = WeaponKind.Bow,
        Armor = ArmorType.Light, MaxHp = 70, MoveSpeed = 3.8f,
        Damage = 15, DamageType = DamageType.Pierce, AttackRange = 14f, AttackCooldown = 1.3f,
        SightRange = 16f, ProjectileSpeed = 22f,
        Strength = "빠른 연사, 방패 없는 느린 보병에 강함", Weakness = "단검병, 기병, 방패",
    };

    public static readonly UnitStats Longbowman = new()
    {
        Key = "longbow", Name = "장궁병", Class = UnitClass.Archer, Weapon = WeaponKind.Longbow,
        Armor = ArmorType.Light, MaxHp = 75, MoveSpeed = 3.5f,
        Damage = 20, DamageType = DamageType.Pierce, AttackRange = 20f, AttackCooldown = 2.2f,
        SightRange = 22f, ProjectileSpeed = 25f, HighGroundRangeBonus = 3f,
        Strength = "최장 사거리, 고지대 사거리 보너스 큼, 기마궁수에 강함", Weakness = "단검병, 기병, 방패",
    };

    public static readonly UnitStats Crossbowman = new()
    {
        Key = "crossbow", Name = "석궁병", Class = UnitClass.Archer, Weapon = WeaponKind.Crossbow,
        Armor = ArmorType.Medium, MaxHp = 85, MoveSpeed = 3.4f,
        Damage = 24, DamageType = DamageType.Bolt, AttackRange = 12f, AttackCooldown = 3.0f,
        SightRange = 14f, ProjectileSpeed = 35f,
        ArmorBonus = new Dictionary<ArmorType, float> { [ArmorType.Heavy] = 1.6f },   // 관통 1.4 × 1.6 ≈ 중장갑에 2.2배
        Strength = "관통: 중장갑에 2.2배 (중갑기병 잡이)", Weakness = "느린 장전, 짧은 사거리, 단검병",
    };

    // ── 기병 ──────────────────────────────────────────────

    public static readonly UnitStats SwordCavalry = new()
    {
        Key = "sword_cav", Name = "기병(검)", Class = UnitClass.Cavalry, Weapon = WeaponKind.Sword,
        Armor = ArmorType.Medium, HasShield = true, Mounted = true, Radius = CavalryRadius,
        MaxHp = 160, MoveSpeed = 7.5f,
        Damage = 13, DamageType = DamageType.Slash, AttackRange = 1.5f, AttackCooldown = 1.1f,
        ClassBonus = new Dictionary<UnitClass, float> { [UnitClass.Archer] = 1.6f },
        RangedDefense = 0.6f,
        Strength = "빠름, 궁병에 1.6배, 방패", Weakness = "창병",
    };

    public static readonly UnitStats Lancer = new()
    {
        Key = "lancer", Name = "창기병", Class = UnitClass.Cavalry, Weapon = WeaponKind.Spear,
        Armor = ArmorType.Medium, Mounted = true, Radius = CavalryRadius,
        MaxHp = 150, MoveSpeed = 8.0f,
        Damage = 12, DamageType = DamageType.Pierce, AttackRange = 2.0f, AttackCooldown = 1.6f,
        ChargeMultiplier = 3.0f,
        Strength = "돌격 첫 타 3배", Weakness = "창병, 숲·산·협곡(돌격 불가)",
    };

    public static readonly UnitStats HorseArcher = new()
    {
        Key = "horse_archer", Name = "기마궁수", Class = UnitClass.Cavalry, Weapon = WeaponKind.Bow,
        Armor = ArmorType.Light, Mounted = true, Radius = CavalryRadius,
        MaxHp = 110, MoveSpeed = 8.5f,
        Damage = 10, DamageType = DamageType.Pierce, AttackRange = 12f, AttackCooldown = 1.2f,
        SightRange = 15f, ProjectileSpeed = 22f,
        Strength = "가장 빠름, 기동 원거리, 느린 보병에 강함", Weakness = "창병, 장궁병, 근접 기병",
    };

    public static readonly UnitStats HeavyCavalry = new()
    {
        Key = "heavy_cav", Name = "중갑기병", Class = UnitClass.Cavalry, Weapon = WeaponKind.Hammer,
        Armor = ArmorType.Heavy, Mounted = true, Radius = CavalryRadius,
        MaxHp = 170, MoveSpeed = 6.0f,
        Damage = 13, DamageType = DamageType.Blunt, AttackRange = 1.5f, AttackCooldown = 1.6f,
        ClassBonus = new Dictionary<UnitClass, float> { [UnitClass.Infantry] = 1.15f },
        Strength = "최고 체력·중장갑, 보병에 1.15배", Weakness = "망치병, 석궁병, 창병",
    };

    /// <summary>기병 정찰대: 모든 병종 중 가장 빠르고 시야가 가장 넓다.</summary>
    public static readonly UnitStats ScoutCavalry = new()
    {
        Key = "scout_cav", Name = "기병 정찰대", Class = UnitClass.Cavalry, Weapon = WeaponKind.Sword,
        Armor = ArmorType.Light, Mounted = true, Radius = CavalryRadius,
        MaxHp = 90, MoveSpeed = 10.0f,
        Damage = 6, DamageType = DamageType.Slash, AttackRange = 1.5f, AttackCooldown = 1.0f,
        SightRange = 32f, IsScout = true,
        Strength = "가장 빠름, 시야 32m, 정찰대에 1.5배", Weakness = "창병, 궁병",
    };

    public static readonly IReadOnlyList<UnitStats> All = new[]
    {
        Spearman, Swordsman, Dagger, Hammerman, Scout,
        Archer, Longbowman, Crossbowman,
        SwordCavalry, Lancer, HorseArcher, HeavyCavalry, ScoutCavalry,
    };
}
