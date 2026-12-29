using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 단계 전진 (사용자 결정 2026-12-24, docs/game-design.md 13-17, 수치는 임시값).
    /// ① 노리는 적이 보급망 끝에서 <see cref="AdvanceReach"/> 넘게 멀면 보급망 끝 + <see cref="FrontStandOff"/> 까지만 공격 이동하고 기다린다
    ///   (그 사이 13-14 전선 저장소가 그쪽으로 지어져 보급망이 늘면 다시 한 걸음). 저장소 상한이 찼거나 <see cref="AdvanceMaxWait"/> 초 넘게
    ///   보급원이 늘지 않으면 거기서 기다리던 부대만 한 번 곧장 공격한다
    ///   (사용자 결정 2026-12-26: 다음에 나가는 부대는 다시 보급망 끝에서 멈춘다. 전에는 보급원이 늘 때까지 모두 계속 곧장 공격했다).
    /// ② 앞 정찰: 정찰 가능한 유닛 <see cref="ForwardScouts"/> 기를 보급망 끝에서 목표 쪽 <see cref="ForwardScoutDistance"/> m 로 보낸다.
    /// ③ 보급선 수비대: 본진에서 가장 먼 완성된 저장소 <see cref="GuardedStorehouses"/> 곳에 <see cref="FrontGuardSize"/> 기씩 남긴다 (주둔 표시).
    /// 판단 한 번에 보급원 수십 개·부대 가운데·정찰 몇 기만 본다.
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>적이 보급망 끝에서 이 거리 안이면 바로 공격한다 (저장소 반경 1개).</summary>
        public const float AdvanceReach = 30f;

        /// <summary>전진 지점에서 보급원이 늘지 않은 채 이만큼 기다리면 그냥 공격한다.
        /// 90 → 45 (기획·밸런스 2026-12-26, 새 경제 재측정 balance-ai-econ2: 6판 중 5판이 30분 안에 안 끝나고 부대별 전진 멈춤이 많음 — 보통 63~114·어려움 105~245, 효과는 재측정으로 확인).</summary>
        public const float AdvanceMaxWait = 45f;

        /// <summary>전진 지점에서 이 거리 안에 모여 있으면 거기서 기다리던 부대로 본다.</summary>
        const float AdvanceHoldRadius = 25f;

        /// <summary>앞 정찰 수.</summary>
        public const int ForwardScouts = 2;

        /// <summary>앞 정찰은 보급망 끝에서 목표 쪽으로 이만큼 나간 자리를 본다.</summary>
        public const float ForwardScoutDistance = 60f;

        /// <summary>앞 정찰 자리가 이만큼 넘게 바뀌면 다시 보낸다.</summary>
        const float ForwardScoutRepath = 15f;

        /// <summary>수비대를 두는 저장소 수 (본진에서 먼 순).</summary>
        public const int GuardedStorehouses = 2;

        /// <summary>저장소 하나에 남기는 수비대 수.</summary>
        public const int FrontGuardSize = 8;

        /// <summary>단계 전진을 쓰는지: 경제가 있고 전선 저장소를 짓는 팀만 (쉬움은 안 짓는다).</summary>
        bool Advances => Economy != null && AllowFrontStorehouses;

        float _advanceWaitStart = -1f;
        int _advanceSources;
        bool _advanceRelease, _advanceReleased;   // 이번 판단에서만 쓴다: 기다리던 부대를 보내도 되는지, 보냈는지
        readonly Dictionary<Entity, float2> _forwardScouts = new Dictionary<Entity, float2>();
        readonly Dictionary<Entity, List<Entity>> _guardOrders = new Dictionary<Entity, List<Entity>>();

        public int AdvanceHolds { get; private set; }
        public int AdvanceGiveUps { get; private set; }
        public int ForwardScoutsSent { get; private set; }
        public int FrontGuardsSent { get; private set; }

        /// <summary>앞 정찰이 볼 자리 (전진을 멈춘 부대가 있는 동안만, 없으면 null).</summary>
        float2? _advanceAim;

        float Now => _world.TickNumber * SimTime.TickSeconds;

        /// <summary>
        /// 이번 판단을 시작할 때 부른다. 기다림 시계를 맞추고, 단계 전진을 쓰지 않는 때면 false.
        /// </summary>
        bool AdvanceAllowed(IReadOnlyList<(float2 Position, float Radius)> sources)
        {
            _advanceRelease = _advanceReleased = false;
            if (!Advances || sources.Count == 0) return false;
            if (_world.BuildingsOf(Team).Count(b => _world.BuildingOf(b).Kind == BuildingKind.Storehouse) >= MaxAllStorehouses) return false;
            if (_advanceWaitStart < 0f) return true;
            if (sources.Count > _advanceSources)
            {
                // 보급망이 늘었다: 다시 처음부터 잰다
                _advanceWaitStart = Now;
                _advanceSources = sources.Count;
                return true;
            }
            if (Now - _advanceWaitStart > AdvanceMaxWait)
            {
                // 오래 기다렸다: 전진 지점의 부대만 이번 한 번 곧장 보낸다 (AdvanceGoal). 저장소가 부서져 줄었으면 그 수에서 다시 센다
                _advanceSources = math.min(_advanceSources, sources.Count);
                _advanceRelease = true;
            }
            return true;
        }

        /// <summary>보급망 끝에서 p 까지 남은 거리 (안이면 음수)와 그 보급원.</summary>
        static (float Gap, int Source) EdgeGap(IReadOnlyList<(float2 Position, float Radius)> sources, float2 p)
        {
            float best = float.MaxValue;
            int at = -1;
            for (int i = 0; i < sources.Count; i++)
            {
                float gap = math.distance(sources[i].Position, p) - sources[i].Radius;
                if (gap < best) { best = gap; at = i; }
            }
            return (best, at);
        }

        /// <summary>
        /// 자리 from 의 부대가 노릴 자리 goal 을 단계 전진에 맞춰 바꾼다: 보급망 끝에서 <see cref="AdvanceReach"/> 안이면 그대로,
        /// 더 멀면 가장 가까운 보급원 끝에서 goal 쪽으로 <see cref="FrontStandOff"/> 나간 자리.
        /// 오래 기다린 부대와, 이미 보급망 밖에서 적 가까이 있는 부대(싸우다 등을 돌리지 않게)는 그대로 간다.
        /// </summary>
        float2 AdvanceGoal(IReadOnlyList<(float2 Position, float Radius)> sources, float2 goal, float2 from)
        {
            var (gap, at) = EdgeGap(sources, goal);
            if (at < 0 || gap <= AdvanceReach) return goal;
            if (math.distancesq(from, goal) <= FirstAttackRadius * FirstAttackRadius && EdgeGap(sources, from).Gap > AdvanceReach) return goal;
            var s = sources[at];
            var dir = math.normalizesafe(goal - s.Position);
            var hold = s.Position + dir * (s.Radius + FrontStandOff);
            hold = HoldSpot(hold, out bool high);   // 어려움: 둘레의 높은 칸에서 기다린다 (TeamAiHighGround.cs). 풀 때도 같은 자리로 잰다
            // 전진 지점에 설 수 없는 지형이면 가까이 모이지 못하므로, 두 배를 기다리면 어디 있든 보낸다
            if (_advanceRelease && (math.distancesq(from, hold) <= AdvanceHoldRadius * AdvanceHoldRadius || Now - _advanceWaitStart > 2f * AdvanceMaxWait))
            {
                _advanceReleased = true;
                return goal;
            }
            if (_advanceWaitStart < 0f)
            {
                _advanceWaitStart = Now;
                _advanceSources = sources.Count;
            }
            AdvanceHolds++;
            if (high) HighHolds++;
            _advanceAim = s.Position + dir * (s.Radius + ForwardScoutDistance);
            return hold;
        }

        /// <summary>판단을 마칠 때 부른다: 멈춘 부대가 없으면 기다림 시계를 지우고, 기다리던 부대를 보냈으면 남은 부대는 처음부터 다시 잰다.</summary>
        void EndAdvance(bool held)
        {
            if (_advanceReleased)
            {
                AdvanceGiveUps++;
                _advanceWaitStart = Now;
                _advanceReleased = false;
            }
            if (held) return;
            _advanceWaitStart = -1f;
            _advanceAim = null;
        }

        /// <summary>앞 정찰 후보인지: 정찰 유닛이거나 자동 탐색이 가능한 유닛 (정찰대 편성 소속은 팀째로 돌므로 뺀다).</summary>
        bool ForwardScoutCandidate(in UnitView u)
            => u.Team == Team && !IsWorker(u) && (u.Stats.IsScout || ScoutExplorer.CanExplore(u.Stats))
               && _world.ScoutsOf(Team).TeamOf(u.Entity) == null && !_huntTargetOf.ContainsKey(u.Entity);

        /// <summary>
        /// 앞 정찰: <see cref="_advanceAim"/> 이 있으면 <see cref="ForwardScouts"/> 기를 그 자리로 보내고, 없으면 풀어 자동 탐색으로 돌린다.
        /// 정찰대 밖에서 자동 탐색 중이던 유닛을 먼저 쓰고 (새 유닛을 빼 오지 않음),
        /// 없으면 탐색 중인 정찰대가 둘 이상일 때 가까운 한 팀을 팀째로 보낸다 (2026-12-25, 정찰병은 모두 정찰대라 전에는 한 번도 나가지 않았다).
        /// </summary>
        void ManageForwardScouts(IReadOnlyList<UnitView> units)
        {
            foreach (var e in _forwardScouts.Keys.Where(e => !_world.IsAlive(e)).ToList()) _forwardScouts.Remove(e);
            if (!(_advanceAim is float2 aim))
            {
                foreach (var e in _forwardScouts.Keys.ToList()) _world.SetAutoExplore(e, true);
                _forwardScouts.Clear();
                return;
            }
            if (_forwardScouts.Count < ForwardScouts)
                foreach (var u in units.Where(u => u.Strategy.AutoExplore && !_forwardScouts.ContainsKey(u.Entity) && ForwardScoutCandidate(u))
                                       .OrderBy(u => math.distancesq(u.Position, aim)).ThenBy(u => u.Id))
                {
                    if (_forwardScouts.Count >= ForwardScouts) break;
                    _world.SetAutoExplore(u.Entity, false);
                    _forwardScouts[u.Entity] = new float2(float.MaxValue);
                    ForwardScoutsSent++;
                }
            if (_forwardScouts.Count == 0)
            {
                var teams = _world.ScoutsOf(Team).Teams
                    .Where(t => t != null && t.IsScout && t.Count > 0 && t.Units.All(e => _world.IsAlive(e) && _world.StrategyOf(e).AutoExplore && !_huntTargetOf.ContainsKey(e)))
                    .OrderBy(t => math.distancesq(_world.PositionOf(t.Units[0]), aim)).ThenBy(t => t.Index).ToList();
                if (teams.Count >= 2)
                    foreach (var e in teams[0].Units)
                    {
                        _world.SetAutoExplore(e, false);
                        _forwardScouts[e] = new float2(float.MaxValue);
                        ForwardScoutsSent++;
                    }
            }
            foreach (var e in _forwardScouts.Keys.ToList())
            {
                bool idle = _world.OrderOf(e).Kind == OrderKind.None && _world.TargetOf(e) == Entity.Null;
                if (!idle && math.distancesq(_forwardScouts[e], aim) <= ForwardScoutRepath * ForwardScoutRepath) continue;
                if (idle && math.distancesq(_world.PositionOf(e), aim) <= ForwardScoutRepath * ForwardScoutRepath) continue;   // 도착해 보고 있다
                _world.IssueMove(new List<Entity> { e }, aim);
                _forwardScouts[e] = aim;
            }
        }

        /// <summary>
        /// 이번에 수비대를 둘 저장소 수: 공격 기준과 요충지에 쓴 병력을 뺀 나머지로 <see cref="FrontGuardSize"/> 기마다 한 곳
        /// (기획·밸런스 결정 2026-12-25, 순서: 본진 방어 → 공격 기준 → 요충지 → 전선 수비대).
        /// </summary>
        int GuardPosts(int army, int garrisoned) => math.clamp((army - ArmyToAttack - garrisoned) / FrontGuardSize, 0, GuardedStorehouses);

        /// <summary>
        /// 보급선 수비대: 본진에서 가장 먼 완성된 저장소 <see cref="GuardedStorehouses"/> 곳(본진 반경 밖)에 <see cref="FrontGuardSize"/> 기씩.
        /// 요충지 주둔(<see cref="AssignGarrisons"/>)과 같은 방식으로, 고른 유닛을 garrison 에 넣고 idle 에서 뺀다.
        /// </summary>
        void GuardFrontStorehouses(List<UnitView> idle, IReadOnlyList<UnitView> units, Dictionary<Entity, float2> garrison, int posts)
        {
            var buildings = _world.BuildingsOf(Team).Select(b => (Entity: b, Info: _world.BuildingOf(b))).ToList();
            var center = buildings.Where(b => b.Info.Kind == BuildingKind.CommandCenter && b.Info.Complete).Select(b => b.Entity).FirstOrDefault();
            if (center == Entity.Null) return;
            var home = _world.PositionOf(center);
            var stores = buildings.Where(b => b.Info.Kind == BuildingKind.Storehouse && b.Info.Complete)
                .Select(b => (b.Entity, Position: _world.PositionOf(b.Entity)))
                .Where(b => !_world.NearHome(Team, b.Position))
                .OrderByDescending(b => math.distancesq(b.Position, home)).ThenBy(b => b.Position.x).ThenBy(b => b.Position.y)
                .Take(posts).ToList();
            foreach (var key in _guardOrders.Keys.Where(k => !stores.Any(s => s.Entity == k)).ToList()) _guardOrders.Remove(key);

            float r = BuildingCatalog.Storehouse.SupplyRadius;
            float r2 = r * r;
            var idleSet = new HashSet<Entity>(idle.Select(u => u.Entity));
            foreach (var s in stores)
            {
                var here = units.Where(u => u.Team == Team && !u.Stats.IsScout && !u.Order.Joining && !IsWorker(u) && !garrison.ContainsKey(u.Entity)
                                            && !_forwardScouts.ContainsKey(u.Entity) && !_defending.Contains(u.Entity)
                                            && (math.distancesq(u.Position, s.Position) <= r2 || KeepsGarrison(u.Strategy, u.Order, u.Position, s.Position)))   // 싸우러 나가도 40m 안·돌아오는 중이면 수비대 그대로
                                .OrderBy(u => math.distancesq(u.Position, s.Position)).ThenBy(u => u.Id).Take(FrontGuardSizeNow).ToList();
                foreach (var u in here)
                {
                    garrison[u.Entity] = s.Position;
                    idleSet.Remove(u.Entity);
                }
                if (!_guardOrders.TryGetValue(s.Entity, out var sent)) _guardOrders[s.Entity] = sent = new List<Entity>();
                sent.RemoveAll(id => !_world.IsAlive(id) || garrison.ContainsKey(id)
                                     || (_world.OrderOf(id).Kind == OrderKind.None && _world.TargetOf(id) == Entity.Null));
                foreach (var id in sent)
                {
                    garrison[id] = s.Position;
                    idleSet.Remove(id);   // 떼어 보낸 병력은 본대가 대기여도 가던 길을 간다
                }

                int need = FrontGuardSizeNow - here.Count - sent.Count;
                if (need <= 0) continue;
                var go = TakeWholeSquads(idle.Where(u => !u.Stats.IsScout && !u.Strategy.HasGarrison).OrderBy(u => math.distancesq(u.Position, s.Position)).ThenBy(u => u.Id),
                    need, idleSet, idle, split: true);   // 큰 부대에서는 필요한 수만
                if (go.Count == 0) continue;
                foreach (var u in go) garrison[u.Entity] = s.Position;
                _world.IssueAttackMove(go.Select(u => u.Entity).ToList(), s.Position);
                sent.AddRange(go.Select(u => u.Entity));
                FrontGuardsSent += go.Count;
                OrdersIssued++;
            }
            idle.RemoveAll(u => !idleSet.Contains(u.Entity));
        }
    }
}
