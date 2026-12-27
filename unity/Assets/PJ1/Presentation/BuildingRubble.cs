using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부서진 건물 잔해 (기획 할당 "건물 피해 상태", 그래픽 세션에게서 넘겨받음, 2026-12-18):
    /// 건물이 부서진 자리에 그을린 땅·무너진 돌·숯이 된 들보·깨진 팀 색 기와가 30초 남고, 마지막 6초 동안 땅으로 가라앉아 사라진다.
    /// 처음 몇 초는 연기가 조금 피어오른다. 시뮬레이션의 <see cref="Battlefield.DestroyedBuildingsThisTick"/> 를 틱마다 모아 그리기만 한다.
    /// 잔해 더미 메시 하나 + 연기 덩이 메시 하나 = 그리기 호출 최대 2번. 적 잔해는 지금 보이는 곳만.
    /// </summary>
    public sealed class BuildingRubble : MonoBehaviour
    {
        public static BuildingRubble Current { get; private set; }

        public const float Lifetime = 30f, SinkSeconds = 6f, SmokeSeconds = 8f;
        const int MaxPiles = 128, SmokePuffs = 3;
        const float SmokeEvery = 0.35f;
        bool _softSmoke;   // 연기를 부드러운 입자로 냈다 → 덩이 메시는 그리지 않는다

        struct Pile
        {
            public float2 Position;
            public float Radius, Born, Yaw, NextSmoke;
            public byte Team;
        }

        PlayGame _game;
        Battlefield _source;
        Material _material;
        InstanceBatch _piles, _smoke;
        NativeArray<InstanceData> _pileData, _smokeData;
        readonly List<Pile> _list = new();
        float _time;

        /// <summary>지금 남은 잔해 수와 이번에 그린 수 (시험용).</summary>
        public int Count => _list.Count;
        public int DrawnPiles { get; private set; }
        public int DrawnSmoke { get; private set; }

        public void Init(PlayGame game)
        {
            _game = game;
            _material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Building Rubble" };
            _material.SetFloat("_WalkFreq", 0f);
            _piles = new InstanceBatch(PileMesh(), _material);
            _smoke = new InstanceBatch(SmokeMesh(), _material);
            _pileData = new NativeArray<InstanceData>(MaxPiles, Allocator.Persistent);
            _smokeData = new NativeArray<InstanceData>(MaxPiles * SmokePuffs, Allocator.Persistent);
            Attach();
            Current = this;
        }

        void Attach()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == _source) return;
            if (_source != null) _source.Ticked -= Collect;
            _source = field;
            if (_source != null) _source.Ticked += Collect;   // 틱마다 모은다 (한 프레임에 틱이 여러 번 돌아도 놓치지 않게)
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_source != null) _source.Ticked -= Collect;
            _piles?.Dispose();
            _smoke?.Dispose();
            if (_pileData.IsCreated) _pileData.Dispose();
            if (_smokeData.IsCreated) _smokeData.Dispose();
        }

        void Collect()
        {
            var gone = _source.DestroyedBuildingsThisTick;
            for (int i = 0; i < gone.Count; i++) Add(gone[i].Position, gone[i].Radius, gone[i].Team, gone[i].Id);
        }

        /// <summary>잔해 하나를 더한다 (가장 오래된 것부터 밀어낸다).</summary>
        public void Add(float2 position, float radius, byte team, int seed)
        {
            if (_list.Count >= MaxPiles) _list.RemoveAt(0);
            uint h = math.hash(new int2(seed, (int)(position.x * 7 + position.y * 13)));
            _list.Add(new Pile { Position = position, Radius = math.max(radius, 2f), Born = _time, Yaw = (h % 6283) / 1000f, Team = team });
        }

        /// <summary>시간을 흘린다 (미리보기·시험은 직접 부른다).</summary>
        public void Advance(float dt)
        {
            _time += dt;
            while (_list.Count > 0 && _time - _list[0].Born >= Lifetime) _list.RemoveAt(0);
            _softSmoke = false;
            var fx = FxEffects.Current;
            if (fx == null || !FxEffects.SoftMode) return;
            var vision = _game != null && _game.Battlefield != null ? _game.Battlefield.VisionOf(_game.PlayerTeam) : null;
            for (int i = _list.Count - 1; i >= 0; i--)
            {
                var p = _list[i];
                float age = _time - p.Born;
                if (age >= SmokeSeconds) break;   // 태어난 순서라 그 앞은 더 오래됐다
                _softSmoke = true;
                if (_time < p.NextSmoke || (vision != null && !vision.IsVisible(p.Position))) continue;
                p.NextSmoke = _time + SmokeEvery;
                _list[i] = p;
                float a = p.Yaw + _time * 5f, r = p.Radius * 0.3f;
                var at = new float3(p.Position.x + math.cos(a) * r, _game != null ? _game.HeightAt(p.Position) : 0f, p.Position.y + math.sin(a) * r);
                if (!fx.Smoke(at, p.Radius * 0.3f * math.lerp(1f, 0.6f, age / SmokeSeconds))) _softSmoke = false;   // 부드러운 입자를 못 쓰면 옛 덩이로
            }
        }

        void LateUpdate()
        {
            if (_material == null) return;
            Attach();
            Advance(Time.deltaTime);
            Draw();
        }

        /// <summary>남은 잔해·연기를 그린다.</summary>
        public void Draw()
        {
            DrawnPiles = DrawnSmoke = 0;
            if (_list.Count == 0) return;
            var field = _game != null ? _game.Battlefield : null;
            var vision = field != null ? field.VisionOf(_game.PlayerTeam) : null;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < _list.Count; i++)
            {
                var p = _list[i];
                if (vision != null && p.Team != _game.PlayerTeam && !vision.IsVisible(p.Position)) continue;
                float age = _time - p.Born;
                float ground = _game != null ? _game.HeightAt(p.Position) : 0f;
                float scale = p.Radius * 0.8f;
                // 마지막 SinkSeconds 동안 땅으로 가라앉는다 (높이 0.45 배율만큼)
                float sink = math.saturate((age - (Lifetime - SinkSeconds)) / SinkSeconds);
                var team = TeamColor(p.Team);
                _pileData[DrawnPiles++] = new InstanceData
                {
                    PosYaw = new float4(p.Position.x, ground - sink * 0.45f * scale, p.Position.y, p.Yaw),
                    Color = new float4(team.r, team.g, team.b, scale),
                    Anim = new float4(0f, 1f, 0f, 0.35f),   // w = 그을림 (Instanced 셰이더의 얼룩)
                };
                lo = math.min(lo, p.Position - p.Radius); hi = math.max(hi, p.Position + p.Radius);
                if (age < SmokeSeconds && !_softSmoke)
                    for (int k = 0; k < SmokePuffs; k++)
                    {
                        // 덩이마다 시차를 두고 올라가며 커졌다가 옅어진다 (옅어짐 = 작아짐)
                        float t = math.frac(age / 2.4f + k / (float)SmokePuffs);
                        float fade = 1f - math.saturate((age - (SmokeSeconds - 3f)) / 3f);
                        float s = scale * (0.18f + 0.22f * t) * math.sin(t * math.PI) * fade;
                        if (s < 0.02f) continue;
                        float a = p.Yaw + k * 2.1f;
                        var off = new float2(math.cos(a), math.sin(a)) * scale * 0.25f;
                        _smokeData[DrawnSmoke++] = new InstanceData
                        {
                            PosYaw = new float4(p.Position.x + off.x, ground + scale * (0.3f + 1.6f * t), p.Position.y + off.y, a),
                            Color = new float4(1f, 1f, 1f, s),
                            Anim = new float4(0f, 1f, 0f, 0f),
                        };
                    }
            }
            if (DrawnPiles == 0) return;
            var center = (lo + hi) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(hi.x - lo.x + 10f, 400f, hi.y - lo.y + 10f));
            _piles.Upload(_pileData, DrawnPiles);
            _piles.Draw(bounds);
            _smoke.Upload(_smokeData, DrawnSmoke);
            _smoke.Draw(bounds);
        }

        static Color TeamColor(byte team)
        {
            var c = (Color)UnitRenderer.TeamColors[math.min(team, UnitRenderer.TeamColors.Length - 1)];
            return (c * 0.6f).linear;   // 깨진 기와는 건물 지붕처럼 유닛보다 어둡게
        }

        // ── 메시 (반경 1 기준, 개체 크기 배율로 키운다) ──────────────────────

        /// <summary>잔해 더미: 그을린 땅 + 무너진 돌 + 숯이 된 들보 + 부러진 기둥 + 깨진 팀 색 기와.</summary>
        static Mesh PileMesh()
        {
            var k = new MeshKit();
            var rng = new Unity.Mathematics.Random(20261218);
            // 그을린 땅 (들쭉날쭉한 원판, 잿빛 흙)
            var ash = new Color(0.31f, 0.27f, 0.23f);
            const int Sides = 14;
            var radii = new float[Sides];
            for (int i = 0; i < Sides; i++) radii[i] = rng.NextFloat(0.78f, 1.05f);
            for (int i = 0; i < Sides; i++)
            {
                float a0 = i * math.PI * 2f / Sides, a1 = (i + 1) * math.PI * 2f / Sides;
                float r0 = radii[i], r1 = radii[(i + 1) % Sides];
                k.Tri(new Vector3(0, 0.03f, 0), new Vector3(math.cos(a1) * r1, 0.02f, math.sin(a1) * r1), new Vector3(math.cos(a0) * r0, 0.02f, math.sin(a0) * r0), ash);
            }
            // 가운데 무너진 흙·기와 더미 (낮은 둔덕)
            k.Blob(new Vector3(0.05f, -0.22f, -0.04f), 0.5f, new Color(0.42f, 0.35f, 0.27f), 7, 4);
            k.Blob(new Vector3(-0.25f, -0.12f, 0.18f), 0.3f, new Color(0.38f, 0.32f, 0.25f), 6, 3);
            // 무너진 돌 (주춧돌·석축 덩이, 밝은 회색)
            for (int i = 0; i < 12; i++)
            {
                float a = rng.NextFloat(0, math.PI * 2f), d = math.sqrt(rng.NextFloat()) * 0.75f;
                float r = rng.NextFloat(0.08f, 0.17f);
                float g = rng.NextFloat(0.5f, 0.64f);
                k.Blob(new Vector3(math.cos(a) * d, r * 0.3f + (d < 0.4f ? 0.12f : 0f), math.sin(a) * d), r, new Color(g, g * 0.97f, g * 0.9f), 5, 3);
            }
            // 숯이 된 들보 (더미 위에 엇갈려 걸침)
            for (int i = 0; i < 8; i++)
            {
                float a = rng.NextFloat(0, math.PI * 2f), d = rng.NextFloat(0f, 0.4f);
                var c = new Vector3(math.cos(a) * d, 0.18f, math.sin(a) * d);
                float dir = rng.NextFloat(0, math.PI * 2f), len = rng.NextFloat(0.5f, 0.9f);
                var half = new Vector3(math.cos(dir), 0f, math.sin(dir)) * len * 0.5f;
                float lift = i % 2 == 0 ? rng.NextFloat(0.15f, 0.35f) : -0.12f;
                var wood = i % 3 == 0 ? new Color(0.1f, 0.08f, 0.06f) : new Color(0.33f, 0.21f, 0.12f);
                k.Bar(c - half, c + half + new Vector3(0, lift, 0), 0.06f, wood);
            }
            // 부러진 기둥 둘 (붉은 칠이 남은 기둥, 조금 기울어 서 있음)
            k.Bar(new Vector3(-0.5f, 0f, 0.25f), new Vector3(-0.56f, 0.55f, 0.3f), 0.065f, new Color(0.55f, 0.16f, 0.11f));
            k.Bar(new Vector3(0.45f, 0f, -0.38f), new Vector3(0.52f, 0.38f, -0.35f), 0.065f, new Color(0.16f, 0.12f, 0.09f));
            // 깨진 기와 조각 (팀 색)
            k.TeamTint = true;
            for (int i = 0; i < 10; i++)
            {
                float a = rng.NextFloat(0, math.PI * 2f), d = rng.NextFloat(0.2f, 0.8f);
                var c = new Vector3(math.cos(a) * d, (d < 0.45f ? 0.2f : 0.05f) + rng.NextFloat(0f, 0.06f), math.sin(a) * d);
                float s = rng.NextFloat(0.09f, 0.15f), r = rng.NextFloat(0, math.PI);
                var u = new Vector3(math.cos(r), 0.15f, math.sin(r)) * s;
                var v = new Vector3(-math.sin(r), -0.1f, math.cos(r)) * s * 0.7f;
                k.Quad(c - u - v, c - u + v, c + u + v, c + u - v, Color.white);
            }
            k.TeamTint = false;
            return k.ToMesh("PJ1 Rubble Pile");
        }

        /// <summary>연기 덩이 (회색 둥근 덩이, 크기 배율로 커졌다 줄어든다).</summary>
        static Mesh SmokeMesh()
        {
            var k = new MeshKit();
            k.Blob(Vector3.zero, 1f, new Color(0.42f, 0.41f, 0.4f), 6, 4);
            return k.ToMesh("PJ1 Rubble Smoke");
        }
    }
}
