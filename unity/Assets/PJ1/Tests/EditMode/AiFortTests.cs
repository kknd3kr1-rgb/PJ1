using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>어려움 이상 AI 의 산성 값 모으기·길목 자리, 공성 병기가 없을 때 적 성 거르기 (TeamAiFort.cs).</summary>
    public class AiFortTests
    {
        static readonly float2 Home = new float2(-120, 1), Front = new float2(-69, 1), Behind = new float2(-165, 1);

        static void Hill(TerrainMap map, float2 at)
        {
            var c = map.CellOf(at);
            map.Fill(c.x - 7, c.y - 7, c.x + 7, c.y + 7, TerrainType.Mountain);
            for (int y = c.y - 7; y <= c.y + 7; y++)
                for (int x = c.x - 7; x <= c.x + 7; x++) map.SetMountainLevel(x, y, math.distance(map.CenterOf(x, y), at) < 4f ? 3 : 2);
        }

        /// <summary>본진 뒤 45m 와 앞(맵 가운데 쪽) 51m 에 산이 있는 들판. 병영 2, 저장소 2, 전투 병력 60기.</summary>
        static Battlefield Field(float food, float wood, float stone, bool front = true)
        {
            var map = new TerrainMap(200, 200, 2f);
            Hill(map, Behind);
            if (front) Hill(map, Front);
            var field = new Battlefield(map);
            field.StartEconomy(0, food, wood, stone);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, Home);
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, 24));
            field.SpawnBuilding(BuildingKind.Barracks, 0, Home + new float2(0, -24));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(14, 36));
            field.SpawnBuilding(BuildingKind.Storehouse, 0, Home + new float2(14, -36));
            var army = Enumerable.Range(0, 60).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, Home + new float2(-14f + i % 10 * 1.5f, 50f + i / 10 * 1.5f))).ToList();
            field.Stop(army);
            ScoutHelpers.Run(field, 0.5f);   // 사령부 시야(80m)로 두 산을 모두 탐색
            return field;
        }

        static TeamAi Ai(Battlefield field, AiDifficulty difficulty) => new TeamAi(field, 0) { Difficulty = difficulty, AllowSentries = false };

        static List<Entity> Forts(Battlefield field) => field.BuildingsOf(0).Where(b => field.BuildingOf(b).Kind == BuildingKind.Fortress).ToList();

        [Test]
        public void 길목_점수는_길에_가까울수록_좋고_뒤쪽과_먼_곳은_뺀다()
        {
            var dir = new float2(1, 0);
            float? At(float x, float y) => TeamAi.LaneScore(float2.zero, dir, 300f, new float2(x, y));
            Assert.That(At(-10, 0), Is.Null, "본진 뒤쪽");
            Assert.That(At(300f * TeamAi.FortLaneReach + 1f, 0), Is.Null, "적에게 너무 가까움");
            Assert.That(At(60, TeamAi.FortLaneWidth + 1f), Is.Null, "길에서 너무 벗어남");
            Assert.That(At(60, 10).Value, Is.LessThan(At(60, 40).Value));
            Assert.That(At(60, 10).Value, Is.LessThan(At(150, 10).Value), "같은 폭이면 본진에 가까운 곳");
        }

        [Test]
        public void 식량은_나무와_돌이_찬_뒤에만_모은다()
        {
            var cost = BuildingCatalog.Fortress.Cost;
            var early = TeamAi.FortReserve(cost.Wood - 1f, cost.Stone);
            Assert.That((early.Food, early.Wood, early.Stone), Is.EqualTo((0f, cost.Wood, cost.Stone)));
            Assert.That(TeamAi.FortReserve(cost.Wood, cost.Stone).Food, Is.EqualTo(cost.Food + TeamAi.FortressFoodReserve));
        }

        [Test]
        public void 산성은_어려움은_길목에_보통은_가까운_산에_짓는다([Values(AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard)] AiDifficulty difficulty)
        {
            using var field = Field(5000f, 3000f, 3000f);
            var ai = Ai(field, difficulty);
            for (int i = 0; i < 60 && ai.FortressesPlaced == 0; i++)
            {
                ai.Think();
                ScoutHelpers.Run(field, 2f);
            }
            if (difficulty == AiDifficulty.Easy) { Assert.That(Forts(field), Is.Empty); return; }
            Assert.That(ai.FortressesPlaced, Is.EqualTo(1));
            var want = difficulty == AiDifficulty.Normal ? Behind : Front;
            Assert.That(math.distance(field.PositionOf(Forts(field).Single()), want), Is.LessThan(5f));
            Assert.That(ai.SavesForFortress, Is.False, "지었으면 더 모으지 않음");
        }

        [Test]
        public void 길목에_산이_없으면_모으지도_짓지도_않는다()
        {
            using var field = Field(5000f, 3000f, 3000f, front: false);
            var ai = Ai(field, AiDifficulty.Hard);
            for (int i = 0; i < 20; i++)
            {
                ai.Think();
                ScoutHelpers.Run(field, 2f);
                Assert.That(ai.SavesForFortress, Is.False);
            }
            Assert.That(ai.FortressesPlaced, Is.EqualTo(0));
        }

        [Test]
        public void 어려움은_모자란_값을_모으고_3분이_지나면_그만두었다_다시_한다()
        {
            using var field = Field(3000f, 320f, 160f);   // 첫 연구 (200/100/50) 를 하면 나무·돌이 모자란다. 숲이 없어 나무는 늘지 않는다
            var ai = Ai(field, AiDifficulty.Hard);
            for (int i = 0; i < 10 && !ai.SavesForFortress; i++)
            {
                ai.Think();
                ScoutHelpers.Run(field, 0.5f);
            }
            Assert.That(ai.ResearchStarted, Is.GreaterThan(0));
            Assert.That(ai.SavesForFortress, Is.True);

            var economy = field.EconomyOf(0);
            float stone = economy.Stone, wood = economy.Wood;
            for (int i = 0; i < 20; i++)
            {
                ai.Think();
                ScoutHelpers.Run(field, 1f);
                Assert.That(economy.Stone, Is.GreaterThanOrEqualTo(stone), "훈련이 돌을 쓰지 않음");
                Assert.That(economy.Wood, Is.GreaterThanOrEqualTo(wood - BuildingCatalog.Quarry.WoodCost * TeamAi.MaxQuarries), "나무는 채석장에만 씀");
                stone = economy.Stone;
            }

            ScoutHelpers.Run(field, TeamAi.FortSaveSeconds);
            ai.Think();
            Assert.That(ai.SavesForFortress, Is.False, "3분 안에 못 모으면 그만둠");
            Assert.That(ai.FortressesPlaced, Is.EqualTo(0));
            ScoutHelpers.Run(field, 60f);
            ai.Think();
            Assert.That(ai.SavesForFortress, Is.False, "5분이 지나기 전에는 쉼");
            ScoutHelpers.Run(field, TeamAi.FortRetrySeconds - 58f);
            ai.Think();
            Assert.That(ai.SavesForFortress, Is.True, "5분 뒤 다시");
        }

        [Test]
        public void 보통은_산성_값을_모으지_않는다()
        {
            using var field = Field(3000f, 320f, 160f);
            var ai = Ai(field, AiDifficulty.Normal);
            for (int i = 0; i < 10; i++)
            {
                ai.Think();
                ScoutHelpers.Run(field, 1f);
                Assert.That(ai.SavesForFortress, Is.False);
            }
        }

        [Test]
        public void 공성_병기가_없으면_적_성은_노리지_않는다([Values(AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard)] AiDifficulty difficulty, [Values] bool ram, [Values] bool barracks)
        {
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, 0f, 0f, 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            field.Stop(Enumerable.Range(0, 30).Select(i => field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60f + i % 5 * 1.5f, i / 5 * 1.5f))).ToList());
            field.SpawnBuilding(BuildingKind.PlainFort, 1, new float2(40, 0));
            for (int i = 0; i < 3; i++) field.Spawn(UnitCatalog.Swordsman, 1, new float2(40, i * 1.5f));   // 성을 지키는 적
            if (barracks) field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(150, 60));
            if (ram) field.SpawnSiege(SiegeKind.Ram, 0, new float2(-70, 0));
            ScoutHelpers.Run(field, 0.5f);

            var ai = Ai(field, difficulty);
            Assert.That(ai.UseFog, Is.False, "모두 아는 판이어야 뜻이 있다");
            ai.Think();
            Assert.That(ai.SkippedForts, Is.EqualTo(ram ? 0 : 1));
            Assert.That(ai.KnownEnemyGroups, Is.GreaterThan(0), "성뿐이면 그대로 노려 멈추지 않는다");
            if (!ram && barracks) Assert.That(ai.KnownEnemyGroups, Is.EqualTo(1), "병영만");
        }

        [Test]
        public void 짓는_중인_적_성은_병사로도_노린다()
        {
            using var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, 0f, 0f, 0f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            field.Spawn(UnitCatalog.Swordsman, 0, new float2(-60, 0));
            field.SpawnBuilding(BuildingKind.PlainFort, 1, new float2(40, 0), complete: false);
            ScoutHelpers.Run(field, 0.5f);
            var ai = Ai(field, AiDifficulty.Normal);
            ai.Think();
            Assert.That(ai.SkippedForts, Is.EqualTo(0));
        }
    }
}
