using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>노는 생산 건물 알림 (2026-12-27, BattlefieldIdleProduction.cs): 시뮬레이션은 읽기만 하는 질의.</summary>
    public class IdleProductionTests
    {
        static Battlefield Field()
        {
            var field = new Battlefield(new TerrainMap(200, 100, 2f));
            field.StartEconomy(0, food: 5000f, wood: 5000f, stone: 5000f);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, new float2(-120, 0));
            return field;
        }

        [Test]
        public void 대기열이_빈_완성된_병영_기마병영만_센다()
        {
            using var field = Field();
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-90, 30));
            var stable = field.SpawnBuilding(BuildingKind.Stable, 0, new float2(-90, -30));
            field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-60, 30), complete: false);   // 짓는 중
            field.SpawnBuilding(BuildingKind.Farm, 0, new float2(-60, -30));                       // 생산 건물 아님
            field.SpawnBuilding(BuildingKind.Barracks, 1, new float2(100, 0));                     // 남의 것
            var idle = field.IdleProducers(0);
            Assert.That(idle.Select(i => i.Building), Is.EquivalentTo(new[] { barracks, stable }));
            Assert.That(idle.All(i => i.Reason == IdleProduction.Empty));
            Assert.That(idle.Select(i => i.Building.Index), Is.Ordered, "엔티티 번호 순");
        }

        [Test]
        public void 훈련을_시키면_빠지고_대기열이_비면_다시_든다()
        {
            using var field = Field();
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-90, 30));
            Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            Assert.IsEmpty(field.IdleProducers(0));
            for (int i = 0; i < 60 * 120 && field.QueueLength(barracks) > 0; i++) field.Tick();
            Assert.That(field.QueueLength(barracks), Is.EqualTo(0), "훈련이 끝났다");
            Assert.That(field.IdleProducers(0).Select(i => i.Building), Is.EqualTo(new[] { barracks }));
        }

        [Test]
        public void 편입_부대에_자리가_없으면_훈련_중이어도_부대_가득()
        {
            using var field = Field();
            var barracks = field.SpawnBuilding(BuildingKind.Barracks, 0, new float2(-90, 30));
            Assert.That(field.Train(barracks, UnitCatalog.Spearman), Is.EqualTo(TrainResult.Ok));
            var roster = field.SquadsOf(0);
            roster.SetPreset(2, new SquadPreset("기병만", new[] { new SquadSlot(UnitCatalog.Lancer.Key, 10) }));   // 병영 병종이 들 자리 없음
            field.SetRallySquad(barracks, 2);
            Assert.That(field.IdleProducers(0), Is.EqualTo(new[] { (barracks, IdleProduction.SquadFull) }));
            Assert.IsFalse(roster.HasRoomFor(2, BuildingKind.Barracks));
            Assert.IsTrue(roster.HasRoomFor(2, BuildingKind.Stable), "기마병영 병종(창기병)은 자리가 있다");

            roster.SetPreset(2, new SquadPreset("섞음", new[] { new SquadSlot(UnitCatalog.Spearman.Key, 10) }));
            Assert.IsEmpty(field.IdleProducers(0), "자리가 생기면 빠진다");
            field.SetRallySquad(barracks, null);
            roster.SetPreset(2, null);
            Assert.IsEmpty(field.IdleProducers(0), "편입 부대를 정하지 않았으면 대기열만 본다");
        }
    }
}
