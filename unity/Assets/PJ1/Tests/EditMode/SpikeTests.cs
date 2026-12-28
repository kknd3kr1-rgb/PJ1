using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;

namespace PJ1.Tests
{
    /// <summary>순간 멈춤 줄이기 b②③ (TODO 50, 2026-12-27): 한 틱 사본 함께 쓰기, 바뀐 주둔만 고치기 — 판이 바뀌지 않아야 한다.</summary>
    public class SpikeTests
    {
        [TearDown]
        public void Restore() => Battlefield.SimShortcuts = true;

        static byte[] Play(bool shortcuts, float seconds)
        {
            Battlefield.SimShortcuts = shortcuts;
            using var session = new PlaySession(new PlaySession.Options
            {
                Seed = 77, Teams = 4, UnitsPerTeam = 40, MapCells = 200,
                Difficulties = new[] { AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.Normal, AiDifficulty.Easy },
            });
            for (int i = 0; i < (int)(seconds / SimTime.TickSeconds); i++) session.Tick();
            return SaveGame.Save(session);
        }

        [Test]
        public void 사본_함께_쓰기와_주둔_건너뛰기는_판을_바꾸지_않는다()
        {
            var on = Play(true, 60f);
            var off = Play(false, 60f);
            CollectionAssert.AreEqual(off, on, "같은 시드, 지름길 켬·끔이 1분 뒤 같은 저장 바이트");
        }

        [Test]
        public void 한_틱_사본은_다음_틱에_새로_만든다()
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f));
            var a = field.Spawn(UnitCatalog.Spearman, 0, new Unity.Mathematics.float2(0, 0));
            var first = field.UnitsThisTick();
            field.Spawn(UnitCatalog.Spearman, 1, new Unity.Mathematics.float2(10, 0));
            Assert.That(field.UnitsThisTick(), Is.SameAs(first), "같은 틱에는 같은 사본");
            field.Tick();
            Assert.That(field.UnitsThisTick().Count, Is.EqualTo(2), "다음 틱에는 새 사본");
            Assert.That(field.UnitsThisTick().Any(u => u.Entity == a));
        }
    }
}
