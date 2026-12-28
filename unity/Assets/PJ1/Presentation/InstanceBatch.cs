using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>PJ1/Instanced 셰이더 한 개체 (HLSL struct Inst 와 같은 배치).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct InstanceData
    {
        public float4 PosYaw;   // xyz 발밑 위치, w 방향 (라디안)
        public float4 Color;    // rgb 팀 색(선형), a 크기 배율
        public float4 Anim;     // x 걷기 세기, y 공격 진행 (1 이상 = 아님), z 걷기 위상, w 예비
        public const int Stride = 48;
    }

    /// <summary>
    /// 메시 하나 + 개체 버퍼 하나를 한 번의 그리기 호출로 그린다. 버퍼는 모자랄 때만 두 배로 키운다.
    /// </summary>
    public sealed class InstanceBatch : IDisposable
    {
        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly MaterialPropertyBlock _props = new();
        private GraphicsBuffer _buffer;
        private int _count;

        public InstanceBatch(Mesh mesh, Material material)
        {
            _mesh = mesh;
            _material = material;
        }

        public int Count => _count;

        public void Upload(NativeArray<InstanceData> data, int count)
        {
            _count = count;
            if (count == 0) return;
            if (_buffer == null || _buffer.count < count)
            {
                _buffer?.Release();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(64, math.ceilpow2(count)), InstanceData.Stride);
                _props.SetBuffer("_Instances", _buffer);
            }
            _buffer.SetData(data, 0, 0, count);
        }

        public void Draw(Bounds bounds, int layer = 0)
        {
            if (_count == 0) return;
            var rp = new RenderParams(_material)
            {
                worldBounds = bounds,
                matProps = _props,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = layer,
            };
            Graphics.RenderMeshPrimitives(rp, _mesh, 0, _count);
            DrawTally.Add(_mesh, _count);
        }

        public void Dispose()
        {
            _buffer?.Release();
            _buffer = null;
        }
    }

    /// <summary>
    /// 여러 메시(병종·팀별 스킨)를 개체 버퍼 하나로 그린다: 버퍼는 메시 번호 순으로 정렬돼 있고,
    /// 메시마다 시작 위치(_InstanceOffset)와 개수만 달리해 그리기 호출을 한 번씩 한다 (메시 수 = 최대 호출 수).
    /// </summary>
    public sealed class MultiMeshBatch : IDisposable
    {
        private readonly Mesh[] _meshes;
        private readonly Material _material;
        private readonly MaterialPropertyBlock[] _props;
        private GraphicsBuffer _buffer;

        public MultiMeshBatch(Mesh[] meshes, Material material)
        {
            _meshes = meshes;
            _material = material;
            _props = new MaterialPropertyBlock[meshes.Length];
            for (int i = 0; i < meshes.Length; i++) _props[i] = new MaterialPropertyBlock();
        }

        public int MeshCount => _meshes.Length;
        public Mesh[] Meshes => _meshes;

        /// <summary>data[0..count) 는 메시 번호 순으로 정렬된 개체, start[m]..start[m+1] 이 메시 m 의 범위.</summary>
        public void Draw(NativeArray<InstanceData> data, int count, NativeArray<int> start, Bounds bounds)
        {
            if (count == 0) return;
            if (_buffer == null || _buffer.count < count)
            {
                _buffer?.Release();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, math.max(64, math.ceilpow2(count)), InstanceData.Stride);
                foreach (var p in _props) p.SetBuffer("_Instances", _buffer);
            }
            _buffer.SetData(data, 0, 0, count);
            for (int m = 0; m < _meshes.Length; m++)
            {
                int n = start[m + 1] - start[m];
                if (n <= 0) continue;
                _props[m].SetInteger("_InstanceOffset", start[m]);
                var rp = new RenderParams(_material)
                {
                    worldBounds = bounds,
                    matProps = _props[m],
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                };
                Graphics.RenderMeshPrimitives(rp, _meshes[m], 0, n);
                DrawTally.Add(_meshes[m], n);
            }
        }

        public void Dispose()
        {
            _buffer?.Release();
            _buffer = null;
        }
    }
}
