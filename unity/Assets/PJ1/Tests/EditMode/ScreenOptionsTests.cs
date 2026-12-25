using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>창 모드·해상도 목록과 만든 이 화면 (스팀 출시 준비 2026-12-25).</summary>
    public class ScreenOptionsTests
    {
        [Test]
        public void 창_크기는_모두_화면_안에_들어간다()
        {
            foreach (var display in new[] { new Vector2Int(1366, 768), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(1024, 600) })
            {
                var sizes = ScreenOptions.Sizes(display, windowed: true);
                Assert.That(sizes, Is.Not.Empty, $"{display}");
                Assert.That(sizes.All(s => s.x <= display.x && s.y < display.y), Is.True, $"{display}");
            }
        }

        [Test]
        public void 전체_화면은_화면_비율을_지키고_마지막이_화면_크기다()
        {
            foreach (var display in new[] { new Vector2Int(1920, 1080), new Vector2Int(2560, 1600), new Vector2Int(3440, 1440), new Vector2Int(1366, 768) })
            {
                var sizes = ScreenOptions.Sizes(display, windowed: false);
                Assert.That(sizes[sizes.Count - 1], Is.EqualTo(display));
                Assert.That(sizes.Distinct().Count(), Is.EqualTo(sizes.Count), "같은 크기가 두 번 나오지 않음");
                foreach (var s in sizes) Assert.That((float)s.x / s.y, Is.EqualTo((float)display.x / display.y).Within(0.02f), $"{display} 에서 {s}");
            }
        }

        [Test]
        public void 가장_가까운_크기를_고른다()
        {
            var sizes = ScreenOptions.Sizes(new Vector2Int(1920, 1080), windowed: true);
            Assert.That(sizes[ScreenOptions.Nearest(sizes, new Vector2Int(1600, 900))], Is.EqualTo(new Vector2Int(1600, 900)));
            Assert.That(ScreenOptions.Nearest(sizes, new Vector2Int(100, 100)), Is.EqualTo(0));
        }

        [Test]
        public void 만든_이_화면에_꼭_필요한_출처와_MIT_문구가_있다()
        {
            string all = string.Join("\n", Credits.Sections.Select(s => s.Title + "\n" + s.Text));
            foreach (var must in new[]
            {
                "Mapzen", "SRTM terrain data courtesy of the U.S. Geological Survey", "Copyright (c) 2026 Patch", "Copyright (c) 2026 Hugo Duprez",
                "The above copyright notice and this permission notice shall be included", "WITHOUT WARRANTY OF ANY KIND",
                "Kay Lousberg", "Quaternius", "Jonas Voland", "Cethiel", "drummyfish",
            })
                Assert.That(all, Does.Contain(must));
        }
    }
}
