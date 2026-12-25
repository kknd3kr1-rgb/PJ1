using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>
    /// 보급 수레 수치 측정 (수치 밸런싱 모음, 세션 4, 2026-12-24). 평소에는 아무것도 하지 않고 환경 변수 PJ1_SIMCART=1 일 때만 돈다.
    /// 보급 범위 끝에서 D m 밖에 선 부대(n 기)에 가득 실은 수레가 저절로 k 대 붙은 채 20분 동안 굶은 시간의 비율과 나른 식량을 잰다. 싸움은 없다.
    /// 결과: unity/Logs/cart-measure.md, 로그 "[simcart]".
    /// 사용 (unity 폴더, bash): PJ1_SIMCART=1 unity test . --mode EditMode --filter CartMeasure
    /// </summary>
    public class CartMeasure
    {
        const int Minutes = 20;

        [Test, Timeout(600000)]
        public void 수레가_먹여_살리는_부대_크기()
        {
            if (Environment.GetEnvironmentVariable("PJ1_SIMCART") != "1") return;
            var sb = new StringBuilder($"# 보급 수레 측정 (적재 {SupplyCartRules.Capacity:0}, 속도 {SupplyCartRules.Stats.MoveSpeed:0.0} m/s, {Minutes}분)\n\n"
                                       + "| 부대 (기) | 보급망 끝에서 (m) | 수레 | 굶은 시간 % | 처음 굶은 때 (초) | 팀 식량에서 줄어든 양 |\n|---|---|---|---|---|---|\n");
            foreach (int n in new[] { 20, 60, 100, 200 })
                foreach (int d in new[] { 60, 120, 200 })
                    foreach (int carts in new[] { SupplyCartRules.CartsFor(n) })
                    {
                        var watch = Stopwatch.StartNew();
                        var (hungry, first, used) = One(n, d, carts);
                        string line = $"| {n} | {d} | {carts} | {hungry:0} | {(first < 0 ? "-" : first.ToString())} | {used:0} |";
                        sb.Append(line + "\n");
                        UnityEngine.Debug.Log($"[simcart] {line} ({watch.Elapsed.TotalSeconds:0.0}초)");
                    }
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Logs", "cart-measure.md"));
            File.WriteAllText(path, sb.ToString());
        }

        static (float HungryPercent, int FirstHungry, float FoodUsed) One(int units, float distance, int carts)
        {
            const float food = 10000f;   // 20분 동안 모자라지 않을 만큼 (200기가 쓰는 양 4,800)
            using var field = new Battlefield(new TerrainMap(320, 100, 2f));
            field.StartEconomy(0, food, wood: 0f, stone: 0f);
            var home = new float2(-260, 0);
            field.SpawnBuilding(BuildingKind.CommandCenter, 0, home);
            float2 at = home + new float2(BuildingCatalog.CommandCenter.SupplyRadius + distance, 0);
            var roster = field.SquadsOf(0);
            var squad = roster.Squads[0];
            for (int i = 0; i < units; i++)
            {
                var u = field.Spawn(UnitCatalog.Spearman, 0, at + new float2((i % 15 - 7) * 1.2f, (i / 15 - units / 30) * 1.2f));
                roster.EnlistNew(u, s => s.Index == 0);
                field.Stop(new[] { u });
            }
            for (int k = 0; k < carts; k++)
                field.SpawnSupplyCart(0, at + new float2(-9f, k * 2f), SupplyCartRules.Capacity, squad: 0);   // 모자란 수레는 저절로 더 생긴다 (13-18)

            var economy = field.EconomyOf(0);
            int hungry = 0, first = -1, seconds = Minutes * 60, perSecond = (int)math.round(1f / SimTime.TickSeconds);
            for (int s = 0; s < seconds; s++)
            {
                for (int t = 0; t < perSecond; t++) field.Tick();
                if (s < 2 || squad.Food > 0f) continue;   // 처음 1~2초는 부대 식량이 아직 채워지기 전
                hungry++;
                if (first < 0) first = s;
            }
            Assert.That(squad.Count, Is.EqualTo(units), "싸움이 없으니 줄지 않아야 함");
            return (hungry * 100f / seconds, first, food - economy.Food);
        }
    }
}
