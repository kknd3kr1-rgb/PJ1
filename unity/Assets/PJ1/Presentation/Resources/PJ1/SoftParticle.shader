// 부드러운 입자(R11) 인스턴싱 셰이더: 카메라를 보는 판에 흐린 먼지 덩이나 작은 알갱이를 그림 없이 식으로 그린다.
// 개체: a.xyz 가운데 월드 위치, a.w 지름(m) / b.rgb 선형색, b.a 불투명도 / c.x 모양(0 흐린 먼지, 1 알갱이, 2 궤적), c.y 1 = 빛 안 받음(불씨·궤적) / d.xyz 속도(m/초, 알갱이를 날아가는 쪽으로 늘임)
Shader "PJ1/SoftParticle"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "Unlit"
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha   // 색에 알파를 미리 곱해 내보낸다 (premultiplied)
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            struct Inst { float4 a; float4 b; float4 c; float4 d; };
            StructuredBuffer<Inst> _Instances;

            struct Attributes { float4 positionOS : POSITION; uint id : SV_InstanceID; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;                    // 가운데 0, 가장자리 1
                nointerpolation float4 color : TEXCOORD1;
                nointerpolation float shape : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id];
                float3 right = UNITY_MATRIX_V[0].xyz, camUp = UNITY_MATRIX_V[1].xyz, toCam = UNITY_MATRIX_V[2].xyz;
                float2 q = v.positionOS.xy * inst.a.w;
                if (inst.c.x > 0.5 && inst.c.x < 1.5)
                {
                    float2 sv = float2(dot(inst.d.xyz, right), dot(inst.d.xyz, camUp));   // 화면에서의 속도
                    float speed = length(sv);
                    float2 along = speed > 0.05 ? sv / speed : float2(1, 0);
                    q.x *= 1.0 + min(speed * 0.4, 1.6);
                    q = along * q.x + float2(-along.y, along.x) * q.y;
                }
                // 큰 먼지 판의 아래쪽이 땅에 잘려 직선이 보이지 않게 크기만큼 카메라 쪽으로 (직교 카메라라 화면 자리는 그대로)
                float3 world = inst.a.xyz + right * q.x + camUp * q.y + toCam * (0.6 + inst.a.w * 0.5);
                float3 light = inst.c.y > 0.5 ? float3(1, 1, 1) : SunShade(normalize(toCam * 0.5 + float3(0, 1, 0)));
                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.uv = v.positionOS.xy * 2.0;
                o.color = float4(inst.b.rgb * light, inst.b.a);
                o.shape = inst.c.x;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                float soft = saturate((exp(-r2 * 4.0) - 0.0183) / 0.9817);   // 가장자리(r=1)에서 꼭 0
                float grain = 1.0 - smoothstep(0.35, 1.0, sqrt(r2));
                float a = i.color.a * (i.shape > 0.5 && i.shape < 1.5 ? grain : soft);
                clip(a - 0.004);
                return half4(i.color.rgb * a, a);
            }
            ENDHLSL
        }
    }
}
