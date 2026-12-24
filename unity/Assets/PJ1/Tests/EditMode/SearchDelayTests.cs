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
    /// 활이 세진 원인 확인 (기획·밸런스 요청 2026-12-24, unity/Logs/bow-measure.md): 근접 유닛이 대상을 정하기까지 몇 틱 걸리는지 직접 센다.
    /// · 시야: 대상이 없는데 살아 있는 적이 시야 안에 들어온 틱 → 대상을 정한 틱
    /// · 죽인 뒤: 대상이 죽은 틱 → 다음 대상을 정한 틱
    /// 지금 규칙과 "함께 찾기"(580121e 이전처럼 못 찾은 유닛이 모두 30틱마다 같은 틱에 다시 찾음, <see cref="BowMeasure"/> 와 같은 흉내)를 비교해 로그 "[찾기 지연]" 에 남긴다.
    /// </summary>
    public class SearchDelayTests
    {
        const int Interval = 30;

        [Test]
        public void 근접이_대상을_정하기까지_걸린_틱()
        {
            var lines = new List<string>();
            double killNow = 0;
            foreach (var (melee, ranged) in new[] { ("dagger", "archer"), ("lancer", "longbow"), ("swordsman", "crossbow") })
            {
                var now = Measure(melee, ranged, sync: false);
                var together = Measure(melee, ranged, sync: true);
                lines.Add($"{melee} 대 {ranged}: 지금 시야 {now.Sight:F1}틱(최대 {now.SightMax}, {now.SightN}번)·죽인 뒤 {now.Kill:F1}틱({now.KillN}번), "
                          + $"함께 찾기 시야 {together.Sight:F1}틱(최대 {together.SightMax}, {together.SightN}번)·죽인 뒤 {together.Kill:F1}틱({together.KillN}번)");
                killNow = math.max(killNow, now.Kill);
            }
            Debug.Log("[찾기 지연]\n" + string.Join("\n", lines));
            Assert.That(killNow, Is.LessThanOrEqualTo(2.0), "대상을 죽인 근접 유닛은 바로(1~2틱 안에) 다음 대상을 찾는다");
        }

        struct Result { public double Sight, Kill; public int SightN, KillN, SightMax; }

        static Result Measure(string meleeKey, string rangedKey, bool sync)
        {
            UnitType melee = UnitCatalog.ByKey(meleeKey), ranged = UnitCatalog.ByKey(rangedKey);
            int nm = BalanceSimCost.CountFor(melee), nr = BalanceSimCost.CountFor(ranged);
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var meleeUnits = Formation.Grid(nm, 1.1f, east).Select(o => field.Spawn(melee, 0, new float2(-30, 0) + o, east)).ToList();
            var rangedUnits = Formation.Grid(nr, 1.1f, -east).Select(o => field.Spawn(ranged, 1, new float2(30, 0) + o, -east)).ToList();
            field.IssueAttackMove(meleeUnits, new float2(30, 0));
            field.IssueAttackMove(rangedUnits, new float2(-30, 0));
            var em = field.EntityManager;
            using var query = em.CreateEntityQuery(ComponentType.ReadWrite<UnitCombat>());

            var seeStart = new Dictionary<Entity, int>();
            var killStart = new Dictionary<Entity, int>();
            var lastTarget = new Dictionary<Entity, Entity>();
            long sightSum = 0, killSum = 0;
            var r = new Result();
            for (int tick = 1; tick < 180 / SimTime.TickSeconds && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; tick++)
            {
                field.Tick();
                if (sync) Rewind(query, tick);
                var enemies = rangedUnits.Where(field.IsAlive).Select(field.PositionOf).ToList();
                foreach (var unit in meleeUnits)
                {
                    if (!field.IsAlive(unit)) continue;
                    var c = em.GetComponentData<UnitCombat>(unit);
                    bool hasTarget = c.Target != Entity.Null && field.IsAlive(c.Target);
                    if (lastTarget.TryGetValue(unit, out var before) && before != Entity.Null && !field.IsAlive(before) && !killStart.ContainsKey(unit))
                        killStart[unit] = tick;   // 쫓던 대상이 죽었다
                    if (hasTarget)
                    {
                        if (seeStart.TryGetValue(unit, out int s)) { int d = tick - s; sightSum += d; r.SightN++; r.SightMax = math.max(r.SightMax, d); seeStart.Remove(unit); }
                        if (killStart.TryGetValue(unit, out int k)) { killSum += tick - k; r.KillN++; killStart.Remove(unit); }
                    }
                    else if (!seeStart.ContainsKey(unit))
                    {
                        var p = field.PositionOf(unit);
                        float sight = em.GetComponentData<UnitCore>(unit).Stats.SightRange;
                        if (enemies.Any(e => math.distance(e, p) <= sight)) seeStart[unit] = tick;
                    }
                    lastTarget[unit] = hasTarget ? c.Target : Entity.Null;
                }
            }
            r.Sight = r.SightN > 0 ? sightSum / (double)r.SightN : 0;
            r.Kill = r.KillN > 0 ? killSum / (double)r.KillN : 0;
            return r;
        }

        /// <summary>함께 찾기 흉내 (<see cref="BowMeasure"/> 와 같음): 대상 없이 기다리는 유닛이 모두 30틱마다 같은 틱에 다시 찾는다.</summary>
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
