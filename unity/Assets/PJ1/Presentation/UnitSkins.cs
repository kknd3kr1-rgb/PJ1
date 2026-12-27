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
            SkinHead.Bare => Lang.T("상투"), SkinHead.Headband => Lang.T("두건"), SkinHead.Hood => Lang.T("삿갓"), SkinHead.StrawHat => Lang.T("밀짚모자"),
            SkinHead.Cap => Lang.T("술 투구"), SkinHead.Kettle => Lang.T("전립"), SkinHead.Helm => Lang.T("찰갑 투구"), _ => Lang.T("깃털 찰갑 투구"),
        };
        public static string Name(SkinTop v) => v switch
        {
            SkinTop.Tunic => Lang.T("천옷"), SkinTop.Leather => Lang.T("가죽 조끼"), SkinTop.Cloak => Lang.T("덧옷"), SkinTop.Chain => Lang.T("사슬 갑옷"),
            SkinTop.Scale => Lang.T("비늘 갑옷"), SkinTop.Plate => Lang.T("판금 갑옷"), _ => Lang.T("판금+겉옷"),
        };
        public static string Name(SkinBottom v) => v switch
        {
            SkinBottom.Bare => Lang.T("맨다리"), SkinBottom.Trousers => Lang.T("바지"), SkinBottom.Tasset => Lang.T("치마 갑옷"), _ => Lang.T("정강이 갑옷"),
        };
        public static string Name(SkinWeapon v) => v switch
        {
            SkinWeapon.Spear => Lang.T("창"), SkinWeapon.Glaive => Lang.T("언월도"), SkinWeapon.Trident => Lang.T("삼지창"), SkinWeapon.Lance => Lang.T("기병창"),
            SkinWeapon.Sword => Lang.T("직검"), SkinWeapon.Saber => Lang.T("곡도"), SkinWeapon.ShortSword => Lang.T("짧은 칼"), SkinWeapon.BattleAxe => Lang.T("전투 도끼"),
            SkinWeapon.Dagger => Lang.T("단검"), SkinWeapon.TwinDaggers => Lang.T("쌍단검"),
            SkinWeapon.WarHammer => Lang.T("전투 망치"), SkinWeapon.Mace => Lang.T("철퇴"), SkinWeapon.Maul => Lang.T("큰 메"),
            SkinWeapon.Bow => Lang.T("활"), SkinWeapon.Recurve => Lang.T("각궁"), SkinWeapon.Longbow => Lang.T("장궁"),
            SkinWeapon.Crossbow => Lang.T("석궁"), SkinWeapon.Arbalest => Lang.T("큰 석궁"),
            SkinWeapon.Axe => Lang.T("도끼"), _ => Lang.T("곡괭이"),
        };
        public static string Name(SkinShield v) => v switch
        {
            SkinShield.None => Lang.T("없음"), SkinShield.Round => Lang.T("둥근 방패"), SkinShield.Kite => Lang.T("연 방패"), _ => Lang.T("네모 방패"),
        };
        public static string Name(SkinMount v) => v switch
        {
            SkinMount.Bay => Lang.T("갈색 말"), SkinMount.Black => Lang.T("검은 말"), SkinMount.White => Lang.T("흰 말"), _ => Lang.T("누런 말"),
        };
    }
}
