using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>마우스·카메라 속도 옵션 (사용자 요청 2026-12-27): 막대와 배율, 범위, 휠.</summary>
    public class CameraOptionsTests
    {
        [Test]
        public void 막대_가운데가_100퍼센트이고_다시_읽어도_같다()
        {
            Assert.That(CameraOptions.FromSlider(0.5f), Is.EqualTo(1f));
            Assert.That(CameraOptions.FromSlider(0f), Is.EqualTo(0.5f));
            Assert.That(CameraOptions.FromSlider(1f), Is.EqualTo(2f));
            for (float f = 0.5f; f < 2.01f; f += 0.05f)
            {
                float snapped = CameraOptions.Snap(f);
                Assert.That(CameraOptions.FromSlider(CameraOptions.ToSlider(snapped)), Is.EqualTo(snapped).Within(0.0001f), "가만히 두면 값이 흐르지 않음");
            }
        }

        [Test]
        public void 이상한_값은_범위_안으로()
        {
            Assert.That(CameraOptions.Snap(0f), Is.EqualTo(0.5f));
            Assert.That(CameraOptions.Snap(99f), Is.EqualTo(2f));
            Assert.That(CameraOptions.Snap(float.NaN), Is.EqualTo(1f));
        }

        [Test]
        public void 휠은_빠르기만큼_더_당기고_되돌리면_제자리()
        {
            var (pan, rotate, zoom) = (CameraOptions.Pan, CameraOptions.Rotate, CameraOptions.Zoom);
            try
            {
                CameraOptions.Set(1f, 1f, 1f);
                Assert.That(CameraOptions.ZoomStep(1f), Is.EqualTo(0.85f).Within(0.0001f));
                CameraOptions.Set(1f, 1f, 2f);
                Assert.That(CameraOptions.ZoomStep(1f), Is.EqualTo(0.7225f).Within(0.0001f));
                Assert.That(CameraOptions.ZoomStep(1f) * CameraOptions.ZoomStep(-1f), Is.EqualTo(1f).Within(0.0001f));
            }
            finally { CameraOptions.Set(pan, rotate, zoom); }
        }
    }
}
