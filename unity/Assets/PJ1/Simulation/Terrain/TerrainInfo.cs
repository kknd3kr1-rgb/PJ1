using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>지형 종류. 효과는 <see cref="TerrainTable"/> 참고. (core/Enums.cs 와 같은 순서·값)</summary>
    public enum TerrainType : byte { Field, DirtRoad, PavedRoad, Forest, Mountain, Cliff, Valley, Canyon }

    /// <summary>
    /// 지형 칸 하나의 효과 (Burst 에서 쓸 수 있게 문자열 없는 값 묶음). 이름·설명은 <see cref="TerrainTable.Name"/>.
    /// Elevation: 높이 단계 (계곡 -1, 평지 0, 산 1~5). 높은 쪽이 공격하면 유리하고, 높을수록 시야가 넓다.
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

        /// <summary>물줄기 (설계 13-12): 이동 보병 40%·기병 50%, 받는 피해 +15%, 돌격 불가. 여울은 계곡 그대로(90%), 다리 위는 100%.</summary>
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
            else if (water == WaterKind.Bridge) info.InfantrySpeed = info.CavalrySpeed = 1f;
            return info;
        }

        /// <summary>표시용 이름.</summary>
        public static string Name(TerrainInfo info)
        {
            switch (info.Type)
            {
                case TerrainType.Field: return Lang.T("들판");
                case TerrainType.DirtRoad: return Lang.T("흙도로");
                case TerrainType.PavedRoad: return Lang.T("포장도로");
                case TerrainType.Forest: return Lang.T("숲");
                case TerrainType.Mountain: return Lang.F($"산 {info.Elevation}단계");
                case TerrainType.Valley: return Lang.T("계곡");
                case TerrainType.Canyon: return Lang.T("협곡");
                default: return Lang.T("절벽");
            }
        }

        /// <summary>표시용 설명.</summary>
        public static string Description(TerrainInfo info)
        {
            switch (info.Type)
            {
                case TerrainType.Field: return Lang.T("기준 지형. 기병 돌격 가능");
                case TerrainType.DirtRoad: return Lang.T("이동 속도 보병 +20%, 기병 +25%");
                case TerrainType.PavedRoad: return Lang.T("이동 속도 보병 +30%, 기병 +45%");
                case TerrainType.Forest: return Lang.T("느림(보병 65%, 기병 40%), 원거리 피해 40% 감소, 돌격 불가, 단검병 매복 +30%");
                case TerrainType.Mountain:
                    string cavalry = info.CavalrySpeed > 0f ? Lang.T("기병 50%") : Lang.T("기병 통행 불가");
                    return Lang.F($"고지대: 시야 +{info.Elevation * 10}%, 아래로 공격 시 높이 차 1단계당 피해 +10%·원거리 사거리 증가, 보병 60%·{cavalry}, 돌격 불가");
                case TerrainType.Valley: return Lang.T("저지대: 위에서 오는 공격에 취약, 넓어서 돌격 가능");
                case TerrainType.Canyon: return Lang.T("좁은 저지대 통로: 돌격 불가, 소수로 다수를 막기 좋음");
                default: return Lang.T("통행 불가");
            }
        }
    }
}
