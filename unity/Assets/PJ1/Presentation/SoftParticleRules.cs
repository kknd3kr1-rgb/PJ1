using Unity.Mathematics;

namespace PJ1.Presentation
{
    /// <summary>부드러운 입자 한 알 (월드 m·초). 색은 sRGB, 그릴 때 선형으로 바꾼다.</summary>
    public struct SoftParticle
    {
        public float3 Pos, Vel, Color;
        public float Age, Life, Size0, Size1, Opacity, Gravity, Drag, GroundY;
        public byte Shape, Unlit;   // Shape 0 = 흐린 먼지 덩이, 1 = 작은 알갱이(핏방울·나무·돌 조각, 날아가는 쪽으로 길쭉), 2 = 휘두른 궤적(겹쳐 띠가 됨)
        public byte Thin;           // 1 = 전투 먼지: 겹쳐도 유닛을 덮지 않게 농도 상한을 받는다 (DustDensity)
    }

    /// <summary>입자를 뿌리는 모양: 사방으로 터짐 / 땅에서 둥글게 밀려남 / 때린 쪽 앞 호(칼) / 앞으로 곧은 줄(창).</summary>
    public enum ParticlePattern : byte { Burst, Ring, Arc, Line }

    /// <summary>효과 한 겹 (먼지 겹·핏방울 겹처럼). 크기·속도·퍼짐은 효과 배율(scale)을 곱한다.</summary>
    public struct ParticleLayer
    {
        public ParticlePattern Pattern;
        public int Count;
        public float3 Color;          // sRGB
        public float Size0, Size1;    // 처음·끝 지름 (m)
        public float Life;            // 초 (알마다 ±20%)
        public float Speed, Up;       // 수평·위 속도 (m/초)
        public float Gravity, Drag;   // 아래로 당김 (m/초², 음수면 떠오름), 공기 저항 (1/초)
        public float Spread, Height;  // 처음 퍼진 반경, 처음 높이 (m). Arc·Line 은 Spread = 호 반경·줄 길이
        public float Opacity, DirBias;   // 불투명도, 때린 방향으로 쏠림 (0..1)
        public byte Shape, Unlit;
    }

    /// <summary>
    /// R11 효과 (0단계 사용자 결정 2026-12-20 "부드러운 입자로 바꿈", docs/graphics-rebuild.md 8장): pixelfx 그림 묶음 대신 흐린 먼지·핏방울 입자.
    /// 효과 종류(<see cref="FxKind"/>)마다 겹 표, 뿌리기(<see cref="Emit"/>)·한 걸음(<see cref="Step"/>)·보이는 크기·불투명도는 여기 순수 함수로 두고 시험한다.
    /// 그리기는 <see cref="SoftParticles"/>.
    /// </summary>
    public static class SoftParticleRules
    {
        static readonly float3 Dust = new(0.5f, 0.43f, 0.33f), PaleDust = new(0.68f, 0.6f, 0.47f), Blood = new(0.36f, 0.06f, 0.05f),
            Steel = new(0.9f, 0.92f, 0.95f), WoodChip = new(0.44f, 0.32f, 0.2f), StoneChip = new(0.63f, 0.61f, 0.57f),
            Smoke = new(0.3f, 0.29f, 0.28f), Ember = new(1f, 0.56f, 0.2f);

        static ParticleLayer L(ParticlePattern p, int n, float3 col, float s0, float s1, float life, float speed, float up, float g, float drag,
            float spread, float height, float alpha, byte shape = 0, float dirBias = 0f, byte unlit = 0)
            => new() { Pattern = p, Count = n, Color = col, Size0 = s0, Size1 = s1, Life = life, Speed = speed, Up = up, Gravity = g, Drag = drag,
                       Spread = spread, Height = height, Opacity = alpha, Shape = shape, DirBias = dirBias, Unlit = unlit };

