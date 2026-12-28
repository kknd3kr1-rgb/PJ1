using System.Linq;
using NUnit.Framework;
using PJ1.Presentation;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>첫 화면 뒤 장면: 길·산·마을이 겹치지 않고, 카메라가 맵 밖을 보지 않고, 같은 길을 이어서 도는지.</summary>
    public class MenuSceneTests
    {
        [Test]
        public void 산성_자리에_산성을_지을_수_있다()
        {
            var map = MenuSceneMap.Create();
            var type = BuildingCatalog.Fortress;
            foreach (var c in EconomyRules.FootprintCells(map, MenuSceneMap.Fort, type.Radius))
                Assert.IsTrue(EconomyRules.MountainBuildable(map.MountainLevelAt(c.x, c.y), type.MinMountainLevel, c.Equals(map.CellOf(MenuSceneMap.Fort))), $"{c}");
        }

        [Test]
        public void 길은_산과_물과_마을을_지나지_않고_이어진다()
        {
            var map = MenuSceneMap.Create();
            var before = MenuSceneMap.Road(0f);
            for (float d = 0f; d <= MenuSceneMap.RoadLength + 1f; d += 0.5f)
            {
                var (p, f) = MenuSceneMap.Road(d);
                Assert.Less(math.distance(p, before.Position), 0.7f, $"{d}m 에서 끊김");
                Assert.Greater(math.dot(f, before.Forward), 0.98f, $"{d}m 에서 방향이 튐");
                before = (p, f);
                foreach (float side in new[] { -2.4f, 0f, 2.4f })
                {
                    var type = map.TypeAt(p + new float2(f.y, -f.x) * side);
                    Assert.IsTrue(type is TerrainType.DirtRoad or TerrainType.Field, $"{d}m 길 옆이 {type}");
                }
                foreach (var b in MenuSceneMap.Village) Assert.Greater(math.distance(p, b.At), 4f + 2.4f, $"{b.Kind} 에 닿음");
            }
        }

        [Test]
        public void 두_무리는_서로_닿지_않고_낮은_품질은_절반쯤이다()
        {
            var march = MenuSceneMap.March(2);
            Assert.That(march.Count, Is.InRange(120, 400));
            Assert.That(MenuSceneMap.March(0).Count, Is.InRange(march.Count * 0.4f, march.Count * 0.6f));
            var spots = march.Select(m => ((m.Along % MenuSceneMap.RoadLength) + MenuSceneMap.RoadLength) % MenuSceneMap.RoadLength).OrderBy(x => x).ToList();
            var gaps = spots.Zip(spots.Skip(1), (a, b) => b - a).Append(spots[0] + MenuSceneMap.RoadLength - spots[^1]).OrderByDescending(x => x).ToList();
            Assert.Greater(gaps[1], 15f, "두 무리 사이가 두 곳 다 비어 있어야 한다");
        }

        [Test]
        public void 카메라는_맵_안만_보고_한_바퀴_뒤_제자리다([Values(16f / 9f, 21f / 9f, 32f / 9f)] float aspect)
        {
            float half = MenuSceneMap.Cells * MenuSceneMap.Cell * 0.5f, sin = math.sin(math.radians(35f));
            for (float t = 0f; t < MenuSceneMap.CameraSeconds; t += 1f)
            {
                var (focus, size) = MenuSceneMap.Camera(t);
                foreach (float u in new[] { -1f, 1f })
                    foreach (float v in new[] { -1f, 1f })
                    {
                        var corner = focus + MenuSceneMap.At(u * size * aspect, v * size / sin);
                        Assert.Less(math.cmax(math.abs(corner)), half, $"{t}초 {aspect:F2}");
                    }
            }
            Assert.Less(math.distance(MenuSceneMap.Camera(0f).Focus, MenuSceneMap.Camera(MenuSceneMap.CameraSeconds).Focus), 0.01f);
        }

        [Test]
        public void 산성은_늘_화면_안에_다_보인다()
        {
            float sin = math.sin(math.radians(35f)), cos = math.cos(math.radians(35f)), r = MenuSceneMap.FortRadius + 2f;
            for (float t = 0f; t < MenuSceneMap.CameraSeconds; t += 1f)
            {
                var (focus, size) = MenuSceneMap.Camera(t);
                var s = MenuSceneMap.ToScreen(MenuSceneMap.Fort - focus);
                Assert.Less((s.y + r) * sin + (10f + 6f - 2f) * cos, size, $"{t}초: 뒤쪽 문루가 위에서 잘림");   // 꼭대기 10m + 문루 6m, 화면 가운데 높이 2m
                Assert.Less(s.x + r, size * 16f / 9f, $"{t}초: 오른쪽에서 잘림");
            }
        }

        [Test]
        public void 그늘은_단추_자리를_가리고_오른쪽은_그대로다()
        {
            Assert.AreEqual(MenuScene.ShadeAlpha, MenuScene.ShadeAt(0.2f), 1e-3f);
            Assert.AreEqual(0f, MenuScene.ShadeAt(0.7f), 1e-3f);
        }

        [Test]
        public void 장면이_끈_카메라_조작은_판이_시작되면_다시_켜진다()
        {
            var cam = new GameObject("카메라").AddComponent<Camera>();
            var rts = cam.gameObject.AddComponent<RtsCameraController>();
            rts.enabled = false;   // MenuScene.Build 가 메뉴에서 꺼 둔다
            var game = PlayGame.Create(new PlaySession.Options { Seed = 5, Teams = 2, MapCells = 200, UnitsPerTeam = 0 }, cam);
            try
            {
                PresentationBootstrap.Begin(game);
                Assert.IsTrue(rts.enabled, "화면 넘기기·줌·회전이 막힘");
            }
            finally
            {
                game.Session.Dispose();   // 에디터 시험에서는 OnDestroy 가 돌지 않는다
                UnityEngine.Object.DestroyImmediate(game.gameObject);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
            }
        }

        [Test]
        public void 배경_무대는_진행_중인_판이_아니다()
        {
            var stage = PlayGame.ForScene(new Battlefield(MenuSceneMap.Create()));
            try
            {
                Assert.AreNotSame(stage, PlayGame.Current);
                Assert.IsNotNull(stage.Battlefield);
            }
            finally
            {
                stage.Battlefield.Dispose();   // 에디터 시험에서는 OnDestroy 가 돌지 않는다
                UnityEngine.Object.DestroyImmediate(stage.gameObject);
            }
        }
    }
}
