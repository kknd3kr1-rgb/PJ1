using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>
    /// 연습 미션의 고정 시드 (docs/tutorial-missions.md "고정 시드 고르기"): 고른 시드의 땅에 미션의 건물이 서고, 투석기가 산성을 쏠 자리까지 걸어간다.
    /// 맵 만들기가 바뀌어 여기가 실패하면 PJ1_TUTORIAL_SEEDS=1 로 다시 골라 <see cref="TutorialMaps.Seeds"/> 를 고친다.
    /// </summary>
    public class TutorialSeedTests
    {
        [Test]
        public void 시작_지점이_실제_판과_같다()
        {
            using var session = new PlaySession(new PlaySession.Options { MapCells = TutorialMaps.Cells, Economy = false });
            Assert.That(math.distance(session.StartOf(0), TutorialMaps.Start), Is.LessThan(0.01f));
        }

        [Test]
        public void 고른_시드의_땅이_조건에_맞는다([Values(1, 2, 3, 4)] int mission)
            => Assert.That(TutorialMaps.Problem(mission, TutorialMaps.Create(mission, TutorialMaps.Seeds[mission - 1])), Is.Null);

        [Test]
        public void 미션_건물을_게임_규칙으로_지을_수_있다([Values(2, 3)] int mission)
        {
            using var field = new Battlefield(TutorialMaps.Create(mission, TutorialMaps.Seeds[mission - 1]));
            field.StartEconomy(0, 5000f, wood: 5000f, stone: 5000f);
            field.VisionOf(0).RevealAll = true;
            foreach (var (kind, at) in TutorialMaps.BuildingsOf(mission))
            {
                Assert.That(field.CanPlace(0, kind, at), Is.EqualTo(PlaceResult.Ok), $"{kind} {at}");
                field.SpawnBuilding(kind, 0, at);
            }
            if (mission == 3)   // 두 저장소가 사령부까지 이어지고, 부대가 설 앞 125m 가 보급 범위 안
                Assert.That(field.SupplySourcesOf(0).Any(s => math.distance(s.Position, TutorialMaps.At(125f)) <= s.Radius), "앞 125m 가 보급 범위 밖");
        }

        [Test]
        public void 투석기가_걸어가서_산성을_쏜다()
        {
            var map = TutorialMaps.Create(4, TutorialMaps.Seeds[3]);
            var (at, _, _) = TutorialMaps.FindFort(map).Value;
            using var field = new Battlefield(map);
            field.StartEconomy(1, 5000f, wood: 5000f, stone: 5000f);
            field.VisionOf(1).RevealAll = true;
            Assert.That(field.CanPlace(1, BuildingKind.Fortress, at), Is.EqualTo(PlaceResult.Ok));
            var fort = field.SpawnBuilding(BuildingKind.Fortress, 1, at);
            float full = field.HealthOf(fort);
            var catapult = field.SpawnSiege(SiegeKind.Catapult, 0, TutorialMaps.Start);
            field.IssueAttack(new[] { catapult }, fort);
            float seconds = 0f;
            for (; seconds < 180f && field.HealthOf(fort) >= full; seconds += 1f) field.Run(1f);
            float distance = math.distance(field.PositionOf(catapult), at);
            Debug.Log($"[연습 미션 4] 산성 {at}, 시작에서 {math.distance(TutorialMaps.Start, at):F0}m, 첫 돌 {seconds:F0}초, 투석기–산성 {distance:F1}m");
            Assert.That(field.HealthOf(fort), Is.LessThan(full), "180초 안에 산성을 맞히지 못함");
            // 서는 거리 = 사거리 + 몸 + 산성 반지름 + 목책 두께 (EconomyRules.AttackRadius). CatapultStand 는 길을 고를 때 더 가까이까지 보는 값이라 쓰지 않는다
            var stats = SiegeRules.StatsOf(SiegeKind.Catapult);
            float reach = stats.AttackRange + stats.Radius + EconomyRules.AttackRadius(field.BuildingOf(fort), map.CellSize);
            Assert.That(distance, Is.LessThanOrEqualTo(reach + 0.5f));
        }

        /// <summary>시드 다시 고르기: PJ1_TUTORIAL_SEEDS=1 일 때만. 결과 unity/Logs/tutorial-seeds.md.</summary>
        [Test]
        public void 시드_고르기()
        {
            if (Environment.GetEnvironmentVariable("PJ1_TUTORIAL_SEEDS") != "1") return;
            var text = new StringBuilder("# 연습 미션 고정 시드 고르기\n\n1번부터 차례로 돌려 처음 맞는 시드. 미션끼리는 다른 시드.\n");
            var chosen = new List<int>();
            for (int mission = 1; mission <= TutorialMaps.Count; mission++)
            {
                text.Append($"\n## 미션 {mission}\n\n");
                var seed = TutorialMaps.FindSeed(mission, 1, 300, chosen, (s, problem) => text.Append($"- {s}: {problem ?? "맞음"}\n"));
                if (seed is int found) chosen.Add(found);
                else text.Append("- 300개 안에 없음\n");
            }
            text.Append($"\n고른 시드: {string.Join(", ", chosen)}\n");
            File.WriteAllText(Path.Combine(Application.dataPath, "../Logs/tutorial-seeds.md"), text.ToString());
            Assert.That(chosen.Count, Is.EqualTo(TutorialMaps.Count));
        }
    }
}
