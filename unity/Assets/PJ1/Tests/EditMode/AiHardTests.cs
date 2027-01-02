using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>어려움 상성 생산·대기열 칸과 매우 어려움 식량 보너스 (사용자 결정 2026-12-27, docs/game-design.md 13-5).</summary>
    public class AiHardTests
    {
        static readonly UnitType[] BarracksTypes = { UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Archer, UnitCatalog.Hammerman };

        static UnitType Best(UnitType[] choices, params (UnitType Type, int Count)[] enemies)
        {
            var mix = enemies.Select(e => (e.Type.Stats, e.Count)).ToList();
            return choices.OrderByDescending(t => TeamAi.CounterScore(t.Stats, mix)).First();
        }

        [Test]
        public void 상성_점수는_설계의_강약과_맞는다()
        {
            Assert.That(Best(BarracksTypes, (UnitCatalog.SwordCavalry, 6)), Is.EqualTo(UnitCatalog.Spearman), "기병에는 창병");
            Assert.That(Best(BarracksTypes, (UnitCatalog.Lancer, 6)), Is.EqualTo(UnitCatalog.Spearman));
            Assert.That(Best(BarracksTypes, (UnitCatalog.Hammerman, 6)), Is.EqualTo(UnitCatalog.Archer), "망치병에는 궁병");
            Assert.That(Best(BarracksTypes, (UnitCatalog.Spearman, 6)), Is.EqualTo(UnitCatalog.Swordsman), "창병에는 검병");
            Assert.That(Best(BarracksTypes, (UnitCatalog.Archer, 6)), Is.EqualTo(UnitCatalog.Swordsman), "궁병에는 방패 든 검병");
            Assert.That(TeamAi.CounterScore(UnitCatalog.Swordsman.Stats, new List<(UnitStats, int)>()), Is.EqualTo(0f), "적을 모르면 0");
        }

        /// <summary>식량이 넉넉한 팀 0 (사령부·병영, 유닛 없음)과, 사령부에서 먼 팀 1 망치병 6기.</summary>
        static (Battlefield Field, Entity Barracks) Setup()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 3000f, wood: 2000f, stone: 500f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-100, 20));
            for (int i = 0; i < 6; i++) field.Spawn(UnitCatalog.Hammerman, 1, new float2(150 + i * 1.5f, 0));
            return (field, barracks);
        }

        [Test]
        public void 어려움은_두_번에_한_번_아는_적에_맞춰_뽑고_대기열은_모든_난이도가_끝까지_채운다([Values(AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard)] AiDifficulty difficulty)
        {
            var (field, barracks) = Setup();
            using var _ = field;
            var ai = new TeamAi(field, 0) { Difficulty = difficulty };
            bool hard = difficulty != AiDifficulty.Normal;
            for (int i = 0; i < 2; i++) ai.Think();
            Assert.That(field.QueueLength(barracks), Is.EqualTo(2), "판단마다 건물당 한 칸씩");
            Assert.That(ai.CounterTrains, Is.EqualTo(hard ? 1 : 0), "두 번에 한 번만 상성 (망치병에는 궁병)");

            field.StartEconomy(0, food: 60000f, wood: 20000f, stone: 5000f);   // 7칸을 다 살 만큼
            for (int i = 0; i < EconomyRules.MaxQueue + 3; i++) ai.Think();
            Assert.That(field.QueueLength(barracks), Is.EqualTo(EconomyRules.MaxQueue), "플레이어와 같은 대기열 끝까지 (사용자 결정 2027-01-01)");
            Assert.That(ai.UnitsTrained, Is.EqualTo(EconomyRules.MaxQueue), "가득 차면 더 넣지 않는다");
        }

        /// <summary>
        /// 2026-12-28: 보이는 적만 세면 본대가 싸우지 않는 동안 상성이 꺼졌다 (테스트2 10판에서 훈련의 15%). 3분 안에 본 적은 기억으로 센다.
        /// 잊는 것은 목격 기록과 같다: 마지막 자리를 다시 봤는데 없을 때 (안 보이는 곳에서 죽은 것은 모른다, 기획 "AI 는 시야를 속이지 않는다").
        /// 시야는 RevealAll 로 켜고 끈다 (유닛·건물로 비추면 AI 명령·싸움이 끼어든다).
        /// </summary>
        [Test]
        public void 시야에서_사라진_적도_기억하고_죽은_적은_그_자리를_다시_봐야_잊는다()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            using var _ = field;
            field.StartEconomy(0, food: 6000f, wood: 4000f, stone: 500f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-100, 20));
            var foes = Enumerable.Range(0, 6).Select(i => field.Spawn(UnitCatalog.Hammerman, 1, new float2(-80, i * 1.5f))).ToList();
            var ai = new TeamAi(field, 0) { Difficulty = AiDifficulty.Hard, UseFog = true };
            var vision = field.VisionOf(0);
            void See(bool all) { vision.RevealAll = all; for (int i = 0; i < 30; i++) field.Tick(); }

            See(false);
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(6), "사령부 시야 안의 망치병 6기");
            Assert.That((ai.CounterTrains, ai.CounterSlots), Is.EqualTo((1, 1)), "보이는 적으로 상성 한 번 (두 칸 중 한 칸)");

            foreach (var f in foes)   // 살아서 시야 밖으로 떠난다: 마지막 자리는 여전히 보인다
                field.EntityManager.SetComponentData(f, new Position { Value = field.PositionOf(f) + new float2(140f, 0f) });
            See(false);
            Assert.That(foes.All(f => !vision.IsVisible(field.PositionOf(f))), "떠난 적은 안 보임");
            Assert.That(vision.IsVisible(new float2(-80, 0)), "마지막 자리는 보임");
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(6), "살아서 떠난 적은 그 자리가 보여도 기억한다");

            See(true);
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(6), "새 자리에서 다시 봄");

            See(false);
            Assert.That(foes.All(f => !vision.IsVisible(field.PositionOf(f))), "이제 아무도 안 보임");
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(6), "안 보여도 기억한 6기를 상성에 센다");

            foreach (var f in foes)   // 안 보이는 곳에서 죽는다
            {
                var hp = field.EntityManager.GetComponentData<Health>(f);
                hp.Value = 0f;
                field.EntityManager.SetComponentData(f, hp);
            }
            for (int i = 0; i < 30; i++) field.Tick();
            Assert.That(foes.All(f => !field.IsAlive(f)), "모두 죽음");
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(6), "죽은 것을 못 봤으니 아직 기억한다");

            See(true);
            ai.Think();
            Assert.That(ai.KnownEnemyCount, Is.EqualTo(0), "그 자리를 다시 보니 없어 잊는다");
        }

        [Test]
        public void 아는_적이_없으면_차례대로_뽑는다()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            using var _ = field;
            field.StartEconomy(0, food: 3000f, wood: 2000f, stone: 500f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-100, 20));
            var ai = new TeamAi(field, 0) { Difficulty = AiDifficulty.Hard };
            ai.Think();
            Assert.That(ai.UnitsTrained, Is.EqualTo(1));
            Assert.That(ai.CounterTrains, Is.EqualTo(0));
        }

        [Test]
        public void 매우_어려움은_판단이_어려움과_같고_밭_식량만_더_번다()
        {
            Assert.That(TeamAi.IntervalFor(AiDifficulty.VeryHard), Is.EqualTo(TeamAi.IntervalFor(AiDifficulty.Hard)));
            Assert.IsFalse(TeamAi.FirstAttackStrongEnough(12, 10, AiDifficulty.VeryHard), "1.3배 비교도 같다");
            Assert.IsTrue(TeamAi.FirstAttackStrongEnough(13, 10, AiDifficulty.VeryHard));

            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            using var _ = field;
            for (byte t = 0; t < 2; t++)
            {
                field.StartEconomy(t, food: 0f);
                field.SpawnBuilding(BuildingKind.CommandCenter, t, new float2(t == 0 ? -120 : 120, 0));
                field.SpawnBuilding(BuildingKind.Farm, t, new float2(t == 0 ? -100 : 100, 30));
            }
            var veryHard = new TeamAi(field, 0) { Difficulty = AiDifficulty.VeryHard };
            var hard = new TeamAi(field, 1) { Difficulty = AiDifficulty.Hard };
            Assert.That(field.FoodBonusOf(0), Is.EqualTo(TeamAi.VeryHardFoodBonus));
            Assert.That(field.FoodBonusOf(1), Is.EqualTo(1f), "다른 단계는 보너스 없음");
            ScoutHelpers.Run(field, 10f);   // AI 판단 없이 경제만
            float ratio = field.EconomyOf(0).Produced / field.EconomyOf(1).Produced;
            Assert.That(ratio, Is.EqualTo(TeamAi.VeryHardFoodBonus).Within(0.01f));

            veryHard.Difficulty = AiDifficulty.Normal;
            Assert.That(field.FoodBonusOf(0), Is.EqualTo(1f), "난이도를 내리면 보너스도 빠진다");
        }

        [Test]
        public void 매우_어려움_보너스는_저장하지_않아도_불러오면_되살아난다()
        {
            using var session = new PlaySession(new PlaySession.Options
            {
                Seed = 5, Teams = 2, MapCells = 160, Difficulties = new[] { AiDifficulty.Normal, AiDifficulty.VeryHard },
            });
            Assert.That(session.Battlefield.FoodBonusOf(1), Is.EqualTo(TeamAi.VeryHardFoodBonus));
            var saved = SaveGame.Save(session);
            using var loaded = SaveGame.Load(saved);
            Assert.That(loaded.Ais.Single().Difficulty, Is.EqualTo(AiDifficulty.VeryHard));
            Assert.That(loaded.Battlefield.FoodBonusOf(1), Is.EqualTo(TeamAi.VeryHardFoodBonus));
            Assert.That(loaded.Battlefield.FoodBonusOf(0), Is.EqualTo(1f));
            CollectionAssert.AreEqual(saved, SaveGame.Save(loaded), "다시 저장하면 같은 바이트 (저장 형식 그대로)");
        }
    }
}
