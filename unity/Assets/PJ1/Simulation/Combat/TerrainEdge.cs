using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 측정용 (기획 2026-12-29 "지형 이득을 받은 피해 비율"): 피해 한 건이 어떤 지형 효과를 받았는지 표시하는 비트.
    /// 피해 계산에는 쓰지 않고, 팀마다 주고받은 유닛 피해를 종류별로 더하기만 한다 (<see cref="Battlefield.TerrainDamageOf"/>).
    /// 한 건이 여러 종류에 들 수 있다.
    /// </summary>
    public static class TerrainEdge
    {
        /// <summary>공격자가 대상보다 높은 곳 (높이 보정 +).</summary>
        public const byte High = 1;
        /// <summary>공격자가 대상보다 낮은 곳 (높이 보정 -).</summary>
        public const byte Low = 2;
        /// <summary>공격자가 언덕 지킴 중 (주는 피해 ×1.4, 근접만).</summary>
        public const byte HillGuard = 4;
        /// <summary>공격자가 숲에 있고 숲 피해 보너스가 있는 병종 (단검병 ×1.3).</summary>
        public const byte ForestBlade = 8;
        /// <summary>대상이 물줄기 안 (받는 피해 ×1.15).</summary>
        public const byte Stream = 16;
        /// <summary>대상이 언덕 지킴 중 (받는 피해 ÷1.4).</summary>
        public const byte Guarded = 32;
        /// <summary>원거리 공격인데 대상이 숲에 있음 (엄폐 ×0.6).</summary>
        public const byte ForestCover = 64;
        /// <summary>공격자가 숨어 있다 덮침: 숨어 있었거나 드러난 지 <see cref="ForestStealth.AmbushCountSeconds"/> 초 안 (측정 2차, 2026-12-29).</summary>
        public const byte Ambush = 128;
        /// <summary>공격자가 대지(절벽 대지) 위. 대지 칸 종류가 아직 없어 <see cref="IsPlateau"/> 가 늘 false 다 (자리만 마련).</summary>
        public const ushort Plateau = 256;

        /// <summary>종류 수: 0 = 모든 유닛 피해, 1~9 = 비트 0~8.</summary>
        public const int Kinds = 10;

        /// <summary>팀 번호 상한 (이 수 이상인 팀은 세지 않는다).</summary>
        public const int MaxTeams = 8;

        /// <summary>표의 한 팀 몫: [준 피해 종류 Kinds] 다음 [받은 피해 종류 Kinds].</summary>
        public const int PerTeam = Kinds * 2;

        /// <summary>대지 칸인지 (측정용). 세션 5 의 절벽 대지 지도가 들어오면 그 칸 종류로 바꾼다.</summary>
        public static bool IsPlateau(in TerrainInfo terrain) => false;

        public static ushort Of(in UnitStats attacker, in TerrainInfo attackerTerrain, in TerrainInfo targetTerrain, bool attackerGuarding, bool targetGuarding, bool ambush = false)
        {
            int edge = 0;
            int diff = attackerTerrain.Elevation - targetTerrain.Elevation;
            if (diff > 0) edge |= High;
            else if (diff < 0) edge |= Low;
            if (attackerGuarding) edge |= HillGuard;
            if (attackerTerrain.Type == TerrainType.Forest && attacker.ForestDamageBonus > 1f) edge |= ForestBlade;
            if (targetTerrain.DamageTaken > 1f) edge |= Stream;
            if (targetGuarding) edge |= Guarded;
            if (attacker.IsRanged && targetTerrain.Type == TerrainType.Forest) edge |= ForestCover;
            if (ambush) edge |= Ambush;
            if (IsPlateau(attackerTerrain)) edge |= Plateau;
            return (ushort)edge;
        }

        /// <summary>피해 한 건을 표에 더한다 (유닛 대상만, 피해 적용 단계에서 한 스레드로).</summary>
        public static void Add(NativeArray<float> table, byte attackerTeam, byte targetTeam, ushort edge, float amount)
        {
            if (!table.IsCreated || amount <= 0f) return;
            if (attackerTeam < MaxTeams) AddRow(table, attackerTeam * PerTeam, edge, amount);
            if (targetTeam < MaxTeams) AddRow(table, targetTeam * PerTeam + Kinds, edge, amount);
        }

        static void AddRow(NativeArray<float> table, int at, ushort edge, float amount)
        {
            table[at] += amount;
            for (int k = 1; k < Kinds; k++)
                if ((edge & (1 << (k - 1))) != 0) table[at + k] += amount;
        }
    }

    /// <summary>한 팀이 주고받은 유닛 피해 (종류별, <see cref="TerrainEdge"/>).</summary>
    public readonly struct TerrainDamage
    {
        public readonly float[] Dealt, Taken;

        public TerrainDamage(float[] dealt, float[] taken) { Dealt = dealt; Taken = taken; }

        /// <summary>준 피해 중 이 종류의 몫 (%), 피해가 없으면 0.</summary>
        public float DealtPercent(ushort kind) => Percent(Dealt, kind);

        /// <summary>준 피해 중 이 종류의 양 (체력).</summary>
        public float DealtAmount(ushort kind) => Dealt == null ? 0f : Dealt[math.tzcnt((int)kind) + 1];

        /// <summary>받은 피해 중 이 종류의 몫 (%).</summary>
        public float TakenPercent(ushort kind) => Percent(Taken, kind);

        static float Percent(float[] row, ushort kind)
        {
            if (row == null || row[0] <= 0f) return 0f;
            int k = math.tzcnt((int)kind) + 1;
            return 100f * row[k] / row[0];
        }
    }
}
