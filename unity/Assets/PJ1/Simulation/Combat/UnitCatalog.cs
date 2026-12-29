using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 전체 병종 목록과 수치 (core/UnitCatalog.cs 명세). 밸런스 조정은 이 파일에서 한다.
    /// 설계 의도는 docs/game-design.md 참고. 병종 번호(<see cref="UnitType.Id"/>)는 <see cref="All"/> 순서.
    /// </summary>
    public static class UnitCatalog
    {
        private const float CavalryRadius = 0.45f;

        private delegate void Tweak(ref UnitStats s);

        private static UnitType Make(int id, string key, string name, UnitStats stats, Tweak tweak, string strength, string weakness)
        {
            tweak?.Invoke(ref stats);
            return new UnitType(id, key, name, stats, strength, weakness);
        }

        // ── 보병 ──────────────────────────────────────────────
        // 이동 속도는 병종마다 모두 다르다 (사용자 결정 2026-12-17): 무기·갑옷이 가벼울수록 빠르다.
        // 보병: 정찰병 5.5 > 단검 5.0 > 검 3.9 > 궁 3.8 > 일꾼 3.7 > 창 3.6 > 장궁 3.5 > 망치 3.4 > 석궁 3.3
        // 기병: 정찰대 10 > 기마궁수 8.5 > 창기병 8.0 > 기병(검) 7.5 > 중갑기병 6.0. 여러 병종이 함께 움직이면 가장 느린 병종에 맞춘다.

        // 기본 피해를 올리고 기병 배율을 낮춰, 기병 상대 초당 피해는 이전(11×2.2/1.4초)과 같게 두고 보병전만 보강 (2026-12-13)
        public static readonly UnitType Spearman = Make(0, "spearman", "창병",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Spear, ArmorType.Medium, 120, 3.6f, 15, DamageType.Pierce, 1.8f, 1.2f),
            (ref UnitStats s) =>
            {
                s.ClassBonus = new float3(1f, 1f, 1.4f);
                s.BracesAgainstCharge = true;
            },
            "기병에 1.4배 피해, 돌격 무효, 경갑 보병에 강함", "검병, 망치병, 궁병");

        public static readonly UnitType Swordsman = Make(1, "swordsman", "검병",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Sword, ArmorType.Medium, 130, 3.9f, 13, DamageType.Slash, 1.2f, 1.1f),
            (ref UnitStats s) =>
            {
                s.HasShield = true;
                s.ClassBonus = new float3(1.25f, 1f, 1f);
                s.RangedDefense = 0.5f;
            },
            "보병전에 강함, 방패로 원거리 피해 절반", "중갑기병, 망치병");

        // 체력 95: 궁병 화살 7발 (궁병 피해 상향 후에도 궁병을 잡는 역할 유지)
        public static readonly UnitType Dagger = Make(2, "dagger", "단검병",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Dagger, ArmorType.Light, 95, 5.0f, 8, DamageType.Slash, 1.0f, 0.6f),
            (ref UnitStats s) =>
            {
                s.ClassBonus = new float3(1f, 1.8f, 1f);
                s.ForestDamageBonus = 1.3f;
            },
            "빠름, 궁병에 1.8배, 숲에서 매복 +30%", "기병, 중장갑");

        public static readonly UnitType Hammerman = Make(3, "hammer", "망치병",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Hammer, ArmorType.Medium, 125, 3.4f, 22, DamageType.Blunt, 1.3f, 1.5f),
            (ref UnitStats s) => s.ArmorBonus = new float3(0.75f, 1f, 1f),   // 무거운 망치는 날랜 경갑을 잘 못 맞힌다
            "둔기: 중장갑에 1.6배, 검병에 강함", "궁병, 경갑(피해 60%)");

        /// <summary>보병 정찰병: 보병 중 가장 빠르고(그래도 어떤 기병보다 느림) 시야가 넓다. 숲에서 덜 느려진다.</summary>
        // 피해 5→3 (사용자 결정 2026-12-17): 같은 비용으로 떼로 뽑으면 모든 병종을 이기던 것을 막음 (docs/balance-log.md)
        public static readonly UnitType Scout = Make(4, "scout", "정찰병",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Dagger, ArmorType.Light, 60, 5.5f, 3, DamageType.Slash, 1.0f, 1.0f),
            (ref UnitStats s) =>
            {
                s.SightRange = 28f;
                s.IsScout = true;
                s.ForestSpeed = 0.85f;
            },
            "보병 중 가장 빠름, 시야 28m, 숲에서 덜 느려짐, 정찰대에 1.5배", "거의 모든 전투 병종");

        // ── 궁병 ──────────────────────────────────────────────

        public static readonly UnitType Archer = Make(5, "archer", "궁병",
            UnitStats.Base(UnitClass.Archer, WeaponKind.Bow, ArmorType.Light, 70, 3.8f, 15, DamageType.Pierce, 14f, 1.3f),
            (ref UnitStats s) =>
            {
                s.SightRange = 16f;
                s.ProjectileSpeed = 22f;
            },
            "빠른 연사, 방패 없는 느린 보병에 강함", "단검병, 기병, 방패");

        public static readonly UnitType Longbowman = Make(6, "longbow", "장궁병",
            UnitStats.Base(UnitClass.Archer, WeaponKind.Longbow, ArmorType.Light, 75, 3.5f, 20, DamageType.Pierce, 20f, 2.2f),
            (ref UnitStats s) =>
            {
                s.SightRange = 22f;
                s.ProjectileSpeed = 25f;
                s.HighGroundRangeBonus = 3f;
            },
            "최장 사거리, 고지대 사거리 보너스 큼, 기마궁수에 강함", "단검병, 기병, 방패");

        public static readonly UnitType Crossbowman = Make(7, "crossbow", "석궁병",
            UnitStats.Base(UnitClass.Archer, WeaponKind.Crossbow, ArmorType.Medium, 85, 3.3f, 24, DamageType.Bolt, 12f, 3.0f),
            (ref UnitStats s) =>
            {
                s.SightRange = 14f;
                s.ProjectileSpeed = 35f;
                s.ArmorBonus = new float3(1f, 1f, 1.6f);   // 관통 1.4 × 1.6 ≈ 중장갑에 2.2배
            },
            "관통: 중장갑에 2.2배 (중갑기병 잡이)", "느린 장전, 짧은 사거리, 단검병");

        // ── 기병 ──────────────────────────────────────────────

        public static readonly UnitType SwordCavalry = Make(8, "sword_cav", "기병(검)",
            UnitStats.Base(UnitClass.Cavalry, WeaponKind.Sword, ArmorType.Medium, 160, 7.5f, 13, DamageType.Slash, 1.5f, 1.1f),
            (ref UnitStats s) =>
            {
                s.HasShield = true;
                s.Mounted = true;
                s.Radius = CavalryRadius;
                s.ClassBonus = new float3(1f, 1.6f, 1f);
                s.RangedDefense = 0.6f;
            },
            "빠름, 궁병에 1.6배, 방패", "창병");

        public static readonly UnitType Lancer = Make(9, "lancer", "창기병",
            UnitStats.Base(UnitClass.Cavalry, WeaponKind.Spear, ArmorType.Medium, 150, 8.0f, 12, DamageType.Pierce, 2.0f, 1.6f),
            (ref UnitStats s) =>
            {
                s.Mounted = true;
                s.Radius = CavalryRadius;
                s.ChargeMultiplier = 3.0f;
            },
            "돌격 첫 타 3배", "창병, 숲·산·협곡(돌격 불가)");

        public static readonly UnitType HorseArcher = Make(10, "horse_archer", "기마궁수",
            UnitStats.Base(UnitClass.Cavalry, WeaponKind.Bow, ArmorType.Light, 110, 8.5f, 10, DamageType.Pierce, 12f, 1.2f),
            (ref UnitStats s) =>
            {
                s.Mounted = true;
                s.Radius = CavalryRadius;
                s.SightRange = 15f;
                s.ProjectileSpeed = 22f;
            },
            "전투 병종 중 가장 빠름, 기동 원거리, 느린 보병에 강함", "창병, 장궁병, 근접 기병");

        public static readonly UnitType HeavyCavalry = Make(11, "heavy_cav", "중갑기병",
            UnitStats.Base(UnitClass.Cavalry, WeaponKind.Hammer, ArmorType.Heavy, 170, 6.0f, 13, DamageType.Blunt, 1.5f, 1.6f),
            (ref UnitStats s) =>
            {
                s.Mounted = true;
                s.Radius = CavalryRadius;
                s.ClassBonus = new float3(1.15f, 1f, 1f);
            },
            "최고 체력·중장갑, 보병에 1.15배", "망치병, 석궁병, 창병");

        /// <summary>기병 정찰대: 모든 병종 중 가장 빠르고 시야가 가장 넓다.</summary>
        // 피해 6→4 (사용자 결정 2026-12-17, 정찰병과 같은 이유)
        public static readonly UnitType ScoutCavalry = Make(12, "scout_cav", "기병 정찰대",
            UnitStats.Base(UnitClass.Cavalry, WeaponKind.Sword, ArmorType.Light, 90, 10.0f, 4, DamageType.Slash, 1.5f, 1.0f),
            (ref UnitStats s) =>
            {
                s.Mounted = true;
                s.Radius = CavalryRadius;
                s.SightRange = 32f;
                s.IsScout = true;
            },
            "가장 빠름, 시야 32m, 정찰대에 1.5배", "창병, 궁병");

        // ── 일꾼 ──────────────────────────────────────────────

        /// <summary>일꾼: 건물·길 자리 반경 안에 있으면 저절로 짓는다 (사용자 결정 2026-12-16). 싸움은 거의 못 한다.</summary>
        // 피해 3→2 (2026-12-17): 정찰병 피해를 3 으로 낮춰도 일꾼이 가장 약하도록
        public static readonly UnitType Worker = Make(13, "worker", "일꾼",
            UnitStats.Base(UnitClass.Infantry, WeaponKind.Dagger, ArmorType.Light, 50, 3.7f, 2, DamageType.Slash, 1.0f, 1.2f),
            null,
            "건물·길 자리 반경 안에 있으면 저절로 짓는다", "모든 전투 병종");

        /// <summary>전체 병종. 순서 = 병종 번호.</summary>
        public static readonly IReadOnlyList<UnitType> All = new[]
        {
            Spearman, Swordsman, Dagger, Hammerman, Scout,
            Archer, Longbowman, Crossbowman,
            SwordCavalry, Lancer, HorseArcher, HeavyCavalry, ScoutCavalry,
            Worker,
        };

        /// <summary>잡에서 병종 번호로 능력치를 찾는 표 (부르는 쪽이 Dispose).</summary>
        public static NativeArray<UnitStats> CreateStatsTable(Allocator allocator)
        {
            var table = new NativeArray<UnitStats>(All.Count, allocator);
            for (int i = 0; i < All.Count; i++) table[i] = All[i].Stats;
            return table;
        }

        /// <summary>키로 병종 찾기 (없으면 예외).</summary>
        public static UnitType ByKey(string key)
        {
            foreach (var t in All)
                if (t.Key == key) return t;
            throw new ArgumentException($"없는 병종 키: {key}", nameof(key));
        }
    }
}
