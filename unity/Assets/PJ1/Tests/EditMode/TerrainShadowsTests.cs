using System.Collections.Generic;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>구운 그림자 (R6): 여러 프레임에 나눠 굽기가 한 번에 굽기·맵 전체 굽기와 같은 그림을 내는지.</summary>
    public class TerrainShadowsTests
    {
        const int N = 80;

        static TerrainMap Map()
        {
            var map = new TerrainMap(N, N, 2f, TerrainType.Field);
            for (int y = 30; y < 44; y++)
                for (int x = 20; x < 32; x++) map[x, y] = TerrainType.Forest;
            return map;
        }

        /// <summary>한쪽에 10m 언덕이 있는 땅.</summary>
        static NativeArray<float> Corner()
        {
            var c = new NativeArray<float>((N + 1) * (N + 1), Allocator.Persistent);
            for (int y = 0; y <= N; y++)
                for (int x = 0; x <= N; x++)
                    c[y * (N + 1) + x] = math.max(0f, 10f - math.distance(new float2(x, y), new float2(34, 52)));
            return c;
        }

        static readonly List<float3> Buildings = new() { new float3(-6f, -4f, 6f), new float3(30f, -40f, 4f), new float3(-70f, 70f, 5f) };

        static void Finish(TerrainShadows s, NativeArray<float> corner)
        {
            for (int i = 0; i < 200 && s.Pending > 0; i++) s.Tick(corner, null);
            Assert.That(s.Pending, Is.EqualTo(0), "줄이 다 비워짐");
        }

        static int Differences(TerrainShadows a, TerrainShadows b)
        {
            var pa = a.Texture.GetPixelData<byte>(0); var pb = b.Texture.GetPixelData<byte>(0);
            Assert.That(pa.Length, Is.EqualTo(pb.Length));
            int n = 0;
            for (int i = 0; i < pa.Length; i++) if (pa[i] != pb[i]) n++;
            return n;
        }

        [Test]
        public void 나눠_구운_그림자는_한_번에_구운_것과_같다()
        {
            var map = Map();
            var corner = Corner();
            var once = new TerrainShadows(map); var spread = new TerrainShadows(map); var whole = new TerrainShadows(map); var bare = new TerrainShadows(map);
            try
            {
                bare.BakeAll(corner, null);

                once.BakeAll(corner, null);
                once.CheckBuildings(corner, null, () => Buildings);
                Assert.That(once.Pending, Is.EqualTo(0), "Tick 을 안 부르면 그 자리에서 굽는다 (촬영 도구)");
                Assert.That(Differences(once, bare), Is.GreaterThan(0), "건물 그림자가 생김");

                spread.BakeAll(corner, null);
                spread.Tick(corner, null);
                spread.CheckBuildings(corner, null, () => Buildings);
                Assert.That(spread.Pending, Is.EqualTo(3), "건물마다 한 줄");
                Assert.That(Differences(spread, bare), Is.EqualTo(0), "줄만 세우고 아직 안 구움");
                Finish(spread, corner);
                Assert.That(Differences(spread, once), Is.EqualTo(0), "나눠 굽기 = 한 번에 굽기");

                whole.CheckBuildings(corner, null, () => Buildings);
                whole.BakeAll(corner, null);
                Assert.That(Differences(once, whole), Is.EqualTo(0), "둘레만 굽기 = 맵 전체 굽기");

                // 건물이 모두 사라지면 그림자도 지워진다
                spread.CheckBuildings(corner, null, () => new List<float3>());
                Finish(spread, corner);
                Assert.That(Differences(spread, bare), Is.EqualTo(0), "사라진 건물 그림자가 지워짐");
            }
            finally { once.Dispose(); spread.Dispose(); whole.Dispose(); bare.Dispose(); corner.Dispose(); }
        }

        [Test]
        public void 굽는_중에_땅이_바뀌거나_치워도_안전하고_같은_줄은_한_번만_선다()
        {
            var corner = Corner();
            var s = new TerrainShadows(Map());
            try
            {
                s.Tick(corner, null);
                var rect = new UnityEngine.RectInt(10, 10, 4, 4);
                s.BakeChanged(rect, corner, null);
                s.BakeChanged(rect, corner, null);
                Assert.That(s.Pending, Is.EqualTo(1));
                s.Tick(corner, null);
                Assert.DoesNotThrow(() => { corner[0] = 3f; }, "작업 스레드는 베낀 높이를 읽는다");
            }
            finally { s.Dispose(); corner.Dispose(); }
        }
    }
}
