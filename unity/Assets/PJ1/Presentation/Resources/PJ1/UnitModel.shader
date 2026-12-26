// 3D 유닛 인스턴싱 셰이더 (Graphics.RenderMeshPrimitives + StructuredBuffer, 개체 형식은 PJ1/Instanced 와 같다).
// 유닛마다 Animator·SkinnedMeshRenderer 를 쓰지 않고, 동작을 구운 뼈 텍스처(_BoneTex)에서 정점마다 뼈 두 개를 읽어 움직인다.
// 정점: color.a = 1 이면 팀 색 면, uv1 = (뼈0, 뼈1, 뼈0 무게), uv2 = (공격 시작 행, 장면 수, 서기 시작 행, 장면 수), uv3 = (이동 시작 행, 장면 수).
// 개체 anim: x = 걷기(이동 중 1, -1 = 시체), y = 공격 진행(시체는 쓰러지기 진행) 0~1 (1 이상 = 공격 아님), z = 걸음 위상(라디안, 이동 거리로 늘어남).
Shader "PJ1/UnitModel"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "Unlit"
            Cull Off   // 코드로 만든 무기·모자의 면 방향을 따지지 않게
            Stencil { Ref 8 WriteMask 8 Comp Always Pass Replace }   // 보이는 유닛 픽셀 표시 (PJ1/UnitSilhouette 가 그 위엔 안 그린다, R10 ②)
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            #include "UnitVat.hlsl"

            struct Varyings { float4 positionCS : SV_POSITION; float3 color : COLOR; float fog : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Inst inst; float3 world, wn;
                UnitPose(v, inst, world, wn);

                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                float3 base = pow(abs(v.color.rgb), 2.2);   // 팔레트 색은 sRGB 로 저장돼 있다
                float3 col = lerp(base, saturate(v.color.rgb * 1.15) * inst.color.rgb, step(0.5, v.color.a));   // 팀 색 면: 밝기(sRGB)만 곱해 팀 색이 바래지 않게
                float flash = saturate((inst.anim.w - 0.73) / 0.27);
                // 발 쪽은 어둡고 머리·어깨 쪽은 밝게 (겹친 무리에서도 한 명씩 보이게, G3). 모델 키 1.8 × 크기 배율, 시체는 누워 있어 고르게
                float tall = saturate((world.y - inst.posYaw.y) / max(1.8 * inst.color.a, 0.01));
                float form = inst.anim.x < -0.5 ? 0.9 : lerp(0.82, 1.12, tall);
                // 팀 색 면은 그늘에서도 색이 읽히게: 빛의 절반을 고른 밝기로 바꾸고 조금 밝힌다 (2026-12-26). 나머지는 그늘만 살짝 덜 어둡게
                float3 light = FormShade(wn);
                light = v.color.a > 0.5 ? lerp(light, 1.0, 0.5) * 1.25 : lerp(light, SunShade(wn), 0.35);
                o.color = col * light * form * (1.0 + 0.45 * flash) + float3(0.07, 0.05, 0.03) * flash;   // 맞음: 제 색 그대로 잠깐 밝아진다 (R9b 사용자 지적: 흰색 70% 는 교전 무리가 하얀 덩어리가 돼 팀·병종을 가림)
                o.fog = SoftFogLod(inst.posYaw.xz, 0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(ApplyFog(i.color, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
