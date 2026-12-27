// 화살·석궁 볼트 인스턴싱 셰이더 (개체 형식은 PJ1/Instanced 와 같다).
// 메시는 +Z 로 누운 막대, 개체 anim.x = 위아래 기울기(라디안, + 면 앞이 위로) 로 날아가는 방향을 따라 기울인다.
Shader "PJ1/Projectile"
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

            struct Inst { float4 posYaw; float4 color; float4 anim; };
            StructuredBuffer<Inst> _Instances;
            int _InstanceOffset;

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; uint id : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 color : COLOR; float fog : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id + _InstanceOffset];
                float3 p = v.positionOS.xyz * inst.color.a * float3(inst.color.r, inst.color.r, 1);   // color.r = 굵기 배율 (멀리서 한 픽셀보다 가늘어지지 않게)
                float sp = sin(inst.anim.x), cp = cos(inst.anim.x);
                p = float3(p.x, p.y * cp + p.z * sp, -p.y * sp + p.z * cp);   // 기울기 (X 축)
                float s = sin(inst.posYaw.w), c = cos(inst.posYaw.w);
                float3 world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;
                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.color = v.color.rgb;
                o.fog = SoftFogLod(inst.posYaw.xz, 0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return half4(ApplyFog(i.color, i.fog), 1); }
            ENDHLSL
        }
    }
}
