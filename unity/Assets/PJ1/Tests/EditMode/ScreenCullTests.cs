using NUnit.Framework;
using PJ1.Presentation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>화면 밖 유닛 거르기 (2026-12-29): 화면에 보이는 자리는 절대 빼지 않고, 여유 폭 밖은 뺀다.</summary>
    public class ScreenCullTests
    {
        [TestCase(40f, 45f)]
        [TestCase(20f, 45f)]
        [TestCase(12f, 45f)]
        [TestCase(12f, 100f)]
        [TestCase(20f, 270f)]
        public void 보이는_자리는_남기고_여유_밖은_뺀다(float zoom, float yaw)
        {
            var cam = new GameObject("시험 카메라").AddComponent<Camera>();
            try
            {
                cam.orthographic = true;
                cam.orthographicSize = zoom;
                cam.aspect = 16f / 9f;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 2000f;
                var turn = Quaternion.Euler(35f, yaw, 0f);
                var focus = new Vector3(120f, 5f, -80f);
                cam.transform.SetPositionAndRotation(focus - turn * Vector3.forward * 400f, turn);
                UnitRenderer.ScreenAxes(cam, UnitRenderer.ScreenMargin, out var right, out var up, out var half);
                var random = new Unity.Mathematics.Random(7);
                int seen = 0, cut = 0;
                for (int i = 0; i < 4000; i++)
                {
                    var p = (float3)focus + new float3(random.NextFloat(-150f, 150f), random.NextFloat(-5f, 9f), random.NextFloat(-150f, 150f));
                    var v = cam.WorldToViewportPoint(p);
                    bool on = UnitRenderer.OnScreen(p, right, up, half);
                    if (v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f) { seen++; Assert.That(on, $"보이는 자리 {p}"); }
                    // 화면 밖으로 나간 거리 (m)
                    float outX = math.max(-v.x, v.x - 1f) * 2f * zoom * cam.aspect, outY = math.max(-v.y, v.y - 1f) * 2f * zoom;
                    if (math.max(outX, outY) > UnitRenderer.ScreenMargin + 0.1f) { cut++; Assert.That(on, Is.False, $"화면 밖 {p}"); }
                }
                Assert.That(seen, Is.GreaterThan(50));
                Assert.That(cut, Is.GreaterThan(50));
            }
            finally { Object.DestroyImmediate(cam.gameObject); }
        }
    }
}
