using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 유닛 메시를 렌더 텍스처에 그린다 (메뉴의 스킨 미리보기·첫 화면 행렬, 에디터 미리보기 그림).
    /// 게임 카메라 없이 실제 유닛 셰이더로 직교 투영해 그리므로 게임과 같은 모습이다.
    /// </summary>
    public sealed class UnitPortrait : IDisposable
    {
        public RenderTexture Texture { get; }
        private readonly Material _material;
        private readonly CommandBuffer _cmd = new() { name = "PJ1 UnitPortrait" };
        private readonly List<GraphicsBuffer> _buffers = new();
        private readonly List<MaterialPropertyBlock> _props = new();

        public UnitPortrait(int width, int height, int msaa = 4)
        {
            var desc = new RenderTextureDescriptor(width, height, GraphicsFormat.R8G8B8A8_SRGB, 24) { msaaSamples = msaa };
            Texture = new RenderTexture(desc) { name = "PJ1 UnitPortrait" };
            Texture.Create();
            _material = UnitMeshes.CreateMaterial("PJ1 Portrait");
        }

        /// <summary>게임 전(지형이 안개를 넣기 전)에 부른다: 안개 없이 모두 보이게.</summary>
        public static void ClearFog()
        {
            Shader.SetGlobalTexture("_PJ1FogTex", Texture2D.whiteTexture);
            // 지형이 이미 넣은 맵 크기는 그대로 둔다: 지형 셰이더도 이 값으로 칸·물·길 텍스처를 읽어, 덮어쓰면 땅 그림이 칸과 어긋난다 (2026-12-24)
            if (Shader.GetGlobalVector("_PJ1MapHalf").x <= 0f) Shader.SetGlobalVector("_PJ1MapHalf", new Vector4(500, 500, 0, 0));
        }

        /// <summary>
        /// 기울기 pitch·방향 yawDeg 의 직교 카메라로 target 을 보고 그린다. orthoSize = 화면 높이의 절반(m).
        /// background 의 알파가 0 이면 투명 바탕 (GUI 위에 겹쳐 그릴 때).
        /// </summary>
        public void Render(IReadOnlyList<(Mesh Mesh, InstanceData[] Instances)> batches, Vector3 target, float orthoSize, float yawDeg, Color background, float pitch = 35f)
        {
            var rot = Quaternion.Euler(pitch, yawDeg, 0f);
            var camPos = target - rot * Vector3.forward * 60f;
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(camPos, rot, Vector3.one).inverse;
            float aspect = (float)Texture.width / Texture.height;
            var proj = Matrix4x4.Ortho(-orthoSize * aspect, orthoSize * aspect, -orthoSize, orthoSize, 1f, 200f);

            _cmd.Clear();
            _cmd.SetRenderTarget(Texture);
            var bg = background.linear;
            bg.a = background.a;
            _cmd.ClearRenderTarget(true, true, bg);
            _cmd.SetViewProjectionMatrices(view, proj);
            for (int i = 0; i < batches.Count; i++)
            {
                var (mesh, inst) = batches[i];
                if (mesh == null || inst == null || inst.Length == 0) continue;
                if (_buffers.Count <= i) { _buffers.Add(null); _props.Add(new MaterialPropertyBlock()); }
                if (_buffers[i] == null || _buffers[i].count < inst.Length)
                {
                    _buffers[i]?.Release();
                    _buffers[i] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.Max(16, Mathf.NextPowerOfTwo(inst.Length)), InstanceData.Stride);
                    _props[i].SetBuffer("_Instances", _buffers[i]);
                }
                _buffers[i].SetData(inst);
                _cmd.DrawMeshInstancedProcedural(mesh, 0, _material, 0, inst.Length, _props[i]);
            }
            bool srgb = GL.sRGBWrite;   // OnGUI 안에서 처음 그리는 초상(부대 카드)은 유니티가 sRGB 쓰기를 꺼 둬 새까맣게 나온다
            GL.sRGBWrite = true;
            Graphics.ExecuteCommandBuffer(_cmd);
            GL.sRGBWrite = srgb;
        }

        /// <summary>개체 하나 (팀 색·크기·걷기·공격 자세).</summary>
        public static InstanceData Instance(Vector3 pos, float yaw, int team, float walk = 0f, float phase = 0f, float attack = 1f)
        {
            var c = UnitRenderer.TeamColors[Mathf.Clamp(team, 0, UnitRenderer.TeamColors.Length - 1)].linear;
            return new InstanceData
            {
                PosYaw = new Unity.Mathematics.float4(pos.x, pos.y, pos.z, yaw),
                Color = new Unity.Mathematics.float4(c.r, c.g, c.b, UnitRenderer.VisualScale),
                Anim = new Unity.Mathematics.float4(walk, attack, phase, 0f),
            };
        }

        public void Dispose()
        {
            foreach (var b in _buffers) b?.Release();
            _buffers.Clear();
            _cmd.Release();
            Texture.Release();
            Destroy(Texture);
            Destroy(_material);
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
