using System.Globalization;
using System.Reflection;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 측정용 (세션 7 제안·기획 2026-12-29 "지형 2차 측정"): 한 팀이 10·20분과 끝에 가진 식량·나무,
    /// 어려움 AI 가 산성 값을 모은 시간(분)과 산성 자리가 있던 때의 몫(%)을 표 칸으로 만든다.
    /// 산성 값 모으기는 세션 7 초안(ai-fort.patch)의 <c>TeamAi.SavesForFortress</c>·<c>TeamAi.FortressSite</c> 를 이름으로 읽는다.
    /// 그 코드가 없는 판에서는 "-" 로 적는다 (이 파일은 그 초안이 있든 없든 컴파일된다). 1분마다 한 번 본다.
    /// </summary>
    sealed class FortWatch
    {
        public const string Header = " 가진 식량 10/20분/끝 | 가진 나무 10/20분/끝 | 산성 값 모은 시간 (분) | 산성 자리 있던 때 % |";
        public const string Rule = "---|---|---|---|";
        public const string Note = "가진 식량·나무 = 그 때 팀 창고에 있던 양 (판이 먼저 끝나면 -). 산성 값 모은 시간 = 어려움 AI 가 산성 몫을 남기며 모은 분(1분마다 봄), "
            + "산성 자리 있던 때 % = 1분마다 본 때 가운데 산성 지을 자리를 찾아 둔 때의 몫. 산성 AI 코드(세션 7)가 없는 판은 -.\n";

        static readonly PropertyInfo SavesProp = typeof(TeamAi).GetProperty("SavesForFortress");
        static readonly PropertyInfo SiteProp = typeof(TeamAi).GetProperty("FortressSite");

        readonly Battlefield _field;
        readonly TeamAi _ai;
        readonly string[] _food = { "-", "-" }, _wood = { "-", "-" };
        int _samples, _saving, _site;

        public FortWatch(Battlefield field, TeamAi ai)
        {
            _field = field;
            _ai = ai;
        }

        /// <summary>틱마다 부른다 (tick = 끝난 틱 수).</summary>
        public void Observe(int tick, int ticksPerMinute)
        {
            int at = tick == 10 * ticksPerMinute ? 0 : tick == 20 * ticksPerMinute ? 1 : -1;
            if (at >= 0)
            {
                var e = _field.EconomyOf(_ai.Team);
                _food[at] = e.Food.ToString("0", CultureInfo.InvariantCulture);
                _wood[at] = e.Wood.ToString("0", CultureInfo.InvariantCulture);
            }
            if (tick % ticksPerMinute != 0) return;
            _samples++;
            if (SavesProp?.GetValue(_ai) is bool saving && saving) _saving++;
            if (SiteProp?.GetValue(_ai) is float2) _site++;   // float2? 는 값이 있을 때만 float2 로 상자에 담긴다
        }

        public string Cells()
        {
            var e = _field.EconomyOf(_ai.Team);
            string saving = SavesProp == null ? "-" : _saving.ToString(CultureInfo.InvariantCulture);
            string site = SiteProp == null ? "-" : (100.0 * _site / System.Math.Max(1, _samples)).ToString("0", CultureInfo.InvariantCulture);
            return $" {_food[0]}/{_food[1]}/{e.Food:0} | {_wood[0]}/{_wood[1]}/{e.Wood:0} | {saving} | {site} |";
        }
    }
}