        /// <summary>종류별 겹 (FxKind 순서). 절제판: 한 번에 수십 알 이하, 1~2.5초 안에 사라진다.</summary>
        static readonly ParticleLayer[][] Table =
        {
            /* Sword    */ new[] { L(ParticlePattern.Arc, 14, Steel, 0.32f, 0.18f, 0.22f, 0.5f, 0f, 0f, 4f, 0.8f, 0.9f, 0.4f, 2, 0f, 1) },
            /* Spear    */ new[] { L(ParticlePattern.Line, 12, Steel, 0.2f, 0.12f, 0.2f, 0.6f, 0f, 0f, 4f, 1.6f, 0.9f, 0.4f, 2, 0f, 1) },
            /* Hit      */ new[] { L(ParticlePattern.Burst, 3, PaleDust, 0.3f, 0.85f, 0.6f, 1.0f, 0.4f, 0.4f, 3f, 0.25f, 0.2f, 0.36f),
                                   L(ParticlePattern.Burst, 3, Blood, 0.13f, 0.08f, 0.38f, 2.0f, 1.6f, 9.8f, 0.5f, 0.12f, 1.0f, 0.8f, 1, 0.6f) },
            /* Heavy    */ new[] { L(ParticlePattern.Burst, 6, PaleDust, 0.4f, 1.15f, 0.75f, 1.7f, 0.5f, 0.4f, 2.5f, 0.35f, 0.2f, 0.38f),
                                   L(ParticlePattern.Burst, 5, Blood, 0.14f, 0.09f, 0.45f, 2.6f, 2.0f, 9.8f, 0.5f, 0.15f, 1.0f, 0.8f, 1, 0.6f) },
            /* Wood     */ new[] { L(ParticlePattern.Burst, 6, WoodChip, 0.16f, 0.14f, 0.7f, 2.0f, 2.6f, 9.8f, 0.4f, 0.2f, 0.8f, 1f, 1),
                                   L(ParticlePattern.Burst, 2, PaleDust, 0.4f, 1.0f, 0.7f, 0.6f, 0.5f, 0f, 2.5f, 0.2f, 0.5f, 0.35f) },
            /* Stone    */ new[] { L(ParticlePattern.Burst, 6, StoneChip, 0.15f, 0.13f, 0.6f, 1.8f, 2.4f, 9.8f, 0.4f, 0.2f, 0.6f, 1f, 1),
                                   L(ParticlePattern.Burst, 2, StoneChip, 0.4f, 1.0f, 0.7f, 0.6f, 0.5f, 0f, 2.5f, 0.2f, 0.4f, 0.35f) },
            /* Build    */ new[] { L(ParticlePattern.Burst, 5, PaleDust, 0.45f, 1.3f, 1.0f, 0.6f, 0.6f, -0.1f, 1.5f, 0.6f, 0.4f, 0.4f) },
            /* Hoof     */ new[] { L(ParticlePattern.Burst, 3, PaleDust, 0.4f, 1.2f, 1.0f, 0.5f, 0.35f, 0f, 2f, 0.3f, 0.15f, 0.42f, 0, 0.7f) },
            /* Collapse */ new[] { L(ParticlePattern.Ring, 18, PaleDust, 0.9f, 3.0f, 2.2f, 3.0f, 0.4f, 0f, 1.2f, 1.0f, 0.4f, 0.26f),
                                   L(ParticlePattern.Burst, 9, PaleDust, 1.0f, 3.2f, 2.0f, 1.8f, 0.6f, 0f, 1.2f, 1.2f, 0.4f, 0.3f),
                                   L(ParticlePattern.Burst, 10, Smoke, 1.0f, 3.0f, 2.5f, 0.4f, 1.6f, -0.4f, 0.6f, 1.0f, 1.0f, 0.5f),
                                   L(ParticlePattern.Burst, 8, Ember, 0.1f, 0.07f, 1.2f, 1.2f, 3.0f, 2.0f, 0.8f, 1.0f, 0.8f, 1f, 1, 0f, 1) },
            /* Fall     */ new[] { L(ParticlePattern.Ring, 8, Dust, 0.3f, 1.0f, 0.8f, 1.2f, 0.1f, 0f, 3f, 0.3f, 0.1f, 0.45f) },
            /* Done     */ new[] { L(ParticlePattern.Ring, 16, PaleDust, 0.5f, 1.5f, 1.1f, 3.0f, 0.2f, 0f, 2.2f, 1.0f, 0.15f, 0.32f) },
        };

