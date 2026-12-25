// PJ1 화면 셰이더 공용 함수: 값 잡음, 햇빛 음영, 전장의 안개.
// _PJ1FogTex·_PJ1MapHalf 는 전역 값 (TerrainRenderer 가 Shader.SetGlobal 로 넣는다).
#ifndef PJ1_COMMON_INCLUDED
#define PJ1_COMMON_INCLUDED

TEXTURE2D(_PJ1FogTex); SAMPLER(sampler_PJ1FogTex);
float4 _PJ1FogTex_TexelSize;
float4 _PJ1MapHalf;   // xy = 맵 절반 크기 (m)
float _PJ1ShadowsOff;   // 1 = 그림자 끔 (ESC 옵션창, GraphicsOptions). 기본 0 = 켬
#define _MapHalf _PJ1MapHalf

float pj1hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float vnoise(float2 p)
{
    float2 i = floor(p), f = frac(p), u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(pj1hash(i), pj1hash(i + float2(1, 0)), u.x), lerp(pj1hash(i + float2(0, 1)), pj1hash(i + float2(1, 1)), u.x), u.y);
}

// 빛 (그래픽 2단계, docs/graphics-redesign.md 4장 색표의 값을 선형으로): 햇빛 #fff1d6 방위 135°·높이 50°,
// 하늘빛 #9db4cc ×0.35, 땅 반사 #8a7a5c ×0.2, 그림자 = 바탕 × (#3e4a66 쪽으로 45%). 지형·유닛·나무·건물이 같은 빛을 쓴다.
static const float3 PJ1_SUN_DIR = float3(-0.455, 0.766, 0.455);   // 해가 있는 쪽 (세계 기준 고정, 높이 50°). R6e(2026-12-22): 옛 (-x,-z) 는 기본 카메라(yaw 45, -x·-z 에서 +x·+z 를 봄) 바로 뒤라 순광 → 그림자가 물체 뒤에 숨음. 화면 왼쪽(-x·+z)으로 90° 돌려 그림자가 화면 오른쪽(+x·-z)으로 떨어지게. TerrainShadows.cs 해 방향 상수와 맞출 것
static const float3 PJ1_SUN = float3(1.0, 0.880, 0.672);
static const float3 PJ1_SKY = float3(0.337, 0.456, 0.604);
static const float3 PJ1_GROUND = float3(0.254, 0.195, 0.107);
static const float3 PJ1_SHADE = float3(0.572, 0.581, 0.610);   // lerp(1, #3e4a66, 0.45): 검게가 아니라 푸르게

/// 빛 배율 (바탕색에 곱한다): 해를 등지면 푸른 그늘, 해 쪽은 따뜻한 햇빛, 하늘빛은 위를 보는 면에 조금 더.
/// sunVis = 햇빛을 받는 정도 (0 = 산·숲 그림자 안, 지형 텍스처에 구움).
float3 SunShade(float3 n, float sunVis)
{
    float ndl = saturate(dot(n, PJ1_SUN_DIR)) * lerp(sunVis, 1.0, _PJ1ShadowsOff);
    float3 hemi = lerp(PJ1_GROUND * 0.2, PJ1_SKY * 0.35, saturate(n.y * 0.5 + 0.5));
    return lerp(PJ1_SHADE, PJ1_SUN * 1.15, ndl) + hemi * 0.25;   // 하늘빛은 약하게 (사용자 확인: 회녹색으로 바래 보임), 평지 풀밭 화면 밝기 0.45~0.50 목표
}
float3 SunShade(float3 n) { return SunShade(n, 1.0); }

/// 유닛·건물용 빛 (G3 2026-12-25): SunShade 와 같은 해·하늘빛에 그늘은 더 어둡게, 해 쪽은 더 밝게 해 입체가 또렷하다.
/// 지형·나무·소품은 SunShade 그대로 (풀밭 명도 0.45~0.50 유지).
float3 FormShade(float3 n)
{
    float ndl = saturate(dot(n, PJ1_SUN_DIR));
    float3 hemi = lerp(PJ1_GROUND * 0.2, PJ1_SKY * 0.35, saturate(n.y * 0.5 + 0.5));
    return lerp(PJ1_SHADE * 0.74, PJ1_SUN * 1.25, ndl) + hemi * 0.25;
}

/// 메시 법선 없이 면 법선 (화면 미분, 로우폴리 면마다 한 색). 보이는 면은 늘 카메라를 향하므로 그쪽으로 뒤집는다.
float3 FaceNormal(float3 worldPos, float3 toCamera)
{
    float3 n = normalize(cross(ddy(worldPos), ddx(worldPos)));
    return dot(n, toCamera) < 0.0 ? -n : n;
}

/// 안개 텍스처(칸 하나 = 한 픽셀)를 부드럽게 읽는다: 잡음으로 흔든 좌표에서 십자 5점 평균 → 칸 톱니 없음
float SoftFogLod(float2 p, float lod)
{
    float2 px = _PJ1FogTex_TexelSize.xy;
    float2 uv = (p + _PJ1MapHalf.xy) / (_PJ1MapHalf.xy * 2.0) + (float2(vnoise(p * 0.3), vnoise(p * 0.3 + 19.0)) - 0.5) * px * 1.6;
    float2 dx = float2(px.x * 0.9, 0), dy = float2(0, px.y * 0.9);
    return SAMPLE_TEXTURE2D_LOD(_PJ1FogTex, sampler_PJ1FogTex, uv, lod).r * 0.4
        + (SAMPLE_TEXTURE2D_LOD(_PJ1FogTex, sampler_PJ1FogTex, uv + dx, lod).r + SAMPLE_TEXTURE2D_LOD(_PJ1FogTex, sampler_PJ1FogTex, uv - dx, lod).r
         + SAMPLE_TEXTURE2D_LOD(_PJ1FogTex, sampler_PJ1FogTex, uv + dy, lod).r + SAMPLE_TEXTURE2D_LOD(_PJ1FogTex, sampler_PJ1FogTex, uv - dy, lod).r) * 0.15;
}
float SoftFog(float2 p) { return SoftFogLod(p, 0); }

/// 안개 적용: 0 미탐색 검정, 0.5 탐색됨 회색, 1 보임 원래 색
float3 ApplyFog(float3 c, float f)
{
    float3 explored = dot(c, float3(0.3, 0.59, 0.11)) * 0.55;
    float3 dark = lerp(float3(0, 0, 0), explored, saturate(f * 2.0));
    return lerp(dark, c, saturate(f * 2.0 - 1.0));
}
#endif
