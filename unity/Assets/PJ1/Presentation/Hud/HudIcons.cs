using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// HUD 아이콘 (스킬 칸·자원). 그림 파일 없이 코드로 그린다: 도형마다 거리 함수(SDF)로 테두리를 부드럽게 칠하고,
    /// 어두운 외곽선 + 위쪽 밝은 면으로 작은 크기에서도 모양이 또렷하게 한다. 처음 요청할 때 한 번 만들어 둔다.
    /// 쓰는 법: GUI.DrawTexture(rect, HudIcons.Food) / HudIcons.Skill(kind) / HudIcons.DrawAutoMark(rect).
    /// </summary>
    public static class HudIcons
    {
        public const int Size = 64;

        private static Texture2D _food, _wood, _stone, _auto, _blank;
        private static readonly Dictionary<SkillKind, Texture2D> _skills = new();

        private static readonly Color Outline = new(0.12f, 0.09f, 0.06f, 1f);

        /// <summary>식량: 밀 이삭 다발.</summary>
        public static Texture2D Food => _food ??= DrawFood();

        /// <summary>나무: 통나무 (나이테가 보이는 단면 + 껍질).</summary>
        public static Texture2D Wood => _wood ??= DrawWood();

        /// <summary>돌: 각진 바위 덩어리.</summary>
        public static Texture2D Stone => _stone ??= DrawStone();

        /// <summary>자동 사용 표시: 초록 둥근 화살표 (칸 오른쪽 위에 작게).</summary>
        public static Texture2D AutoMark => _auto ??= DrawAuto();

        /// <summary>스킬 아이콘. 그림이 없는 스킬은 빈 칸 (투명).</summary>
        public static Texture2D Skill(SkillKind kind)
        {
            if (_skills.TryGetValue(kind, out var tex)) return tex;
            tex = kind switch
            {
                SkillKind.Patrol => DrawPatrol(),
                _ => _blank ??= new Canvas().ToTexture("PJ1 Icon Blank"),
            };
            _skills[kind] = tex;
            return tex;
        }

        /// <summary>칸 오른쪽 위 모서리에 자동 사용 표시를 그린다 (칸 크기의 40%).</summary>
        public static void DrawAutoMark(Rect cell)
        {
            float s = math.min(cell.width, cell.height) * 0.4f;
            GUI.DrawTexture(new Rect(cell.xMax - s - 2f, cell.yMin + 2f, s, s), AutoMark);
        }

        // ---------------- 그림 ----------------

        private static Texture2D DrawFood()
        {
            var c = new Canvas();
            var stalk = new Color(0.72f, 0.58f, 0.25f);
            var grain = new Color(0.93f, 0.76f, 0.32f);
            var tie = new Color(0.55f, 0.3f, 0.18f);
            // 줄기 세 가닥 (아래에서 모여 위로 벌어짐)
            float2 root = new(32, 6);
            float2[] tops = { new(18, 44), new(32, 50), new(46, 44) };
            foreach (var t in tops) c.Shape(p => Sdf.Segment(p, root, t) - 1.6f, stalk);
            // 이삭: 줄기 끝 쪽에 낟알 타원을 양쪽으로
            foreach (var t in tops)
            {
                float2 dir = math.normalize(t - root), side = new(-dir.y, dir.x);
                for (int k = 0; k < 4; k++)
                {
                    float2 at = t - dir * (k * 5.5f);
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float2 center = at + side * (sgn * 3.2f);
                        float ang = math.atan2(dir.y, dir.x) + sgn * 0.5f;
                        c.Shape(p => Sdf.Ellipse(p, center, ang, 3.6f, 2.1f), grain);
                    }
                }
                float2 tip = t + dir * 3f;
                c.Shape(p => Sdf.Ellipse(p, tip, math.atan2(dir.y, dir.x), 3.4f, 2f), grain);
            }
            // 묶은 끈
            c.Shape(p => Sdf.Box(p, new float2(32, 20), new float2(7.5f, 2.4f)), tie);
            return c.ToTexture("PJ1 Icon Food");
        }

        private static Texture2D DrawWood()
        {
            var c = new Canvas();
            var bark = new Color(0.45f, 0.29f, 0.16f);
            var barkDark = new Color(0.33f, 0.2f, 0.11f);
            var cut = new Color(0.86f, 0.68f, 0.42f);
            var ring = new Color(0.66f, 0.47f, 0.26f);
            float ang = 0.35f;
            float2 a = new(14, 22), b = new(46, 40);   // 통나무 축 (왼쪽 아래 → 오른쪽 위)
            c.Shape(p => Sdf.Segment(p, a, b) - 11f, bark);
            // 껍질 결 (축 방향 줄 몇 개)
            float2 dir = math.normalize(b - a), side = new(-dir.y, dir.x);
            for (int k = -1; k <= 1; k++)
            {
                float2 o = side * (k * 5f);
                c.Shape(p => Sdf.Segment(p, a + o + dir * 4f, b + o - dir * 10f) - 0.7f, barkDark, outline: false);
            }
            // 오른쪽 위 단면 (타원) + 나이테
            c.Shape(p => Sdf.Ellipse(p, b, ang + math.PI / 2f, 11f, 8f), cut);
            c.Shape(p => math.abs(Sdf.Ellipse(p, b, ang + math.PI / 2f, 7f, 5f)) - 0.7f, ring, outline: false);
            c.Shape(p => math.abs(Sdf.Ellipse(p, b, ang + math.PI / 2f, 3.5f, 2.5f)) - 0.7f, ring, outline: false);
            return c.ToTexture("PJ1 Icon Wood");
        }

        private static Texture2D DrawStone()
        {
            var c = new Canvas();
            var rock = new Color(0.58f, 0.58f, 0.6f);
            var rockDark = new Color(0.42f, 0.42f, 0.45f);
            var rockLight = new Color(0.74f, 0.74f, 0.76f);
            // 뒤 작은 돌, 앞 큰 돌 (볼록 다각형)
            float2[] back = { new(36, 14), new(56, 16), new(58, 30), new(48, 38), new(38, 32) };
            float2[] front = { new(8, 10), new(40, 8), new(46, 24), new(36, 42), new(18, 44), new(6, 28) };
            c.Shape(p => Sdf.Polygon(p, back), rockDark);
            c.Shape(p => Sdf.Polygon(p, front), rock);
            // 윗면 밝은 면
            float2[] top = { new(18, 44), new(36, 42), new(32, 32), new(16, 34) };
            c.Shape(p => Sdf.Polygon(p, top), rockLight, outline: false);
            return c.ToTexture("PJ1 Icon Stone");
        }

        /// <summary>순찰: 두 깃발 사이를 오가는 화살표 두 개 (위 →, 아래 ←).</summary>
        private static Texture2D DrawPatrol()
        {
            var c = new Canvas();
            var pole = new Color(0.4f, 0.3f, 0.2f);
            var flag = new Color(0.25f, 0.5f, 0.95f);
            var arrow = new Color(0.95f, 0.9f, 0.75f);
            foreach (float x in new[] { 12f, 52f })
            {
                float px = x;
                c.Shape(p => Sdf.Segment(p, new float2(px, 8), new float2(px, 52)) - 1.6f, pole);
                float2[] f = { new(px, 52), new(px, 40), new(px + (px < 32 ? 12 : -12), 46) };
                c.Shape(p => Sdf.Polygon(p, f), flag);
            }
            // 위: 오른쪽으로, 아래: 왼쪽으로 가는 화살표 (오간다)
            c.Shape(p => Sdf.Segment(p, new float2(19, 34), new float2(40, 34)) - 2.2f, arrow);
            c.Shape(p => Sdf.Segment(p, new float2(24, 20), new float2(45, 20)) - 2.2f, arrow);
            float2[] headR = { new(47, 34), new(38, 41), new(38, 27) };
            float2[] headL = { new(17, 20), new(26, 27), new(26, 13) };
            c.Shape(p => Sdf.Polygon(p, headR), arrow);
            c.Shape(p => Sdf.Polygon(p, headL), arrow);
            return c.ToTexture("PJ1 Icon Patrol");
        }

        /// <summary>자동 표시: 초록 원 안의 둥근 화살표.</summary>
        private static Texture2D DrawAuto()
        {
            var c = new Canvas();
            var green = new Color(0.25f, 0.75f, 0.3f);
            var white = new Color(0.95f, 1f, 0.95f);
            c.Shape(p => Sdf.Circle(p, new float2(32, 32), 28f), green);
            c.Shape(p => math.abs(Sdf.Circle(p, new float2(32, 32), 15f)) - 3.5f, white, outline: false,
                    clip: p => !(p.x > 32f && p.y > 32f));   // 오른쪽 위 1/4 비움
            float2[] head = { new(32, 56), new(32, 37), new(44, 47) };
            c.Shape(p => Sdf.Polygon(p, head) - 0.5f, white, outline: false);
            return c.ToTexture("PJ1 Icon Auto");
        }

        // ---------------- 그리기 도구 ----------------

        /// <summary>64×64 RGBA 캔버스 (y 위쪽). 도형을 차례로 덮어 칠한다.</summary>
        private sealed class Canvas
        {
            private readonly Color[] _px = new Color[Size * Size];

            /// <summary>
            /// 거리 함수 sdf(p) &lt; 0 인 곳을 color 로 칠한다 (가장자리 1px 부드럽게).
            /// outline: 바깥 1.6px 어두운 테두리. 위쪽은 조금 밝게, 아래쪽은 조금 어둡게 (빛이 위에서).
            /// clip: false 를 돌려주는 곳은 칠하지 않는다.
            /// </summary>
            public void Shape(Func<float2, float> sdf, Color color, bool outline = true, Func<float2, bool> clip = null)
            {
                const float edge = 1.6f;
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        var p = new float2(x + 0.5f, y + 0.5f);
                        if (clip != null && !clip(p)) continue;
                        float d = sdf(p);
                        if (d > edge + 1f) continue;
                        int i = y * Size + x;
                        if (outline)
                        {
                            float oa = math.saturate(edge + 0.5f - d);
                            Blend(i, Outline, oa);
                        }
                        float fa = math.saturate(0.5f - d);
                        if (fa <= 0f) continue;
                        float shade = 0.85f + 0.3f * (y / (float)Size);   // 위가 밝게
                        var c = new Color(color.r * shade, color.g * shade, color.b * shade, color.a);
                        Blend(i, c, fa * color.a);
                    }
            }

            private void Blend(int i, Color c, float a)
            {
                var dst = _px[i];
                float outA = a + dst.a * (1f - a);
                if (outA <= 1e-4f) return;
                _px[i] = new Color(
                    (c.r * a + dst.r * dst.a * (1f - a)) / outA,
                    (c.g * a + dst.g * dst.a * (1f - a)) / outA,
                    (c.b * a + dst.b * dst.a * (1f - a)) / outA,
                    outA);
            }

            public Texture2D ToTexture(string name)
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false)
                { name = name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels(_px);
                tex.Apply(true, false);   // 작아서 읽기 가능하게 둔다 (미리보기 PNG 저장용)
                return tex;
            }
        }

        /// <summary>2D 거리 함수 (밖 +, 안 −, 단위 px).</summary>
        private static class Sdf
        {
            public static float Circle(float2 p, float2 c, float r) => math.length(p - c) - r;

            public static float Segment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a, ba = b - a;
                float h = math.saturate(math.dot(pa, ba) / math.dot(ba, ba));
                return math.length(pa - ba * h);
            }

            public static float Box(float2 p, float2 c, float2 half)
            {
                float2 d = math.abs(p - c) - half;
                return math.length(math.max(d, 0f)) + math.min(math.max(d.x, d.y), 0f);
            }

            /// <summary>회전한 타원 (근사: 축을 늘린 원 거리 × 짧은 반지름).</summary>
            public static float Ellipse(float2 p, float2 c, float angle, float ra, float rb)
            {
                float s = math.sin(angle), co = math.cos(angle);
                float2 q = p - c;
                q = new float2(q.x * co + q.y * s, -q.x * s + q.y * co);
                return (math.length(q / new float2(ra, rb)) - 1f) * math.min(ra, rb);
            }

            /// <summary>단순 다각형 (꼭짓점 순서 무관, 짝홀 규칙).</summary>
            public static float Polygon(float2 p, float2[] v)
            {
                float d = math.dot(p - v[0], p - v[0]);
                float sign = 1f;
                for (int i = 0, j = v.Length - 1; i < v.Length; j = i, i++)
                {
                    float2 e = v[j] - v[i], w = p - v[i];
                    float2 b = w - e * math.saturate(math.dot(w, e) / math.dot(e, e));
                    d = math.min(d, math.dot(b, b));
                    bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w.y > e.y * w.x;
                    if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) sign = -sign;
                }
                return sign * math.sqrt(d);
            }
        }
    }
}
