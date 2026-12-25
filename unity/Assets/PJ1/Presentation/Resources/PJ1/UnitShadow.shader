// 유닛 발밑 흐린 둥근 그림자 (그래픽 2단계): 8,000기라 실시간 그림자 맵 대신 유닛 버퍼 그대로 네모 하나씩 한 번에 그린다.
// 곱하기 섭기로 땅을 푸른 그늘색(PJ1_SHADE) 쪽으로 어둡게, 해 반대쪽으로 조금 밀린다. 메시 = -1~1 네모 (x·z).
Shader "PJ1/UnitShadow"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" }
        Pass
        {
            Name "Shadow"
            Blend DstColor Zero
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            struct Inst { float4 posYaw; float4 color; float4 anim; };   // UnitRenderer InstanceData 와 같은 모양
            StructuredBuffer<Inst> _Instances;
            struct Attributes { float4 positionOS : POSITION; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float fog : TEXCOORD1; float depth : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id];
                float r = 0.6 * inst.color.a;
                float2 away = -normalize(PJ1_SUN_DIR.xz) * 0.3 * inst.color.a;
                float3 world = inst.posYaw.xyz + float3(v.positionOS.x * r + away.x, 0.05, v.positionOS.z * r + away.y);
                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.uv = v.positionOS.xz;
                o.depth = inst.color.a > 2.0 ? 0.8 : 0.6;   // 큰 판(건물)은 구운 건물 그림자와 겹치므로 옅게 (G3)
                o.fog = SoftFogLod(inst.posYaw.xz, 0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float a = smoothstep(0.0, 1.0, saturate(1.0 - dot(i.uv, i.uv))) * saturate(i.fog * 2.0 - 1.0);
                return half4(lerp(float3(1, 1, 1), PJ1_SHADE * i.depth, a), 1);   // 테스트: 0.75·×0.85 는 너무 옇음
            }
            ENDHLSL
        }
    }
}
