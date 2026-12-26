using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 본진 파수 (사용자 결정 2026-12-26): 본진 둘레를 보는 눈이 없어 적 수십 기가 200m 안에 와도 1분 가까이 모르다가 사령부를 잃었다.
    /// 사령부에서 <see cref="SentryDistance"/> 떨어진 네 곳에 싼 보병을 1기씩 세운다. 보병 시야가 14m 라 사방으로 흩으면 대부분을 놓치고
    /// 구석 본진은 절반이 맵 밖이므로, 적이 오는 맵 안쪽을 향한 부채꼴로 세운다. 죽으면 본진이 조용할 때 다시 채운다.
    /// 파수는 공격·주둔·방어에 쓰지 않는다.
    /// </summary>
    public sealed partial class TeamAi
    {
        public const int Sentries = 4;
        public const float SentryDistance = 110f;

        /// <summary>
        /// 부채꼴에서 이웃한 파수 사이 각도 (도). 양 끝이 ±45도라 구석 본진에서 맵 가장자리 두 줄을 막는다. 110m 에서 약 57m 간격.
        /// (22도였을 때 적 128기가 가장자리를 따라 들어와 본진 80m 앞까지 몰랐다, 2026-12-26 시드 4002 쉬움 대 어려움)
        /// </summary>
        public const float SentrySpreadDegrees = 30f;

        /// <summary>전투 병력이 이만큼은 있어야 파수를 새로 세운다: 첫 공격 12기를 채우고 남는 병력으로 (첫 공격이 늦거나 작아지지 않게).</summary>
        public const int SentryMinArmy = AttackArmySize + Sentries;

        /// <summary>전투 병력이 이보다 적으면 파수도 풀어 함께 싸운다.</summary>
        const int SentryReleaseArmy = 8;

        /// <summary>파수를 뽑는 범위 (사령부에서, m).</summary>
        const float SentryPickRadius = 150f;

        /// <summary>통행할 수 있는 자리가 정한 자리에서 이보다 멀면 (물·바위) 그 자리는 비운다.</summary>
        const float SentryMaxShift = 40f;

        /// <summary>자리에서 이만큼 벗어나 서 있으면 돌려보낸다.</summary>
        const float SentryReturn = 8f;

        /// <summary>파수 → 자리 번호.</summary>
        readonly Dictionary<Entity, int> _sentries = new Dictionary<Entity, int>();

        /// <summary>본진 파수를 세우는지.</summary>
        public bool AllowSentries { get; set; } = true;

        /// <summary>파수로 보낸 유닛 수 (누적).</summary>
        public int SentriesSent { get; private set; }

        /// <summary>지금 파수인 유닛들.</summary>
        public IReadOnlyCollection<Entity> SentryUnits => _sentries.Keys;

        /// <summary>파수 자리: 사령부에서 맵 한가운데 쪽을 향한 부채꼴. 설 수 없는 자리는 null.</summary>
        public static float2?[] SentryPosts(TerrainMap map, float2 home)
        {
            var posts = new float2?[Sentries];
            float2 ahead = math.normalizesafe(-home, new float2(1f, 0f));   // 맵 한가운데 = (0, 0)
            for (int i = 0; i < Sentries; i++)
            {
                math.sincos(math.radians((i - (Sentries - 1) * 0.5f) * SentrySpreadDegrees), out float sin, out float cos);
                var want = home + new float2(ahead.x * cos - ahead.y * sin, ahead.x * sin + ahead.y * cos) * SentryDistance;
                var at = map.NearestPassable(want);
                if (math.distance(at, want) <= SentryMaxShift) posts[i] = at;
            }
            return posts;
        }

        static float PriceOf(in UnitView u)
        {
            var p = EconomyRules.UnitPrice(UnitCatalog.All[u.Core.TypeId]);
            return p.Food + p.Wood + p.Stone;
        }

        /// <summary>죽은 파수를 빼고, 모자라면 본진 가까운 싼 보병으로 채우고, 자리를 벗어난 파수를 돌려보낸다. 뽑은 유닛은 idle 에서 뺀다.</summary>
        void ManageSentries(List<UnitView> idle, IReadOnlyList<UnitView> units, int soldiers)
        {
            foreach (var e in _sentries.Keys.Where(e => !_world.IsAlive(e)).ToList()) _sentries.Remove(e);
            if (!AllowSentries || Economy == null || _homes.Count == 0 || soldiers < SentryReleaseArmy) { _sentries.Clear(); return; }
            var home = _homes[0];
            var posts = SentryPosts(_world.Terrain, home);

            // 첫 공격을 미루고 병력을 모으는 중 (TeamAiRally.cs) 에는 빼 가지 않는다: 모자라서 기다리는데 더 모자라게 된다
            bool massing = !HasAttacked && _firstAttackWaitStart >= 0f;
            if (!massing && soldiers >= SentryMinArmy && _homeSeen.Count == 0 && _homeHits.Count == 0)
                for (int i = 0; i < Sentries; i++)
                {
                    if (!(posts[i] is float2 post) || _sentries.ContainsValue(i)) continue;
                    UnitView? best = null;
                    (float Price, float Dist, int Id) bestKey = default;
                    foreach (var u in units)
                    {
                        if (u.Team != Team || u.Stats.IsScout || u.Stats.Mounted || IsWorker(u) || u.Combat.Target != Entity.Null || u.Strategy.AutoExplore
                            || _sentries.ContainsKey(u.Entity) || _huntTargetOf.ContainsKey(u.Entity)
                            || u.Strategy.HasGarrison                   // 요충지·전선 저장소를 지키는 병력은 그대로 둔다
                            || (u.HasMoveOrder && !u.Order.Joining)   // 명령을 받아 가는 병력은 두고, 서 있거나 부대로 가는 새 병력에서
                            || math.distancesq(u.Position, home) > SentryPickRadius * SentryPickRadius) continue;
                        var key = (PriceOf(u), math.distancesq(u.Position, post), u.Id);
                        if (best != null && key.CompareTo(bestKey) >= 0) continue;
                        best = u;
                        bestKey = key;
                    }
                    if (!(best is UnitView pick)) break;
                    _sentries[pick.Entity] = i;
                    _world.IssueMove(new[] { pick.Entity }, post);
                    SentriesSent++;
                }

            foreach (var u in units)
                if (_sentries.TryGetValue(u.Entity, out int i) && IsIdle(u) && posts[i] is float2 post
                    && math.distancesq(u.Position, post) > SentryReturn * SentryReturn)
                    _world.IssueMove(new[] { u.Entity }, post);
            idle.RemoveAll(u => _sentries.ContainsKey(u.Entity));
        }
    }
}
