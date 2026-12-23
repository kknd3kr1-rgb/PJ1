using System;
using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>보급 수레 3D 모델 (tools/unit-bake/cart.py, 설계 docs/game-design.md 13-2): units.bytes 에 수레·짐 부품이 구워져 있다.</summary>
    public class SupplyCartModelTests
    {
        [Test]
        public void 수레와_짐_부품이_말_뼈에_붙어_있다()
        {
            var d = UnitModelData.Shared;
            int back = 2 * d.HumanBoneCount + Array.IndexOf(d.HorseBones, "Back");
            foreach (var name in new[] { "Cart", "Cart_Load" })
            {
                Assert.IsTrue(d.Parts.TryGetValue(name, out var p), name + " 부품이 없음");
                Assert.AreEqual(2, p.Kind, name + " 은 말 뼈 부품");
                Assert.AreEqual(3, p.Lods.Length, name + " LOD 3단계");
                for (int l = 0; l < 3; l++)
                {
                    var lod = p.Lods[l];
                    Assert.Greater(lod.Indices.Length, 0);
                    Assert.AreEqual(0, lod.Indices.Length % 3);
                    for (int v = 0; v < lod.Positions.Length; v++)
                        Assert.AreEqual(back, lod.Bones[v * 4], name + " 정점은 말 Back 뼈");
                }
                // 멀리 볼수록 삼각형이 줄거나 같다
                Assert.LessOrEqual(p.Lods[2].Indices.Length, p.Lods[0].Indices.Length);
            }
        }

        [Test]
        public void 짐_덮개는_팀_색이고_수레는_말_뒤에_있다()
        {
            var d = UnitModelData.Shared;
            bool team = false;
            foreach (var c in d.Parts["Cart_Load"].Lods[2].Colors) team |= c.a > 128;
            Assert.IsTrue(team, "멀리서도 덮개가 팀 색");
            // 바퀴가 땅에 닿고(가장 낮은 점 ≈ 0), 짐칸은 말 엉덩이(z ≈ -0.71) 뒤
            float minY = float.MaxValue, minZ = float.MaxValue;
            foreach (var p in d.Parts["Cart"].Lods[0].Positions) { minY = Math.Min(minY, p.y); minZ = Math.Min(minZ, p.z); }
            Assert.That(minY, Is.InRange(-0.05f, 0.1f));
            Assert.Less(minZ, -2f);
        }
    }
}
