using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>큰 전투 가독성 (2026-12-29 점검): 체력 막대가 무리를 덮지 않고, 갈라진 부대의 깃발이 빈 땅에 서지 않는다.</summary>
    public class ReadabilityTests
    {
        static List<float2> Block(float2 at, int count) => Enumerable.Range(0, count).Select(i => at + new float2(i % 5 - 2, i / 5 - 1)).ToList();
        static float2 Mean(List<float2> p) => p.Aggregate((a, b) => a + b) / p.Count;

        [Test]
        public void 체력_막대는_기본_줌에서_한_명_폭을_넘지_않는다()
        {
            foreach (float zoom in new[] { 40f, 30f, 20f, 12f })
            {
                var size = SelectionRenderer.BarPixels(zoom);
                Assert.That(size.x, Is.LessThanOrEqualTo(540f / zoom), $"줌 {zoom}: 1m 의 픽셀보다 좁다");
                Assert.That(size.x, Is.InRange(10f, 26f));
            }
            Assert.That(SelectionRenderer.BarPixels(12f), Is.EqualTo(new Vector2(26f, 4f)), "가까이 보면 예전 크기");
        }

        [Test]
        public void 많이_고르면_다친_유닛의_막대만_그린다()
        {
            Assert.That(SelectionRenderer.ShowBar(1, 1f), "적게 고르면 모두");
            Assert.That(SelectionRenderer.ShowBar(SelectionRenderer.CrowdedCount, 1f), Is.False);
            Assert.That(SelectionRenderer.ShowBar(200, 0.5f), "다친 유닛은 늘");
        }

        [Test]
        public void 모인_부대의_깃발은_평균_자리에_둔다()
        {
            var p = Block(new float2(10f, 5f), 40);
            Assert.That(SquadBanners.Clump(p, Mean(p), null), Is.Null);
        }

        [Test]
        public void 갈라진_부대의_깃발은_큰_덩어리_위에_선다()
        {
            var p = Block(new float2(-30f, 0f), 25);
            p.AddRange(Block(new float2(30f, 0f), 15));
            var at = SquadBanners.Clump(p, Mean(p), null);
            Assert.That(at.HasValue);
            Assert.That(math.distance(at.Value, new float2(-30f, 0f)), Is.LessThan(3f));
        }

        [Test]
        public void 비슷한_두_덩어리_사이를_오가지_않는다()
        {
            var left = new float2(-30f, 0f); var right = new float2(30f, 0f);
            var p = Block(left, 21);
            p.AddRange(Block(right, 19));
            Assert.That(math.distance(SquadBanners.Clump(p, Mean(p), right).Value, right), Is.LessThan(3f), "조금 적어도 지난 덩어리에 머문다");
            var few = Block(left, 30);
            few.AddRange(Block(right, 10));
            Assert.That(math.distance(SquadBanners.Clump(few, Mean(few), right).Value, left), Is.LessThan(3f), "많이 줄면 옮긴다");
        }
    }
}
