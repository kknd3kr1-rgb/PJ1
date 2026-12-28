// 고른 유닛 머리 위 체력 막대 (인스턴싱 한 번, 개체 형식은 PJ1/Instanced 와 같다).
// 줌과 상관없이 화면에서 같은 크기로 그린다: 1080p 이하는 _Size 픽셀, 더 큰 화면은 높이만큼 크게 (4K 에서 두 배). 메시는 uv (0~1) 네모 하나.
// 개체: posYaw.xyz = 막대 가운데 월드 위치, color.rgb = 채운 부분 색(선형), anim.x = 남은 체력 비율 0~1.
Shader "PJ1/HealthBar"
{
    Properties { _Size ("픽셀 크기 (너비, 높이)", Vector) = (26, 4, 0, 0) }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }
        Pass
        {
            Name "Unlit"
            Cull Off
            ZTest Always   // 다른 유닛·나무에 가리지 않게
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Inst { float4 posYaw; float4 color; float4 anim; };
            StructuredBuffer<Inst> _Instances;
            int _InstanceOffset;
            float4 _Size;

            float ScreenUnit() { return max(1.0, _ScreenParams.y / 1080.0); }   // 막대 1칸 = 몇 픽셀

            struct Attributes { float2 uv : TEXCOORD0; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation float3 fill : TEXCOORD1; nointerpolation float hp : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id + _InstanceOffset];
                float4 c = TransformWorldToHClip(inst.posYaw.xyz);
                // 테두리 1픽셀씩 더한 크기, 화면 픽셀 → 클립 공간
                float2 px = (v.uv - 0.5) * (_Size.xy + 2.0) * ScreenUnit();
                c.xy += px * 2.0 / _ScreenParams.xy * c.w;
                Varyings o;
                o.positionCS = c;
                o.uv = v.uv;
                o.fill = inst.color.rgb;
                o.hp = inst.anim.x;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 바깥 1픽셀은 검은 테두리, 안쪽은 체력만큼 채우고 나머지는 어둡게
                float2 inner = (i.uv * (_Size.xy + 2.0) - 1.0) / _Size.xy;
                if (any(inner < 0.0) || any(inner > 1.0)) return half4(0.02, 0.02, 0.02, 1);
                return inner.x <= i.hp ? half4(i.fill, 1) : half4(0.12, 0.08, 0.06, 1);
            }
            ENDHLSL
        }
    }
}
