using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 부서져 가는 건물의 연기 기둥: 부드러운 입자 셰이더(PJ1/SoftParticle)로 흐린 덩이를 겹쳐 그린다 (그리기 호출 하나).
    /// 덩이 자리는 시간에서 바로 셈한다 (살아 있는 알 목록이 없어 <see cref="SoftParticles"/> 의 전투 먼지 자리를 쓰지 않는다).
    /// </summary>
    public sealed class BuildingSmoke : IDisposable
    {
        struct Puff { public float4 A, B, C, D; }   // SoftParticle.shader 의 Inst 와 같은 순서 (자리·지름 / 색·불투명도 / 모양 / 속도)

        const int PerColumn = 16, MaxPuffs = PerColumn * 128;   // 화면에 연기 나는 건물 128채까지
        const float Rise = 7.5f, Seconds = 4f;

        readonly Material _material;
        readonly Mesh _quad;
        readonly MaterialPropertyBlock _props = new();
        readonly GraphicsBuffer _buffer;
        NativeArray<Puff> _puffs;
        int _count;
        float3 _lo, _hi;

        public BuildingSmoke()
        {
            _puffs = new NativeArray<Puff>(MaxPuffs, Allocator.Persistent);
            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxPuffs, 64);
            _props.SetBuffer("_Instances", _buffer);
            var shader = Resources.Load<Shader>("PJ1/SoftParticle");
            if (shader != null) _material = new Material(shader) { name = "PJ1 Building Smoke" };
            _quad = new Mesh { name = "PJ1 Building Smoke", vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) }, triangles = new[] { 0, 2, 1, 0, 3, 2 } };
        }

        public void Clear() { _count = 0; _lo = float.MaxValue; _hi = float.MinValue; }

        /// <summary>at 에서 피어오르는 기둥 하나. offset(0~1) 으로 건물마다 어긋나게.</summary>
        public void Column(float3 at, float offset, float time)
        {
            if (_count + PerColumn > MaxPuffs) return;
            float t = time / Seconds + offset;
            for (int i = 0; i < PerColumn; i++)
            {
                // 덩이마다 간격·크기·진하기를 다르게: 고르면 덩이가 올라가도 기둥이 멈춘 것처럼 보인다 (2026-12-26 띠 그림으로 확인)
                float strong = Hash(i, 2);
                float u = math.frac(t + (i + 0.6f * (Hash(i, 1) - 0.5f)) / PerColumn), turn = i * 2.4f;   // 0 = 지붕, 1 = 흩어짐
                float2 swirl = new float2(math.sin(turn + u * 3f), math.cos(turn * 1.7f + u * 2f)) * (0.15f + 0.8f * u);
                float2 wind = new float2(1.6f, 0.8f) * u * u * 2f;
                float3 pos = at + new float3(swirl.x + wind.x, u * Rise, swirl.y + wind.y);
                float size = math.lerp(1.5f, 4.6f, math.sqrt(u)) * math.lerp(0.75f, 1.25f, strong);
                float alpha = math.lerp(0.45f, 0.95f, strong) * math.smoothstep(0f, 0.08f, u) * math.pow(1f - u, 1.1f);
                float grey = math.lerp(0.13f, 0.43f, u) + 0.1f * Hash(i, 3);   // 밑은 검고 위로 갈수록 옅다
                _puffs[_count++] = new Puff { A = new float4(pos, size), B = new float4(math.pow(new float3(grey, grey * 0.97f, grey * 0.94f), 2.2f), alpha), C = float4.zero, D = float4.zero };
                _lo = math.min(_lo, pos); _hi = math.max(_hi, pos);
            }
        }

        static float Hash(int i, int k) => math.frac(math.abs(math.sin(i * 12.9898f + k * 78.233f)) * 437.585f);

        public void Draw()
        {
            if (_count == 0 || _material == null) return;
            _buffer.SetData(_puffs, 0, 0, _count);
            var bounds = new Bounds((Vector3)((_lo + _hi) * 0.5f), (Vector3)(_hi - _lo + 20f));
            var rp = new RenderParams(_material) { worldBounds = bounds, matProps = _props, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMeshPrimitives(rp, _quad, 0, _count);
        }

        public void Dispose()
        {
            _buffer.Release();
            if (_puffs.IsCreated) _puffs.Dispose();
            Remove(_material); Remove(_quad);
        }

        static void Remove(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
