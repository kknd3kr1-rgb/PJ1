namespace PJ1.Core;

/// <summary>규칙 값의 한국어 이름 (화면 표시용).</summary>
public static class Names
{
    public static string Korean(this UnitClass c) => c switch
    {
        UnitClass.Infantry => "보병",
        UnitClass.Archer => "궁병",
        UnitClass.Cavalry => "기병",
        _ => c.ToString(),
    };

    public static string Korean(this ArmorType a) => a switch
    {
        ArmorType.Light => "경갑",
        ArmorType.Medium => "중갑",
        ArmorType.Heavy => "중장갑",
        _ => a.ToString(),
    };

    public static string Korean(this DamageType d) => d switch
    {
        DamageType.Slash => "베기",
        DamageType.Pierce => "찌르기",
        DamageType.Blunt => "둔기",
        DamageType.Bolt => "관통",
        _ => d.ToString(),
    };
}
