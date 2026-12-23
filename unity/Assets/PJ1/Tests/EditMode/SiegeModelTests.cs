using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>공성 병기 3D 모델 (tools/unit-bake/siege.py, 설계 docs/game-design.md 13-11): 충차·투석기 부품과 동작이 구워져 있다.</summary>
    public class SiegeModelTests
    {
        [Test]
        public void 충차와_투석기_부품이_공성_뼈를_쓴다()
        {
            var d = UnitModelData.Shared;
            int siegeBase = 2 * d.HumanBoneCount + d.HorseBones.Length;
            Assert.GreaterOrEqual(d.Width / 3, siegeBase + 6, "공성 뼈 6개가 뼈 텍스처에 있음");
            foreach (var name in new[] { "Ram", "Catapult" })
            {
                Assert.IsTrue(d.Parts.TryGetValue(name, out var p), name + " 부품이 없음");
                Assert.AreEqual(2, p.Kind);
                Assert.AreEqual(3, p.Lods.Length);
                bool team = false;
                foreach (var lod in p.Lods)
                {
                    Assert.AreEqual(0, lod.Indices.Length % 3);
                    for (int v = 0; v < lod.Positions.Length; v++)
                    {
                        Assert.GreaterOrEqual(lod.Bones[v * 4], siegeBase, name + " 정점은 공성 뼈");
                        Assert.Less(lod.Bones[v * 4], siegeBase + 6);
                    }
                }
                foreach (var c in p.Lods[2].Colors) team |= c.a > 128;
                Assert.IsTrue(team, name + " 은 멀리서도 팀 색 면이 있음");
            }
        }

        [Test]
        public void 공성_동작이_있고_맞는_순간이_정해져_있다()
        {
            var d = UnitModelData.Shared;
            foreach (var name in new[] { "siege_roll", "catapult_deploy", "catapult_fire", "ram_hit" })
            {
                Assert.IsTrue(d.Clips.TryGetValue(name, out var c), name + " 동작이 없음");
                Assert.Greater(c.Frames, 0);
                Assert.LessOrEqual(c.Start + c.Frames, d.Rows);
            }
            Assert.AreEqual(3f, d.Clips["catapult_deploy"].Seconds, 0.01f, "쏘기 전 세우기 3초");
            Assert.That(d.Clips["catapult_fire"].Impact, Is.InRange(0.1f, 0.3f));
            Assert.That(d.Clips["ram_hit"].Impact, Is.InRange(0.5f, 0.7f));
        }
    }
}
