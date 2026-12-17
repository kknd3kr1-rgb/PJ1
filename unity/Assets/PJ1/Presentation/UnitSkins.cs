using System;
using PJ1.Simulation;

namespace PJ1.Presentation
{
    // 병종 스킨: 몸은 선 그대로 두고, 머리(투구)·상의(갑옷)·하의·무기·방패·말 색을 부위별로 갈아 끼운다.
    // 게임 규칙에는 영향이 없는 화면 전용 값이다. 갑옷 모양은 병종의 갑옷 등급(경갑·중갑·중장갑) 안에서만 고를 수 있어
    // 어떤 스킨을 골라도 무거운 병종과 가벼운 병종이 화면에서 구분된다. 팀 색은 모든 상의에 남는다.

    public enum SkinHead : byte { Bare, Headband, Hood, StrawHat, Cap, Kettle, Helm, PlumedHelm }
    public enum SkinTop : byte { Tunic, Leather, Cloak, Chain, Scale, Plate, Surcoat }
    public enum SkinBottom : byte { Bare, Trousers, Tasset, Greaves }
    public enum SkinWeapon : byte
    {
        Spear, Glaive, Trident, Lance,
        Sword, Saber, ShortSword, BattleAxe,
        Dagger, TwinDaggers,
        WarHammer, Mace, Maul,
        Bow, Recurve, Longbow, Crossbow, Arbalest,
        Axe, Pickaxe,
    }
    public enum SkinShield : byte { None, Round, Kite, Square }
    public enum SkinMount : byte { Bay, Black, White, Dun }

    /// <summary>병종 하나의 스킨 (부위별 선택).</summary>
    [Serializable]
    public struct UnitSkin : IEquatable<UnitSkin>
    {
        public SkinHead Head;
        public SkinTop Top;
        public SkinBottom Bottom;
        public SkinWeapon Weapon;
        public SkinShield Shield;
        public SkinMount Mount;

