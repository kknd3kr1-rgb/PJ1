using System;
using NUnit.Framework;
using PJ1.Presentation;
using Unity.Mathematics;

namespace PJ1.Tests
{
    /// <summary>R11 부드러운 입자: 종류별 겹 표, 뿌리기, 움직임, 불투명도, 살아 있는 알 관리.</summary>
    public class SoftParticleRulesTests
    {
        static readonly FxKind[] Kinds = (FxKind[])Enum.GetValues(typeof(FxKind));

        [Test]
        public void 모든_효과에_겹이_있고_절제판_상한을_지킨다()
        {
            foreach (var kind in Kinds)
            {
                Assert.That(SoftParticleRules.Layers(kind), Is.Not.Empty, kind.ToString());
                Assert.That(SoftParticleRules.CountOf(kind), Is.InRange(1, 45), kind + " 알 수");
                Assert.That(SoftParticleRules.MaxLife(kind), Is.InRange(0.05f, 3.001f), kind + " 길이");
            }
        }

        [Test]
        public void 같은_seed_는_같은_모양이고_다른_seed_는_다르다()
        {
            foreach (var kind in Kinds)
            {
                var a = new SoftParticle[64]; var b = new SoftParticle[64]; var c = new SoftParticle[64];
                int n = SoftParticleRules.Emit(kind, 7, new float3(1, 2, 3), new float2(1, 1), 1.2f, a, 0);
                SoftParticleRules.Emit(kind, 7, new float3(1, 2, 3), new float2(1, 1), 1.2f, b, 0);
                SoftParticleRules.Emit(kind, 8, new float3(1, 2, 3), new float2(1, 1), 1.2f, c, 0);
                Assert.That(n, Is.EqualTo(SoftParticleRules.CountOf(kind)), kind.ToString());
                bool differs = false;
                for (int i = 0; i < n; i++)
                {
                    Assert.That(a[i], Is.EqualTo(b[i]), $"{kind} {i}");
                    differs |= a[i].Life != c[i].Life;
                }
                Assert.That(differs, Is.True, kind + " 다른 seed");
            }
        }

        [Test]
        public void 버퍼가_차면_넘치지_않고_버린다()
        {
            var buf = new SoftParticle[10];
            int n = SoftParticleRules.Emit(FxKind.Hit, 1, float3.zero, float2.zero, 1f, buf, 6);
            Assert.That(n, Is.EqualTo(10));
            Assert.That(SoftParticleRules.Emit(FxKind.Hit, 2, float3.zero, float2.zero, 1f, buf, n), Is.EqualTo(10));
        }

        [Test]
        public void 수명이_지나면_모두_사라지고_땅_아래로_가지_않으며_불투명도는_0에서_1_사이다()
        {
            const float dt = 1f / 30f, ground = 4f;
            foreach (var kind in Kinds)
            {
                var buf = new SoftParticle[64];
                int n = SoftParticleRules.Emit(kind, 3, new float3(0, ground, 0), new float2(0, 1), 1f, buf, 0);
                int steps = (int)math.ceil(SoftParticleRules.MaxLife(kind) / dt) + 1;
                for (int i = 0; i < n; i++)
                {
                    bool alive = true;
                    for (int s = 0; s < steps && alive; s++)
                    {
                        alive = SoftParticleRules.Step(ref buf[i], dt);
                        Assert.That(buf[i].Pos.y, Is.GreaterThanOrEqualTo(ground), $"{kind} {i} 높이");
                        Assert.That(SoftParticleRules.Alpha(buf[i]), Is.InRange(0f, 1f), $"{kind} {i} 불투명도");
                        Assert.That(SoftParticleRules.Size(buf[i]), Is.GreaterThan(0f), $"{kind} {i} 크기");
                    }
                    Assert.That(alive, Is.False, $"{kind} {i} 사라짐");
                    Assert.That(SoftParticleRules.Alpha(buf[i]), Is.EqualTo(0f).Within(1e-4f), $"{kind} {i} 끝 불투명도");
                }
            }
        }

        [Test]
        public void 핏방울은_때린_방향으로_쏠린다()
        {
            foreach (var kind in new[] { FxKind.Hit, FxKind.Heavy })
                foreach (var dir in new[] { new float2(1, 0), new float2(0, -1), new float2(-3, 3) })
                {
                    var buf = new SoftParticle[64];
                    int n = SoftParticleRules.Emit(kind, 11, float3.zero, dir, 1f, buf, 0);
                    int blood = SoftParticleRules.Layers(kind)[0].Count;   // 두 번째 겹이 핏방울
                    float2 sum = 0f;
                    for (int i = blood; i < n; i++) sum += buf[i].Vel.xz;
                    Assert.That(math.dot(sum / (n - blood), math.normalize(dir)), Is.GreaterThan(0f), $"{kind} {dir}");
                }
        }

