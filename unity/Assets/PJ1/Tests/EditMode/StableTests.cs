using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>기마병영 (사용자 결정 2026-12-24): 기병 모두와 정찰병·기병 정찰대는 여기서만 만든다.</summary>
    public class StableTests
    {
        static readonly UnitType[] Mounted =
            { UnitCatalog.SwordCavalry, UnitCatalog.Lancer, UnitCatalog.HorseArcher, UnitCatalog.HeavyCavalry, UnitCatalog.Scout, UnitCatalog.ScoutCavalry };

        [Test]
        public void 기병과_정찰_병종은_기마병영에서만_나머지는_병영에서만_만든다()
        {
            foreach (var type in UnitCatalog.All)
            {
                var places = BuildingCatalog.All.Where(b => b.CanTrain(type)).Select(b => b.Kind).ToArray();
                if (type.Id == UnitCatalog.Worker.Id)
                {
                    Assert.That(places, Is.Empty, "일꾼은 만들지 않는다 (13-18)");
                    continue;
                }
                var expected = Mounted.Any(m => m.Id == type.Id) ? BuildingKind.Stable : BuildingKind.Barracks;
                Assert.That(places, Is.EqualTo(new[] { expected }), type.Name);
            }
        }

        [Test]
        public void 건물_목록의_순서는_종류_번호와_같다()
        {
            for (int i = 0; i < BuildingCatalog.All.Count; i++) Assert.That((int)BuildingCatalog.All[i].Kind, Is.EqualTo(i));
            Assert.That((int)BuildingKind.Bridge, Is.EqualTo(6), "예전 저장 파일의 건물 번호가 그대로");
        }

        [Test]
        public void 기마병영을_짓고_거기서_기병을_훈련한다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var economy = field.StartEconomy(0, food: 2000f, wood: 1000f, stone: 1000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-30, 0));
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(0, 30));
            field.Stop(new[] { field.Spawn(UnitCatalog.Scout, 0, new float2(8, 0)) });   // 지을 자리를 밝힌다
            Run(field, 1f);
            float wood = economy.Wood;
            Assert.That(field.PlaceBuilding(0, BuildingKind.Stable, float2.zero, out var stable), Is.EqualTo(PlaceResult.Ok));
            Assert.That(economy.Wood, Is.EqualTo(wood - BuildingCatalog.Stable.WoodCost).Within(0.01f));
            Assert.That(field.Train(stable, UnitCatalog.Lancer), Is.EqualTo(TrainResult.NotComplete));
            Run(field, BuildingCatalog.Stable.BuildSeconds + 2f);
            Assert.That(field.BuildingOf(stable).Complete, Is.True);

            foreach (var type in Mounted) Assert.That(field.Train(barracks, type), Is.EqualTo(TrainResult.WrongBuilding), type.Name);
            Assert.That(field.Train(stable, UnitCatalog.Swordsman), Is.EqualTo(TrainResult.WrongBuilding));
            Assert.That(field.Train(stable, UnitCatalog.Lancer), Is.EqualTo(TrainResult.Ok));
            Assert.That(field.Train(stable, UnitCatalog.ScoutCavalry), Is.EqualTo(TrainResult.Ok));
            Run(field, EconomyRules.UnitCost(UnitCatalog.Lancer).Seconds + EconomyRules.UnitCost(UnitCatalog.ScoutCavalry).Seconds + 2f);
            Assert.That(field.UnitsOf(0).Count(u => field.TypeOf(u).Id == UnitCatalog.Lancer.Id), Is.EqualTo(EconomyRules.BatchSize), "전투 기병은 4기 묶음");
            Assert.That(field.UnitsOf(0).Count(field.IsScoutUnit), Is.EqualTo(2), "처음 정찰병 + 기병 정찰대는 한 기씩");
        }

        [Test]
        public void 부대_프리셋에는_기병을_그대로_넣을_수_있다()
        {
            foreach (var type in new[] { UnitCatalog.Lancer, UnitCatalog.HorseArcher, UnitCatalog.HeavyCavalry, UnitCatalog.SwordCavalry })
                Assert.That(SquadPresetPlan.Types.Any(t => t.Id == type.Id), Is.True, type.Name);
            Assert.That(SquadPresetPlan.Types.Any(t => t.Stats.IsScout || t.Id == UnitCatalog.Worker.Id), Is.False);
        }

        static void Run(Battlefield field, float seconds)
        {
            for (float t = 0; t < seconds; t += SimTime.TickSeconds) field.Tick();
        }
    }
}
