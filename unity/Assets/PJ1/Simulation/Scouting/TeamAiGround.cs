using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>적을 치러 갈 땅: 보통, 불리함(적이 높은 곳이나 물 건너), 적이 물속.</summary>
    public enum AttackGround : byte { Even, Bad, Wet }

    /// <summary>
    /// 어려움·매우 어려움 AI 지형 고르기 (기획 2026-12-29, unity/Logs/terrain-audit-ai.md 안 ②·④).
    /// ② 본진 방어: 사령부로 오는 적과 사령부 사이의 언덕에 먼저 서서 기다렸다 받는다. 적이 우리를 때리기 시작했거나 오래 기다렸으면 전처럼 나가서 친다.
    /// ④ 공격 문턱: 적이 높은 곳이나 물 건너에 있으면 병력이 더 모일 때까지 기다리고, 가까운 적이 물속에 있으면 적은 병력으로도 바로 친다.
    /// 모두 판단 때만 계산한다: 적 유닛 수에 비례하는 한 번 훑기 + 부대마다 칸 몇십 개.
    /// 기다림 시계는 저장하지 않는다 (불러오면 처음부터 다시 잰다).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>시험·측정용: false 면 이 파일의 판단을 모두 끈다.</summary>
        public static bool UsesGround = true;

        // ── ② 언덕에서 본진 방어 ───────────────────────────────

        /// <summary>사령부에서 이 거리 안의 언덕만 쓴다 (m).</summary>
        public const float HomeHillRadius = 80f;

        /// <summary>적이 이보다 적으면 기다리지 않고 바로 친다.</summary>
        public const int HomeHillMinThreat = 6;

        /// <summary>적이 우리를 때리지 않아도 이만큼(초) 기다렸으면 나가서 친다.</summary>
        public const float HomeHillMaxWait = 45f;   // 150m 에서 오는 보병(초속 3.9m)이 언덕까지 약 27초: 닿기 전에 버리고 나가지 않게 (임시값)

        /// <summary>적보다 이만큼(m) 넘게 사령부 쪽에 있는 언덕만 쓴다 (적 앞에서 자리를 잡다 맞지 않게).</summary>
        public const float HomeHillLead = 20f;

        /// <summary>
        /// 적이 언덕 자리의 이 거리(m, 무리 반지름은 따로 더함) 안에 오면 근접 병력이 내려친다. 자리가 언덕 끝이라 적이 발치에 있을 때다:
        /// 더 멀리서 풀면 평지까지 내려가 싸우고, 늦게 풀면 적이 올라와 같은 높이에서 싸운다.
        /// </summary>
        public const float HomeHillStrike = 8f;

        /// <summary>언덕 끝에서 물러서는 거리 (m, 무리 반지름은 따로 더함): 앞줄이 언덕 끝에 선다.</summary>
        const float HomeHillSetback = 1f;

        /// <summary>count 기가 모여 선 무리의 반지름 어림 (m).</summary>
        static float CrowdRadius(int count) => 0.6f * math.sqrt(count);

        /// <summary>언덕을 찾는 자리: 사령부에서 적 쪽으로 이만큼 나간 곳들 (m). 둘레 30m 씩 본다.</summary>
        static readonly float[] HomeHillSteps = { 30f, 50f, 70f };

        readonly HashSet<Entity> _hillSent = new HashSet<Entity>();   // 이번 위협에서 언덕으로 보낸 유닛
        readonly List<float2> _hillSpots = new List<float2>();        // 이번 위협에서 쓴 언덕 (판단마다 자리가 흔들리지 않게)
        readonly List<float2> _hillWaiting = new List<float2>();      // 이번 판단에서 기다리는 언덕
        float _hillWaitStart = -1f;
        bool _hillStruck;   // 근접 병력이 내려치기 시작했는지

        /// <summary>언덕으로 보낸 유닛 수 (누적, 측정용, 저장하지 않음).</summary>
        public int HillDefendersSent { get; private set; }

        /// <summary>이 언덕이 home 으로 오는 enemy 를 받기에 맞는지: 사령부 가까이, 적보다 앞서, 오는 길 곁.</summary>
        static bool HomeHillFits(float2 home, float2 spot, float2 enemy)
        {
            float toEnemy = math.distance(home, enemy);
            if (math.distance(home, spot) > math.min(HomeHillRadius, toEnemy - HomeHillLead) || math.distance(spot, enemy) < HomeHillLead) return false;
            var dir = (enemy - home) / math.max(toEnemy, 1e-3f);
            var rel = spot - home;
            float along = math.dot(rel, dir);
            return along > 0f && math.distance(rel, dir * along) <= SquadRules.NoticeRange;   // 지나가는 적을 알아챌 수 있는 거리
        }

        /// <summary>사령부 home 으로 오는 enemy 를 받을 언덕: 오는 길 곁에서 가장 높은 곳 (같으면 사령부에 가까운 언덕)의 적 쪽 끝. count = 설 병력 수 어림. 없으면 null.</summary>
        public static float2? HomeHillSpot(TerrainMap map, float2 home, float2 enemy, int count)
        {
            var dir = math.normalizesafe(enemy - home);
            float2? best = null;
            int bestLevel = 0;
            foreach (float t in HomeHillSteps)
            {
                if (t > math.distance(home, enemy) - HomeHillLead) break;
                var from = home + dir * t;
                if (!map.IsPassable(from, mounted: true)) continue;
                var at = HighHoldSpot(map, from) ?? from;   // 이미 가장 높은 칸이면 그 자리
                var info = map.InfoAt(at);
                if (info.Type != TerrainType.Mountain || info.Elevation <= bestLevel || !HomeHillFits(home, at, enemy)) continue;
                bestLevel = info.Elevation;
                best = at;
            }
            if (!(best is float2 top)) return null;
            var brow = TowardBrow(map, top, enemy, HomeHillSetback + CrowdRadius(count));
            return HomeHillFits(home, brow, enemy) ? brow : top;
        }

        /// <summary>top 에서 적 쪽으로 같은 높이(또는 더 높은 곳)가 이어지는 끝까지 간 뒤 setback 만큼 물러난 자리. 끝이 그보다 가까우면 top 그대로.</summary>
        static float2 TowardBrow(TerrainMap map, float2 top, float2 enemy, float setback)
        {
            var dir = math.normalizesafe(enemy - top);
            int level = map.InfoAt(top).Elevation;
            float brow = 0f;
            for (float d = 1f; d <= HighHoldRadius; d += 1f)
            {
                var info = map.InfoAt(top + dir * d);
                if (info.Elevation < level || !info.PassableFor(mounted: true)) break;
                brow = d;
            }
            return top + dir * math.max(0f, brow - setback);
        }

        /// <summary>at 에 온 적 threat 기를 기다렸다 받을 언덕. 어려움이 아니거나, 적이 이미 때리고 있거나, 오래 기다렸으면 null (바로 친다).</summary>
        float2? HomeHillFor(int threat, float2 at)
        {
            if (!UsesGround || !HardLike || _homes.Count == 0 || threat < HomeHillMinThreat || _homeHits.Count > 0) return null;
            if (_hillWaitStart >= 0f && Now - _hillWaitStart > HomeHillMaxWait) return null;
            var home = _homes[0];
            foreach (var h in _homes) if (math.distancesq(h, at) < math.distancesq(home, at)) home = h;
            foreach (var s in _hillSpots) if (HomeHillFits(home, s, at)) return s;
            return HomeHillSpot(_world.Terrain, home, at, threat * HomeDefendRatio);
        }

        /// <summary>언덕으로 보낸 유닛이 가는 중이거나 거기 서 있는지.</summary>
        bool OnHill(in UnitView u, float2 hill)
            => _hillSent.Contains(u.Entity)
               && math.distancesq(u.HasMoveOrder ? u.Order.Slot : u.Position, hill) <= HomeGoingRadius * HomeGoingRadius;

        /// <summary>적보다 먼저 닿을 수 있는 병력이 있는지 (처음 보낼 때만 본다).</summary>
        static bool ReachesFirst(List<UnitView> free, float2 hill, float2 enemy)
        {
            float d = math.distancesq(hill, enemy);
            foreach (var u in free) if (math.distancesq(u.Position, hill) < d) return true;
            return false;
        }

        /// <summary>언덕에서 기다리기 시작한다 (판단마다, 보낸 유닛이 있든 없든).</summary>
        void WaitOnHill(float2 hill)
        {
            if (_hillWaitStart < 0f) _hillWaitStart = Now;
            if (!_hillSpots.Any(s => math.all(s == hill))) _hillSpots.Add(hill);
            if (!_hillWaiting.Any(s => math.all(s == hill))) _hillWaiting.Add(hill);
        }

        void SentToHill(IEnumerable<UnitView> units)
        {
            foreach (var u in units)
                if (_hillSent.Add(u.Entity)) HillDefendersSent++;
        }

        /// <summary>언덕에 닿은 유닛은 자리를 지킨다: 28m 밖에서 알아채고 언덕을 버리고 내려가지 않게. 근접 병력은 적이 다가오면 푼다.</summary>
        void HoldHill(IReadOnlyList<UnitView> units, float2 hill)
        {
            List<Entity> arrived = null;
            foreach (var u in units)
            {
                if (u.Team != Team || u.Order.Hold || u.Order.Joining || !IsIdle(u) || !OnHill(u, hill)) continue;
                if (_hillStruck && !u.Stats.IsRanged) continue;
                (arrived ??= new List<Entity>()).Add(u.Entity);
            }
            if (arrived != null) _world.HoldPosition(arrived);
        }

        /// <summary>1초마다·판단마다: 적이 언덕 발치에 오거나 우리가 맞기 시작하면 근접 병력의 지키기를 풀어 내려치게 한다. 적 수 × 언덕 수만 본다.</summary>
        void StrikeFromHill()
        {
            if (_hillStruck || _hillSent.Count == 0) return;
            float reach = HomeHillStrike + CrowdRadius(_hillSent.Count);
            bool near = _homeHits.Count > 0;   // 화살을 맞으며 서 있지 않게
            foreach (var s in _homeSeen.Values)
                foreach (var h in _hillSpots) near |= math.distancesq(s.Position, h) <= reach * reach;
            if (!near) return;
            _hillStruck = true;
            FreeHill(meleeOnly: true);
        }

        /// <summary>언덕에서 지키던 유닛의 지키기를 푼다. 치고 있는 궁병은 그대로 둔다.</summary>
        void FreeHill(bool meleeOnly)
        {
            var ids = new List<Entity>();
            foreach (var e in _hillSent)
            {
                if (!_world.IsAlive(e) || !_world.OrderOf(e).Hold) continue;
                bool ranged = _world.EntityManager.GetComponentData<UnitCore>(e).Stats.IsRanged;
                if (ranged && (meleeOnly || _world.TargetOf(e) != Entity.Null)) continue;
                ids.Add(e);
            }
            if (ids.Count == 0) return;
            var em = _world.EntityManager;
            ids.Sort((a, b) => em.GetComponentData<UnitCore>(a).Id.CompareTo(em.GetComponentData<UnitCore>(b).Id));   // 늘 같은 차례로
            _world.Stop(ids);
        }

        /// <summary>본진이 조용해졌다: 지키기를 풀고 처음으로 돌린다.</summary>
        void EndHill()
        {
            if (_hillSent.Count > 0) FreeHill(meleeOnly: false);
            _hillSent.Clear();
            _hillSpots.Clear();
            _hillWaitStart = -1f;
            _hillStruck = false;
        }

        /// <summary>본진 가까이의 enemy 를 노리려는 부대가 대신 갈 언덕 (기다리는 중이 아니면 null).</summary>
        float2? WaitingHillFor(float2 enemy)
        {
            if (_hillWaiting.Count == 0 || !_homes.Any(h => math.distancesq(h, enemy) <= HomeDefendRadius * HomeDefendRadius)) return null;
            var best = _hillWaiting[0];
            foreach (var h in _hillWaiting) if (math.distancesq(h, enemy) < math.distancesq(best, enemy)) best = h;
            return best;
        }

        // ── ④ 땅에 따라 바꾸는 공격 문턱 ───────────────────────

        /// <summary>불리한 땅에서는 우리가 이 배 이상일 때만 친다 (보통 땅은 <see cref="HardAttackRatio"/>).</summary>
        public const float BadGroundRatio = 1.6f;

        /// <summary>적이 물속이면 이만큼만 있어도 친다 (물속은 받는 피해 +15%, 낮은 땅).</summary>
        public const float WetGroundRatio = 0.8f;

        /// <summary>적이 물속일 때 바로 치는 거리 (m). 더 멀면 닿기 전에 건넌다.</summary>
        public const float WetStrikeRange = 50f;

        /// <summary>적 앞 이만큼(m)의 땅을 본다: 싸움이 벌어지는 곳.</summary>
        public const float GroundLook = 40f;

        /// <summary>적이 이 단계 넘게 높으면 불리한 땅.</summary>
        public const float BadGroundLevels = 2f;

        /// <summary>불리한 땅 앞에서 이만큼(초) 기다렸으면 같은 시간 동안 이 판단을 쉬고 그냥 친다 (공격이 끊기지 않게).</summary>
        public const float GroundMaxWait = 60f;

        float _groundWaitStart = -1f, _groundFreeUntil = -1f;
        bool _groundHeld;
        readonly Dictionary<int, (float Elevation, int Wet, int Count)> _enemyGround = new Dictionary<int, (float, int, int)>();   // 적 무리마다 (판단마다 다시)

        /// <summary>불리한 땅이라 기다린 판단 수, 물속의 적을 바로 친 수 (누적, 측정용, 저장하지 않음).</summary>
        public int GroundHolds { get; private set; }
        public int WetStrikes { get; private set; }

        /// <summary>판단마다: 보이는 적의 높이와 물속 여부를 무리마다 더한다.</summary>
        void NoteEnemyGround(int key, float2 position)
        {
            if (!UsesGround || !HardLike) return;
            var info = _world.Terrain.InfoAt(position);
            _enemyGround.TryGetValue(key, out var g);
            _enemyGround[key] = (g.Elevation + info.Elevation, g.Wet + (info.DamageTaken > 1f ? 1 : 0), g.Count + 1);
        }

        AttackGround GroundTo(float2 from, float2 enemy, int key)
        {
            if (!UsesGround || !HardLike || Economy == null) return AttackGround.Even;
            if (_enemyGround.TryGetValue(key, out var g)) return GroundFor(_world.Terrain, from, enemy, g.Elevation / g.Count, g.Wet / (float)g.Count);
            return GroundFor(_world.Terrain, from, enemy, _world.Terrain.InfoAt(enemy).Elevation, 0f);   // 기억 속의 적·건물
        }

        /// <summary>
        /// from 에서 enemy 를 치러 갈 때의 땅. 적 절반 이상이 물속이고 가까우면 Wet.
        /// 적 앞 <see cref="GroundLook"/> m 에 물줄기가 있거나(여울·다리는 괜찮음) 적이 그 땅보다 <see cref="BadGroundLevels"/> 단계 넘게 높으면 Bad.
        /// </summary>
        public static AttackGround GroundFor(TerrainMap map, float2 from, float2 enemy, float enemyElevation, float wetShare)
        {
            float distance = math.distance(from, enemy);
            if (wetShare >= 0.5f) return distance <= WetStrikeRange ? AttackGround.Wet : AttackGround.Even;
            var back = (from - enemy) / math.max(distance, 1e-3f);
            float look = math.min(GroundLook, distance);
            for (float s = 0f; s <= look; s += map.CellSize)
            {
                var info = map.InfoAt(enemy + back * s);
                if (info.DamageTaken > 1f || enemyElevation - info.Elevation >= BadGroundLevels - 1e-3f) return AttackGround.Bad;
            }
            return AttackGround.Even;
        }

        static bool GroundStrongEnough(int ours, int enemies, AttackGround ground)
            => ours >= enemies * (ground == AttackGround.Bad ? BadGroundRatio : WetGroundRatio) - 1e-3f;

        /// <summary>첫 공격 뒤: 불리한 땅의 적을 치기에 병력이 모자라면 true (기다린다).</summary>
        bool HoldsBadGround(AttackGround ground, float2 center, float2 target, List<UnitView> idle, Dictionary<int, (float2 Sum, int Count)> enemyCells, int targetKey)
        {
            if (ground != AttackGround.Bad || Now < _groundFreeUntil) return false;
            var (ours, enemies) = LocalForces(center, target, idle, enemyCells, targetKey);
            if (GroundStrongEnough(ours, enemies, ground)) return false;
            if (_groundWaitStart < 0f) _groundWaitStart = Now;
            else if (Now - _groundWaitStart > GroundMaxWait)
            {
                _groundWaitStart = -1f;
                _groundFreeUntil = Now + GroundMaxWait;
                return false;
            }
            _groundHeld = true;
            GroundHolds++;
            return true;
        }

        /// <summary>불리한 땅의 적을 기다리는 자리는 적과 <see cref="GroundLook"/> m 넘게 떨어져야 한다 (적이 선 언덕을 높은 대기 자리로 고르지 않게).</summary>
        static bool WaitsClear(AttackGround ground, float2 spot, float2 enemy)
            => ground != AttackGround.Bad || math.distancesq(spot, enemy) > GroundLook * GroundLook;

        /// <summary>판단을 마칠 때: 기다린 부대가 없으면 시계를 지운다.</summary>
        void EndGroundWait()
        {
            if (!_groundHeld) _groundWaitStart = -1f;
        }
    }
}
