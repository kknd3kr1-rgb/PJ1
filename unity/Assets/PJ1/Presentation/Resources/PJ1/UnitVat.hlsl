// PJ1/UnitModel·PJ1/UnitSilhouette 가 함께 쓰는 유닛 정점 계산 (뼈 텍스처 VAT + 인스턴싱, R10 ② 에서 뺌).
// 쓰기 전에 Core.hlsl 과 PJ1Common.hlsl 을 include 한다.
#ifndef PJ1_UNIT_VAT_INCLUDED
#define PJ1_UNIT_VAT_INCLUDED

struct Inst
{
    float4 posYaw;   // xyz = 발밑 월드 위치, w = 바라보는 방향 (라디안)
    float4 color;    // rgb = 팀 색 (선형), a = 크기 배율
    float4 anim;     // x = 걷기, y = 공격 진행, z = 걸음 위상, w = 맞음 1→0 (0.45초, UnitRenderer.HitReactSeconds) — 앞 0.12초 번쩍임 0~1
};
StructuredBuffer<Inst> _Instances;
int _InstanceOffset;
Texture2D<float4> _BoneTex;
float _VatFps;
float4 _DeathClip;   // x = 쓰러지기 시작 행, y = 장면 수
float4 _HitClip;     // x = 맞고 움찔 시작 행, y = 장면 수 (0 이면 없음)

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 color : COLOR;
    float4 bones : TEXCOORD1;
    float4 clip : TEXCOORD2;
    float4 move : TEXCOORD3;
    uint id : SV_InstanceID;
};

void Bone(int bone, int row, out float4 r0, out float4 r1, out float4 r2)
{
    int x = bone * 3;
    r0 = _BoneTex.Load(int3(x, row, 0));
    r1 = _BoneTex.Load(int3(x + 1, row, 0));
    r2 = _BoneTex.Load(int3(x + 2, row, 0));
}

// 이번 장면의 자세로 옮긴 월드 위치·법선 (개체 inst 도 돌려준다).
void UnitPose(Attributes v, out Inst inst, out float3 world, out float3 wn)
{
    inst = _Instances[v.id + _InstanceOffset];

    // 이번 장면 행: 공격 > 이동 > 서기
    float row;
    if (inst.anim.x < -0.5)   // 시체: 쓰러지기 진행 anim.y (1 이면 마지막 장면에 누워 있다)
        row = _DeathClip.x + min(floor(inst.anim.y * _DeathClip.y), _DeathClip.y - 1.0);
    else if (inst.anim.y < 1.0)
        row = v.clip.x + min(floor(inst.anim.y * v.clip.y), v.clip.y - 1.0);
    else if (inst.anim.w > 0.0 && inst.anim.x < 0.5 && _HitClip.y > 0.0)   // 서서 맞으면 움찔 동작
        row = _HitClip.x + min(floor((1.0 - inst.anim.w) * _HitClip.y), _HitClip.y - 1.0);
    else if (inst.anim.x > 0.5)
        row = v.move.x + min(floor(frac(inst.anim.z * 0.15915494) * v.move.y), v.move.y - 1.0);
    else
    {
        float t = _Time.y * _VatFps + pj1hash(inst.posYaw.xz) * 97.0;   // 개체마다 어긋나게
        row = v.clip.z + fmod(floor(t), v.clip.w);
    }

    float4 a0, a1, a2, b0, b1, b2;
    Bone((int)(v.bones.x + 0.5), (int)row, a0, a1, a2);
    Bone((int)(v.bones.y + 0.5), (int)row, b0, b1, b2);
    float w = v.bones.z;
    float4 p4 = float4(v.positionOS.xyz, 1);
    float3 p = w * float3(dot(a0, p4), dot(a1, p4), dot(a2, p4)) + (1 - w) * float3(dot(b0, p4), dot(b1, p4), dot(b2, p4));
    float3 n = w * float3(dot(a0.xyz, v.normalOS), dot(a1.xyz, v.normalOS), dot(a2.xyz, v.normalOS))
             + (1 - w) * float3(dot(b0.xyz, v.normalOS), dot(b1.xyz, v.normalOS), dot(b2.xyz, v.normalOS));

    // 맞음: 윗몸을 뒤로 젖힌다 (높을수록 더, 공격·이동 중에도)
    float flinch = inst.anim.x < -0.5 ? 0.0 : sin(3.14159265 * (1.0 - inst.anim.w)) * step(0.001, inst.anim.w);
    p.z -= flinch * 0.14 * max(p.y, 0.0);
    float s = sin(inst.posYaw.w), c = cos(inst.posYaw.w);
    p *= inst.color.a;
    world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;
    wn = normalize(float3(n.x * c + n.z * s, n.y, -n.x * s + n.z * c));
}

#endif
