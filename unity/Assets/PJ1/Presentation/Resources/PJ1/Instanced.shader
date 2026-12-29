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
        // 깊이 쓰기 (기본 켬). 유닛 위에 겹쳐 그리는 부대 테두리(FormationOutline)만 끈다
        [Enum(Off, 0, On, 1)] _ZWrite ("ZWrite", Float) = 1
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
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            // 짓는 중·손상 건물만 켠다 (BuildingRenderer 의 자르기 재질): 진행 높이 위를 자르고, 손상 단계대로 지붕 구멍·벽 금·불씨. 나무·멀쩡한 건물은 clip 이 없어 깊이 미리 거르기가 그대로 된다
            #pragma multi_compile_local _ PJ1_CUT
            #define PJ1_BROKEN 0.675   // BuildingLook.BrokenScorch: 체력 33%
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
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float fog : TEXCOORD0; float4 scorch : TEXCOORD1; float4 local : TEXCOORD2;
                #ifdef PJ1_CUT
                float2 cut : TEXCOORD3;   // x = 자르는 높이까지 남은 높이 (음수 = 잘림), y = 자르는 높이 (1000 = 안 자름)
                #endif
            };   // local.xyz = 건물 로컬 위치(m, 돌리기 전), w = 건물 재질 번호 (R9)   // scorch.xyz = 월드 위치, w = 그을림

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
                #ifdef PJ1_CUT
                // 체력 33% 아래: 위로 갈수록 한쪽으로 내려앉는다 (반듯한 면이 찢어지지 않게 자리에 고르게 비례)
                if (inst.anim.w > PJ1_BROKEN && p.y > 0.0) p.y *= 1.0 - (0.09 + 0.014 * clamp(p.x - p.z, -6.0, 6.0));
                #endif
                p *= inst.color.a;
                float3 world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;

                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                #ifdef PJ1_CUT
                o.cut = float2(inst.anim.z - p.y, inst.anim.z);
                #endif
                float tint = fmod(v.part.y + 0.01, 2.0) > 0.5 ? 1.0 : 0.0;   // R9: uv0.y = 팀 색(0/1) + 2 × 건물 재질 번호 (MeshKit.MaterialOf). 재질 무늬는 다음 단계
                float eave = v.part.y > 1.5 ? v.color.a : 1.0;   // 건물(재질 번호 있음)만: 처마 밑 그늘 (MeshKit.BakeEaves 가 정점 색 a 에 구움)
                o.color = float4(lerp(v.color.rgb, v.color.rgb * inst.color.rgb * 1.3, tint) * treeShade, eave);
                o.local = float4(p, floor((v.part.y + 0.01) * 0.5));   // R9 재질 번호 (0 = 무늬 없음: 유닛·나무·소품)
                o.scorch = float4(world, inst.anim.w);   // 그을림은 픽셀마다 (지붕처럼 넓은 면에도 얼룩이 보이게)
                o.fog = SoftFogLod(inst.posYaw.xz, 0);   // 개체 하나는 발밑 안개 하나로 (반쯤 잘려 보이지 않게)
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 빛 (그래픽 2단계): 나무·건물도 지형·유닛과 같은 햇빛·그늘 (면 법선)
                float3 n = FaceNormal(i.scorch.xyz, -GetViewForwardDir());
                float ember = 0.0;
                #ifdef PJ1_CUT
                clip(i.cut.x);
                int part = (int)(i.local.w + 0.5);
                bool holed = false;
                if (i.scorch.w > 0.0)
                {
                    float3 at = i.scorch.xyz;
                    bool broken = i.scorch.w > PJ1_BROKEN;
                    float slope = abs(n.y);
                    if (part != 2 && part != 4 && slope > 0.3 && slope < 0.95 && i.local.y > 1.6)   // 비탈진 지붕(과 걸친 천)
                    {
                        float open = vnoise(at.xz * 0.85) * 0.7 + vnoise(at.xz * 2.9 + 11.0) * 0.3 - (broken ? 0.47 : 0.36);
                        if (open < 0.0)
                        {
                            holed = frac((i.local.x + i.local.z) / 0.95) < 0.2;   // 구멍 안에 드러난 서까래
                            clip(holed ? 1.0 : -1.0);
                        }
                        else if (broken) ember = smoothstep(0.05, 0.0, open) * smoothstep(0.5, 0.68, vnoise(at.xz * 0.6 + 31.0));   // 군데군데만
                    }
                }
                #endif
                // R9 건물 재질 (코드 건물 + 절차 무늬, docs/graphics-rebuild.md 결정 2·3): 텍스처 없이 로컬 위치로 그린다
                int mat = (int)(i.local.w + 0.5);
                float3 c = i.color.rgb * (mat > 0 ? FormShade(n) * i.color.a : SunShade(n));   // 건물은 대비가 큰 빛 + 처마 그늘 (G3)
                if (mat > 0)
                {
                    float3 lp = i.local.xyz;
                    float k = 1.0;
                    if (mat == 1)        // 기와: 처마와 나란한 줄(0.35m) + 경사 따라 골(0.3m)
                    {
                        float row = abs(frac(lp.y / 0.35) - 0.5) * 2.0;
                        float col = abs(frac((lp.x + lp.z) / 0.3) - 0.5) * 2.0;
                        k = lerp(0.8, 1.06, smoothstep(0.15, 0.55, row)) * lerp(0.88, 1.04, smoothstep(0.2, 0.6, col));
                    }
                    else if (mat == 2)   // 회벽: 옅은 얼룩 + 아래 1m 빗물 때
                        k = (0.95 + 0.1 * vnoise(lp.xz * 1.7 + lp.y * 2.3)) * lerp(0.86, 1.0, saturate(lp.y / 1.0));
                    else if (mat == 3)   // 목재: 세로 나뭇결
                        k = 0.9 + 0.14 * vnoise(float2((lp.x + lp.z) * 9.0, lp.y * 0.8));
                    else if (mat == 4)   // 돌: 0.45m 줄, 줄마다 엇갈린 0.7m 블록, 줄눈 어둡게
                    {
                        bool flat = abs(n.y) > 0.8;   // 윗면(성벽 길·기단)은 바닥돌: 벽 무늬를 그대로 쓰면 굵은 빗금으로 늘어난다
                        float r = (flat ? lp.z : lp.y) / 0.45, rid = floor(r);
                        float u = (flat ? lp.x : lp.x + lp.z) / 0.7 + rid * 0.5;
                        float joint = min(abs(frac(r) - 0.5), abs(frac(u) - 0.5) * 0.64);
                        k = lerp(0.68, 1.0, smoothstep(0.38, 0.46, 0.5 - joint)) * (0.92 + 0.16 * frac(sin(dot(float2(rid, floor(u)), float2(12.9898, 78.233))) * 43758.5453));
                    }
                    else if (mat == 5)   // 초가: 아래로 흐르는 짚 결
                        k = 0.86 + 0.2 * vnoise(float2((lp.x + lp.z) * 6.0, lp.y * 1.5));
                    // 접지 AO: 땅에 닿은 아랫부분 어둡게 (구운 AO 대신, 지붕 높이에선 영향 없음)
                    if (mat != 6) k *= lerp(0.72, 1.0, saturate(lp.y / 1.2));   // 6 = 무늬 없는 건물 면 (깃발·밭·단청)
                    c *= k;
                }
                #ifdef PJ1_CUT
                // 지붕이 뚫리거나 아직 없으면 처마 밑 단청 띠의 넓은 윗면이 드러난다: 밝은 청록 대신 어두운 마루널로
                if (mat == 6 && n.y > 0.9 && i.local.y > 1.6 && i.color.g > i.color.r * 1.3 && i.color.g > i.color.b) c = FormShade(n) * float3(0.13, 0.08, 0.045) * (0.8 + 0.2 * step(0.12, frac(i.local.x * 2.2)));
                if (i.cut.y < 900.0 && mat != 6) c = lerp(c, FormShade(n) * float3(0.55, 0.34, 0.15), smoothstep(0.32, 0.26, i.cut.x) * 0.85);   // 짓는 중: 맨 윗단은 새 나무·갓 쌓은 돌
                if (i.scorch.w > 0.0 && (mat == 2 || mat == 4) && abs(n.y) < 0.6)   // 벽 금
                {
                    float2 q = float2(i.scorch.x + i.scorch.z, i.scorch.y * 0.7);
                    float seam = abs(vnoise(q * 0.9) * 0.75 + vnoise(q * 3.3) * 0.25 - 0.5);
                    c *= lerp(0.22, 1.0, smoothstep(0.0, i.scorch.w > PJ1_BROKEN ? 0.045 : 0.026, seam));
                }
                #endif
                // 그을림 (건물 피해): 자리마다 다른 얼룩이 그을림 값만큼 번져 검게 타고, 가장자리는 갈색으로 눌는다
                if (i.scorch.w > 0.0)
                {
                    float3 w = i.scorch.xyz;
                    float stain = vnoise(w.xz * 0.9 + w.y * 1.3) * 0.65 + vnoise(w.xz * 2.7 - w.y * 2.1) * 0.35;
                    float level = i.scorch.w * 0.8;
                    #ifdef PJ1_CUT
                    level = i.scorch.w * (mat == 6 ? 0.3 : mat == 4 ? 0.4 : 0.5);   // 손상은 구멍·금·불씨가 말해 주므로 그을림은 옅게: 깃발·천의 팀 색과 돌벽이 남는다
                    #endif
                    float burnt = smoothstep(stain - 0.03, stain + 0.03, level);
                    float edge = smoothstep(stain - 0.12, stain - 0.03, level) - burnt;
                    c = lerp(c, c * float3(0.62, 0.42, 0.26), edge * 0.8);
                    c = lerp(c, float3(0.035, 0.03, 0.03), burnt * 0.9);
                }
                #ifdef PJ1_CUT
                if (holed) c = float3(0.03, 0.022, 0.018);
                // 불씨: 구멍 가장자리가 자리마다 다르게 깜박인다
                c = lerp(c, float3(0.04, 0.03, 0.025), saturate(ember * 2.5));   // 둘레를 먼저 태워야 파란 천에서 분홍으로 섞이지 않는다
                c = lerp(c, float3(1.0, 0.3, 0.04), ember * (0.55 + 0.45 * sin(_Time.y * 3.0 + vnoise(i.scorch.xz * 2.0) * 12.0)));
                #endif
                return half4(ApplyFog(c, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
