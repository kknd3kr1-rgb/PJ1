// 회화풍 지형 (조명 없이 직접 햇빛 음영). Godot 보관본 TerrainView.FogShader 를 URP HLSL 로 옮겼다.
// 정점 색 = 칸 색(선형, 알파 0 = 맵 가장자리 단면), 정점 법선 = 완만한 언덕의 부드러운 법선.
Shader "PJ1/Terrain"
{
    Properties
    {
        _CellTex ("칸 색 (알파 = 얼룩 세기)", 2D) = "white" {}
        _RoadTex ("길 표시 (R 길, G 포장길)", 2D) = "black" {}
        _GrassTex ("풀 무늬 (R5 뒤 안 씀)", 2D) = "gray" {}
        _MatArr ("재질 배열 (R5, TerrainMaterials)", 2DArray) = "" {}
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
            TEXTURE2D_ARRAY(_MatArr); SAMPLER(sampler_MatArr);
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

            // 높이 섞기: w = 섞을 비율(0~1), h = 위에 올라갈 재질의 높이(0~1). w 가 0·1 이면 그대로, 사이는 높이가 경계를 또렷하게 자른다
            float HBlend(float w, float h) { return smoothstep(0.44, 0.56, w + (h - 0.5) * 0.7); }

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
                float3 n = normalize(lerp(ns, fn, smoothstep(0.7, 0.45, fn.y) * 0.15 * facet));   // 0.35→0.15: 산 계단 2.5m 뒤 계단을 가로지르는 삼각형만 어두워져 톱니 조각이 됨 (R5 촬영)

                // R5 지형 스플랫: 수채 재질 배열(TerrainMaterials, RGB = 0.5×무늬, A = 높이)로 잡음 함수 색 계산을 대신한다.
                // 같은 층도 크기·방향을 바꿔 두 번 읽어 반복 주기를 가린다. 경계는 높이 섞기(HBlend)로 또렷하고 들쭉날쭉하게.
                float4 gA = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, q / 14.0, 0);                          // 풀 (기본)
                float4 gB = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(q.y, -q.x) / 10.5 + 0.37, 1);   // 풀 (덩어리, 90° 돌림)
                float4 big = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, q / 160.0 + 0.21, 1);                // 큰 무늬 (10~50m 얼룩)
                float4 big2 = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(-q.y, q.x) / 70.0 + 0.6, 2);  // 흙 자국 자리
                float4 dt = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, q / 12.0, 2);                          // 흙
                float4 rk = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, q / 9.0, 3);                           // 바위
                float m = lerp(gA.a, big.a, 0.5);           // 풀빛 얼룩 (예전 fbm(q*0.3) 자리, 0~1)
                float3 dirtT = dt.rgb * 2.0;                // 흙 무늬 (평균 1)
                float3 rockT = rk.rgb * 2.0;                // 바위 무늬 (평균 1)

                // 칸 색: 텍스처 높이로 흔든 좌표에서 읽어 경계를 불규칙하게 번지게 한다
                float2 warp = (float2(big2.a, gB.a) - 0.5) * _CellUV.xy * 1.3;
                float4 cell = SAMPLE_TEXTURE2D(_CellTex, sampler_CellTex, uv + warp);
                float detail = cell.a * i.color.a;
                float3 c = lerp(i.color.rgb, cell.rgb, i.color.a);
                // 큰 무늬: 마른 풀(높은 곳)·짙은 풀(낮은 곳) 얼룩. 높이 섞기라 가장자리가 풀 덩어리 모양으로 또렷하다
                float dry = HBlend(smoothstep(0.55, 0.85, big.a), gB.a), lush = HBlend(smoothstep(0.5, 0.82, 1.0 - big.a), gA.a);
                c = lerp(c, _DryCol.rgb, dry * detail * 0.22);   // 0.5→0.22: 짙은 얼룩이 그림자처럼 보임 (사용자 지적 2026-12-21)
                c = lerp(c, _LushCol.rgb, lush * (1.0 - dry) * detail * 0.25);
                // 풀밭 무늬: 두 풀 층을 높이 섞기로 겹친다 (덩어리 풀이 기본 풀 위로 솟음)
                float3 grass = lerp(gA.rgb, gB.rgb, HBlend(0.5, gB.a - gA.a + 0.5)) * 2.0;
                c *= lerp(float3(1, 1, 1), grass, detail);
                c *= lerp(float3(1, 1, 1), float3(0.93, 1.04, 0.97), detail);   // 덜 누렇게: 갈색 도는 올리브를 풀빛 쪽으로 (사용자 요청 2026-12-21)
                // 흙 자국: 넓은 자리(big2)를 흙 높이로 잘라 흙이 풀 사이로 들쭉날쭉 드러나게
                float dirtPatch = HBlend(smoothstep(0.7, 0.95, big2.a), 1.0 - gA.a) * detail;   // R5 첫 촬영: 0.6~0.9·0.7 은 흙 얼룩이 풀밭을 덮음 → 자리 줄이고 옅게
                c = lerp(c, _DirtCol.rgb * lerp(float3(1, 1, 1), dirtT, 0.7), dirtPatch * 0.45);
                // 비탈은 바위, 가파를수록 어두운 바위. 바위 높이로 경계를 자른다 (바위가 풀을 뚫고 나온 모양)
                // 비탈 판정은 부드러운 정점 법선만: 각진 면(fn)을 섞으면 계단을 가로지르는 삼각형 하나하나가 바위로 칠해져 검은 대시가 줄지어 보였다 (R5 촬영, 테스트 세션 2026-12-21)
                float slope = 1.0 - ns.y;
                float rock = HBlend(smoothstep(0.05, 0.3, slope), rk.a);
                float darkRock = smoothstep(0.3, 0.65, slope) * 0.6;
                c = lerp(c, lerp(_RockCol.rgb, _RockDark.rgb, darkRock) * lerp(float3(1, 1, 1), rockT, 0.8), rock);
                // 절벽·가파른 비탈: 가로 바위 결 (높이를 따라 흔들리는 띠). 가파른 면은 밝은 바위 층을 옆에서 투영
                float steep = smoothstep(0.25, 0.55, slope);
                float3 sideT = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr,
                    float2(abs(ns.x) > abs(ns.z) ? q.y : q.x, i.worldPos.y) / 7.0, 4).rgb * 2.0;
                float strata = 0.86 + 0.14 * sin(i.worldPos.y * 5.0 + rk.a * 4.0);
                c *= lerp(float3(1, 1, 1), strata * sideT, steep);
                c *= 0.88 + 0.2 * m;

                // 협곡: 깊은 그늘 + 어두운 바위빛
                float2 tm = SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv + warp * 0.6).rg;
                // 협곡 벽: 메시를 고르게 다듬은 대신 바위빛·가로 바위 결을 칸 비율로 칠하고, 깊을수록 어둡게
                float cw = smoothstep(0.08, 0.55, tm.g);
                float wallSlope = smoothstep(0.02, 0.2, 1.0 - ns.y);
                float3 cliffRock = lerp(_RockCol.rgb, _RockDark.rgb, 0.35 + 0.4 * wallSlope) * lerp(float3(1, 1, 1), rockT, 0.6);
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
                rc *= (0.9 + 0.12 * m) * lerp(float3(1, 1, 1), lerp(dirtT, paveT.xxx, road.g), 0.7) * 3.9;   // R5f: 실효(땅 배율 곱) 2.70→2.93 으로 길만 더 밝게 (R5e 는 실효 그대로라 길 +0.045). R5e: 땅 ×0.87 만큼 올림. R5c: 땅 ×0.93 만큼 올림. R5b: 2.3 은 흙길 0.56 = 풀밭 0.56 → 풀밭 ×1.1 을 뺀 만큼과 +0.08 차이를 위해 2.7   // 1.9: 흑백에서 길이 풀밭보다 0.08 이상 밝게 (테스트 측정: ×1.45 일 때 길 0.50~0.52 vs 풀밭 0.52~0.54)
                c = lerp(c, _DirtCol.rgb * lerp(float3(1, 1, 1), dirtT, 0.5), (smoothstep(0.2, 0.36, edge) - onRoad) * 0.4 * (1.0 - rock));   // 길 가장자리 흙 번짐
                c = lerp(c, rc, onRoad);
                c *= 1.0 - 0.12 * (smoothstep(0.24, 0.36, edge) - onRoad);   // 길 가장자리 얕은 그늘

                // 계곡: 한가운데 물줄기, 그 둘레 물가 모래 (길 위에는 그리지 않는다)
                float wv = tm.r + (vnoise(q * 0.7) - 0.5) * 0.14;
                float sand = smoothstep(0.6, 0.72, wv) * (1.0 - onRoad);
                float water = smoothstep(0.83, 0.88, wv) * (1.0 - onRoad);
                c = lerp(c, _SandCol.rgb * lerp(float3(1, 1, 1), dirtT, 0.35) * (0.92 + 0.1 * m), sand * (1.0 - water));
                float depth = smoothstep(0.88, 1.0, wv);
                float ripple = vnoise(q * 1.3 + _Time.y * float2(0.35, 0.22)) * 0.6 + vnoise(q * 3.1 - _Time.y * float2(0.2, 0.4)) * 0.4;
                float3 wc = lerp(_WaterShallow.rgb, _WaterDeep.rgb, depth) * 5.2;   // 4.3→5.2: 8-bright 측정 강 0.30, 목표 0.36~0.42   // 빛·후처리 뒤 남색으로 가라앉지 않게 (색표 명도 0.36~0.42: 후처리 줄인 뒤 ×2.4 는 0.22, ×3.4·노출 0.35 는 0.30)
                wc += smoothstep(0.62, 0.85, ripple) * 0.12;                 // 반짝이는 잔물결
                wc = lerp(wc, wc * 0.8, smoothstep(0.83, 0.86, wv) - smoothstep(0.86, 0.9, wv));   // 물가 젖은 띠
                c = lerp(c, wc, water);

                // 채도 상한 0.45 (색표 확인 규칙, sRGB HSV 기준 — 감마 2 로 어림잡아 잰다): 풀 무늬 텍스처가 색을 진하게 해도 넘지 않게
                float3 g = sqrt(max(c, 0.0));
                float gmax = max(g.r, max(g.g, g.b)), gsat = (gmax - min(g.r, min(g.g, g.b))) / max(gmax, 1e-4);
                g = gmax - (gmax - g) * min(1.0, 0.45 / max(gsat, 1e-4));
                c = lerp(g * g, c, water);   // 물은 색표대로 두고 땅만
                c *= (0.97 + 0.03 * clamp(i.worldPos.y, -2.0, 6.0))  * lerp(0.75, 1.0, water);   // R5e ×0.87 은 ①⑥ 0.53 (배율의 약 1/3 만 명도에 반영) → ×0.75. R5d ×0.93 은 0.518 (후처리로 덜 내려감) → ×0.87. R5b ×1.1 은 풀밭 0.56, R5c ×1.0 은 0.53 → ×0.93 으로 목표 0.45~0.50   // 높이별 색: 높을수록 조금 밝고 낮은 계곡·협곡은 조금 어둡게 (높낮이가 읽히게)
                if (i.color.a < 0.5) c = i.color.rgb;   // 맵 가장자리 단면

                c *= SunShade(n, SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv).b);   // B = 구운 산·숲 그림자·땅 어둠 (TerrainRenderer.SunVisibility)
                return half4(ApplyFog(c, SoftFog(q)), 1);
            }
            ENDHLSL
        }
    }
}
