using NUnit.Framework;
using PJ1.Presentation;

namespace PJ1.Tests
{
    /// <summary>다리 모양 (BridgeMeshes, 설계 docs/game-design.md 13-12): 짓는 중·완성·부서짐 세 모양이 한 칸 안에 들어간다.</summary>
    public class BridgeMeshTests
    {
        [Test]
        public void 세_모양이_칸_안에_들어간다()
        {
            foreach (BridgeShape s in System.Enum.GetValues(typeof(BridgeShape)))
            {
                var mesh = BridgeMeshes.Get(s);
                Assert.Greater(BridgeMeshes.Build(s).TriangleCount, 20, s + " 삼각형");
                var b = mesh.bounds;
                // 건너는 방향(z)은 칸 앞뒤로 이어 붙으니 ±0.5 안, 옆(x)은 떠내려간 널판까지 0.7 안
                Assert.LessOrEqual(b.max.z, 0.56f, s + " 앞");
                Assert.GreaterOrEqual(b.min.z, -0.56f, s + " 뒤");
                Assert.LessOrEqual(b.extents.x, 0.7f, s + " 옆");
                Assert.LessOrEqual(b.max.y, BridgeMeshes.DeckY + 0.4f, s + " 높이");
            }
        }

        [Test]
        public void 부서진_다리는_완성보다_적게_남는다()
        {
            Assert.Less(BridgeMeshes.Build(BridgeShape.Broken).TriangleCount, BridgeMeshes.Build(BridgeShape.Built).TriangleCount);
        }
    }
}
