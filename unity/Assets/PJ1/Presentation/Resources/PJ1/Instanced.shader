// 나무·선 유닛 공용 인스턴싱 셰이더 (Graphics.RenderMeshPrimitives + StructuredBuffer).
// 유닛마다 GameObject 를 만들지 않고, CPU 가 화면 안 개체만 버퍼에 담아 한 번에 그린다.
// 메시 uv0.x = 부품 번호 (0 몸통·고정, 1 왼다리, 2 오른다리, 3 왼팔, 4 오른팔+무기), uv0.y = 1 이면 팀 색으로 물들임.
Shader "PJ1/Instanced"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "Unlit"
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            struct Inst
            {
                float4 posYaw;   // xyz = 발밑 월드 위치, w = 바라보는 방향 (라디안, +Z 기준 시계 반대)
                float4 color;    // rgb = 팀 색 (선형), a = 크기 배율
                float4 anim;     // x = 걷기 세기 0~1, y = 공격 진행 0~1 (1 이상 = 공격 아님), z = 걷기 위상, w = 은신·흐림 등 예비
            };
            StructuredBuffer<Inst> _Instances;
            float _HipY, _ShoulderY, _WalkFreq;

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 part : TEXCOORD0; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float fog : TEXCOORD0; };

            float3 RotX(float3 p, float pivotY, float ang)
            {
                float s = sin(ang), c = cos(ang);
                p.y -= pivotY;
                p = float3(p.x, p.y * c - p.z * s, p.y * s + p.z * c);
                p.y += pivotY;
                return p;
            }

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id];
                float3 p = v.positionOS.xyz;
                int part = (int)(v.part.x + 0.5);

                // 팔다리 흔들기: 걸을 때 다리·팔이 번갈아, 공격 때 오른팔을 내려친다
                float swing = sin(_Time.y * _WalkFreq + inst.anim.z) * 0.55 * inst.anim.x;
                float a = inst.anim.y;
                float chop = a < 1.0 ? sin(saturate(a / 0.35) * PI) : 0.0;
                if (part == 1) p = RotX(p, _HipY, swing);
                else if (part == 2) p = RotX(p, _HipY, -swing);
                else if (part == 3) p = RotX(p, _ShoulderY, -swing * 0.7);
                else if (part == 4) p = RotX(p, _ShoulderY, swing * 0.7 - chop * 1.6);

                float s = sin(inst.posYaw.w), c = cos(inst.posYaw.w);
                p *= inst.color.a;
                float3 world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;

                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.color = float4(lerp(v.color.rgb, v.color.rgb * inst.color.rgb * 1.3, v.part.y), 1);
                o.fog = SoftFogLod(inst.posYaw.xz, 0);   // 개체 하나는 발밑 안개 하나로 (반쯤 잘려 보이지 않게)
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(ApplyFog(i.color.rgb, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
