// 회화풍 지형 (조명 없이 직접 햇빛 음영). Godot 보관본 TerrainView.FogShader 를 URP HLSL 로 옮겼다.
// 정점 색 = 칸 색(선형, 알파 0 = 맵 가장자리 단면), 정점 법선 = 완만한 언덕의 부드러운 법선.
Shader "PJ1/Terrain"
{
    Properties
    {
        _CellTex ("칸 색 (알파 = 얼룩 세기)", 2D) = "white" {}
        _RoadTex ("길 표시 (R 길, G 포장길)", 2D) = "black" {}
        _GrassTex ("풀 무늬", 2D) = "gray" {}
        _DetailTex ("흙·포장돌 무늬", 2D) = "gray" {}
        _CellUV ("칸 하나의 UV 크기", Vector) = (0.0039, 0.0039, 0, 0)
        _DirtCol ("흙", Color) = (0.659, 0.561, 0.373, 1)
        _RockCol ("바위", Color) = (0.561, 0.518, 0.459, 1)
        _RockDark ("어두운 바위", Color) = (0.431, 0.392, 0.345, 1)
        _DirtRoadCol ("흙길", Color) = (0.702, 0.604, 0.408, 1)
        _PavedCol ("포장길", Color) = (0.710, 0.690, 0.651, 1)
    }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            TEXTURE2D(_CellTex); SAMPLER(sampler_CellTex);
            TEXTURE2D(_RoadTex); SAMPLER(sampler_RoadTex);
            TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
            TEXTURE2D(_DetailTex); SAMPLER(sampler_DetailTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _CellUV;
                float4 _DirtCol, _RockCol, _RockDark, _DirtRoadCol, _PavedCol;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 worldPos : TEXCOORD0; float3 worldNrm : TEXCOORD1; float4 color : COLOR; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.worldPos = TransformObjectToWorld(v.positionOS.xyz);
                o.worldNrm = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.worldPos);
                o.color = v.color;
                return o;
            }

            float fbm(float2 p) { return vnoise(p) * 0.6 + vnoise(p * 2.1 + 5.0) * 0.3 + vnoise(p * 4.3 + 11.0) * 0.1; }

            half4 frag(Varyings i) : SV_Target
            {
                float3 fn = normalize(cross(ddy(i.worldPos), ddx(i.worldPos)));
                if (fn.y < 0.0) fn = -fn;
                // 완만한 언덕은 정점 법선으로 부드럽게, 절벽처럼 가파른 곳만 각진 면 그대로
                float3 n = normalize(lerp(normalize(i.worldNrm), fn, smoothstep(0.7, 0.45, fn.y)));
                float2 q = i.worldPos.xz;
                float2 uv = (q + _MapHalf.xy) / (_MapHalf.xy * 2.0);

                float m = fbm(q * 0.3);                     // 풀빛 얼룩
                float d = fbm(q * 0.09 + float2(7.0, 3.0)); // 흙 자국
                float3 grass = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, q / 20.0).rgb * 2.0;
                float dirtT = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, q / 12.0).r * 2.0;

                // 칸 색: 잡음으로 흔든 좌표에서 읽어 경계를 불규칙하게 번지게 한다
                float2 warp = (float2(fbm(q * 0.22), fbm(q * 0.22 + 17.0)) - 0.5) * _CellUV.xy * 1.3;
                float4 cell = SAMPLE_TEXTURE2D(_CellTex, sampler_CellTex, uv + warp);
                float detail = cell.a * i.color.a;
                float3 c = lerp(i.color.rgb, cell.rgb, i.color.a);
                c = lerp(c, c * float3(1.15, 1.08, 0.72), smoothstep(0.45, 0.75, m) * detail);   // 마른 풀 기운
                c *= lerp(float3(1, 1, 1), grass, detail);                                         // 풀밭 붓질 무늬
                c = lerp(c, _DirtCol.rgb * lerp(1.0, dirtT, 0.6), smoothstep(0.66, 0.82, d) * detail * 0.5);
                // 비탈은 바위, 아주 가파르면 어두운 바위 (흙 갈라짐 무늬를 빌려 쓴다)
                float rock = saturate((0.78 - n.y) * 3.0) * 0.9;
                c = lerp(c, lerp(_RockCol.rgb, _RockDark.rgb, step(n.y, 0.5)) * lerp(1.0, dirtT, 0.5), rock);
                c *= 0.86 + 0.24 * m;

                // 길: 4배 해상도로 흐린 길 표시를 잡음 섞인 문턱으로 잘라 가장자리를 둥글게
                float2 road = SAMPLE_TEXTURE2D(_RoadTex, sampler_RoadTex, uv + warp * 0.35).rg;
                float edge = road.r + (vnoise(q * 1.7) - 0.5) * 0.16;
                float onRoad = smoothstep(0.36, 0.46, edge);
                float paveT = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, q / 4.0).g * 2.0;
                float3 rc = lerp(_DirtRoadCol.rgb, _PavedCol.rgb, road.g);
                rc *= (0.9 + 0.12 * m) * lerp(1.0, lerp(dirtT, paveT, road.g), 0.7);
                c = lerp(c, rc, onRoad);
                c *= 1.0 - 0.12 * (smoothstep(0.24, 0.36, edge) - onRoad);   // 길 가장자리 얕은 그늘

                if (i.color.a < 0.5) c = i.color.rgb;   // 맵 가장자리 단면

                c *= SunShade(n);
                return half4(ApplyFog(c, SoftFog(q)), 1);
            }
            ENDHLSL
        }
    }
}
