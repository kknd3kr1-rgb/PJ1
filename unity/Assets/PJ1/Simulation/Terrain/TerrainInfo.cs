using System.Collections.Generic;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>지형 종류. 효과는 <see cref="TerrainTable"/> 참고. (core/Enums.cs 와 같은 순서·값)</summary>
    public enum TerrainType : byte { Field, DirtRoad, PavedRoad, Forest, Mountain, Cliff, Valley, Canyon }

    /// <summary>
    /// 지형 칸 하나의 효과 (Burst 에서 쓸 수 있게 문자열 없는 값 묶음). 이름·설명은 <see cref="TerrainTable.Name"/>·<see cref="TerrainTable.Effects"/>.
    /// Elevation: 높이 단계 (계곡 -1, 평지와 다리 위 0, 산 1~5). 높은 쪽이 공격하면 유리하고, 높을수록 시야가 넓다.
    /// CavalrySpeed 가 0 이면 기병 통행 불가. RangedDamageTaken: 이 지형에 있는 유닛이 받는 원거리 피해 배율 (엄폐).
    /// AllowCharge: 이 지형에서 출발한 돌격 배율 적용 여부.
    /// </summary>
    public struct TerrainInfo
    {
        public TerrainType Type;
        public bool Passable;
        public int Elevation;
        public float InfantrySpeed;
        public float CavalrySpeed;
        public float RangedDamageTaken;
        public bool AllowCharge;

        /// <summary>이 칸에 있는 유닛이 받는 모든 피해 배율 (물줄기 +15%).</summary>
        public float DamageTaken;

        public TerrainInfo(TerrainType type, bool passable, int elevation, float infantrySpeed, float cavalrySpeed, float rangedDamageTaken, bool allowCharge)
        {
            Type = type;
            Passable = passable;
            Elevation = elevation;
            InfantrySpeed = infantrySpeed;
            CavalrySpeed = cavalrySpeed;
            RangedDamageTaken = rangedDamageTaken;
            AllowCharge = allowCharge;
            DamageTaken = 1f;
        }

        /// <summary>이 땅에 선 적에게는 돌격이 통하지 않는다 (숲·산, 사용자 결정 2026-12-29). 물줄기·협곡은 아니다.</summary>
        public bool SheltersFromCharge => Type == TerrainType.Forest || Type == TerrainType.Mountain;

        public float SpeedFor(bool mounted) => mounted ? CavalrySpeed : InfantrySpeed;

        /// <summary>통행 가능 여부. 기병은 기병 속도가 0 인 지형(4단계 이상 산)에 못 들어간다.</summary>
        public bool PassableFor(bool mounted) => Passable && (!mounted || CavalrySpeed > 0f);
    }

    /// <summary>지형 종류별 효과표. 밸런스 조정은 여기서 한다 (core/TerrainInfo.cs 명세).</summary>
    public static class TerrainTable
    {
        /// <summary>산의 최대 높이 단계.</summary>
        public const int MaxMountainLevel = 5;

        /// <summary>기병이 오를 수 있는 산의 최고 단계. 이보다 높으면 통행 불가.</summary>
        public const int MaxCavalryMountainLevel = 3;

        /// <summary>산에서 기병 이동 속도 배율 (-50%).</summary>
        public const float MountainCavalrySpeed = 0.5f;

        /// <summary>지형 중 가장 빠른 속도 배율 (포장도로). 길찾기 추정값에 쓴다.</summary>
        public const float MaxInfantrySpeed = 1.3f;
        public const float MaxCavalrySpeed = 1.45f;

        /// <summary>지형 종류의 기본 효과. 산은 1단계 기준 (단계별은 <see cref="Mountain"/>).</summary>
        public static TerrainInfo Of(TerrainType type)
        {
            switch (type)
            {
                case TerrainType.Field: return new TerrainInfo(type, true, 0, 1.0f, 1.0f, 1.0f, true);
                case TerrainType.DirtRoad: return new TerrainInfo(type, true, 0, 1.2f, 1.25f, 1.0f, true);
                case TerrainType.PavedRoad: return new TerrainInfo(type, true, 0, 1.3f, 1.45f, 1.0f, true);
                case TerrainType.Forest: return new TerrainInfo(type, true, 0, 0.65f, 0.4f, 0.6f, false);
                case TerrainType.Mountain: return Mountain(1);
                case TerrainType.Valley: return new TerrainInfo(type, true, -1, 0.9f, 0.9f, 1.0f, true);
                case TerrainType.Canyon: return new TerrainInfo(type, true, -1, 0.85f, 0.7f, 1.0f, false);
                default: return new TerrainInfo(TerrainType.Cliff, false, 6, 0f, 0f, 1.0f, false);
            }
        }

        /// <summary>높이 단계별 산 효과 (1~5). 4단계부터 기병 통행 불가.</summary>
        public static TerrainInfo Mountain(int level)
        {
            level = math.clamp(level, 1, MaxMountainLevel);
            float cavalry = level > MaxCavalryMountainLevel ? 0f : MountainCavalrySpeed;
            return new TerrainInfo(TerrainType.Mountain, true, level, 0.6f, cavalry, 0.85f, false);
        }

        /// <summary>칸의 효과: 산이면 높이 단계를 반영한다.</summary>
        public static TerrainInfo Cell(TerrainType type, int mountainLevel)
            => type == TerrainType.Mountain ? Mountain(mountainLevel) : Of(type);

        /// <summary>물줄기 (설계 13-12): 이동 보병 40%·기병 50%, 받는 피해 +15%, 돌격 불가. 여울은 계곡 그대로(90%), 다리 위는 100%에 평지 높이.</summary>
        public const float StreamInfantrySpeed = 0.4f, StreamCavalrySpeed = 0.5f, StreamDamageTaken = 1.15f;

        /// <summary>계곡 칸에 물 종류를 반영한다.</summary>
        public static TerrainInfo WithWater(TerrainInfo info, WaterKind water)
        {
            if (info.Type != TerrainType.Valley) return info;
            if (water == WaterKind.Stream)
            {
                info.InfantrySpeed = StreamInfantrySpeed;
                info.CavalrySpeed = StreamCavalrySpeed;
                info.DamageTaken = StreamDamageTaken;
                info.AllowCharge = false;
            }
            else if (water == WaterKind.Bridge)
            {
                info.InfantrySpeed = info.CavalrySpeed = 1f;
                info.Elevation = 0;   // 다리 위는 강가 들판과 같은 높이 (2026-12-29)
            }
            return info;
        }

        /// <summary>표시용 이름. 계곡은 물 종류(물줄기·여울·다리)까지 나눈다.</summary>
        public static string Name(TerrainInfo info, WaterKind water = WaterKind.None)
        {
            switch (info.Type)
            {
                case TerrainType.Field: return Lang.T("들판");
                case TerrainType.DirtRoad: return Lang.T("흙길");
                case TerrainType.PavedRoad: return Lang.T("돌길");
                case TerrainType.Forest: return Lang.T("숲");
                case TerrainType.Mountain: return Lang.F($"산 {info.Elevation}단계");
                case TerrainType.Valley:
                    return water == WaterKind.Stream ? Lang.T("물줄기") : water == WaterKind.Ford ? Lang.T("여울") : water == WaterKind.Bridge ? Lang.T("다리") : Lang.T("계곡");
                case TerrainType.Canyon: return Lang.T("협곡");
                default: return Lang.T("절벽");
            }
        }

        /// <summary>
        /// 표시용 효과 글 (땅에 마우스를 멈추면 나오는 설명, 2026-12-29). 숫자는 모두 규칙에서 읽는다: 규칙을 바꾸면 글도 바뀐다.
        /// 높이 효과는 평지(0단계)의 적과 싸울 때로 적는다.
        /// </summary>
        public static List<string> Effects(TerrainInfo info)
        {
            var lines = new List<string>();
            if (!info.Passable) { lines.Add(Lang.T("통행 불가")); return lines; }
            float Percent(float multiplier) => math.round(math.abs(multiplier - 1f) * 100f);

            if (info.CavalrySpeed <= 0f) lines.Add(Lang.F($"이동 속도: 보병 {info.InfantrySpeed * 100f:0}%, 기병은 오르지 못함"));
            else if (info.InfantrySpeed != 1f || info.CavalrySpeed != 1f) lines.Add(Lang.F($"이동 속도: 보병 {info.InfantrySpeed * 100f:0}%, 기병 {info.CavalrySpeed * 100f:0}%"));

            int level = info.Elevation;
            if (level > 0)
            {
                int steps = math.min(level, CombatRules.MaxRangeBonusLevels);
                lines.Add(Lang.F($"평지의 적에게 주는 피해 +{Percent(CombatRules.HeightMultiplier(level)):0}%, 받는 피해 -{Percent(CombatRules.HeightMultiplier(-level)):0}%"));
                lines.Add(Lang.F($"평지의 적을 쏘는 사거리 +{UnitCatalog.Archer.Stats.HighGroundRangeBonus * steps:0}m (장궁병 +{UnitCatalog.Longbowman.Stats.HighGroundRangeBonus * steps:0}m)"));
                lines.Add(Lang.F($"시야 +{CombatRules.SightBonusPerLevel * level * 100f:0}%"));
                lines.Add(Lang.F($"명령 없이 지키는 근접 병력: 주는 피해 +{Percent(HillGuardRules.Bonus):0}%, 받는 피해 -{Percent(1f / HillGuardRules.Bonus):0}%"));
            }
            else if (level < 0)
                lines.Add(Lang.F($"평지의 적에게 주는 피해 -{Percent(CombatRules.HeightMultiplier(level)):0}%, 받는 피해 +{Percent(CombatRules.HeightMultiplier(-level)):0}%"));

            if (info.RangedDamageTaken < 1f) lines.Add(Lang.F($"화살에 받는 피해 -{Percent(info.RangedDamageTaken):0}%"));
            if (info.DamageTaken > 1f) lines.Add(Lang.F($"모든 공격에 받는 피해 +{Percent(info.DamageTaken):0}%"));
            if (info.Type == TerrainType.Forest)
            {
                lines.Add(Lang.F($"단검병이 주는 피해 +{Percent(UnitCatalog.Dagger.Stats.ForestDamageBonus):0}%"));
                lines.Add(Lang.T("멈춰 있는 보병·정찰대는 적에게 잘 보이지 않음"));

            }
            lines.Add(info.AllowCharge ? Lang.T("기병 돌격 가능") : Lang.T("기병 돌격 불가"));
            if (info.SheltersFromCharge) lines.Add(Lang.T("이곳에 선 적에게는 돌격이 통하지 않음"));
            return lines;
        }
    }
}