        /// <summary>무너진 건물 자리에서 이어서 피어오르는 연기 한 모금 (0.35초마다, 2026-12-27: 불투명한 다면체 덩이는 회색 바위로 보였다).</summary>
        static readonly ParticleLayer[] SmokeLayers = { L(ParticlePattern.Burst, 2, Smoke, 0.5f, 1.9f, 2.4f, 0.25f, 1.0f, -0.35f, 0.5f, 0.5f, 0.6f, 0.34f) };

        /// <summary>그 종류의 겹들 (시험·미리보기용).</summary>
        public static ParticleLayer[] Layers(FxKind kind) => Table[(int)kind];

        /// <summary>그 종류 한 번에 뿌리는 알 수 (배율과 상관없음).</summary>
        public static int CountOf(FxKind kind) { int n = 0; foreach (var l in Table[(int)kind]) n += l.Count; return n; }

        /// <summary>그 종류가 다 사라지는 가장 긴 시간 (초, 알마다 +20% 포함).</summary>
        public static float MaxLife(FxKind kind) { float m = 0f; foreach (var l in Table[(int)kind]) m = math.max(m, l.Life * 1.2f); return m; }

        /// <summary>
        /// 효과 한 번을 buf[count..] 에 뿌리고 새 개수를 돌려준다 (buf 가 차면 남는 알은 버림, 할당 없음).
        /// at = 발밑 자리, dir = 때린 방향 (xz, 0 이면 쏠림 없음·호는 +x), seed 가 같으면 같은 모양.
        /// </summary>
        public static int Emit(FxKind kind, uint seed, float3 at, float2 dir, float scale, SoftParticle[] buf, int count)
            => Emit(Table[(int)kind], kind != FxKind.Collapse && kind != FxKind.Done && kind != FxKind.Build, seed, at, dir, scale, buf, count);   // 건물 먼지는 짙어도 된다

        /// <summary>잔해 연기 한 모금.</summary>
        public static int EmitSmoke(uint seed, float3 at, float scale, SoftParticle[] buf, int count) => Emit(SmokeLayers, false, seed, at, float2.zero, scale, buf, count);

