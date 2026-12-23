// 가려진 유닛 실루엣 (R10 ②, docs/graphics-redesign.md 9장 결정 6): 큰 나무·건물·언덕에 가려진 유닛 몸을 팀 색 반투명 단색으로 비춘다.
// PJ1/UnitModel 과 같은 정점 계산(UnitVat.hlsl)·같은 개체 버퍼를 쓰고, UnitRenderer 가 본 유닛을 그린 뒤 한 번 더 그린다.
// - ZTest Greater: 앞에 무언가 있을 때만. 단 비교 깊이를 카메라 쪽으로 _Lift(m) 당겨, 땅에 살짝 묻힌 발·풀 같은 얕은 가림은 무시한다.
// - 스텐실: UnitModel 이 보이는 유닛 픽셀에 8 을 쓴다 → 그 위(자기 몸·앞 유닛)에는 안 그린다. 한 번 그린 픽셀엔 4 를 써서 겹쳐 진해지지 않게 한다.
// - 대기열 2460: 나무·건물·지형(불투명 2000) 뒤, 투명(3000) 앞.
Shader "PJ1/UnitSilhouette"
{
    Properties
    {
        _Alpha ("불투명도", Range(0, 1)) = 0.5
        _Tint ("팀 색 배율", Range(0, 2)) = 0.85
        _Lift ("무시할 가림 깊이 (m)", Float) = 0.6
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest+10" }
        Pass
        {
            Name "Silhouette"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest Greater
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil { Ref 4 ReadMask 12 WriteMask 4 Comp Greater Pass Replace }   // 통과 조건: 4 > (스텐실 & 12) = 유닛도 실루엣도 아직 없는 픽셀
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"
            #include "UnitVat.hlsl"

            float _Alpha, _Tint, _Lift;

            struct Varyings { float4 positionCS : SV_POSITION; float3 color : COLOR; float fog : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Inst inst; float3 world, wn;
                UnitPose(v, inst, world, wn);
                Varyings o;
                o.positionCS = TransformWorldToHClip(world - GetViewForwardDir() * _Lift);   // 카메라 쪽으로 당겨 얕은 가림 무시
                if (inst.anim.x < -0.5) o.positionCS = float4(2, 2, 2, 1);   // 시체는 비추지 않는다 (화면 밖으로)
                o.color = inst.color.rgb * _Tint;
                o.fog = SoftFogLod(inst.posYaw.xz, 0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(ApplyFog(i.color, i.fog), _Alpha);
            }
            ENDHLSL
        }
    }
}
