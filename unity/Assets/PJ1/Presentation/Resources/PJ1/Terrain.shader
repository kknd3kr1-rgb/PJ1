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
        _TypeTex ("칸 종류 (R 계곡, G 협곡, B 절벽, A 여울 둘레 비율)", 2D) = "black" {}
        _ShadowTex ("구운 햇빛 그림자 R·AO G (R6, TerrainShadows)", 2D) = "white" {}
        _WaterTex ("물 거리장 m (R7, 계곡 안 +, 밖 -)", 2D) = "black" {}
        _WaterRange ("물 거리장 범위 m", Float) = 16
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
            // 땅을 유닛보다 나중에 그리므로, 언덕이 유닛을 덮은 픽셀에서는 "보이는 유닛" 표시(8)를 지운다. 안 지우면 가려진 유닛 실루엣이 사라진다
            Stencil { Ref 0 WriteMask 8 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ PJ1_TERRAIN_SIMPLE   // 그래픽 품질 낮음 (GraphicsLevel.SimpleTerrain)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

            TEXTURE2D(_CellTex); SAMPLER(sampler_CellTex);
            TEXTURE2D(_RoadTex); SAMPLER(sampler_RoadTex);
            TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
            TEXTURE2D_ARRAY(_MatArr); SAMPLER(sampler_MatArr);
            TEXTURE2D(_DetailTex); SAMPLER(sampler_DetailTex);
            TEXTURE2D(_TypeTex); SAMPLER(sampler_TypeTex);
            TEXTURE2D(_ShadowTex); SAMPLER(sampler_ShadowTex);
            TEXTURE2D(_WaterTex); SAMPLER(sampler_WaterTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _CellUV;
                float _WaterRange;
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

            float2 CobbleHash(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            // 여울 자갈 (보로노이): x = 가장 가까운 돌 가운데까지 거리, y = 돌마다 다른 값(0~1). p 는 자갈 한 칸 = 1
            float2 Cobble(float2 p)
            {
                float2 ip = floor(p), fp = frac(p);
                float d1 = 8.0, d2 = 8.0, id = 0.0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 o = float2(x, y), h = CobbleHash(ip + o);
                        float2 r = o + 0.15 + 0.7 * h - fp;
                        float d = dot(r, r);
                        if (d < d1) { d2 = d1; d1 = d; id = h.x; } else if (d < d2) d2 = d;
                    }
                return float2(sqrt(d1), id);   // BridgePreview4: 칸 경계 거리(d2−d1)는 돌이 맞붙은 포장 돌처럼 보였다 → 가장 가까운 돌 가운데까지 거리로 작은 둥근 돌을 그린다
            }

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
                // T1: 흙 자국 둘레는 마른 풀이 테를 두른다 (풀 → 마른 풀 → 흙 차례로 이어져 얼룩이 땅에 붙어 보이게)
                float dry = HBlend(max(smoothstep(0.55, 0.85, big.a), smoothstep(0.56, 0.74, big2.a) * 0.8), gB.a), lush = HBlend(smoothstep(0.5, 0.82, 1.0 - big.a), gA.a);
                c = lerp(c, _DryCol.rgb, dry * detail * 0.32);   // T1: 0.22→0.32 (흙 자국 둘레 마른 풀 테가 보이게). 0.5 는 짙은 얼룩이 그림자처럼 보였다 (사용자 지적 2026-12-21)
                c = lerp(c, _LushCol.rgb, lush * (1.0 - dry) * detail * 0.25);
                // 풀밭 무늬: 두 풀 층을 높이 섞기로 겹친다 (덩어리 풀이 기본 풀 위로 솟음)
                float3 grass = lerp(gA.rgb, gB.rgb, HBlend(0.5, gB.a - gA.a + 0.5)) * 2.0;
                c *= lerp(float3(1, 1, 1), grass, detail);
                c *= lerp(float3(1, 1, 1), float3(0.93, 1.04, 0.97), detail);   // 덜 누렇게: 갈색 도는 올리브를 풀빛 쪽으로 (사용자 요청 2026-12-21)
                // 흙 자국: 넓은 자리(big2)를 흙 높이로 잘라 흙이 풀 사이로 들쭉날쭉 드러나게
                float dirtPatch = HBlend(smoothstep(0.72, 0.92, big2.a), 1.0 - gA.a) * detail;   // R5 첫 촬영: 0.6~0.9·0.7 은 흙 얼룩이 풀밭을 덮음 → 자리 줄이고 옅게
                c = lerp(c, _DirtCol.rgb * lerp(float3(1, 1, 1), dirtT, 0.7), dirtPatch * 0.6);
                // 비탈은 바위, 가파를수록 어두운 바위. 바위 높이로 경계를 자른다 (바위가 풀을 뚫고 나온 모양)
                // 비탈 판정은 부드러운 정점 법선만: 각진 면(fn)을 섞으면 계단을 가로지르는 삼각형 하나하나가 바위로 칠해져 검은 대시가 줄지어 보였다 (R5 촬영, 테스트 세션 2026-12-21)
                float slope = 1.0 - ns.y;
                float steep = smoothstep(0.25, 0.55, slope);
                // R7 트라이플래너: 가파른 면은 바위 층(3·4)을 x·z 두 방향 옆에서 투영해 섞는다.
                // 위에서 내려 찍은 무늬(rk)는 절벽 면에서 세로로 길게 늘어져 보였다 (⑦). 예전엔 한 방향만 골라 모서리에 이음매가 생겼다
                float2 tw = pow(abs(ns.xz) + 1e-3, 4.0); tw /= tw.x + tw.y;
                #if defined(PJ1_TERRAIN_SIMPLE)
                float2 wall = float2(tw.x > 0.5 ? q.y : q.x, i.worldPos.y);   // 낮음: 더 마주 보는 한 방향만
                float4 side = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, wall / 7.0, 4), sideB = side;
                #else
                float4 sX = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(q.y, i.worldPos.y) / 7.0, 4);
                float4 sZ = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(q.x, i.worldPos.y) / 7.0, 4);
                float4 bX = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(q.y, i.worldPos.y * 1.6) / 11.0 + 0.3, 3);
                float4 bZ = SAMPLE_TEXTURE2D_ARRAY(_MatArr, sampler_MatArr, float2(q.x, i.worldPos.y * 1.6) / 11.0 + 0.3, 3);
                float4 side = sX * tw.x + sZ * tw.y, sideB = bX * tw.x + bZ * tw.y;
                #endif
                float3 sideT = lerp(side.rgb, sideB.rgb, 0.4) * 2.0;     // 평균 1
                float sideH = lerp(side.a, sideB.a, 0.4);                // 바위 덩어리 높이 (낮은 곳 = 틈)
                float3 rockTex = lerp(rockT, sideT, steep);              // 완만한 비탈은 위에서, 가파른 면은 옆에서
                float rockH = lerp(rk.a, sideH, steep);
                float rock = max(HBlend(smoothstep(0.12, 0.42, slope), rockH), steep);   // R9b 사용자 지적: 산비탈 풀밭에 검붉은 바위 조각이 점점이 → 완만한 비탈(0.05~)은 풀로 두고 더 가파른 곳부터.   // R7a: 가파른 면에서 바위 높이가 낮은 곳이 풀색 구멍으로 보였다 → 가파르면 바위만
                // T2: 산비탈 바위. T1 은 납작한 검은 띠로 보였다 → 자리를 줄이고, 2~3m 조각으로 갈라 풀이 사이로 들어오고, 둘레는 흙이 받치고, 높이마다 턱을 둔다
                float crag = 0.0, cragSoil = 0.0;
                #if !defined(PJ1_TERRAIN_SIMPLE)
                [branch] if (i.worldPos.y > 1.2)
                {
                float spot = smoothstep(0.46, 0.7, vnoise(q / 21.0 + 5.3) * 0.7 + vnoise(q / 8.0 + 2.7) * 0.3) * smoothstep(1.2, 2.8, i.worldPos.y) * smoothstep(0.05, 0.17, slope);
                float broken = vnoise(q / 2.3 + 11.0) * 0.6 + vnoise(q / 1.0 + 3.0) * 0.4;
                crag = HBlend(spot * (0.45 + 0.75 * broken), rockH) * (1.0 - rock);
                cragSoil = smoothstep(0.12, 0.5, spot) * (1.0 - rock);
                rock = max(rock, crag);
                }
                #endif
                // R9a ⑦: 절벽 꼭대기(높은 곳)는 둘레 풀 칸 색이 번져 풀빛 구멍으로 보였다 → 절벽 둘레이면서 2m 넘게 솟은 곳은 바위
                // R10d·R10e 의 풀 구멍은 촬영 도구가 _PJ1MapHalf 를 500 으로 덮어써 uv 가 밀린 탓이었다 (UnitPortrait.ClearFog, 2026-12-24)
                float cliffAround = SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv).b;
                rock = max(rock, HBlend(smoothstep(0.1, 0.6, cliffAround), rockH) * smoothstep(1.0, 2.0, i.worldPos.y));   // 경계는 바위 높이로 들쭉날쭉하게
                // R9b 사용자 지적: 절벽이 풀밭·숲 사이에 떠 있는 덩어리로 보임 → 발치 한두 칸은 부스러진 돌·흙이 풀 사이로 번지게 이어 준다
                float scree = HBlend(smoothstep(0.0, 0.3, cliffAround) * 0.75, dt.a) * (1.0 - rock);
                c = lerp(c, lerp(_DirtCol.rgb * dirtT, _RockCol.rgb * rockT, 0.5) * 1.6, scree * 0.6);
                c = lerp(c, _DirtCol.rgb * dirtT * 1.5, cragSoil * HBlend(0.5, dt.a) * (1.0 - crag) * 0.45);   // T2: 바위 둘레의 드러난 흙
                float rockLift = lerp(4.8, 2.7, saturate(dot(n, PJ1_SUN_DIR)));   // R9b: ×2.4~1.3 은 면 0.21~0.24 → 목표 0.28~0.38. 완만한 바위(산비탈 검갈색 얼룩 0.2)도 같이 밝힌다
                float darkRock = smoothstep(0.3, 0.65, slope) * 0.2;   // R9a: 0.35 도 절벽 면이 거의 검은 갈색(명도 0.17) → 0.2. R7a: 0.6 은 진한 갈색 한 덩어리
                c = lerp(c, lerp(_RockCol.rgb, _RockDark.rgb, darkRock) * lerp(float3(1, 1, 1), rockTex, 0.8) * rockLift, rock);   // T2: 밝히기를 섞기 전에 곱한다 (섞은 뒤 곱하면 풀과 바위 사이가 하얀 테로 보였다)
                // R9a ⑦: 바위 무늬 텍스처가 갈색이라 절벽이 흙빛으로 보였다 → 가파른 면은 회색 쪽으로 반쯤 (조금 푸른 회색)
                float rockLum = dot(c, float3(0.299, 0.587, 0.114));
                c = lerp(c, rockLum * float3(0.97, 0.99, 1.04), 0.65 * rock);
                // 절벽 면: 가로 바위 층(높이를 따라 흔들리는 띠) + 덩어리 사이 틈은 어둡게, 솟은 면은 밝게 → 멀리서도 바위 덩어리로 읽힌다
                float strata = 0.72 + 0.4 * smoothstep(-0.25, 0.35, sin(i.worldPos.y * 2.4 + sideH * 0.9 + vnoise(q * 0.2) * 1.2));   // R9b: 흔들림(×3·×2)이 커서 층이 아니라 연기처럼 번졌다 → 줄이고 또렷하게.   // R9a: 0.82~1.04 는 층이 여전히 안 보임 → 0.72~1.12. R7a: 층이 안 보여 띠를 또렷하게
                float crevice = lerp(0.8, 1.15, smoothstep(0.22, 0.62, sideH));
                // R9a ⑦: 가파른 면은 햇빛 반대쪽 그늘·AO 를 같이 받아 다른 땅(풀은 무늬 ×2, 길 ×3.9)보다 훨씬 어두웠다 → 가파른 바위를 밝힌다.
                // 해를 등진 면 ×2.4, 해를 받는 면 ×1.3 (산비탈 양지가 하얗게 뜨지 않게)
                float ledge = frac(i.worldPos.y * 0.8 + vnoise(q * 0.35) * 1.3 + rockH * 0.25);   // T2: 산비탈 바위의 턱 (윗면은 밝고 아래로 갈수록 그늘)
                c *= lerp(1.0, strata * crevice, steep) * lerp(1.0, 0.82 + 0.42 * smoothstep(0.0, 0.7, ledge), crag * (1.0 - steep));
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

                // R7 물가: 물 거리장 d (m, 계곡 가장자리 0, 안쪽 +) 로 모래 띠 → 젖은 띠 → 거품 선 → 얕은 물 → 깊은 물 (길 위에는 그리지 않는다).
                // 예전엔 3×3 계곡 비율(tm.r)을 문턱으로 잘라 띠 폭이 칸마다 들쭉날쭉하고 깊이 색이 거의 없었다
                float d = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uv).r;
                float shoreN = (vnoise(q * 0.45) - 0.5) * 1.6 + (gA.a - 0.5) * 0.6;          // 물가 선을 흔든다 (±1m 안팎)
                float shore = 2.0 + shoreN;                                                   // 계곡 가장자리 2m 안쪽부터 물
                float notRoad = 1.0 - onRoad;
                // 모래 띠: 물가에서 바깥으로 약 5m (계곡 밖 둑 1.5~3m 까지). 바깥 가장자리는 모래 높이(흙 층)로 풀과 들쭉날쭉 섞는다
                float sandOuter = -2.4 + (vnoise(q * 0.055 + 3.1) - 0.5) * 4.4 + (big2.a - 0.5) * 2.0;   // T1: 폭이 고른 띠 → 20m 안팎으로 넓은 모래톱·좁은 둑이 번갈아
                float sand = HBlend(smoothstep(sandOuter - 0.8, sandOuter + 0.8, d), dt.a) * notRoad;
                float3 sandC = _SandCol.rgb * lerp(float3(1, 1, 1), dirtT, 0.25) * (0.92 + 0.1 * m) * 2.7;   // R9a ⑥: ×1.3 은 흙길(×3.9, 화면 181,148,91)보다 어두운 갈색(146,117,66)으로 남아 모래로 안 읽힘 → ×2.7 (흙길보다 조금 밝고 옅게 목표). R7a: 무늬 덜
                sandC = lerp(sandC, dot(sandC, float3(0.299, 0.587, 0.114)).xxx, 0.25);   // R9b: 흙길과 색이 비슷해 경계가 흐림 → 모래만 조금 바래게
                // T1: 물 가까운 모래에 자갈 무리 (약 0.25~0.45m). 기본 줌에서 3~6픽셀이라 점으로 읽힌다
                #if !defined(PJ1_TERRAIN_SIMPLE)
                float gravel = smoothstep(0.5, 0.68, vnoise(q * 0.16 + 8.7)) * smoothstep(shore - 4.0, shore - 1.6, d);
                [branch] if (gravel * sand > 0.01)
                {
                    float2 pb = Cobble(q / 0.62);
                    float pr = lerp(0.2, 0.36, frac(pb.y * 13.7));
                    float peb = (1.0 - smoothstep(pr - 0.07, pr, pb.x)) * step(pb.y, gravel * 0.75);
                    sandC = lerp(sandC, sandC * lerp(0.58, 0.86, frac(pb.y * 7.13)) * float3(0.95, 0.99, 1.06), peb);
                }
                #endif
                float3 wetC = sandC * lerp(1.0, 0.74, smoothstep(shore - 1.1, shore - 0.5, d));   // 젖은 띠: 물 바로 앞 1.1m 안, 0.5m 안은 가장 짙게 (R7a: 1.2m·×0.72 는 띠 전체가 젖은 흙으로 보였다)
                c = lerp(c, wetC, sand);
                float water = smoothstep(shore - 0.15, shore + 0.15, d) * notRoad;
                // 여울 (설계 13-12): 칸 종류 A = 둘레 3×3 여울 비율. 여울 자리는 깊은 색 없이 얕고, 바닥 자갈·돌이 비친다
                float ford = smoothstep(0.1, 0.55, SAMPLE_TEXTURE2D(_TypeTex, sampler_TypeTex, uv + warp * 0.6).a);
                float depth = smoothstep(shore + 0.5, shore + 7.0, d) * (1.0 - ford);          // 얕은 곳(밝은 청록) → 깊은 곳(진한 청록), 약 6m 에 걸쳐
                float ripple = vnoise(q * 1.3 + _Time.y * float2(0.35, 0.22)) * 0.6 + vnoise(q * 3.1 - _Time.y * float2(0.2, 0.4)) * 0.4;
                float3 shallowC = lerp(_WaterShallow.rgb * 1.18, sandC * 0.26, 0.25 * (1.0 - smoothstep(shore, shore + 1.5, d)));   // 물가는 바닥 모래가 비쳐 보임 (R9a: 모래 ×1.3→×2.7 이라 0.55→0.26 으로 예전 밝기 유지)
                float3 wc = lerp(shallowC, _WaterDeep.rgb * 0.88, depth) * 4.95;   // R7a: 강 0.43 → 목표 0.36~0.42 안으로 (5.2→4.95)   // 4.3→5.2: 8-bright 측정 강 0.30, 목표 0.36~0.42   // 빛·후처리 뒤 남색으로 가라앉지 않게 (색표 명도 0.36~0.42: 후처리 줄인 뒤 ×2.4 는 0.22, ×3.4·노출 0.35 는 0.30)
                // T1: 넓은 흰 조각으로 보이던 잔물결 → 가로로 길고 가는 붓 자국으로 드문드문
                #if !defined(PJ1_TERRAIN_SIMPLE)
                [branch] if (water > 0.0)
                {
                float2 rq = float2(q.x - q.y, q.x + q.y) * 0.707;   // 기본 카메라의 화면 가로·세로 방향
                float stroke = vnoise(float2(rq.x * 0.55, rq.y * 2.6) + _Time.y * float2(0.18, 0.1)) * 0.65 + vnoise(rq * 0.22 + 4.0) * 0.35;
                wc += smoothstep(0.66, 0.8, stroke) * 0.09 * (0.5 + 0.5 * depth);
                }   // 반짝이는 잔물결 (깊은 곳일수록)
                #endif
                // 거품 선: 물가 선 바로 안쪽 0.3~0.6m 밝은 띠, 천천히 일렁인다
                float foamW = 0.35 + 0.25 * vnoise(q * 0.8 + _Time.y * 0.15);
                float foam = (smoothstep(shore, shore + 0.12, d) - smoothstep(shore + foamW * 0.6, shore + foamW, d)) * smoothstep(0.3, 0.6, ripple + 0.2);
                wc = lerp(wc, float3(1.55, 1.65, 1.6), foam * 0.5);   // 흰빛 (물 색과 같은 ×5.2 배율 안의 값)
                // 여울 바닥: 얕은 청록 물 아래 둥근 자갈(약 0.7m, 크기·밝기 제각각, 군데군데 모래), 자갈 테두리엔 흰 물살이 일렁인다 (건널 곳이 멀리서도 보이게)
                // (BridgePreview3: 바위 텍스처 높이로 자른 돌은 가까이서 큰 삼각형 얼룩이 되풀이돼 보였다 → 셰이더 보로노이 자갈. 여울 자리에서만 계산)
                float3 fordC = wc;
                [branch] if (ford * water > 0.002)
                {
                    float2 cb = Cobble(q / 0.7 + float2(vnoise(q * 0.9), vnoise(q * 0.9 + 17.3)) * 0.35);   // 살짝 일그러뜨려 너무 고른 칸이 안 되게
                    float present = step(0.4, cb.y);                                            // 40% 칸은 돌 없이 물·모래
                    float rad = lerp(0.18, 0.36, frac(cb.y * 13.7));                            // 돌 크기 들쭉날쭉 (칸 = 0.7m 이라 지름 약 0.25~0.5m, 사이에 물이 보임)
                    float stones = (1.0 - smoothstep(rad - 0.07, rad, cb.x)) * present;       // 둥근 돌, 가장자리는 부드럽게
                    float3 bed = lerp(sandC * 0.62, _RockCol.rgb * rockT * 1.9, stones * 0.6);  // 땅 배율 (땅은 뒤에서 ×0.75)
                    // 얕은 청록 물빛을 바탕에 깔고 돌 자리만 어둡게 + 바닥색은 조금만 비친다.
                    // (R16: 바닥과 물을 0.42−0.18 로 섞으니 마른 자갈밭, BridgePreview2: 0.62−0.2 도 모래 주황과 청록이 서로 지워 "푸른 회색" → 강가 얕은 물과 색이 이어지게)
                    float3 shallowW = _WaterShallow.rgb * 1.18 * 4.95;
                    float shade = lerp(0.62, 0.84, frac(cb.y * 7.13));                          // 돌마다 밝기 다르게
                    shade = lerp(shade, shade + 0.1, 1.0 - smoothstep(0.0, rad * 0.7, cb.x));    // 돌 가운데(꼭대기)는 조금 밝게
                    fordC = lerp(shallowW * lerp(1.06, shade, stones), bed, 0.2 + 0.12 * stones);
                    float riffle = (smoothstep(rad - 0.02, rad + 0.02, cb.x) - smoothstep(rad + 0.05, rad + 0.12, cb.x)) * present * smoothstep(0.6, 0.85, ripple);   // 돌 테두리 바깥, 잔물결 높은 곳만 군데군데 (BridgePreview4: 모든 돌을 두른 흰 선이 그물처럼 보였다)
                    fordC = lerp(fordC, float3(1.55, 1.65, 1.6), saturate(riffle * 0.5 + smoothstep(0.7, 0.9, ripple) * 0.12));
                }
                wc = lerp(wc, fordC, ford);
                c = lerp(c, wc, water);

                // 채도 상한 0.45 (색표 확인 규칙, sRGB HSV 기준 — 감마 2 로 어림잡아 잰다): 풀 무늬 텍스처가 색을 진하게 해도 넘지 않게
                float3 g = sqrt(max(c, 0.0));
                float gmax = max(g.r, max(g.g, g.b)), gsat = (gmax - min(g.r, min(g.g, g.b))) / max(gmax, 1e-4);
                g = gmax - (gmax - g) * min(1.0, 0.45 / max(gsat, 1e-4));
                c = lerp(g * g, c, water);   // 물은 색표대로 두고 땅만
                c *= (0.97 + 0.03 * clamp(i.worldPos.y, -2.0, 6.0))  * lerp(0.75, 1.0, water);   // R5e ×0.87 은 ①⑥ 0.53 (배율의 약 1/3 만 명도에 반영) → ×0.75. R5d ×0.93 은 0.518 (후처리로 덜 내려감) → ×0.87. R5b ×1.1 은 풀밭 0.56, R5c ×1.0 은 0.53 → ×0.93 으로 목표 0.45~0.50   // 높이별 색: 높을수록 조금 밝고 낮은 계곡·협곡은 조금 어둡게 (높낮이가 읽히게)
                if (i.color.a < 0.5) c = i.color.rgb;   // 맵 가장자리 단면

                float2 sh = SAMPLE_TEXTURE2D(_ShadowTex, sampler_ShadowTex, uv).rg;   // R6: R = 구운 햇빛(산·절벽·나무 모양 그림자), G = 지형 AO (TerrainShadows)
                c *= SunShade(n, sh.r) * sh.g;
                #if defined(PJ1_TERRAIN_SIMPLE)
                return half4(ApplyFog(c, SAMPLE_TEXTURE2D(_PJ1FogTex, sampler_PJ1FogTex, uv).r), 1);
                #else
                return half4(ApplyFog(c, SoftFog(q)), 1);
                #endif
            }
            ENDHLSL
        }
    }
}
