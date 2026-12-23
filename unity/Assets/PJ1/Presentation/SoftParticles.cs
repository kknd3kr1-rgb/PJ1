using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부드러운 입자 계층 (R11, docs/graphics-rebuild.md 8장): 살아 있는 알을 배열 하나에 두고 그리기 호출 1번으로 그린다.
    /// 모양·움직임 규칙은 <see cref="SoftParticleRules"/>, 언제 뿌릴지는 <see cref="FxEffects"/> (SoftMode 가 켜졌을 때만).
    /// </summary>
    public sealed class SoftParticles : IDisposable
    {
        public const int MaxParticles = 6000;
        const float MaxStep = 0.05f;   // 한 걸음 최대 시간 (초). 프레임이 길면 나눠 걸어 포물선이 어긋나지 않게

        [StructLayout(LayoutKind.Sequential)]
        struct Instance { public float4 A, B, C, D; public const int Stride = 64; }

        readonly SoftParticle[] _particles = new SoftParticle[MaxParticles];
        readonly Instance[] _instances = new Instance[MaxParticles];
        readonly Material _material;
        readonly Mesh _quad;
        readonly MaterialPropertyBlock _props = new();
        readonly DustDensity _dust = new();
        GraphicsBuffer _buffer;
        int _count;
        uint _seed;

        /// <summary>지금 살아 있는 알 수.</summary>
        public int Active => _count;

        /// <summary>셰이더가 읽혀 그릴 수 있는지.</summary>
        public bool Ready => _material != null;

        public SoftParticles()
        {
            var shader = Resources.Load<Shader>("PJ1/SoftParticle");
            if (shader == null) return;
            _material = new Material(shader) { name = "PJ1 Soft Particle" };
            _quad = BuildQuad();
        }

        /// <summary>효과 한 번을 뿌린다. 자리가 없어 한 알도 못 뿌리면 false.</summary>
        public bool Emit(FxKind kind, float3 at, float2 dir, float scale)
        {
            int before = _count;
            _count = SoftParticleRules.Emit(kind, ++_seed, at, dir, scale, _particles, _count);
            return _count > before;
        }

        public void Clear() => _count = 0;

        /// <summary>시간을 흘리고 죽은 알을 지운다. 순서를 지켜 앞으로 당긴다 (끝 알과 바꾸면 겹친 먼지의 앞뒤가 바뀌어 깜빡임).</summary>
        public void Update(float dt)
        {
            while (dt > 0f && _count > 0)
            {
                float step = math.min(dt, MaxStep);
                dt -= step;
                int kept = 0;
                for (int i = 0; i < _count; i++)
                    if (SoftParticleRules.Step(ref _particles[i], step))
                    {
                        if (kept != i) _particles[kept] = _particles[i];
                        kept++;
                    }
                _count = kept;
            }
        }

        /// <summary>살아 있는 알을 모두 그린다. 그린 수를 돌려준다.</summary>
        public int Draw()
        {
            if (_count == 0 || !Ready) return 0;
            float3 lo = float.MaxValue, hi = float.MinValue;
            _dust.Clear();
            for (int i = 0; i < _count; i++)
                if (_particles[i].Thin != 0) _dust.Add(_particles[i].Pos.xz, SoftParticleRules.Size(_particles[i]), SoftParticleRules.Alpha(_particles[i]));
            for (int i = 0; i < _count; i++)
            {
                ref var p = ref _particles[i];
                float alpha = SoftParticleRules.Alpha(p) * (p.Thin != 0 ? _dust.Scale(p.Pos.xz) : 1f);
                _instances[i] = new Instance
                {
                    A = new float4(p.Pos, SoftParticleRules.Size(p)),
                    B = new float4(math.pow(math.saturate(p.Color), 2.2f), alpha),
                    C = new float4(p.Shape, p.Unlit, 0f, 0f),
                    D = new float4(p.Vel, 0f),
                };
                lo = math.min(lo, p.Pos); hi = math.max(hi, p.Pos);
            }
            if (_buffer == null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxParticles, Instance.Stride);
                _props.SetBuffer("_Instances", _buffer);
            }
            _buffer.SetData(_instances, 0, 0, _count);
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
            Remove(_material);
            Remove(_quad);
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
