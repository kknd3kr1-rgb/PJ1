using System.Collections.Generic;

namespace PJ1.Simulation
{
    /// <summary>
    /// 팀별 식량 수입 배수 (매우 어려움 AI 보너스, 사용자 결정 2026-12-27, docs/game-design.md 13-5).
    /// 저장하지 않는다: AI 난이도를 정하거나 불러올 때 <see cref="TeamAi.Difficulty"/> 가 다시 넣는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, float> _foodBonus = new Dictionary<byte, float>();

        /// <summary>팀의 밭 식량 수입 배수를 정한다 (1 이면 지운다).</summary>
        public void SetFoodBonus(byte team, float multiplier)
        {
            if (multiplier == 1f) _foodBonus.Remove(team);
            else _foodBonus[team] = multiplier;
        }

        /// <summary>팀의 밭 식량 수입 배수 (기본 1).</summary>
        public float FoodBonusOf(byte team) => _foodBonus.TryGetValue(team, out var m) ? m : 1f;
    }
}