        [Test]
        public void 전투_먼지는_아무리_겹쳐도_농도_상한을_크게_넘지_않는다()
        {
            var one = new DustDensity();
            var at = new float2(-37.3f, 12.9f);
            one.Add(at, 1f, 0.36f);
            Assert.That(one.Scale(at), Is.EqualTo(1f), "하나는 그대로");

            // 무거운 맞음 60번이 반경 2m 안에 몰림
            var buf = new SoftParticle[2000]; int n = 0;
            for (uint s = 0; s < 60; s++) n = SoftParticleRules.Emit(FxKind.Heavy, s, new float3(at.x + s % 5 * 0.5f, 0, at.y + s / 5 % 4 * 0.5f), new float2(1, 0), 1f, buf, n);
            for (int i = 0; i < n; i++) SoftParticleRules.Step(ref buf[i], 0.15f);
            var before = new DustDensity(); var after = new DustDensity();
            for (int i = 0; i < n; i++) if (buf[i].Thin != 0) before.Add(buf[i].Pos.xz, SoftParticleRules.Size(buf[i]), SoftParticleRules.Alpha(buf[i]));
            for (int i = 0; i < n; i++) if (buf[i].Thin != 0) after.Add(buf[i].Pos.xz, SoftParticleRules.Size(buf[i]), SoftParticleRules.Alpha(buf[i]) * before.Scale(buf[i].Pos.xz));
            float hiBefore = 0f, hiAfter = 0f;
            for (float x = -4f; x <= 6f; x += 0.5f)
                for (float y = -4f; y <= 6f; y += 0.5f)
                {
                    hiBefore = math.max(hiBefore, before.At(at + new float2(x, y))); hiAfter = math.max(hiAfter, after.At(at + new float2(x, y)));
                }
            Assert.That(hiBefore, Is.GreaterThan(DustDensity.Limit * 2f), "상한이 없으면 짙다");
            Assert.That(hiAfter, Is.LessThan(DustDensity.Limit * 1.5f), "상한을 두면 옅다 (옆 칸과 섞어 읽어 조금은 넘는다)");
        }

        [Test]
        public void 농도_상한은_먼지에만_걸리고_건물_먼지는_빠진다()
        {
            foreach (var kind in Kinds)
            {
                var buf = new SoftParticle[64];
                int n = SoftParticleRules.Emit(kind, 5, float3.zero, new float2(1, 0), 1f, buf, 0);
                bool building = kind == FxKind.Collapse || kind == FxKind.Done || kind == FxKind.Build;
                for (int i = 0; i < n; i++) Assert.That(buf[i].Thin != 0, Is.EqualTo(!building && buf[i].Shape == 0), $"{kind} {i}");
            }
        }

        [Test]
        public void 입자_계층은_상한을_지키고_시간이_지나면_빈다()
        {
            Assert.That(FxEffects.SoftMode, Is.True, "기본으로 켜짐 (사용자 결정 2026-12-24)");
            using var soft = new SoftParticles();
            Assert.That(soft.Ready, Is.True, "셰이더 읽힘");
            Assert.That(soft.Emit(FxKind.Hit, float3.zero, new float2(1, 0), 1f), Is.True);
            Assert.That(soft.Active, Is.EqualTo(SoftParticleRules.CountOf(FxKind.Hit)));
            for (int i = 0; i < 1000; i++) soft.Emit(FxKind.Hit, float3.zero, new float2(1, 0), 1f);
            Assert.That(soft.Active, Is.EqualTo(SoftParticles.MaxParticles));
            Assert.That(soft.Emit(FxKind.Hit, float3.zero, float2.zero, 1f), Is.False, "가득 차면 버림");
            Assert.That(soft.Draw(), Is.EqualTo(SoftParticles.MaxParticles), "가득 찬 채로 그림 (Burst 그리기 준비)");
            soft.Update(0.3f);
            Assert.That(soft.Active, Is.GreaterThan(0), "아직 떠 있음");
            soft.Update(5f);
            Assert.That(soft.Active, Is.EqualTo(0));
        }
    }
}
