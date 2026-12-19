// 전투·작업 효과 그림 묶음(pixelfx 스프라이트 시트) 인스턴싱 셰이더: 카메라를 보는 판에 한 칸을 그린다.
// 개체: a.xyz 기준점(발밑) 월드 위치, a.w 픽셀당 m (음수면 좌우 뒤집기) / b 칸의 uv (x, y, 너비, 높이)
//       c.xy 칸 크기(px), c.zw 기준점(px, 왼쪽 위에서) / d.x 불투명도
Shader "PJ1/FxSprite"
{
    Properties { _MainTex ("시트", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "Unlit"
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha   // pixelfx 시트는 색에 알파를 미리 곱해 둔다 (premultiplied)
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Inst { float4 a; float4 b; float4 c; float4 d; };
            StructuredBuffer<Inst> _Instances;
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            struct Attributes { float4 positionOS : POSITION; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float alpha : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id];
                float2 q = v.positionOS.xy;                      // 0..1 판 (y 위로)
                float m = inst.a.w;
                float px = q.x * inst.c.x - inst.c.z;            // 기준점에서 오른쪽 픽셀
                float up = inst.c.w - (1 - q.y) * inst.c.y;      // 기준점에서 위쪽 픽셀
                float3 right = UNITY_MATRIX_V[0].xyz, camUp = UNITY_MATRIX_V[1].xyz, toCam = UNITY_MATRIX_V[2].xyz;
                float3 world = inst.a.xyz + right * (px * m) + camUp * (up * abs(m)) + toCam * 0.6;   // 땅에 묻히지 않게 카메라 쪽으로 조금
                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.uv = inst.b.xy + q * inst.b.zw;
                o.alpha = inst.d.x;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                c *= i.alpha;
                clip(c.a - 0.01);
                return c;
            }
            ENDHLSL
        }
    }
}
