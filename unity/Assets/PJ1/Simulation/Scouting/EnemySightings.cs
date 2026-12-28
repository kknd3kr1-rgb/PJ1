using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>적 무리를 마지막으로 본 기록 하나. Count: 그때 본 수, SeenAt: 마지막으로 본 게임 시각 (초).</summary>
    public struct Sighting
    {
        public int Team;
        public float2 Position;
        public int Count;
        public float SeenAt;
    }

    /// <summary>
    /// 한 팀의 "적 마지막 목격" 기록 (core EnemySightings 와 같은 규칙). 시야 안의 적을 큰 칸(<see cref="CellSize"/>)·팀별로 묶어
    /// 위치·수·시각을 남기고, 그 적이 시야에서 사라져도 기록은 남는다.
    /// · 기록한 자리가 다시 보이는데 적이 없으면 지운다. · <see cref="MaxAge"/> 초가 지나면 지운다.
    /// 비용은 갱신마다 유닛 수에 비례.
    /// </summary>
    public sealed partial class EnemySightings
    {
        public const float CellSize = 24f;
        public const float UpdateInterval = 0.5f;
        public const float MaxAge = 180f;

        readonly Battlefield _world;
        readonly VisionMap _vision;
        readonly int _cols, _rows;
        readonly Dictionary<long, Sighting> _records = new Dictionary<long, Sighting>();
        readonly Dictionary<long, (float2 Sum, int Count)> _now = new Dictionary<long, (float2, int)>();
        float _timer;

        public EnemySightings(Battlefield world, VisionMap vision)
        {
            _world = world;
            _vision = vision;
            _cols = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfWidth / CellSize));
            _rows = Math.Max(1, (int)MathF.Ceiling(2f * world.Terrain.HalfHeight / CellSize));
            _timer = SimPhase.SightingsOffset(vision.Team);   // 팀마다 다른 틱에 (SimPhase.cs)
        }

        public byte Team => _vision.Team;

        /// <summary>지금 게임 시각 (이 기록이 센 시간, 초).</summary>
        public float Time { get; private set; }

        /// <summary>현재 기록들 (지금 보이는 적 포함).</summary>
        public IEnumerable<Sighting> All => _records.Values;

        public int Count => _records.Count;

        /// <summary>마지막 갱신 시각 (초).</summary>
        public float LastRefresh { get; private set; }

        /// <summary>지금은 안 보이는(마지막 목격만 남은) 기록인지.</summary>
        public bool IsStale(Sighting s) => s.SeenAt < LastRefresh;

        public int StaleCount => _records.Values.Count(IsStale);

        /// <summary>기록이 얼마나 오래됐는지 (초). 0 이면 지금 보이는 중.</summary>
        public float AgeOf(Sighting s) => Time - s.SeenAt;

        public void Update(float dt)
        {
            Time += dt;
            _timer -= dt;
            if (_timer > 0f) return;
            _timer += UpdateInterval;
            Refresh();
        }

        /// <summary>바로 한 번 갱신한다.</summary>
        public void Refresh()
        {
            LastRefresh = Time;
            _now.Clear();
            foreach (var u in _world.UnitsThisTick())   // 위치·팀·은신만 본다
            {
                if (u.Team == Team || u.IsHiddenFrom(Team) || !_vision.IsVisible(u.Position)) continue;
                long key = KeyOf(u.Position, u.Team);
                _now.TryGetValue(key, out var e);
                _now[key] = (e.Sum + u.Position, e.Count + 1);
            }

            // 지금 보이는 적으로 덮어쓴다
            foreach (var kv in _now)
                _records[kv.Key] = new Sighting
                {
                    Team = (int)(kv.Key & 0xFF), Position = kv.Value.Sum / kv.Value.Count, Count = kv.Value.Count, SeenAt = Time,
                };

            // 다시 봤는데 없거나, 너무 오래된 기록은 지운다
            List<long> gone = null;
            foreach (var kv in _records)
            {
                if (_now.ContainsKey(kv.Key)) continue;
                if (Time - kv.Value.SeenAt > MaxAge || _vision.IsVisible(kv.Value.Position))
                    (gone ??= new List<long>()).Add(kv.Key);
            }
            if (gone != null) foreach (long key in gone) _records.Remove(key);
        }

        long KeyOf(float2 p, int team)
        {
            int cx = Math.Clamp((int)((p.x + _world.Terrain.HalfWidth) / CellSize), 0, _cols - 1);
            int cy = Math.Clamp((int)((p.y + _world.Terrain.HalfHeight) / CellSize), 0, _rows - 1);
            return ((long)(cy * _cols + cx) << 8) | (uint)(team & 0xFF);
        }
    }
}
