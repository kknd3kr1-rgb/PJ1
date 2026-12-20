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
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PJ1Common.hlsl"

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
            struct Varyings { float4 positionCS : SV_POSITION; float3 color : COLOR; float fog : TEXCOORD0; };

            void Bone(int bone, int row, out float4 r0, out float4 r1, out float4 r2)
            {
                int x = bone * 3;
                r0 = _BoneTex.Load(int3(x, row, 0));
                r1 = _BoneTex.Load(int3(x + 1, row, 0));
                r2 = _BoneTex.Load(int3(x + 2, row, 0));
            }

            Varyings vert(Attributes v)
            {
                Inst inst = _Instances[v.id + _InstanceOffset];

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
                float3 world = float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c) + inst.posYaw.xyz;
                float3 wn = normalize(float3(n.x * c + n.z * s, n.y, -n.x * s + n.z * c));

                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                float3 base = pow(abs(v.color.rgb), 2.2);   // 팔레트 색은 sRGB 로 저장돼 있다
                float3 col = lerp(base, saturate(v.color.rgb * 1.15) * inst.color.rgb, step(0.5, v.color.a));   // 팀 색 면: 밝기(sRGB)만 곱해 팀 색이 바래지 않게
                o.color = lerp(col * SunShade(wn), float3(1.0, 0.95, 0.85), saturate((inst.anim.w - 0.73) / 0.27) * 0.7);   // 맞음: 잠깐 밝게 번쩍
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
