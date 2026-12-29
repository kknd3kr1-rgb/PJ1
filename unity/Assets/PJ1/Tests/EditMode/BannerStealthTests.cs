using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>적 부대 깃발은 숲에 숨은 병사를 세지 않는다 (2026-12-29: 깃발이 매복 자리를 알려 주지 않게).</summary>
    public class BannerStealthTests
    {
        [Test]
        public void 숨은_적은_드러날_때까지_깃발에_세지_않는다()
        {
            var map = new TerrainMap(80, 80, 2f);
            map.Fill(30, 30, 50, 50, TerrainType.Forest);
            using var field = new Battlefield(map);
            using var vision = new VisionMap(map, 1) { RevealAll = true };   // 칸은 모두 보인다: 숨음만 가린다
            var hidden = field.Spawn(UnitCatalog.Scout, 0, float2.zero);
            var open = field.Spawn(UnitCatalog.Spearman, 0, new float2(-60f, -60f));
            field.Stop(new[] { hidden, open });
            Assert.That(SquadBanners.Seen(field, hidden, 1, vision), Is.True, "숨기 전");

            ScoutHelpers.Run(field, 3f);
            Assert.That(field.StealthOf(hidden).Concealed, Is.True);
            Assert.That(SquadBanners.Seen(field, hidden, 1, vision), Is.False, "숨은 적");
            Assert.That(SquadBanners.Seen(field, open, 1, vision), Is.True, "숲 밖의 적");

            var close = field.Spawn(UnitCatalog.Spearman, 1, new float2(ForestStealth.RevealRange - 1.5f, 0f));
            field.Stop(new[] { close });
            ScoutHelpers.Run(field, 0.5f);
            Assert.That(SquadBanners.Seen(field, hidden, 1, vision), Is.True, "가까이 가서 드러남");
        }

        [Test]
        public void 보이지_않는_칸의_적은_세지_않는다()
        {
            var map = new TerrainMap(80, 80, 2f);
            using var field = new Battlefield(map);
            using var vision = new VisionMap(map, 1);
            var enemy = field.Spawn(UnitCatalog.Spearman, 0, float2.zero);
            Assert.That(SquadBanners.Seen(field, enemy, 1, vision), Is.False);
        }
    }
}