        static int Emit(ParticleLayer[] layers, bool thin, uint seed, float3 at, float2 dir, float scale, SoftParticle[] buf, int count)
        {
            var rng = new Random(seed * 747796405u + 2891336453u | 1u);
            bool hasDir = math.lengthsq(dir) > 1e-6f;
            float2 d = hasDir ? math.normalize(dir) : new float2(1f, 0f);
            scale = math.max(0.1f, scale);
            foreach (var layer in layers)
            {
                for (int i = 0; i < layer.Count && count < buf.Length; i++)
                {
                    float2 h;      // 수평 퍼짐 방향
                    float3 pos, vel;
                    float ang = rng.NextFloat(0f, 2f * math.PI);
                    switch (layer.Pattern)
                    {
                        case ParticlePattern.Ring:
                            ang = (i + rng.NextFloat(-0.6f, 0.6f)) / layer.Count * 2f * math.PI;
                            h = new float2(math.cos(ang), math.sin(ang));
                            pos = at + new float3(h.x, 0f, h.y) * layer.Spread * scale * rng.NextFloat(0.6f, 1f) + new float3(0f, layer.Height * scale, 0f);
                            vel = new float3(h.x, 0f, h.y) * layer.Speed * scale * rng.NextFloat(0.45f, 1.15f) + new float3(0f, layer.Up * rng.NextFloat(0.5f, 1.2f), 0f);
                            break;
                        case ParticlePattern.Arc:
                        {
                            // 때린 방향 둘레 -60°..+60° 호, 가운데가 조금 높게 (휘두른 궤적)
                            float t = layer.Count > 1 ? i / (float)(layer.Count - 1) : 0.5f;
                            float a = math.radians(math.lerp(-60f, 60f, t));
                            float2 r = new(d.x * math.cos(a) - d.y * math.sin(a), d.x * math.sin(a) + d.y * math.cos(a));
                            pos = at + new float3(r.x, 0f, r.y) * layer.Spread * scale + new float3(0f, (layer.Height + 0.25f * math.sin(t * math.PI)) * scale, 0f);
                            float2 tan = new(-r.y, r.x);
                            vel = new float3(tan.x, 0f, tan.y) * layer.Speed * scale;
                            h = r;
                            break;
                        }
                        case ParticlePattern.Line:
                        {
                            float t = layer.Count > 1 ? i / (float)(layer.Count - 1) : 0.5f;
                            pos = at + new float3(d.x, 0f, d.y) * math.lerp(0.3f, layer.Spread, t) * scale + new float3(0f, layer.Height * scale, 0f);
                            vel = new float3(d.x, 0f, d.y) * layer.Speed * scale;
                            h = d;
                            break;
                        }
                        default:
                            h = new float2(math.cos(ang), math.sin(ang));
                            if (hasDir && layer.DirBias > 0f) h = math.normalizesafe(math.lerp(h, d, layer.DirBias), d);
                            pos = at + new float3(h.x, 0f, h.y) * layer.Spread * scale * rng.NextFloat(0f, 1f) + new float3(0f, layer.Height * scale * rng.NextFloat(0.7f, 1.3f), 0f);
                            vel = new float3(h.x, 0f, h.y) * layer.Speed * scale * rng.NextFloat(0.5f, 1f) + new float3(0f, layer.Up * rng.NextFloat(0.6f, 1.2f), 0f);
                            break;
                    }
                    // 궤적은 가운데가 두껍고 양 끝이 가늘며, 휘두르기 시작한 쪽부터 사라진다
                    float width = layer.Pattern == ParticlePattern.Ring ? rng.NextFloat(0.6f, 1.25f) : 1f, life = rng.NextFloat(0.8f, 1.2f);
                    if (layer.Shape == 2)
                    {
                        float t = layer.Count > 1 ? i / (float)(layer.Count - 1) : 0.5f;
                        width = 0.3f + 0.7f * math.sin(t * math.PI);
                        life = math.lerp(0.65f, 1.1f, t) * rng.NextFloat(0.97f, 1.03f);
                    }
                    buf[count++] = new SoftParticle
                    {
                        Pos = pos, Vel = vel, Color = layer.Color * rng.NextFloat(0.9f, 1.08f),
                        Age = 0f, Life = layer.Life * life,
                        Size0 = layer.Size0 * scale * width, Size1 = layer.Size1 * scale * width, Opacity = layer.Opacity,
                        Gravity = layer.Gravity, Drag = layer.Drag, GroundY = at.y, Shape = layer.Shape, Unlit = layer.Unlit,
                        Thin = (byte)(thin && layer.Shape == 0 ? 1 : 0),
                    };
                }
            }
            return count;
        }

        /// <summary>한 걸음: 중력·공기 저항·땅에 닿으면 멈춤. 아직 살아 있으면 true.</summary>
        public static bool Step(ref SoftParticle p, float dt) => SoftParticleMath.Step(ref p, dt);

        /// <summary>지금 지름 (m): 먼지는 빨리 퍼지다 느려진다.</summary>
        public static float Size(in SoftParticle p) => SoftParticleMath.Size(p);

        /// <summary>지금 불투명도: 먼지는 살짝 나타났다 천천히 옅어지고, 알갱이는 끝 30% 에서만, 궤적은 뒤로 갈수록 빨리 옅어진다.</summary>
        public static float Alpha(in SoftParticle p) => SoftParticleMath.Alpha(p);
    }

