using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 후방 피격 표시 (기획 할당 ④, 사용자 결정 2026-12-18 "후방 공격 = 받는 피해 ×1.43"):
    /// 뒤에서 맞은 유닛 머리 위에 짧은 주황 불꽃(0.35초, 맞음 번쩍임의 흰빛과 다른 색), 우리 부대가 뒤에서 맞으면 부대 카드 테두리가 0.5초 주황.
    /// 시뮬레이션의 <see cref="Battlefield.RearHitThisTick"/> 를 틱마다 모아 그리기만 한다. 그리기 호출 1번, 적 유닛은 지금 보이는 곳만.
    /// </summary>
    public sealed class RearHitMarks : MonoBehaviour
    {
        public static RearHitMarks Current { get; private set; }

        public const float FlashSeconds = 0.35f, CardSeconds = 0.5f;
        public static readonly Color Orange = new(1f, 0.46f, 0.06f);
        const float Height = 2.1f, MountedHeight = 2.8f;   // 굶주림 역삼각(1.75·2.4m) 위
        const int MaxMarks = 4096;

        PlayGame _game;
        Battlefield _source;
        Material _material;
        InstanceBatch _batch;
        NativeArray<InstanceData> _data;
        readonly Dictionary<Entity, float> _marks = new();
        readonly Dictionary<int, float> _squadHit = new();   // 우리 부대 번호 → 마지막 후방 피격 시각
        readonly List<Entity> _expired = new();
        float _time;

        /// <summary>이번에 그린 불꽃 수 (시험용).</summary>
        public int Drawn { get; private set; }
        public int Active => _marks.Count;

        public void Init(PlayGame game)
        {
            _game = game;
            _material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Rear Hit Marks" };
            _material.SetFloat("_WalkFreq", 0f);
            _batch = new InstanceBatch(BurstMesh(), _material);
            _data = new NativeArray<InstanceData>(256, Allocator.Persistent);
            Attach();
            Current = this;
        }

        void Attach()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == _source) return;
            if (_source != null) _source.Ticked -= Collect;
            _source = field;
            if (_source != null) _source.Ticked += Collect;
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_source != null) _source.Ticked -= Collect;
            _batch?.Dispose();
            if (_data.IsCreated) _data.Dispose();
        }

        void Collect()
        {
            var hits = _source.RearHitThisTick;
            if (hits.Length == 0) return;
            for (int i = 0; i < hits.Length; i++) Note(hits[i]);
        }

        /// <summary>뒤에서 맞은 유닛 하나를 적는다 (불꽃 + 우리 부대면 카드 테두리).</summary>
        public void Note(Entity e)
        {
            if (_marks.Count < MaxMarks || _marks.ContainsKey(e)) _marks[e] = _time;
            if (_game.Battlefield.SquadsOf(_game.PlayerTeam).SquadOf(e) is int squad) _squadHit[squad] = _time;
        }

        /// <summary>부대 카드 테두리 주황 세기 (뒤에서 맞은 뒤 0.5초 동안 1 → 0).</summary>
        public float SquadFlash(int squad)
            => _squadHit.TryGetValue(squad, out float t) ? math.saturate(1f - (_time - t) / CardSeconds) : 0f;

        /// <summary>시간을 흘린다 (미리보기·시험은 직접 부른다).</summary>
        public void Advance(float dt) => _time += dt;

        void LateUpdate()
        {
            if (_material == null) return;
            Attach();
            Advance(Time.deltaTime);
            Draw();
        }

        public void Draw()
        {
            Drawn = 0;
            if (_marks.Count == 0) return;
            var field = _game.Battlefield;
            var em = field.EntityManager;
            var vision = field.VisionOf(_game.PlayerTeam);
            float alpha = _game.TickAlpha;
            var c = Orange.linear;
            float2 lo = float.MaxValue, hi = float.MinValue;
            _expired.Clear();
            foreach (var kv in _marks)
            {
                float age = _time - kv.Value;
                var e = kv.Key;
                if (age >= FlashSeconds || !em.Exists(e) || !em.HasComponent<UnitCore>(e)) { _expired.Add(e); continue; }
                float2 p = math.lerp(em.GetComponentData<TickStart>(e).Value, em.GetComponentData<Position>(e).Value, alpha);
                if (em.GetComponentData<Team>(e).Value != _game.PlayerTeam && !vision.IsVisible(p)) continue;
                bool mounted = em.GetComponentData<UnitCore>(e).Stats.Mounted;
                float t = age / FlashSeconds;
                float s = 0.9f + 0.9f * math.sin(math.min(t * 1.6f, 1f) * math.PI * 0.5f);   // 빠르게 커지고
                s *= 1f - t * t;                                                              // 끝에 줄어 사라짐
                if (Drawn == _data.Length)
                {
                    var bigger = new NativeArray<InstanceData>(_data.Length * 2, Allocator.Persistent);
                    NativeArray<InstanceData>.Copy(_data, bigger, _data.Length);
                    _data.Dispose();
                    _data = bigger;
                }
                float y = (_game.HeightAt != null ? _game.HeightAt(p) : 0f) + (mounted ? MountedHeight : Height);
                _data[Drawn++] = new InstanceData
                {
                    PosYaw = new float4(p.x, y, p.y, t * 2f),
                    Color = new float4(c.r, c.g, c.b, s),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                lo = math.min(lo, p); hi = math.max(hi, p);
            }
            foreach (var e in _expired) _marks.Remove(e);
            if (Drawn == 0) return;
            var center = (lo + hi) * 0.5f;
            _batch.Upload(_data, Drawn);
            _batch.Draw(new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(hi.x - lo.x + 6f, 400f, hi.y - lo.y + 6f)));
        }

        /// <summary>작은 불꽃: 가운데 덩이 + 사방·위로 뻗은 가시 (팀 색 자리에 주황을 넣어 물들인다).</summary>
        static Mesh BurstMesh()
        {
            var k = new MeshKit { TeamTint = true };
            k.Blob(Vector3.zero, 0.12f, Color.white, 5, 3);
            for (int i = 0; i < 6; i++)
            {
                float a = i * math.PI / 3f;
                var d = new Vector3(math.cos(a), 0.35f, math.sin(a)).normalized;
                k.Bar(d * 0.08f, d * 0.32f, 0.05f, Color.white);
            }
            k.Bar(new Vector3(0, 0.08f, 0), new Vector3(0, 0.36f, 0), 0.05f, Color.white);
            return k.ToMesh("PJ1 Rear Hit Burst");
        }
    }
}
