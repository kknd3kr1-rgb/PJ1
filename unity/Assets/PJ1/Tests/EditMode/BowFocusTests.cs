using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Tests
{
    /// <summary>
    /// 활이 세진 원인 확인 2 (테스트 세션 제안 2026-12-24, <see cref="SearchDelayTests"/> 에서 근접 지연은 원인이 아님을 확인한 뒤):
    /// 같은 판을 지금 규칙과 "함께 찾기" 흉내로 돌려 활 쪽을 비교해 로그 "[활 몰아쏘기]" 에 남긴다.
    /// · 첫 사격 틱: 활 한 기마다 처음 화살을 쏜 틱의 평균 (전체에서 가장 이른 틱도)
    /// · 버린 화살: 날아가는 동안 대상이 죽어 버린 화살의 비율
    /// · 몰아 노리기: 살아 있는 대상 하나를 같은 틱에 노리는 활 수의 평균·최대
    /// </summary>
    public class BowFocusTests
    {
        const int Interval = 30;

        [Test]
        public void 활이_화살을_버리고_몰아_노리는_정도()
        {
            var lines = new List<string>();
            foreach (var (ranged, melee) in new[] { ("archer", "dagger"), ("longbow", "lancer"), ("crossbow", "swordsman") })
            {
                var now = Measure(ranged, melee, sync: false);
                var together = Measure(ranged, melee, sync: true);
                lines.Add($"{ranged} 대 {melee}: 지금 {Text(now)} / 함께 찾기 {Text(together)}");
                Assert.That(now.Shots, Is.GreaterThan(0), $"{ranged}: 화살을 쏘아야 비교가 뜻이 있다");
            }
            Debug.Log("[활 몰아쏘기]\n" + string.Join("\n", lines));
        }

        static string Text(Result r) =>
            $"첫 사격 평균 {r.FirstShot:F1}틱(가장 이른 {r.EarliestShot}), 화살 {r.Shots}발 중 버림 {r.Wasted}발({100.0 * r.Wasted / math.max(1, r.Shots):F1}%), "
            + $"대상 하나를 노린 활 평균 {r.Focus:F2}기(최대 {r.FocusMax}), 끝 {r.Ticks}틱 남은 활 {r.RangedLeft}·근접 {r.MeleeLeft}";

        struct Result { public double FirstShot, Focus; public int EarliestShot, Shots, Wasted, FocusMax, Ticks, RangedLeft, MeleeLeft; }

        static Result Measure(string rangedKey, string meleeKey, bool sync)
        {
            UnitType ranged = UnitCatalog.ByKey(rangedKey), melee = UnitCatalog.ByKey(meleeKey);
            int nr = BalanceSimCost.CountFor(ranged), nm = BalanceSimCost.CountFor(melee);
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var meleeUnits = Formation.Grid(nm, 1.1f, east).Select(o => field.Spawn(melee, 0, new float2(-30, 0) + o, east)).ToList();
            var rangedUnits = Formation.Grid(nr, 1.1f, -east).Select(o => field.Spawn(ranged, 1, new float2(30, 0) + o, -east)).ToList();
            var rangedSet = new HashSet<Entity>(rangedUnits);
            field.IssueAttackMove(meleeUnits, new float2(30, 0));
            field.IssueAttackMove(rangedUnits, new float2(-30, 0));
            var em = field.EntityManager;
            using var combatQuery = em.CreateEntityQuery(ComponentType.ReadWrite<UnitCombat>());
            using var shotQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Projectile>());

            var firstShot = new Dictionary<Entity, int>();
            var seen = new HashSet<Entity>();
            var wasted = new HashSet<Entity>();
            long focusSum = 0; int focusN = 0;
            var r = new Result { EarliestShot = -1 };
            int tick = 1;
            for (; tick < 180 / SimTime.TickSeconds && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; tick++)
            {
                field.Tick();
                if (sync) Rewind(combatQuery, tick);

                var shots = shotQuery.ToEntityArray(Allocator.Temp);
                foreach (var s in shots)
                {
                    var p = em.GetComponentData<Projectile>(s);
                    if (!rangedSet.Contains(p.Owner)) continue;
                    if (seen.Add(s))
                    {
                        r.Shots++;
                        if (!firstShot.ContainsKey(p.Owner)) firstShot[p.Owner] = tick;
                        if (r.EarliestShot < 0) r.EarliestShot = tick;
                    }
                    if (p.Target != Entity.Null && !field.IsAlive(p.Target)) wasted.Add(s);
                }
                shots.Dispose();

                var byTarget = new Dictionary<Entity, int>();
                foreach (var unit in rangedUnits)
                {
                    if (!field.IsAlive(unit)) continue;
                    var t = em.GetComponentData<UnitCombat>(unit).Target;
                    if (t == Entity.Null || !field.IsAlive(t)) continue;
                    byTarget.TryGetValue(t, out int n);
                    byTarget[t] = n + 1;
                }
                foreach (var n in byTarget.Values) { focusSum += n; focusN++; r.FocusMax = math.max(r.FocusMax, n); }
            }
            r.Wasted = wasted.Count;
            r.FirstShot = firstShot.Count > 0 ? firstShot.Values.Average() : 0;
            r.Focus = focusN > 0 ? focusSum / (double)focusN : 0;
            r.Ticks = tick;
            r.RangedLeft = field.CountAlive(1);
            r.MeleeLeft = field.CountAlive(0);
            return r;
        }

        /// <summary>함께 찾기 흉내 (<see cref="SearchDelayTests"/>·<see cref="BowMeasure"/> 와 같음): 대상 없이 기다리는 유닛이 모두 30틱마다 같은 틱에 다시 찾는다.</summary>
        static void Rewind(EntityQuery query, int tick)
        {
            var combats = query.ToComponentDataArray<UnitCombat>(Allocator.Temp);
            for (int i = 0; i < combats.Length; i++)
            {
                var c = combats[i];
                if (c.Target == Entity.Null && c.SearchTimer > 0f)
                    c.SearchTimer = (Interval - tick % Interval - 0.5f) * SimTime.TickSeconds;
                combats[i] = c;
            }
            query.CopyFromComponentDataArray(combats);
            combats.Dispose();
        }
    }
}
