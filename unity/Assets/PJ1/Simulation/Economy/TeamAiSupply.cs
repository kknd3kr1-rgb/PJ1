using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 보급망 넓히기 (사용자 결정 2026-12-23, docs/game-design.md 13-14 A, 수치는 임시값).
    /// · 끊긴 저장소가 있으면 보급망과 그 저장소 사이를 잇는 저장소를 먼저 짓는다.
    /// · 부대 병력의 <see cref="FrontOutShare"/> 넘게 보급 밖이면, 보급 밖에서 가장 큰 부대 무리(주력) 쪽으로 보급망 끝에서 저장소를 하나 잇는다.
    /// 부대 가운데 위치와 보급원만 본다 (자리 후보 확인 말고는 유닛 순회 없음).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>저장소 상한 (식량용 + 전선, 짓는 중 포함). 단계 전진(13-17, 사용자 결정 2026-12-24)으로 4 → 6.</summary>
        public const int MaxAllStorehouses = 6;

        /// <summary>보급원 반경 끝에서 저장소 반경의 이 배만큼 더 나가 짓는다 (나머지 0.2배만큼 반경이 겹친다).</summary>
        public const float FrontStep = 0.8f;

        /// <summary>부대 병력이 이 비율 넘게 보급 밖이면 넓힌다 (13-14 측정 목표 30%).</summary>
        public const float FrontOutShare = 0.3f;

        /// <summary>이 거리 안의 부대는 한 무리로 센다.</summary>
        public const float FrontGroupRadius = 40f;

        /// <summary>주력 자리에서 이만큼 뒤에 짓는다.</summary>
        public const float FrontStandOff = 15f;

        /// <summary>아는 적이 이 거리 안에 있는 자리에는 짓지 않는다 (일꾼을 적 앞으로 보내지 않게).</summary>
        public const float FrontEnemyDistance = 30f;

        /// <summary>전선 저장소를 지을지 (쉬움 난이도는 끔, 13-5·13-14).</summary>
        public bool AllowFrontStorehouses { get; set; } = true;

        public int FrontStorehousesPlaced { get; private set; }

        /// <summary>전선 저장소를 지을 자리 (지을 필요가 없거나 자리가 없으면 null). 비용은 보지 않는다.</summary>
        float2? FrontStorehouseSpot(List<(Entity Entity, Building Info)> buildings)
        {
            if (!AllowFrontStorehouses || buildings.Count(b => b.Info.Kind == BuildingKind.Storehouse) >= MaxAllStorehouses
                || !buildings.Any(b => b.Info.Kind == BuildingKind.Barracks && b.Info.Complete)) return null;
            var sources = _world.SupplySourcesOf(Team);
            if (sources.Count == 0) return null;
            float own = BuildingCatalog.Storehouse.SupplyRadius;

            // ① 끊긴 저장소 잇기: 보급망 끝과 가장 가까운 것부터
            float2? cut = null;
            float bestGap = float.MaxValue;
            foreach (var b in buildings)
            {
                if (b.Info.Kind != BuildingKind.Storehouse || !b.Info.Complete) continue;
                var p = _world.PositionOf(b.Entity);
                float gap = sources.Min(s => math.distance(s.Position, p) - s.Radius);
                if (sources.Any(s => math.distancesq(s.Position, p) < 0.01f) || gap >= bestGap) continue;
                bestGap = gap;
                cut = p;
            }
            // 양쪽 반경 끝의 가운데 (한 번에 못 이으면 한 걸음만)
            if (cut is float2 c && SpotToward(sources, c, s => s.Radius + math.min(own * FrontStep, (math.distance(s.Position, c) - s.Radius - own) * 0.5f)) is float2 link)
                return link;

            // ② 주력 쪽으로 넓히기
            return ArmyOutOfSupply(sources) is float2 army
                ? SpotToward(sources, army, s => math.min(s.Radius + own * FrontStep, math.distance(s.Position, army) - FrontStandOff))
                : null;
        }

        /// <summary>
        /// 부대의 본대: 요충지에 섰거나 지키러 떼어 보낸 병력(주둔 표시)을 뺀 나머지의 가운데와 수. 남는 병력이 없으면 null.
        /// 요충지에 선 병력은 보급 안이라 빼고, 본대까지 함께 빼지는 않는다 (2026-12-27, 일부만 떼어 보내면 앞에 나간 본대의 전선 저장소를 안 짓던 것).
        /// <see cref="Battlefield.SquadCenter"/> 처럼 합류하러 오는 중인 병력은 가운데에서 빼고, 그 병력뿐일 때만 쓴다.
        /// </summary>
        public static (float2 Center, int Count)? MainBody(Battlefield world, Squad squad)
        {
            float2 sum = float2.zero, joiningSum = float2.zero;
            int n = 0, joining = 0;
            foreach (var u in squad.Units)
            {
                if (!world.IsAlive(u)) continue;
                var s = world.StrategyOf(u);
                if (s.HeldPoint >= 0 || s.HasGarrison) continue;
                if (world.IsJoining(u)) { joiningSum += world.PositionOf(u); joining++; continue; }
                sum += world.PositionOf(u);
                n++;
            }
            if (n + joining == 0) return null;
            return (n > 0 ? sum / n : joiningSum / joining, n + joining);
        }

        /// <summary>부대 병력이 <see cref="FrontOutShare"/> 넘게 보급 밖이면, 보급 밖에서 가장 큰 부대 무리의 가운데 부대 위치.</summary>
        float2? ArmyOutOfSupply(IReadOnlyList<(float2 Position, float Radius)> sources)
        {
            int total = 0, outside = 0;
            var outs = new List<(float2 Position, int Count)>();
            foreach (var squad in _world.SquadsOf(Team).Squads)
            {
                total += squad.Count;
                if (!(MainBody(_world, squad) is (float2 center, int count))) continue;   // 모두 주둔 중
                if (sources.Any(s => math.distancesq(s.Position, center) <= s.Radius * s.Radius)) continue;
                outside += count;
                outs.Add((center, count));
            }
            if (outs.Count == 0 || outside <= total * FrontOutShare) return null;
            float2 best = outs[0].Position;
            int most = -1;
            foreach (var a in outs)
            {
                int near = outs.Where(b => math.distancesq(a.Position, b.Position) <= FrontGroupRadius * FrontGroupRadius).Sum(b => b.Count);
                if (near <= most) continue;
                most = near;
                best = a.Position;
            }
            return best;
        }

        /// <summary>
        /// target 에 가까운 보급원부터, 그쪽으로 reach m 나간 곳에서 안쪽·옆으로 옮겨 가며 지을 수 있는 자리를 찾는다.
        /// 보급원과 반경이 겹치고 보급망을 target 쪽으로 넓히는 자리만.
        /// </summary>
        float2? SpotToward(IReadOnlyList<(float2 Position, float Radius)> sources, float2 target, System.Func<(float2 Position, float Radius), float> reach)
        {
            const int maxSources = 3;
            float own = BuildingCatalog.Storehouse.SupplyRadius;
            float covered = sources.Min(s => math.distance(s.Position, target) - s.Radius);   // 지금 보급망 끝에서 남은 거리
            List<float2> enemies = null;
            int checks = 0;
            using var search = _world.BeginSiteSearch();
            foreach (var s in sources.OrderBy(s => math.distance(s.Position, target) - s.Radius).ThenBy(s => s.Position.x).ThenBy(s => s.Position.y).Take(maxSources))
            {
                var straight = math.normalizesafe(target - s.Position);
                float far = reach(s);
                // 곧은 쪽이 산·숲에 막히면 ±15·30·45도로 비켜 같은 찾기를 한다 (2026-12-27 TODO "전선 저장소 자리 찾기 넓히기", 테스트2 지도 1,000개 어림:
                // 막히는 자리 52~55% → 28~29%). 규칙(보급원 반경 안·목표 쪽으로 넓어질 것·적과 거리)은 그대로다.
                bool enemyBlocked = false;   // 지을 땅은 있는데 적 때문에 못 지었는지
                int angles = Thinks % SpotSideEvery == 1 ? SpotAngles.Length : 1;   // 비켜 찾기는 판단 세 번에 한 번 (막힌 자리에서 판단마다 270번씩 재지 않게)
                for (int a = 0; a < angles; a++)
                {
                    float angle = SpotAngles[a];
                    if (enemyBlocked) break;   // 적이 막은 것이면 비키지 않는다 (적 앞에는 짓지 않는다는 규칙 그대로, 비키기는 땅이 막았을 때만)
                    var dir = Rotate(straight, math.radians(angle));
                    var side = new float2(-dir.y, dir.x);
                    for (float t = far; t >= math.max(far - 24f, 8f); t -= 6f)
                        for (int i = 0; i < 9; i++)
                        {
                            var p = s.Position + dir * t + side * ((i + 1) / 2 * 6f * (i % 2 == 0 ? 1f : -1f));   // 가운데 → 좌우 번갈아 24m 까지
                            if (math.distance(p, s.Position) > s.Radius + own - 1f || math.distance(p, target) - own > covered - 1f) continue;
                            if (++checks > MaxSpotChecks) return null;   // 자리 찾기 비용 상한 (순간 멈춤을 늘리지 않게)
                            if (!SiteOk(_world.CanPlace(Team, BuildingKind.Storehouse, p))) continue;
                            enemies ??= KnownEnemyPositions();
                            if (enemies.Any(e => math.distancesq(e, p) < FrontEnemyDistance * FrontEnemyDistance)) { enemyBlocked = true; continue; }
                            return p;
                        }
                }
            }
            return null;
        }

        /// <summary>전선 저장소 자리를 찾는 방향: 곧은 쪽 먼저, 막히면 좌우 번갈아 15도씩 45도까지.</summary>
        static readonly float[] SpotAngles = { 0f, 15f, -15f, 30f, -30f, 45f, -45f };

        /// <summary>한 번 찾을 때 자리를 실제로 재 보는(CanPlace) 수의 상한. 곧은 쪽만 볼 때 보급원 셋 × 45 = 135 였다.</summary>
        public const int MaxSpotChecks = 270;

        /// <summary>비켜 찾기(±15~45도)를 하는 판단 간격 (첫 판단부터 세 번에 한 번). 곧은 쪽은 판단마다 전처럼 본다.</summary>
        public const int SpotSideEvery = 3;

        static float2 Rotate(float2 v, float radians)
        {
            math.sincos(radians, out float sin, out float cos);
            return new float2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }

        static bool SiteOk(PlaceResult r)
            => r is PlaceResult.Ok or PlaceResult.NotEnoughFood or PlaceResult.NotEnoughWood or PlaceResult.NotEnoughStone;

        /// <summary>아는 적 유닛(정찰대 제외)과 건물의 위치.</summary>
        List<float2> KnownEnemyPositions()
        {
            var list = new List<float2>(_knownBuildings.Values);
            foreach (var u in _world.UnitsThisTick())
                if (u.Team != Team && !u.Stats.IsScout && Knows(u)) list.Add(u.Position);
            return list;
        }
    }
}
