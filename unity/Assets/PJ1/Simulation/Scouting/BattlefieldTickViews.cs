using System.Collections.Generic;

namespace PJ1.Simulation
{
    /// <summary>
    /// 한 틱 동안 함께 쓰는 유닛 사본 (순간 멈춤 줄이기 b③, 2026-12-27).
    /// <see cref="Units"/> 는 명령 하나에도 다시 만들어지는데(8,000기면 사본 3MB), AI 가운데 위치·팀·병종·은신만 보는 곳은
    /// 이번 틱의 첫 사본을 같이 써도 결과가 같다: AI 판단 동안에는 유닛이 움직이거나 죽거나 생기지 않고 은신도 바뀌지 않는다.
    /// 명령·대상·주둔·자동 탐색처럼 판단 중에 바뀌는 값은 이 사본에서 믿지 말고 <see cref="Units"/> 를 쓴다.
    /// </summary>
    public sealed partial class Battlefield
    {
        IReadOnlyList<UnitView> _tickViews;

        /// <summary>
        /// 시험용 (b②③): false 면 지름길을 끈다 — 한 틱 사본 함께 쓰기와 주둔이 그대로인 유닛 건너뛰기 (TeamAi).
        /// 켬·끔이 같은 판을 만드는지 견준다. 게임에서는 늘 true.
        /// </summary>
        public static bool SimShortcuts = true;

        /// <summary>이번 틱에 처음 만든 사본 (위치·팀·병종·은신만 믿을 것). 틱을 넘겨 들고 있지 않는다.</summary>
        public IReadOnlyList<UnitView> UnitsThisTick()
        {
            if (!SimShortcuts) return Units();
            return _tickViews ??= Units();
        }
    }
}
