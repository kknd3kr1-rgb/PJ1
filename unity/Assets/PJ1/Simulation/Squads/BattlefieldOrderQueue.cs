using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>예약할 수 있는 명령 종류.</summary>
    public enum QueuedOrderKind : byte
    {
        Move,
        AttackMove,
        Attack,
        Patrol,

        /// <summary>자리 지키기 (Shift+H): 각자 제자리에 닿았을 때 켠다 (hold-ambush-plan 1-4).</summary>
        Hold,
    }

    /// <summary>예약된 명령 한 단계: 지점(이동·공격 이동·순찰) 또는 대상(공격).</summary>
    public struct QueuedOrder
    {
        public QueuedOrderKind Kind;
        public float2 At;
        public Entity Target;
    }

    /// <summary>
    /// 명령 묶음 하나: Shift 로 함께 명령을 받은 무리와 그 차례 (<see cref="Battlefield.QueueOrder"/>).
    /// <see cref="Index"/> 는 지금 하는 단계 (-1 = 예약 전부터 하던 명령을 마치는 중).
    /// </summary>
    public sealed class OrderQueue
    {
        public byte Team;
        public readonly List<Entity> Units = new List<Entity>();
        public readonly List<QueuedOrder> Steps = new List<QueuedOrder>();
        public int Index = -1;

        /// <summary>아직 시작하지 않은 단계 수.</summary>
        public int Pending => Steps.Count - (Index + 1);
    }

    /// <summary>
    /// 명령 예약과 집결 지점 (사용자 결정 2026-12-27, docs/game-design.md 13-20):
    /// Shift+오른쪽 클릭(이동·공격·공격 이동·순찰)은 고른 무리의 차례 끝에 붙고, Shift 없는 명령은 차례를 지운다.
    /// 무리의 살아 있는 인원 절반 넘게 지금 단계를 마치면 다음 단계를 진형 그대로 준다 (<see cref="QueueIntervalTicks"/> 마다 확인).
    /// 유닛은 묶음 번호만 가진다 (유닛마다 차례를 따로 두지 않는다). 병영·마구간의 집결 지점: 새 병력은 그 지점을 거쳐 부대로 간다.
    /// AI 는 쓰지 않는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>한 묶음에 쌓아 둘 수 있는 예약 단계 수.</summary>
        public const int MaxQueuedOrders = 8;

        /// <summary>차례·집결 지점 확인 주기 (틱, 0.25초).</summary>
        const int QueueIntervalTicks = 15, QueuePhase = 7;

        readonly Dictionary<int, OrderQueue> _queues = new Dictionary<int, OrderQueue>();
        readonly Dictionary<Entity, int> _queueOf = new Dictionary<Entity, int>();
        readonly Dictionary<Entity, float2> _rallyPoints = new Dictionary<Entity, float2>();
        readonly Dictionary<Entity, float2> _viaPoints = new Dictionary<Entity, float2>();
        int _nextQueueId;
        bool _advancingQueue;

        /// <summary>
        /// 명령을 차례 끝에 붙인다 (Shift+오른쪽 클릭). 고른 무리가 이미 한 묶음이면 그 끝에, 아니면 새 묶음을 만든다.
        /// 놀고 있는 무리면 바로 시작한다. 차례가 가득 찼거나 받을 유닛이 없으면 false.
        /// </summary>
        public bool QueueOrder(byte team, IEnumerable<Entity> units, QueuedOrder step)
        {
            var list = WithoutJoiners(units.Where(u => IsAlive(u) && IsCommandable(u)).Distinct().ToList());
            if (list.Count == 0) return false;
            if (step.Kind == QueuedOrderKind.Attack && !IsAlive(step.Target) && !IsBuilding(step.Target)) return false;

            var queue = SameQueue(list);
            if (queue != null)
            {
                if (queue.Pending >= MaxQueuedOrders) return false;
                queue.Steps.Add(step);
                return true;
            }

            RemoveFromQueues(list);
            queue = new OrderQueue { Team = team };
            queue.Units.AddRange(list);
            queue.Steps.Add(step);
            int id = _nextQueueId++;
            _queues[id] = queue;
            foreach (var u in list) _queueOf[u] = id;
            if (CountDone(queue, out int alive) == alive) Advance(queue);   // 놀던 무리: 바로 첫 단계
            return true;
        }

        /// <summary>유닛이 든 묶음 (없으면 null).</summary>
        public OrderQueue QueueOf(Entity unit) => _queueOf.TryGetValue(unit, out int id) && _queues.TryGetValue(id, out var q) ? q : null;

        /// <summary>고른 유닛들이 든 묶음들 (화면 표시용, 겹치지 않게).</summary>
        public IEnumerable<OrderQueue> QueuesOf(IEnumerable<Entity> units)
        {
            var seen = new HashSet<int>();
            foreach (var u in units)
                if (_queueOf.TryGetValue(u, out int id) && seen.Add(id) && _queues.TryGetValue(id, out var q)) yield return q;
        }

        /// <summary>병영·마구간의 집결 지점 (null 이면 지운다). 새 병력은 이 지점을 거쳐 부대로 간다.</summary>
        public void SetRallyPoint(Entity building, float2? point)
        {
            if (point is float2 p) _rallyPoints[building] = Terrain.NearestPassable(p);
            else _rallyPoints.Remove(building);
        }

        public float2? RallyPointOf(Entity building) => _rallyPoints.TryGetValue(building, out var p) ? p : (float2?)null;

        /// <summary>집결 지점으로 가는 중인지 (닿으면 부대로 간다).</summary>
        public bool IsGoingToRally(Entity unit) => _viaPoints.ContainsKey(unit);

        /// <summary>고른 무리가 모두 한 묶음에 들어 있고 그 묶음의 살아 있는 인원과 같으면 그 묶음.</summary>
        OrderQueue SameQueue(List<Entity> units)
        {
            if (!_queueOf.TryGetValue(units[0], out int id) || !_queues.TryGetValue(id, out var queue)) return null;
            foreach (var u in units)
                if (!_queueOf.TryGetValue(u, out int other) || other != id) return null;
            int alive = 0;
            foreach (var u in queue.Units) if (IsAlive(u)) alive++;
            return alive == units.Count ? queue : null;
        }

        /// <summary>직접 명령·후퇴를 받은 유닛을 차례·집결 길에서 뺀다 (<see cref="Commandable"/> 이 부른다).</summary>
        void RemoveFromQueues(List<Entity> units)
        {
            if (_advancingQueue) return;
            if (_viaPoints.Count > 0) foreach (var u in units) _viaPoints.Remove(u);
            if (_queueOf.Count == 0) return;
            foreach (var u in units)
            {
                if (!_queueOf.TryGetValue(u, out int id)) continue;
                _queueOf.Remove(u);
                if (!_queues.TryGetValue(id, out var q)) continue;
                q.Units.Remove(u);
                if (q.Units.Count == 0) _queues.Remove(id);
            }
        }

        /// <summary>지금 단계를 마친 살아 있는 인원 수: 서 있고 (이동 명령 없음) 살아 있는 대상을 직접 공격하지 않는다.</summary>
        int CountDone(OrderQueue queue, out int alive)
        {
            var em = EntityManager;
            int done = 0;
            alive = 0;
            foreach (var u in queue.Units)
            {
                if (!IsAlive(u)) continue;
                alive++;
                if (em.GetComponentData<UnitOrder>(u).Kind != OrderKind.None) continue;
                var c = em.GetComponentData<UnitCombat>(u);
                if (c.TargetIsManual && (IsAlive(c.Target) || IsBuilding(c.Target))) continue;
                done++;
            }
            return done;
        }

        /// <summary>다음 단계를 준다 (죽은 대상을 치는 단계는 건너뛴다). 남은 단계가 없으면 묶음을 지운다.</summary>
        void Advance(OrderQueue queue)
        {
            var units = queue.Units.Where(IsAlive).ToList();
            _advancingQueue = true;
            try
            {
                while (queue.Index + 1 < queue.Steps.Count)
                {
                    var step = queue.Steps[++queue.Index];
                    switch (step.Kind)
                    {
                        case QueuedOrderKind.Move: IssueMoveKeepingFormation(queue.Team, units, step.At); return;
                        case QueuedOrderKind.AttackMove: IssueMoveKeepingFormation(queue.Team, units, step.At, true); return;
                        case QueuedOrderKind.Patrol: IssuePatrol(units, step.At); return;
                        case QueuedOrderKind.Hold: HoldCore(units, onArrival: true); return;

                        case QueuedOrderKind.Attack:
                            if (!IsAlive(step.Target) && !IsBuilding(step.Target)) continue;
                            IssueAttack(units, step.Target);
                            return;
                    }
                }
            }
            finally { _advancingQueue = false; }
        }

        /// <summary>
        /// 차례를 넘기고 집결 지점에 닿은 병력을 부대로 보낸다 (<see cref="QueueIntervalTicks"/> 마다).
        /// 인원 절반 넘게 지금 단계를 마치면 다음 단계, 마지막 단계까지 마치면 묶음을 지운다.
        /// </summary>
        void UpdateQueues()
        {
            if (_queues.Count > 0)
            {
                List<int> finished = null;
                foreach (var kv in _queues)
                {
                    var queue = kv.Value;
                    int done = CountDone(queue, out int alive);
                    if (alive == 0 || (done * 2 > alive && queue.Pending == 0)) { (finished ??= new List<int>()).Add(kv.Key); continue; }
                    if (done * 2 > alive) Advance(queue);
                }
                if (finished != null)
                    foreach (int id in finished)
                    {
                        foreach (var u in _queues[id].Units) _queueOf.Remove(u);
                        _queues.Remove(id);
                    }
            }
            UpdateViaPoints();
        }

        /// <summary>새 병력을 집결 지점으로 보낸다 (같은 지점으로 가는 병력과 흐름장을 함께 쓴다).</summary>
        void SendToRally(Entity unit, float2 point)
        {
            var em = EntityManager;
            var core = em.GetComponentData<UnitCore>(unit);
            bool mounted = core.Stats.Mounted;
            point = Terrain.NearestPassable(point, mounted);
            int flow = -1;
            foreach (var other in _viaPoints.Keys)
            {
                if (!IsAlive(other) || em.GetComponentData<UnitCore>(other).Stats.Mounted != mounted) continue;
                var o = em.GetComponentData<UnitOrder>(other);
                if (o.Kind != OrderKind.None && o.FlowSlot >= 0 && math.all(o.Slot == point)) { flow = o.FlowSlot; break; }
            }
            if (flow < 0) flow = RequestFlow(point, mounted);
            StartMove(unit, core, point, flow, 0f, OrderKind.Move);
            SetFrontOfMember(unit, math.normalizesafe(point - PositionOf(unit), new float2(0f, 1f)), FormationKind.Box, em.GetComponentData<UnitStrategy>(unit).Veterancy);
            _viaPoints[unit] = point;
        }

        /// <summary>집결 지점에 닿았거나 (또는 멈춘) 병력을 집결 길에서 뺀다: 합류 중이면 다음 <see cref="UpdateJoining"/> 이 부대로 보낸다.</summary>
        void UpdateViaPoints()
        {
            if (_viaPoints.Count == 0) return;
            List<Entity> arrived = null;
            foreach (var kv in _viaPoints)
            {
                var u = kv.Key;
                if (!IsAlive(u) || EntityManager.GetComponentData<UnitOrder>(u).Kind == OrderKind.None
                    || math.distance(PositionOf(u), kv.Value) <= SquadRules.JoinRadius)
                    (arrived ??= new List<Entity>()).Add(u);
            }
            if (arrived != null) foreach (var u in arrived) _viaPoints.Remove(u);
        }

        void SaveOrderQueues(SaveWriter w)
        {
            w.Int(_nextQueueId);
            w.Map(_queues, w.Int, q =>
            {
                w.Byte(q.Team);
                w.Int(q.Index);
                w.List(q.Units, w.Ref);
                w.List(q.Steps, s => { w.Byte((byte)s.Kind); w.Float2(s.At); w.Ref(s.Target); });
            });
            w.Map(_queueOf, w.Ref, w.Int);
            w.Map(_rallyPoints, w.Ref, w.Float2);
            w.Map(_viaPoints, w.Ref, w.Float2);
        }

        void LoadOrderQueues(SaveReader r)
        {
            _nextQueueId = r.Int();
            r.Map(_queues, r.Int, () =>
            {
                var q = new OrderQueue { Team = r.Byte(), Index = r.Int() };
                q.Units.AddRange(r.List(r.Ref));
                q.Steps.AddRange(r.List(() => new QueuedOrder { Kind = (QueuedOrderKind)r.Byte(), At = r.Float2(), Target = r.Ref() }));
                return q;
            });
            r.Map(_queueOf, r.Ref, r.Int);
            r.Map(_rallyPoints, r.Ref, r.Float2);
            r.Map(_viaPoints, r.Ref, r.Float2);
        }
    }
}
