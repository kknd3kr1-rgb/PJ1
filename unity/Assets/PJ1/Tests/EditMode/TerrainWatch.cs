using System.Globalization;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (기획 2026-12-29 "지형 이득을 받은 피해 비율"): 판이 끝날 때 한 팀이 주고받은 유닛 피해 가운데 지형 효과를 받은 몫을 표 칸으로 만든다.
    /// 수는 <see cref="Battlefield.TerrainDamageOf"/> 가 피해 적용 단계에서 센 것을 읽기만 한다.
    /// </summary>
    static class TerrainWatch
    {
        public const string Header = " 높은 대기 | 준 피해 지형 % 높은 곳/낮은 곳/언덕 지킴/숲 단검/물속 적 | 받은 피해 지형 % 높은 적/낮은 적/언덕 지킴 중/숲 엄폐/물속 | 매복 피해 (준 피해 중 %) | 대지 위 준 피해 % |";
        public const string Rule = "---|---|---|---|---|";
        public const string Note = "높은 대기 = 어려움 AI 가 첫 공격·단계 전진 대기 자리를 둘레 30m 의 높은 산 칸으로 옮겨 부대를 보낸 횟수. "
            + "지형 % = 유닛에게 실제로 들어간 피해(넘친 몫 뺌, 건물 뺌) 가운데 그 지형 효과를 받은 몫. 한 건이 여러 칸에 들 수 있다. "
            + "높은 곳/낮은 곳 = 공격자가 대상보다 높음/낮음, 언덕 지킴 = 공격자가 언덕 지킴 중(근접), 숲 단검 = 숲에서 숲 피해 보너스 병종이 침, 물속 = 대상이 물줄기 안, "
            + "언덕 지킴 중 = 맞은 쪽이 언덕 지킴 중, 숲 엄폐 = 숲에 있는 대상을 원거리로 침. "
            + "매복 피해 = 숲에 숨어 있던 유닛이 숨어 있는 동안과 드러난 뒤 3초(ForestStealth.AmbushCountSeconds) 안에 준 피해(체력)와 그 몫. "
            + "대지 위 = 공격자가 대지 칸에 서서 준 피해의 몫 (대지 칸 종류가 아직 없어 늘 0, TerrainEdge.IsPlateau). 판을 불러오면 0부터 센다.\n";

        public static string Cells(Battlefield field, byte team, int highHolds)
        {
            var d = field.TerrainDamageOf(team);
            string P(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
            return $" {highHolds} | {P(d.DealtPercent(TerrainEdge.High))}/{P(d.DealtPercent(TerrainEdge.Low))}/{P(d.DealtPercent(TerrainEdge.HillGuard))}/{P(d.DealtPercent(TerrainEdge.ForestBlade))}/{P(d.DealtPercent(TerrainEdge.Stream))}"
                   + $" | {P(d.TakenPercent(TerrainEdge.High))}/{P(d.TakenPercent(TerrainEdge.Low))}/{P(d.TakenPercent(TerrainEdge.Guarded))}/{P(d.TakenPercent(TerrainEdge.ForestCover))}/{P(d.TakenPercent(TerrainEdge.Stream))} |"
                   + $" {d.DealtAmount(TerrainEdge.Ambush):0} ({P(d.DealtPercent(TerrainEdge.Ambush))}) | {P(d.DealtPercent(TerrainEdge.Plateau))} |";
        }
    }
}
