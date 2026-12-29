using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 어려움 이상의 산성 (2026-12-29 기획 결정, 까닭은 unity/Logs/ai-fort-why.md, 수치는 임시값).
    /// 전에는 산성 값(식량 800·나무 300·돌 150)을 모으는 규칙이 없어 26판 42팀이 하나도 짓지 못했다.
    /// · 값 모으기: 조건이 맞으면 나무·돌부터 남기고, 둘이 다 차면 식량을 모은다. <see cref="FortSaveSeconds"/> 안에 못 모으면 풀고 <see cref="FortRetrySeconds"/> 뒤 다시 한다.
    ///   본진이 공격받는 동안은 남기지 않는다 (시계는 그대로 간다).
    /// · 자리: 본진에서 적 쪽으로 가는 길 곁이고 보급망에 이어지는 산. 없으면 짓지 않는다. <see cref="FortSearchSeconds"/> 마다만 찾는다.
    /// 보통은 전과 같고(모으지 않음), 쉬움은 짓지 않는다.
    /// · 적 성 거르기 (모든 난이도): 공성 병기가 없으면 완성된 적 성과 그 목책 안의 적은 공격 목표로 삼지 않는다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>값을 모으기 시작하는 전투 병력과 완성된 병영 수.</summary>
        public const int FortSaveArmy = 60;
        public const int FortSaveBarracks = 2;

        /// <summary>이 시간(초) 안에 못 모으면 그만두고, 그만둔 뒤 이만큼 지나야 다시 모은다.</summary>
        public const float FortSaveSeconds = 180f;
        public const float FortRetrySeconds = 300f;

        /// <summary>자리를 이 시간(초)마다만 찾는다 (한 번에 몇 ms).</summary>
        public const float FortSearchSeconds = 30f;

        /// <summary>본진과 적을 잇는 직선에서 이 거리(m) 안의 산만 길목으로 본다.</summary>
        public const float FortLaneWidth = 80f;

        /// <summary>본진에서 적까지 거리의 이 비율까지만 나간다.</summary>
        public const float FortLaneReach = 0.6f;

        /// <summary>아는 요충지가 이 거리(m) 안이면 자리 점수를 이만큼(m) 좋게 본다.</summary>
        public const float FortPointRadius = 30f;
        const float FortPointBonus = 30f;

        // 저장한다 (저장 형식 18): 빠지면 불러온 AI 가 다른 때 모으고 다른 때 찾는다
        /// <summary>값을 모으기 시작한 때 (모으지 않으면 -1).</summary>
        float _fortSaveStart = -1f;
        /// <summary>이때부터 다시 모을 수 있다.</summary>
        float _fortRetryAt;
        /// <summary>이때부터 자리를 다시 찾는다.</summary>
        float _fortSearchAt;
        float2? _fortSite;

        /// <summary>산성 값을 모으는 중인지 (확인용).</summary>
        public bool SavesForFortress => _fortSaveStart >= 0f;

        /// <summary>지금 고른 산성 자리 (없으면 null, 확인용).</summary>
        public float2? FortressSite => _fortSite;

        /// <summary>이번 판단에서 산성 몫으로 남길 값. 모으지 않으면 모두 0.</summary>
        Cost FortKept(TeamEconomy economy) => _fortSaveStart >= 0f && _homeSeen.Count == 0 ? FortReserve(economy.Wood, economy.Stone) : default;

        /// <summary>모으는 동안 남길 값: 나무·돌은 늘, 식량은 나무·돌이 다 찬 뒤에만 (병력이 오래 끊기지 않게).</summary>
        public static Cost FortReserve(float wood, float stone)
        {
            var cost = BuildingCatalog.Fortress.Cost;
            return new Cost(wood >= cost.Wood && stone >= cost.Stone ? cost.Food + FortressFoodReserve : 0f, cost.Wood, cost.Stone);
        }

        /// <summary>
        /// 산성 자리와 값 모으기를 갱신하고, 지을 수 있으면 짓는다. 지었으면 그 건물, 아니면 null.
        /// </summary>
        Entity? ManageHardFortress(List<(Entity Entity, Building Info)> buildings, TeamEconomy economy, float2 home, bool freeSlot)
        {
            if (buildings.Any(b => b.Info.Kind == BuildingKind.Fortress))
            {
                _fortSaveStart = -1f;
                _fortSite = null;
                return null;
            }
            float now = Now;
            bool ready = buildings.Count(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete) >= FortSaveBarracks
                         && economy.Capacity >= BuildingCatalog.Fortress.FoodCost + FortressFoodReserve   // 식량을 담을 저장소가 있어야 한다
                         && ResearchStarted > 0   // 1단계 연구 하나가 먼저 (값이 싸고 모든 병력에 든다)
                         && _world.UnitsThisTick().Count(u => u.Team == Team && !u.Stats.IsScout && !IsWorker(u)) >= FortSaveArmy;
            if (!ready)
            {
                _fortSaveStart = -1f;
                return null;
            }
            if (now >= _fortSearchAt)
            {
                _fortSearchAt = now + FortSearchSeconds;
                _fortSite = FindLaneFortressSite(home);
            }
            if (_fortSaveStart >= 0f && (now - _fortSaveStart >= FortSaveSeconds || _fortSite == null))
            {
                if (_fortSite != null) _fortRetryAt = now + FortRetrySeconds;   // 자리가 사라진 것은 벌을 주지 않는다
                _fortSaveStart = -1f;
            }
            if (!(_fortSite is float2 site)) return null;
            if (_fortSaveStart < 0f && now >= _fortRetryAt) _fortSaveStart = now;

            if (!freeSlot || _homeSeen.Count > 0 || economy.Food < BuildingCatalog.Fortress.FoodCost + FortressFoodReserve || !economy.CanAfford(BuildingCatalog.Fortress.Cost)) return null;
            if (_world.PlaceBuilding(Team, BuildingKind.Fortress, site, out var fort) != PlaceResult.Ok)
            {
                _fortSearchAt = now;   // 그 사이 다른 건물이 들어섰다: 다음 판단에서 다시 찾는다
                return null;
            }
            _fortSaveStart = -1f;
            _fortSite = null;
            return fort;
        }

        /// <summary>산성 값을 모으는 동안 이 건물을 지어도 되는지: 벌목장·채석장은 늘, 나머지는 산성 몫을 남기고도 살 수 있을 때만.</summary>
        static bool FortAllows(BuildingKind kind, TeamEconomy economy, Cost kept)
        {
            if (kind == BuildingKind.LumberCamp || kind == BuildingKind.Quarry) return true;
            var c = BuildingCatalog.Of(kind).Cost;
            return (kept.Wood <= 0f || economy.Wood - c.Wood >= kept.Wood)
                   && (kept.Stone <= 0f || c.Stone <= 0f || economy.Stone - c.Stone >= kept.Stone)
                   && (kept.Food <= 0f || economy.Food - c.Food >= kept.Food);
        }

        /// <summary>
        /// 길목의 산성 자리: 보급망(사령부·저장소)에 이어지고, 본진 → 적 직선의 <see cref="FortLaneWidth"/> 안이며, 적까지 거리의 <see cref="FortLaneReach"/> 안인 탐색한 산.
        /// 점수 = 길에서 벗어난 거리 + 본진에서의 거리 × 0.25 − 요충지 곁이면 30 (낮을수록 좋음). 좋은 순으로 <see cref="MaxFortressSiteChecks"/> 곳만 자리를 확인한다.
        /// </summary>
        float2? FindLaneFortressSite(float2 home)
        {
            var sources = _world.SupplySourcesOf(Team);
            if (sources.Count == 0) return null;
            var enemy = LaneEnemy(home);
            float far = math.distance(home, enemy);
            if (far < 1f) return null;
            var dir = (enemy - home) / far;
            float link = EconomyRules.SupplyRadiusOf(BuildingKind.Fortress, 1);
            var map = _world.Terrain;
            var vision = _world.VisionOf(Team);

            float2 lo = sources[0].Position, hi = lo;
            foreach (var s in sources)
            {
                lo = math.min(lo, s.Position - (s.Radius + link));
                hi = math.max(hi, s.Position + (s.Radius + link));
            }
            int2 c0 = math.max(map.CellOf(lo), 0) / FortressSiteStride * FortressSiteStride;
            int2 c1 = math.min(map.CellOf(hi), new int2(map.Width - 1, map.Height - 1));
            var points = _world.Strategic?.Points.Where(p => StrategicPoints.IsDiscovered(vision, p)).Select(p => p.Position).ToList();

            var candidates = new List<(float Score, float2 Pos)>();
            for (int y = c0.y; y <= c1.y; y += FortressSiteStride)
                for (int x = c0.x; x <= c1.x; x += FortressSiteStride)
                {
                    if (map.MountainLevelAt(x, y) < BuildingCatalog.Fortress.MinMountainLevel || vision.At(x, y) == Visibility.Unexplored) continue;
                    var p = map.CenterOf(x, y);
                    if (!(LaneScore(home, dir, far, p) is float score)) continue;
                    bool linked = false;
                    foreach (var s in sources) linked |= math.distancesq(s.Position, p) <= (s.Radius + link) * (s.Radius + link);
                    if (!linked) continue;
                    if (points != null)
                        foreach (var q in points)
                            if (math.distancesq(p, q) <= FortPointRadius * FortPointRadius) { score -= FortPointBonus; break; }
                    candidates.Add((score, p));
                }
            using var search = _world.BeginSiteSearch();
            foreach (var c in candidates.OrderBy(c => c.Score).ThenBy(c => c.Pos.x).ThenBy(c => c.Pos.y).Take(MaxFortressSiteChecks))
                if (SiteOk(_world.CanPlace(Team, BuildingKind.Fortress, c.Pos)) && !ThreatNear(c.Pos)) return c.Pos;
            return null;
        }

        /// <summary>길목 점수 (낮을수록 좋음). 본진 뒤쪽이거나, 너무 멀거나, 길에서 <see cref="FortLaneWidth"/> 넘게 벗어나면 null.</summary>
        public static float? LaneScore(float2 home, float2 dir, float enemyDistance, float2 p)
        {
            var d = p - home;
            float along = math.dot(d, dir), side = math.length(d - dir * along);
            if (along <= 0f || along > enemyDistance * FortLaneReach || side > FortLaneWidth) return null;
            return side + math.length(d) * 0.25f;
        }

        /// <summary>길목을 정할 때 적이 오는 쪽: 본진에서 가장 가까운 아는 적 건물, 모르면 맵 가운데.</summary>
        float2 LaneEnemy(float2 home)
        {
            float2 best = float2.zero;
            float bestD = float.MaxValue;
            foreach (var p in _knownBuildings.Values)
            {
                float d = math.distancesq(p, home);
                if (d > bestD || (d == bestD && (p.x > best.x || (p.x == best.x && p.y >= best.y)))) continue;
                bestD = d;
                best = p;
            }
            return best;
        }

        // ── 적 성 거르기 (모든 난이도) ──

        /// <summary>시험용: false 면 전처럼 공성 병기가 없어도 적 성을 노린다. 게임에서는 늘 true.</summary>
        public static bool SkipsForts = true;

        /// <summary>이번 판단에서 노리지 않는 적 성의 자리와 목책 반경 (판단마다 새로 채움, 저장하지 않는다).</summary>
        readonly List<(float2 Position, float Radius)> _skippedForts = new List<(float2, float)>();

        /// <summary>이번 판단에서 거른 적 성의 수 (확인용).</summary>
        public int SkippedForts => _skippedForts.Count;

        /// <summary>공성 병기가 없으면 아는 완성된 적 성을 거른다. 짓는 중인 것이 보이는 성은 병사로도 부술 수 있어 거르지 않는다.</summary>
        void FindSkippedForts()
        {
            _skippedForts.Clear();
            if (!SkipsForts || Economy == null) return;
            foreach (var kv in _knownBuildings)
            {
                if (!_world.IsBuilding(kv.Key)) continue;
                var b = _world.BuildingOf(kv.Key);
                if (!EconomyRules.IsFort(b.Kind) || (!b.Complete && (Vision == null || Vision.IsVisible(kv.Value)))) continue;
                _skippedForts.Add((kv.Value, EconomyRules.AttackRadius(b, _world.Terrain.CellSize)));
            }
            if (_skippedForts.Count > 0 && _world.SiegeUnitsOf(Team).Count > 0) _skippedForts.Clear();
        }

        /// <summary>노리지 않는 적 성의 목책 안인지.</summary>
        bool InSkippedFort(float2 p)
        {
            foreach (var f in _skippedForts)
                if (math.distancesq(f.Position, p) <= f.Radius * f.Radius) return true;
            return false;
        }
    }
}
