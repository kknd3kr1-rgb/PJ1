// 나무·선 유닛 공용 인스턴싱 셰이더 (Graphics.RenderMeshPrimitives + StructuredBuffer).
// 유닛마다 GameObject 를 만들지 않고, CPU 가 화면 안 개체만 버퍼에 담아 한 번에 그린다.
// 메시 uv0.x = 부품 번호 (0 몸통·고정, 1 왼다리, 2 오른다리, 3 왼팔, 4 오른팔+무기, 5·6 말 다리 대각 짝, 10 을 더하면 말 탄 사람 = 어깨가 _MountLift 만큼 위),
// uv0.y = 1 이면 팀 색으로 물들임.
Shader "PJ1/Instanced"
{
    Properties
    {
        // 깊이 비교 (기본 LessEqual = 4). 짓기 자리의 못 짓는 칸은 Always(8) 로 건물·나무 위에도 보이게.
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        // 나무 머티리얼(ForestRenderer)만 쓴다: _Tree 1 = 나무, _TreeTop = 메시 꼭대기 로컬 높이(명암 기준), _TreeSway = 꼭대기 흔들림 (로컬 단위, 개체 크기 배율이 곱해진다)
        [HideInInspector] _Tree ("Tree", Float) = 0
        [HideInInspector] _TreeTop ("Tree top (local y)", Float) = 1.5
        [HideInInspector] _TreeSway ("Tree sway", Float) = 0.05
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "Unlit"
            Cull Off
            ZTest [_ZTest]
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
                float4 anim;     // x = 걷기 세기 0~1, y = 공격 진행 0~1 (1 이상 = 공격 아님), z = 걷기 위상, w = 그을림 0~1 (건물 피해, 0 = 없음)
            };
            StructuredBuffer<Inst> _Instances;
            int _InstanceOffset;   // 여러 메시가 버퍼 하나를 나눠 쓸 때 이 메시의 시작 위치 (없으면 0)
            float _HipY, _ShoulderY, _WalkFreq, _MountLift, _HorseHipY;
            float _Tree, _TreeTop, _TreeSway;   // _Tree 1 = 나무 (ForestRenderer 머티리얼): 바람 흔들림·잎 높이 명암·정점 AO(색 a). 건물·표식은 0

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 part : TEXCOORD0; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float fog : TEXCOORD0; float4 scorch : TEXCOORD1; };   // scorch.xyz = 월드 위치, w = 그을림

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
                Inst inst = _Instances[v.id + _InstanceOffset];
                float3 p = v.positionOS.xyz;
                int part = (int)(v.part.x + 0.5);
                float lift = 0.0;
                if (part >= 10) { part -= 10; lift = _MountLift; }

                // 팔다리 흔들기: 걸을 때 다리·팔이 번갈아, 공격 때 오른팔을 내려친다
                float swing = sin(_Time.y * _WalkFreq + inst.anim.z) * 0.55 * inst.anim.x;
                float a = inst.anim.y;
                float chop = a < 1.0 ? sin(saturate(a / 0.35) * PI) : 0.0;
                if (part == 1) p = RotX(p, _HipY, swing);
                else if (part == 2) p = RotX(p, _HipY, -swing);
                else if (part == 3) p = RotX(p, _ShoulderY + lift, -swing * 0.7);
                else if (part == 4) p = RotX(p, _ShoulderY + lift, swing * 0.7 - chop * 1.6);
                else if (part == 5) p = RotX(p, _HorseHipY, swing * 0.8);
                else if (part == 6) p = RotX(p, _HorseHipY, -swing * 0.8);

                float s = sin(inst.posYaw.w), c = cos(inst.posYaw.w);
                // 나무: 잇은 위로 갈수록 밝고(아래는 그늘), 꼭대기일수록 바람에 조금 흔들린다 (나무마다 위상 다르게)
                float treeShade = 1.0;
                if (_Tree > 0.5)
                {
                    float hgt = saturate(p.y / _TreeTop);   // 나무 메시 꼭대기 로컬 높이 (옛 코드 메시 0.5~1.5, 새 나무 메시는 1.0 = 키로 정규화)
                    treeShade = lerp(0.78, 1.12, hgt) * (0.3 + 0.7 * v.color.a);   // 정점 AO (a): 안쪽·아래 가지는 어둡게
                    float phase = dot(inst.posYaw.xz, float2(0.37, 0.53));
                    p.xz += float2(sin(_Time.y * 1.3 + phase), cos(_Time.y * 1.1 + phase * 1.7)) * _TreeSway * hgt * hgt;   // 꼭대기에서 _TreeSway × 크기 배율 (월드 약 0.05~0.06m)
                }
                p *= inst.color.a;
                float3 world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;

                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.color = float4(lerp(v.color.rgb, v.color.rgb * inst.color.rgb * 1.3, v.part.y) * treeShade, 1);
                o.scorch = float4(world, inst.anim.w);   // 그을림은 픽셀마다 (지붕처럼 넓은 면에도 얼룩이 보이게)
                o.fog = SoftFogLod(inst.posYaw.xz, 0);   // 개체 하나는 발밑 안개 하나로 (반쯤 잘려 보이지 않게)
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 빛 (그래픽 2단계): 나무·건물도 지형·유닛과 같은 햇빛·그늘 (면 법선)
                float3 c = i.color.rgb * SunShade(FaceNormal(i.scorch.xyz, -GetViewForwardDir()));
                // 그을림 (건물 피해): 자리마다 다른 얼룩이 그을림 값만큼 번져 검게 타고, 가장자리는 갈색으로 눌는다
                if (i.scorch.w > 0.0)
                {
                    float3 w = i.scorch.xyz;
                    float stain = vnoise(w.xz * 0.9 + w.y * 1.3) * 0.65 + vnoise(w.xz * 2.7 - w.y * 2.1) * 0.35;
                    float level = i.scorch.w * 0.8;
                    float burnt = smoothstep(stain - 0.03, stain + 0.03, level);
                    float edge = smoothstep(stain - 0.12, stain - 0.03, level) - burnt;
                    c = lerp(c, c * float3(0.62, 0.42, 0.26), edge * 0.8);
                    c = lerp(c, float3(0.035, 0.03, 0.03), burnt * 0.9);
                }
                return half4(ApplyFog(c, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