    /// <summary>한 알의 걸음·크기·불투명도 (정적 필드 없음 → Burst 잡에서 부른다. SoftParticleRules 는 겹 표가 있어 잡에서 못 부름).</summary>
    public static class SoftParticleMath
    {
        public static bool Step(ref SoftParticle p, float dt)
        {
            p.Age += dt;
            p.Vel.y -= p.Gravity * dt;
            p.Vel *= math.exp(-p.Drag * dt);
            p.Pos += p.Vel * dt;
            if (p.Pos.y < p.GroundY) { p.Pos.y = p.GroundY; p.Vel = float3.zero; }
            return p.Age < p.Life;
        }

        public static float Size(in SoftParticle p)
        {
            float t = math.saturate(p.Age / math.max(1e-4f, p.Life));
            return math.lerp(p.Size0, p.Size1, 1f - (1f - t) * (1f - t));
        }

        public static float Alpha(in SoftParticle p)
        {
            float t = math.saturate(p.Age / math.max(1e-4f, p.Life));
            float f = p.Shape == 0 ? math.smoothstep(0f, 0.12f, t) * math.pow(1f - t, 1.5f)
                : p.Shape == 2 ? 1f - t * t : math.saturate((1f - t) / 0.3f);
            return p.Opacity * f;
        }
    }

    /// <summary>
    /// 전투 먼지 농도 상한 (R11 촬영 2026-12-23: 여럿이 한곳에서 싸우면 먼지가 겹쳐 유닛이 안 보였다).
    /// 2m 격자에 살아 있는 전투 먼지의 덮는 양을 더해 두고, 상한을 넘는 곳의 알은 그만큼 옅게 그린다. 네 칸에 나눠 담고 섞어 읽어 경계에서 깜빡이지 않는다.
    /// </summary>
    public sealed class DustDensity
    {
        public const float Cell = 2f;
        /// <summary>땅 1m² 를 덮는 불투명도 합의 상한 (옆 칸과 섞어 읽어 실제로는 1.5배쯤까지 넘고, 그때 화면 불투명도가 대략 1/4).</summary>
        public const float Limit = 0.18f;
        public const int N = 128;   // 256m 마다 되풀이: 화면(142m)보다 넓어 서로 섞이지 않는다
        readonly float[] _sum = new float[N * N];

        public void Clear() => System.Array.Clear(_sum, 0, _sum.Length);

        /// <summary>흐린 원 하나가 덮는 양 (불투명도 × 넓이, exp(-4r²) 를 원 안에서 더한 값).</summary>
        public static float Cover(float size, float alpha) => alpha * size * size * 0.193f;

        public void Add(float2 at, float size, float alpha)
        {
            float v = Cover(size, alpha) / (Cell * Cell);
            Corners(at, out int4 i, out float4 w);
            _sum[i.x] += v * w.x; _sum[i.y] += v * w.y; _sum[i.z] += v * w.z; _sum[i.w] += v * w.w;
        }

        /// <summary>그 자리의 농도.</summary>
        public float At(float2 at)
        {
            Corners(at, out int4 i, out float4 w);
            return math.dot(new float4(_sum[i.x], _sum[i.y], _sum[i.z], _sum[i.w]), w);
        }

        /// <summary>그 자리의 알에 곱할 불투명도 배율 (상한 아래면 1).</summary>
        public float Scale(float2 at) => Limit / math.max(Limit, At(at));

        /// <summary>그 자리를 나눠 담는 네 칸과 무게 (SoftParticles 의 Burst 잡도 같은 셈을 쓴다).</summary>
        public static void Corners(float2 at, out int4 i, out float4 w)
        {
            float2 g = at / Cell, f = math.frac(g);
            int2 a = (int2)math.floor(g) & (N - 1), b = (a + 1) & (N - 1);
            i = new int4(a.y * N + a.x, a.y * N + b.x, b.y * N + a.x, b.y * N + b.x);
            w = new float4((1f - f.x) * (1f - f.y), f.x * (1f - f.y), (1f - f.x) * f.y, f.x * f.y);
        }
    }
}
