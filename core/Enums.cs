namespace PJ1.Core;

/// <summary>병종 대분류.</summary>
public enum UnitClass { Infantry, Archer, Cavalry }

/// <summary>방어구 등급.</summary>
public enum ArmorType { Light, Medium, Heavy }

/// <summary>공격 피해 종류. 방어구 등급과의 상성은 <see cref="CombatRules"/> 참고.</summary>
public enum DamageType { Slash, Pierce, Blunt, Bolt }

/// <summary>들고 있는 무기 (화면 표현용).</summary>
public enum WeaponKind { Spear, Sword, Dagger, Hammer, Bow, Longbow, Crossbow }

/// <summary>지형 종류. 효과는 <see cref="TerrainInfo"/> 참고.</summary>
public enum TerrainType { Field, DirtRoad, PavedRoad, Forest, Mountain, Cliff, Valley, Canyon }
