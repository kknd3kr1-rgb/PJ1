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
        _TypeTex ("칸 종류 (R 계곡, G 협곡 둘레 비율)", 2D) = "black" {}
        _SandCol ("물가 모래", Color) = (0.80, 0.72, 0.52, 1)
        _WaterDeep ("물 (깊은 곳)", Color) = (0.13, 0.33, 0.40, 1)
        _WaterShallow ("물 (얕은 곳)", Color) = (0.30, 0.52, 0.52, 1)
        _DryCol ("마른 풀 얼룩", Color) = (0.26, 0.25, 0.10, 1)
        _LushCol ("짙은 풀 얼룩", Color) = (0.09, 0.16, 0.05, 1)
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
            TEXTURE2D(_TypeTex); SAMPLER(sampler_TypeTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _CellUV;
                float4 _DirtCol, _RockCol, _RockDark, _DirtRoadCol, _PavedCol, _SandCol, _WaterDeep, _WaterShallow, _DryCol, _LushCol;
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
                // 빛은 부드러운 정점 법선 위주 (가파른 곳만 각진 면을 조금 섞는다: 삼각형 무늬가 두드러지지 않게)
                float3 ns = normalize(i.worldNrm);
                float2 q = i.worldPos.xz;
                float2 uv = (q + _MapHalf.xy) / (_MapHalf.xy * 2.0);
                // 협곡 둘레는 각진 면을 섞지 않는다 (좁은 홈의 삼각형이 지그재그로 드러나지 않게)
                float canyonAround = SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv).g;
                float facet = 1.0 - smoothstep(0.0, 0.06, canyonAround);
                float3 n = normalize(lerp(ns, fn, smoothstep(0.7, 0.45, fn.y) * 0.35 * facet));

                float m = fbm(q * 0.3);                     // 풀빛 얼룩
                float d = fbm(q * 0.09 + float2(7.0, 3.0)); // 흙 자국
                float3 grass = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, q / 20.0).rgb * 2.0;
                float dirtT = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, q / 12.0).r * 2.0;

                // 칸 색: 잡음으로 흔든 좌표에서 읽어 경계를 불규칙하게 번지게 한다
                float2 warp = (float2(fbm(q * 0.22), fbm(q * 0.22 + 17.0)) - 0.5) * _CellUV.xy * 1.3;
                float4 cell = SAMPLE_TEXTURE2D(_CellTex, sampler_CellTex, uv + warp);
                float detail = cell.a * i.color.a;
                float3 c = lerp(i.color.rgb, cell.rgb, i.color.a);
                // 큰 무늬 노이즈 2겹 (그래픽 3단계): 수십 m 크기의 마른 풀·짙은 풀 얼룩으로 같은 무늬 반복을 가린다
                float dry = smoothstep(0.52, 0.74, fbm(q * 0.035 + 3.0)), lush = smoothstep(0.55, 0.76, fbm(q * 0.05 + 31.0));
                c = lerp(c, _DryCol.rgb, dry * detail * 0.55);
                c = lerp(c, _LushCol.rgb, lush * (1.0 - dry) * detail * 0.5);
                c = lerp(c, lerp(c, _DryCol.rgb, 0.5), smoothstep(0.55, 0.75, m) * detail * 0.3);   // 작은 마른 풀 기운
                c *= lerp(float3(1, 1, 1), grass, detail);                                         // 풀밭 붓질 무늬
                c = lerp(c, _DirtCol.rgb * lerp(1.0, dirtT, 0.6), smoothstep(0.66, 0.82, d) * detail * 0.5);
                // 비탈은 바위, 가파를수록 어두운 바위 (흙 갈라짐 무늬를 빌려 쓴다). 경계는 부드럽게 섞는다
                float slope = max(1.0 - ns.y, (1.0 - fn.y) * 0.8 * facet);
                float rock = smoothstep(0.1, 0.32, slope + (vnoise(q * 0.6) - 0.5) * 0.08);
                float darkRock = smoothstep(0.3, 0.65, slope) * 0.6;
                c = lerp(c, lerp(_RockCol.rgb, _RockDark.rgb, darkRock) * lerp(1.0, dirtT, 0.5), rock);
                // 절벽·가파른 비탈: 가로 바위 결 (높이를 따라 흔들리는 띠)
                float steep = smoothstep(0.25, 0.55, slope);
                float strata = 0.86 + 0.14 * sin(i.worldPos.y * 5.0 + vnoise(q * 0.45) * 4.0);
                c *= lerp(1.0, strata, steep);
                c *= 0.86 + 0.24 * m;

                // 협곡: 깊은 그늘 + 어두운 바위빛
                float2 tm = SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv + warp * 0.6).rg;
                // 협곡 벽: 메시를 고르게 다듬은 대신 바위빛·가로 바위 결을 칸 비율로 칠하고, 깊을수록 어둡게
                float cw = smoothstep(0.08, 0.55, tm.g);
                float wallSlope = smoothstep(0.02, 0.2, 1.0 - ns.y);
                float3 cliffRock = lerp(_RockCol.rgb, _RockDark.rgb, 0.35 + 0.4 * wallSlope) * lerp(1.0, dirtT, 0.45);
                cliffRock *= 0.84 + 0.16 * sin(i.worldPos.y * 7.0 + vnoise(q * 0.5) * 3.0);
                c = lerp(c, cliffRock, cw * (0.45 + 0.55 * wallSlope));
                float deep = smoothstep(-0.1, -0.9, i.worldPos.y) * cw;
                c = lerp(c, c * float3(0.55, 0.56, 0.64), deep * 0.8 + cw * 0.15);

                // 길: 4배 해상도로 흐린 길 표시를 잡음 섞인 문턱으로 잘라 가장자리를 둥글게
                float2 road = SAMPLE_TEXTURE2D(_RoadTex, sampler_RoadTex, uv + warp * 0.35).rg;
                float edge = road.r + (vnoise(q * 1.7) - 0.5) * 0.16;
                float onRoad = smoothstep(0.36, 0.46, edge);
                float paveT = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, q / 4.0).g * 2.0;
                float3 rc = lerp(_DirtRoadCol.rgb, _PavedCol.rgb, road.g);
                rc *= (0.9 + 0.12 * m) * lerp(1.0, lerp(dirtT, paveT, road.g), 0.7) * 2.3;   // 1.9: 흑백에서 길이 풀밭보다 0.08 이상 밝게 (테스트 측정: ×1.45 일 때 길 0.50~0.52 vs 풀밭 0.52~0.54)
                c = lerp(c, _DirtCol.rgb * lerp(1.0, dirtT, 0.5), (smoothstep(0.2, 0.36, edge) - onRoad) * 0.4 * (1.0 - rock));   // 길 가장자리 흙 번짐
                c = lerp(c, rc, onRoad);
                c *= 1.0 - 0.12 * (smoothstep(0.24, 0.36, edge) - onRoad);   // 길 가장자리 얕은 그늘

                // 계곡: 한가운데 물줄기, 그 둘레 물가 모래 (길 위에는 그리지 않는다)
                float wv = tm.r + (vnoise(q * 0.7) - 0.5) * 0.14;
                float sand = smoothstep(0.6, 0.72, wv) * (1.0 - onRoad);
                float water = smoothstep(0.83, 0.88, wv) * (1.0 - onRoad);
                c = lerp(c, _SandCol.rgb * lerp(1.0, dirtT, 0.35) * (0.92 + 0.1 * m), sand * (1.0 - water));
                float depth = smoothstep(0.88, 1.0, wv);
                float ripple = vnoise(q * 1.3 + _Time.y * float2(0.35, 0.22)) * 0.6 + vnoise(q * 3.1 - _Time.y * float2(0.2, 0.4)) * 0.4;
                float3 wc = lerp(_WaterShallow.rgb, _WaterDeep.rgb, depth) * 4.3;   // 빛·후처리 뒤 남색으로 가라앉지 않게 (색표 명도 0.36~0.42: 후처리 줄인 뒤 ×2.4 는 0.22, ×3.4·노출 0.35 는 0.30)
                wc += smoothstep(0.62, 0.85, ripple) * 0.12;                 // 반짝이는 잔물결
                wc = lerp(wc, wc * 0.8, smoothstep(0.83, 0.86, wv) - smoothstep(0.86, 0.9, wv));   // 물가 젖은 띠
                c = lerp(c, wc, water);

                // 채도 상한 0.45 (색표 확인 규칙, sRGB HSV 기준 — 감마 2 로 어림잡아 잰다): 풀 무늬 텍스처가 색을 진하게 해도 넘지 않게
                float3 g = sqrt(max(c, 0.0));
                float gmax = max(g.r, max(g.g, g.b)), gsat = (gmax - min(g.r, min(g.g, g.b))) / max(gmax, 1e-4);
                g = gmax - (gmax - g) * min(1.0, 0.45 / max(gsat, 1e-4));
                c = lerp(g * g, c, water);   // 물은 색표대로 두고 땅만
                c *= 0.97 + 0.03 * clamp(i.worldPos.y, -2.0, 6.0);   // 높이별 색: 높을수록 조금 밝고 낮은 계곡·협곡은 조금 어둡게 (높낮이가 읽히게)
                if (i.color.a < 0.5) c = i.color.rgb;   // 맵 가장자리 단면

                c *= SunShade(n, SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv).b);   // B = 구운 산·숲 그림자·땅 어둠 (TerrainRenderer.SunVisibility)
                return half4(ApplyFog(c, SoftFog(q)), 1);
            }
            ENDHLSL
        }
    }
}
