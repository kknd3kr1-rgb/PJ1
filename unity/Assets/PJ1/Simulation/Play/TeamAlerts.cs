using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    public enum AlertKind : byte { BaseAttacked, BuildingAttacked, SquadEngaged, SquadStarving, SupplyCut, BuildingDone, TrainingDone }

    /// <summary>경고 하나: 종류, 자리, 화면 글자, 난 시각(게임 초).</summary>
    public readonly struct TeamAlert
    {
        public readonly AlertKind Kind;
        public readonly float2 Position;
        public readonly string Text;
        public readonly float Time;

        public TeamAlert(AlertKind kind, float2 position, string text, float time)
        {
            Kind = kind;
            Position = position;
            Text = text;
            Time = time;
        }

        /// <summary>위험을 알리는 경고인지 (아니면 완성 같은 소식).</summary>
        public bool IsDanger => Kind < AlertKind.BuildingDone;
    }

    /// <summary>
    /// 한 팀의 경고 알림 (사용자 결정 2026-12-23, docs/game-design.md 13-15): 전장을 읽기만 한다.
    /// 틱마다 맞은 것만 훑어 표시해 두고(O(맞은 수)), 0.5초마다 판정한다. 같은 종류·같은 32m 구역은 15초에 한 번만 알린다.
    /// </summary>
    public sealed class TeamAlerts : IDisposable
    {
        public const float RegionSize = 32f, RepeatSeconds = 15f, BaseRadius = 40f;
        public const int IntervalTicks = 30, MaxRecent = 5;

        readonly Battlefield _field;
        readonly byte _team;
        readonly Dictionary<(AlertKind, int2), float> _lastTime = new Dictionary<(AlertKind, int2), float>();
        readonly Dictionary<Entity, BuildingState> _buildings = new Dictionary<Entity, BuildingState>();
        readonly Dictionary<int, float> _squadHit = new Dictionary<int, float>();   // 부대 번호 → 마지막으로 맞은 시각
        readonly HashSet<int> _starving = new HashSet<int>();
        readonly List<float2> _commands = new List<float2>();
        readonly List<TeamAlert> _recent = new List<TeamAlert>();
        readonly HashSet<Entity> _hitBuildings = new HashSet<Entity>();
        readonly Dictionary<int, float2> _hitSquads = new Dictionary<int, float2>();
        float2? _hitBase;
        int _next;

        struct BuildingState { public bool Complete, Cut, Training, Researching; }

        /// <summary>경고가 날 때마다 부른다 (경고음 등).</summary>
        public event Action<TeamAlert> Raised;

        /// <summary>최근 경고 (새것부터 최대 <see cref="MaxRecent"/> 개).</summary>
        public IReadOnlyList<TeamAlert> Recent => _recent;

        /// <summary>알림 글에 쓰는 부대 이름 (0부터). 화면이 바뀐 키 이름으로 바꾼다 (키 설정 13-21).</summary>
        public Func<int, string> SquadName = i => $"F{i + 1}";

        public TeamAlerts(Battlefield field, byte team)
        {
            _field = field;
            _team = team;
            Evaluate(silent: true);   // 처음부터 있던 건물은 알리지 않는다
            field.Ticked += OnTick;
        }

        public void Dispose() => _field.Ticked -= OnTick;

        float Now => _field.TickNumber * SimTime.TickSeconds;

        /// <summary>같은 종류·같은 구역에서 <see cref="RepeatSeconds"/> 초가 지났으면 알린다. 알렸으면 true.</summary>
        public bool Raise(AlertKind kind, float2 position, string text)
        {
            var key = (kind, (int2)math.floor(position / RegionSize));
            float now = Now;
            if (_lastTime.TryGetValue(key, out float last) && now - last < RepeatSeconds) return false;
            _lastTime[key] = now;
            var alert = new TeamAlert(kind, position, text, now);
            _recent.Insert(0, alert);
            if (_recent.Count > MaxRecent) _recent.RemoveAt(MaxRecent);
            _next = 0;
            Raised?.Invoke(alert);
            return true;
        }

        /// <summary>화면을 옮길 경고 자리: 부를 때마다 하나씩 앞 경고로, 끝까지 가면 처음으로. 새 경고가 나면 그것부터. 없으면 null.</summary>
        public TeamAlert? NextJump()
        {
            if (_recent.Count == 0) return null;
            var alert = _recent[_next % _recent.Count];
            _next = (_next + 1) % _recent.Count;
            return alert;
        }

        void OnTick()
        {
            var em = _field.EntityManager;
            var hits = _field.HitThisTick;
            for (int i = 0; i < hits.Length; i++)
            {
                var target = hits[i];
                if (!em.Exists(target) || !em.HasComponent<Team>(target) || em.GetComponentData<Team>(target).Value != _team) continue;
                var position = em.GetComponentData<Position>(target).Value;
                if (NearBase(position)) _hitBase ??= position;
                else if (em.HasComponent<Building>(target)) _hitBuildings.Add(target);
                else if (_field.SquadsOf(_team).SquadOf(target) is int squad && !_hitSquads.ContainsKey(squad)) _hitSquads[squad] = position;
            }
            if (_field.TickNumber % IntervalTicks == 11) Evaluate(silent: false);
        }

        bool NearBase(float2 position)
        {
            foreach (var c in _commands)
                if (math.distancesq(c, position) <= BaseRadius * BaseRadius) return true;
            return false;
        }

        void Evaluate(bool silent)
        {
            if (_field.EconomyOf(_team) != null) CheckBuildings(silent);
            CheckHits();
            foreach (var squad in _field.SquadsOf(_team).Squads)
            {
                if (!squad.Starving || squad.Count == 0) { _starving.Remove(squad.Index); continue; }
                if (_starving.Add(squad.Index) && !silent && _field.SquadCenter(squad) is float2 center)
                    Raise(AlertKind.SquadStarving, center, Lang.F($"{SquadName(squad.Index)} 부대가 굶주리기 시작했습니다"));
            }
        }

        void CheckHits()
        {
            if (_hitBase is float2 home) Raise(AlertKind.BaseAttacked, home, Lang.T("본진이 공격받고 있습니다"));
            foreach (var b in _hitBuildings)
                if (_field.IsBuilding(b))
                    Raise(AlertKind.BuildingAttacked, _field.PositionOf(b), Lang.F($"{BuildingCatalog.Of(_field.BuildingOf(b).Kind).Name}: 공격받고 있습니다"));
            float now = Now;
            foreach (var kv in _hitSquads)
            {
                // 교전 "시작"만: 이어지는 싸움은 다른 구역으로 옮겨 가도 다시 알리지 않는다
                bool started = !_squadHit.TryGetValue(kv.Key, out float last) || now - last >= RepeatSeconds;
                _squadHit[kv.Key] = now;
                if (started) Raise(AlertKind.SquadEngaged, kv.Value, Lang.F($"{SquadName(kv.Key)} 부대가 교전을 시작했습니다"));
            }
            _hitBase = null;
            _hitBuildings.Clear();
            _hitSquads.Clear();
        }

        void CheckBuildings(bool silent)
        {
            _commands.Clear();
            var linked = new HashSet<float2>();
            foreach (var s in _field.SupplySourcesOf(_team)) linked.Add(s.Position);
            var alive = new HashSet<Entity>();
            foreach (var entity in _field.BuildingsOf(_team))
            {
                alive.Add(entity);
                var b = _field.BuildingOf(entity);
                var position = _field.PositionOf(entity);
                if (b.Kind == BuildingKind.CommandCenter) _commands.Add(position);
                bool known = _buildings.TryGetValue(entity, out var old);
                var state = new BuildingState
                {
                    Complete = b.Complete,
                    Cut = b.Complete && EconomyRules.SupplyRadiusOf(b.Kind, b.Level) > 0f && !linked.Contains(position),
                    Training = b.Training >= 0 || _field.QueueLength(entity) > 0,
                    Researching = Battlefield.IsResearch(b.Training),
                };
                _buildings[entity] = state;
                if (silent || !known) continue;   // 처음 본 건물 (점령한 성 등) 은 지금 상태만 적는다
                string name = BuildingCatalog.Of(b.Kind).Name;
                if (state.Complete && !old.Complete) Raise(AlertKind.BuildingDone, position, Lang.F($"{name} 완성"));
                if (state.Cut && !old.Cut) Raise(AlertKind.SupplyCut, position, Lang.F($"{name}: 보급망에서 끊겼습니다"));
                if (old.Training && !state.Training) Raise(AlertKind.TrainingDone, position, old.Researching ? Lang.F($"{name}: 연구 완료") : Lang.F($"{name}: 훈련 완료"));
            }
            if (_buildings.Count == alive.Count) return;
            var gone = new List<Entity>();
            foreach (var e in _buildings.Keys) if (!alive.Contains(e)) gone.Add(e);
            foreach (var e in gone) _buildings.Remove(e);
        }
    }
}