        public bool Equals(UnitSkin o) => Head == o.Head && Top == o.Top && Bottom == o.Bottom && Weapon == o.Weapon && Shield == o.Shield && Mount == o.Mount;
        public override bool Equals(object obj) => obj is UnitSkin o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Head, Top, Bottom, Weapon, Shield, Mount);
    }

    /// <summary>병종마다 고를 수 있는 부위별 선택지. 첫 값이 기본 스킨이다.</summary>
    public sealed class UnitSkinOptions
    {
        public SkinHead[] Heads;
        public SkinTop[] Tops;
        public SkinBottom[] Bottoms;
        public SkinWeapon[] Weapons;
        public SkinShield[] Shields;
        public SkinMount[] Mounts;

        public UnitSkin Default => Variant(0);

        /// <summary>미리보기용 n 번째 조합: 부위마다 선택지를 조금씩 다르게 돌린다 (0 = 기본).</summary>
        public UnitSkin Variant(int n) => new()
        {
            Head = Heads[n % Heads.Length],
            Top = Tops[(n + n / 2) % Tops.Length],
            Bottom = Bottoms[(n * 3 / 2) % Bottoms.Length],
            Weapon = Weapons[n % Weapons.Length],
            Shield = Shields[n % Shields.Length],
            Mount = Mounts[n % Mounts.Length],
        };

        /// <summary>선택지 밖의 값은 그 부위의 기본값으로 바꾼다 (저장된 값이 바뀌어도 안전하게).</summary>
        public UnitSkin Sanitize(UnitSkin s) => new()
        {
            Head = Array.IndexOf(Heads, s.Head) >= 0 ? s.Head : Heads[0],
            Top = Array.IndexOf(Tops, s.Top) >= 0 ? s.Top : Tops[0],
            Bottom = Array.IndexOf(Bottoms, s.Bottom) >= 0 ? s.Bottom : Bottoms[0],
            Weapon = Array.IndexOf(Weapons, s.Weapon) >= 0 ? s.Weapon : Weapons[0],
            Shield = Array.IndexOf(Shields, s.Shield) >= 0 ? s.Shield : Shields[0],
            Mount = Array.IndexOf(Mounts, s.Mount) >= 0 ? s.Mount : Mounts[0],
        };
    }

    public static class UnitSkinCatalog
    {
        private static readonly SkinMount[] Horses = { SkinMount.Bay, SkinMount.Black, SkinMount.White, SkinMount.Dun };
        private static readonly SkinMount[] NoHorse = { SkinMount.Bay };
        private static readonly SkinShield[] NoShield = { SkinShield.None };
        private static readonly SkinShield[] Shields = { SkinShield.Round, SkinShield.Kite, SkinShield.Square };

        // 갑옷 등급별 머리·상의·하의 (가벼운 병종은 투구 없음, 중장갑은 통투구·판금만)
        private static readonly SkinHead[] LightHeads = { SkinHead.Headband, SkinHead.Bare, SkinHead.Hood };
        private static readonly SkinHead[] MediumHeads = { SkinHead.Cap, SkinHead.Kettle, SkinHead.Headband };
        private static readonly SkinHead[] HeavyHeads = { SkinHead.Helm, SkinHead.PlumedHelm };
        private static readonly SkinTop[] LightTops = { SkinTop.Tunic, SkinTop.Leather, SkinTop.Cloak };
        private static readonly SkinTop[] MediumTops = { SkinTop.Chain, SkinTop.Scale, SkinTop.Leather };
        private static readonly SkinTop[] HeavyTops = { SkinTop.Plate, SkinTop.Surcoat };
        private static readonly SkinBottom[] LightBottoms = { SkinBottom.Bare, SkinBottom.Trousers };
        private static readonly SkinBottom[] MediumBottoms = { SkinBottom.Trousers, SkinBottom.Tasset };
        private static readonly SkinBottom[] HeavyBottoms = { SkinBottom.Greaves, SkinBottom.Tasset };

        private static UnitSkinOptions Make(ArmorType armor, bool mounted, bool shield, params SkinWeapon[] weapons) => new()
        {
            Heads = armor switch { ArmorType.Light => LightHeads, ArmorType.Medium => MediumHeads, _ => HeavyHeads },
            Tops = armor switch { ArmorType.Light => LightTops, ArmorType.Medium => MediumTops, _ => HeavyTops },
            Bottoms = armor switch { ArmorType.Light => LightBottoms, ArmorType.Medium => MediumBottoms, _ => HeavyBottoms },
            Weapons = weapons,
            Shields = shield ? Shields : NoShield,
            Mounts = mounted ? Horses : NoHorse,
        };

        /// <summary>병종 번호(UnitCatalog.All 순서)별 선택지.</summary>
        public static readonly UnitSkinOptions[] ByType = Build();

        private static UnitSkinOptions[] Build()
        {
            var all = UnitCatalog.All;
            var o = new UnitSkinOptions[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i].Stats;
                SkinWeapon[] w = all[i].Key switch
                {
                    "spearman" => new[] { SkinWeapon.Spear, SkinWeapon.Glaive, SkinWeapon.Trident },
                    "swordsman" => new[] { SkinWeapon.Sword, SkinWeapon.Saber, SkinWeapon.BattleAxe },
                    "dagger" => new[] { SkinWeapon.TwinDaggers, SkinWeapon.Dagger },
                    "hammer" => new[] { SkinWeapon.WarHammer, SkinWeapon.Mace, SkinWeapon.Maul },
                    "scout" => new[] { SkinWeapon.ShortSword, SkinWeapon.Dagger },
                    "archer" => new[] { SkinWeapon.Bow, SkinWeapon.Recurve },
                    "longbow" => new[] { SkinWeapon.Longbow },
                    "crossbow" => new[] { SkinWeapon.Crossbow, SkinWeapon.Arbalest },
                    "sword_cav" => new[] { SkinWeapon.Sword, SkinWeapon.Saber },
                    "lancer" => new[] { SkinWeapon.Lance, SkinWeapon.Glaive },
                    "horse_archer" => new[] { SkinWeapon.Recurve, SkinWeapon.Bow },
                    "heavy_cav" => new[] { SkinWeapon.Mace, SkinWeapon.WarHammer },
                    "scout_cav" => new[] { SkinWeapon.Saber, SkinWeapon.ShortSword },
                    "worker" => new[] { SkinWeapon.Axe, SkinWeapon.Pickaxe },
                    _ => new[] { SkinWeapon.Spear },
                };
                o[i] = Make(s.Armor, s.Mounted, s.HasShield, w);
            }
            // 일꾼은 군인 머리 대신 밀짚모자·두건
            o[UnitCatalog.Worker.Id].Heads = new[] { SkinHead.StrawHat, SkinHead.Bare, SkinHead.Hood };
            // 정찰병·기병 정찰대는 두건이 기본
            o[UnitCatalog.Scout.Id].Heads = new[] { SkinHead.Hood, SkinHead.Headband, SkinHead.Bare };
            o[UnitCatalog.ScoutCavalry.Id].Heads = new[] { SkinHead.Hood, SkinHead.Headband, SkinHead.Bare };
            return o;
        }

        public static string Name(SkinHead v) => v switch
        {
            SkinHead.Bare => "맨머리", SkinHead.Headband => "머리띠", SkinHead.Hood => "두건", SkinHead.StrawHat => "밀짚모자",
            SkinHead.Cap => "원뿔 투구", SkinHead.Kettle => "챙 투구", SkinHead.Helm => "통투구", _ => "깃털 통투구",
        };
        public static string Name(SkinTop v) => v switch
        {
            SkinTop.Tunic => "천옷", SkinTop.Leather => "가죽 조끼", SkinTop.Cloak => "망토", SkinTop.Chain => "사슬 갑옷",
            SkinTop.Scale => "비늘 갑옷", SkinTop.Plate => "판금 갑옷", _ => "판금+겉옷",
        };
        public static string Name(SkinBottom v) => v switch
        {
            SkinBottom.Bare => "맨다리", SkinBottom.Trousers => "바지", SkinBottom.Tasset => "치마 갑옷", _ => "정강이 갑옷",
        };
        public static string Name(SkinWeapon v) => v switch
        {
            SkinWeapon.Spear => "창", SkinWeapon.Glaive => "언월도", SkinWeapon.Trident => "삼지창", SkinWeapon.Lance => "기병창",
            SkinWeapon.Sword => "직검", SkinWeapon.Saber => "곡도", SkinWeapon.ShortSword => "짧은 칼", SkinWeapon.BattleAxe => "전투 도끼",
            SkinWeapon.Dagger => "단검", SkinWeapon.TwinDaggers => "쌍단검",
            SkinWeapon.WarHammer => "전투 망치", SkinWeapon.Mace => "철퇴", SkinWeapon.Maul => "큰 메",
            SkinWeapon.Bow => "활", SkinWeapon.Recurve => "각궁", SkinWeapon.Longbow => "장궁",
            SkinWeapon.Crossbow => "석궁", SkinWeapon.Arbalest => "큰 석궁",
            SkinWeapon.Axe => "도끼", _ => "곡괭이",
        };
        public static string Name(SkinShield v) => v switch
        {
            SkinShield.None => "없음", SkinShield.Round => "둥근 방패", SkinShield.Kite => "연 방패", _ => "네모 방패",
        };
        public static string Name(SkinMount v) => v switch
        {
            SkinMount.Bay => "갈색 말", SkinMount.Black => "검은 말", SkinMount.White => "흰 말", _ => "누런 말",
        };
    }
}
