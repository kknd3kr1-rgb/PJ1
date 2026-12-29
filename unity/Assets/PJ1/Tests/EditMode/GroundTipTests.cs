using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>땅에 마우스를 멈추면 나오는 칸 정보가 규칙과 맞는지 (2026-12-29).</summary>
    public class GroundTipTests
    {
        [SetUp] public void 시작() => Lang.Use(Language.Korean);
        [TearDown] public void 끝() => Lang.Use(Language.Korean);

        static string Effects(TerrainInfo info) => string.Join("\n", TerrainTable.Effects(info));

        [Test]
        public void 산은_단계마다_피해_사거리_시야가_늘고_4단계부터_기병이_못_오른다()
        {
            string three = Effects(TerrainTable.Mountain(3)), five = Effects(TerrainTable.Mountain(5));
            Assert.That(three, Does.Contain("주는 피해 +30%, 받는 피해 -24%").And.Contain("사거리 +6m (장궁병 +9m)").And.Contain("시야 +30%")
                .And.Contain("화살에 받는 피해 -15%").And.Contain("보병 60%, 기병 50%").And.Contain("돌격 불가"));
            Assert.That(five, Does.Contain("주는 피해 +50%, 받는 피해 -40%").And.Contain("사거리 +8m (장궁병 +12m)").And.Contain("기병은 오르지 못함"));
            Assert.That(three, Does.Contain("근접 병력: 주는 피해 +40%, 받는 피해 -29%"));
        }

        [Test]
        public void 물줄기는_돌격이_안_되고_더_다치며_여울과_다리는_그렇지_않다()
        {
            var valley = TerrainTable.Of(TerrainType.Valley);
            string Water(WaterKind w) => TerrainTable.Name(TerrainTable.WithWater(valley, w), w) + "\n" + Effects(TerrainTable.WithWater(valley, w));
            Assert.That(Water(WaterKind.Stream), Does.StartWith("물줄기").And.Contain("보병 40%, 기병 50%").And.Contain("모든 공격에 받는 피해 +15%").And.Contain("돌격 불가"));
            Assert.That(Water(WaterKind.Ford), Does.StartWith("여울").And.Contain("보병 90%, 기병 90%").And.Contain("돌격 가능").And.Not.Contain("모든 공격"));
            Assert.That(Water(WaterKind.Bridge), Does.StartWith("다리").And.Not.Contain("이동 속도").And.Not.Contain("평지의 적").And.Contain("돌격 가능"));
        }

        [Test]
        public void 돌격_글은_모든_지형에서_규칙과_같다()
        {
            foreach (TerrainType type in Enum.GetValues(typeof(TerrainType)))
            {
                var info = TerrainTable.Of(type);
                string text = Effects(info);
                if (!info.Passable) Assert.AreEqual("통행 불가", text);
                else
                {
                    Assert.That(text, Does.Contain(info.AllowCharge ? "기병 돌격 가능" : "기병 돌격 불가"), type.ToString());
                    Assert.AreEqual(info.SheltersFromCharge, text.Contains("이곳에 선 적에게는 돌격이 통하지 않음"), type.ToString());
                }
            }
        }

        [Test]
        public void 탐색하지_않은_곳은_지형을_알려_주지_않는다()
        {
            var map = new TerrainMap(20, 20, 2f);
            map[5, 5] = TerrainType.Forest;
            using var vision = new VisionMap(map, 0);
            var hidden = GameHud.GroundTip(map, vision, new int2(5, 5));
            Assert.AreEqual("탐색하지 않은 곳", hidden.ToString());
            vision.RevealAll = true;
            StringAssert.StartsWith("숲", GameHud.GroundTip(map, vision, new int2(5, 5)).ToString());
            Assert.IsNull(GameHud.GroundTip(map, vision, new int2(-1, 3)));
        }

        [Test]
        public void 영어에_한국어가_남지_않는다()
        {
            Lang.Use(Language.English);
            foreach (TerrainType type in Enum.GetValues(typeof(TerrainType)))
                foreach (WaterKind water in Enum.GetValues(typeof(WaterKind)))
                    for (int level = 1; level <= TerrainTable.MaxMountainLevel; level++)
                    {
                        var info = TerrainTable.WithWater(TerrainTable.Cell(type, level), water);
                        string text = TerrainTable.Name(info, water) + "\n" + Effects(info);
                        Assert.IsFalse(Regex.IsMatch(text, "[가-힣]"), text);
                    }
        }
    }
}
