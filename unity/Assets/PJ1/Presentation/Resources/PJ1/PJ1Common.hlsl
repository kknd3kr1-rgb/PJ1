// PJ1 화면 셰이더 공용 함수: 값 잡음, 햇빛 음영, 전장의 안개.
// _PJ1FogTex·_PJ1MapHalf 는 전역 값 (TerrainRenderer 가 Shader.SetGlobal 로 넣는다).
#ifndef PJ1_COMMON_INCLUDED
#define PJ1_COMMON_INCLUDED

TEXTURE2D(_PJ1FogTex); SAMPLER(sampler_PJ1FogTex);
float4 _PJ1FogTex_TexelSize;
float4 _PJ1MapHalf;   // xy = 맵 절반 크기 (m)
#define _MapHalf _PJ1MapHalf

float pj1hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float vnoise(float2 p)
{
    float2 i = floor(p), f = frac(p), u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(pj1hash(i), pj1hash(i + float2(1, 0)), u.x), lerp(pj1hash(i + float2(0, 1)), pj1hash(i + float2(1, 1)), u.x), u.y);
}

/// 햇빛(북서쪽 위) 음영 배율: 높낮이가 이것으로 보인다
float SunShade(float3 n) { return 0.6 + 0.52 * max(dot(n, normalize(float3(-0.45, 0.8, -0.4))), 0.0); }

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
