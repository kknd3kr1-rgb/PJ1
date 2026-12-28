using System;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부드러운 입자 계층 (R11, docs/graphics-rebuild.md 8장): 살아 있는 알을 배열 하나에 두고 그리기 호출 1번으로 그린다.
    /// 모양·움직임 규칙은 <see cref="SoftParticleRules"/>, 언제 뿌릴지는 <see cref="FxEffects"/> (SoftMode 가 켜졌을 때만).
    /// 걸음·그리기 준비는 Burst 잡 (R11 성능, 2026-12-24: 8,000기에서 관리 코드 루프가 장면당 4~8ms 들었다).
    /// </summary>
    public sealed class SoftParticles : IDisposable
    {
        public const int MaxParticles = 6000;
        const float MaxStep = 0.05f;   // 한 걸음 최대 시간 (초). 프레임이 길면 나눠 걸어 포물선이 어긋나지 않게

        [StructLayout(LayoutKind.Sequential)]
        struct Instance { public float4 A, B, C, D; public const int Stride = 64; }

        NativeArray<SoftParticle> _particles;
        NativeArray<Instance> _instances;
        NativeArray<float> _dust;      // DustDensity 와 같은 격자 (N×N)
        NativeArray<int> _countRef;    // 걸음 잡이 돌려주는 남은 수
        NativeArray<float3> _bounds;   // 그리기 준비 잡이 돌려주는 lo, hi
        readonly SoftParticle[] _scratch = new SoftParticle[128];   // 한 번 뿌리기 (가장 많은 무너짐도 45알)
        readonly Material _material;
        readonly Mesh _quad;
        readonly MaterialPropertyBlock _props = new();
        GraphicsBuffer _buffer;
        int _count, _budget = MaxParticles;
        uint _seed;

        /// <summary>지금 살아 있는 알 수.</summary>
        public int Active => _count;

        /// <summary>새로 뿌릴 수 있는 알 수 상한 (MaxParticles 이하, 기본 가득). 그래픽 품질 단계만 줄인다 (GraphicsLevel.Particles):
        /// 줌별로 낮추는 안은 새 칼자국·핏방울이 덜 떠 모습이 바뀌어 빼 두었다 (세션 5·그래픽 합의 2026-12-24, Burst 만으로 재 보고 모자라면 다시).</summary>
        public int Budget { get => _budget; set => _budget = math.clamp(value, 0, MaxParticles); }

        /// <summary>셰이더가 읽혀 그릴 수 있는지.</summary>
        public bool Ready => _material != null;

        public SoftParticles()
        {
            _particles = new NativeArray<SoftParticle>(MaxParticles, Allocator.Persistent);
            _instances = new NativeArray<Instance>(MaxParticles, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _dust = new NativeArray<float>(DustDensity.N * DustDensity.N, Allocator.Persistent);
            _countRef = new NativeArray<int>(1, Allocator.Persistent);
            _bounds = new NativeArray<float3>(2, Allocator.Persistent);
            var shader = Resources.Load<Shader>("PJ1/SoftParticle");
            if (shader == null) return;
            _material = new Material(shader) { name = "PJ1 Soft Particle" };
            _quad = BuildQuad();
        }

        /// <summary>효과 한 번을 뿌린다. 자리가 없어 한 알도 못 뿌리면 false.</summary>
        public bool Emit(FxKind kind, float3 at, float2 dir, float scale)
        {
            int room = _budget - _count;
            if (room <= 0 || !_particles.IsCreated) return false;
            return Take(math.min(room, SoftParticleRules.Emit(kind, ++_seed, at, dir, scale, _scratch, 0)));
        }

        /// <summary>잔해 연기 한 모금 (<see cref="SoftParticleRules.EmitSmoke"/>).</summary>
        public bool EmitSmoke(float3 at, float scale)
        {
            int room = _budget - _count;
            if (room <= 0 || !_particles.IsCreated) return false;
            return Take(math.min(room, SoftParticleRules.EmitSmoke(++_seed, at, scale, _scratch, 0)));
        }

        bool Take(int n)
        {
            for (int i = 0; i < n; i++) _particles[_count + i] = _scratch[i];
            _count += n;
            return n > 0;
        }

        public void Clear() => _count = 0;

        /// <summary>시간을 흘리고 죽은 알을 지운다. 순서를 지켜 앞으로 당긴다 (끝 알과 바꾸면 겹친 먼지의 앞뒤가 바뀌어 깜빡임).</summary>
        public void Update(float dt)
        {
            if (_count == 0 || dt <= 0f || !_particles.IsCreated) return;
            _countRef[0] = _count;
            new StepJob { Particles = _particles, Count = _countRef, Dt = dt }.Run();
            _count = _countRef[0];
        }

        /// <summary>살아 있는 알을 모두 그린다. 그린 수를 돌려준다.</summary>
        public int Draw()
        {
            if (_count == 0 || !Ready) return 0;
            new PrepJob { Particles = _particles, Count = _count, Dust = _dust, Out = _instances, Bounds = _bounds }.Run();
            if (_buffer == null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxParticles, Instance.Stride);
                _props.SetBuffer("_Instances", _buffer);
            }
            _buffer.SetData(_instances, 0, 0, _count);
            float3 lo = _bounds[0], hi = _bounds[1];
            var bounds = new Bounds((Vector3)((lo + hi) * 0.5f), (Vector3)(hi - lo + 20f));   // 판 크기·카메라 쪽 밀기 여유
            var rp = new RenderParams(_material) { worldBounds = bounds, matProps = _props, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMeshPrimitives(rp, _quad, 0, _count);
            return _count;
        }

        public void Dispose()
        {
            _count = 0;
            _buffer?.Release();
            _buffer = null;
            if (_particles.IsCreated) _particles.Dispose();
            if (_instances.IsCreated) _instances.Dispose();
            if (_dust.IsCreated) _dust.Dispose();
            if (_countRef.IsCreated) _countRef.Dispose();
            if (_bounds.IsCreated) _bounds.Dispose();
            Remove(_material);
            Remove(_quad);
        }

        [BurstCompile]
        struct StepJob : IJob
        {
            public NativeArray<SoftParticle> Particles;
            public NativeArray<int> Count;
            public float Dt;

            public void Execute()
            {
                int count = Count[0];
                float dt = Dt;
                while (dt > 0f && count > 0)
                {
                    float step = math.min(dt, MaxStep);
                    dt -= step;
                    int kept = 0;
                    for (int i = 0; i < count; i++)
                    {
                        var p = Particles[i];
                        if (!SoftParticleMath.Step(ref p, step)) continue;
                        Particles[kept++] = p;
                    }
                    count = kept;
                }
                Count[0] = count;
            }
        }

        /// <summary>전투 먼지 농도(DustDensity 와 같은 셈)를 모은 뒤 알마다 그리기 자료를 만든다.</summary>
        [BurstCompile]
        struct PrepJob : IJob
        {
            [ReadOnly] public NativeArray<SoftParticle> Particles;
            public int Count;
            public NativeArray<float> Dust;
            [WriteOnly] public NativeArray<Instance> Out;
            public NativeArray<float3> Bounds;

            public void Execute()
            {
                for (int i = 0; i < Dust.Length; i++) Dust[i] = 0f;
                const float perCell = 1f / (DustDensity.Cell * DustDensity.Cell);
                for (int i = 0; i < Count; i++)
                {
                    var p = Particles[i];
                    if (p.Thin == 0) continue;
                    float v = DustDensity.Cover(SoftParticleMath.Size(p), SoftParticleMath.Alpha(p)) * perCell;
                    DustDensity.Corners(p.Pos.xz, out int4 c, out float4 w);
                    Dust[c.x] += v * w.x; Dust[c.y] += v * w.y; Dust[c.z] += v * w.z; Dust[c.w] += v * w.w;
                }
                float3 lo = float.MaxValue, hi = float.MinValue;
                for (int i = 0; i < Count; i++)
                {
                    var p = Particles[i];
                    float alpha = SoftParticleMath.Alpha(p);
                    if (p.Thin != 0)
                    {
                        DustDensity.Corners(p.Pos.xz, out int4 c, out float4 w);
                        float at = math.dot(new float4(Dust[c.x], Dust[c.y], Dust[c.z], Dust[c.w]), w);
                        alpha *= DustDensity.Limit / math.max(DustDensity.Limit, at);
                    }
                    Out[i] = new Instance
                    {
                        A = new float4(p.Pos, SoftParticleMath.Size(p)),
                        B = new float4(math.pow(math.saturate(p.Color), 2.2f), alpha),
                        C = new float4(p.Shape, p.Unlit, 0f, 0f),
                        D = new float4(p.Vel, 0f),
                    };
                    lo = math.min(lo, p.Pos); hi = math.max(hi, p.Pos);
                }
                Bounds[0] = lo; Bounds[1] = hi;
            }
        }

        static void Remove(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>가운데가 기준인 네모 판 (-0.5..0.5).</summary>
        static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "PJ1 Soft Particle Quad" };
            mesh.SetVertices(new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) });
            mesh.SetIndices(new[] { 0, 2, 1, 0, 3, 2 }, MeshTopology.Triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return mesh;
        }
    }
}
