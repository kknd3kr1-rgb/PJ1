using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 창 없이 잴 때(<see cref="BenchMode"/>) 카메라를 프레임마다 직접 그린다: -batchmode 의 출시판은 카메라를 스스로 그리지 않는다 (2026-12-29 실제 빌드로 확인).
    /// 유닛·숲·건물이 LateUpdate 에서 이번 프레임의 그리기를 모두 건 뒤여야 하므로 맨 나중에 돈다.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class BenchCamera : MonoBehaviour
    {
        public Camera Camera;

        private void LateUpdate()
        {
            if (Camera != null) Camera.Render();
        }
    }
}
