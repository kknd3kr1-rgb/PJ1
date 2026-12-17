using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 진형 아이콘 (graphics-plan 5단계, 2026-12-17). 그림을 따로 그리지 않고 시뮬레이션의 진형 계산(<see cref="Formation.Slots"/>·<see cref="Formation.Assign"/>)으로
    /// 근접 40 · 궁병 30 · 기병 20 의 자리를 구해 점으로 찍는다 → 진형 규칙이 바뀌면 아이콘도 저절로 따라간다.
    /// 점 색은 부대 카드와 같다 (근접 흰색 · 궁병 초록 · 기병 금색), 위쪽이 진행 방향.
    /// </summary>
    public static class FormationIcons
    {
        public const int Size = 64;
        private const int Melee = 40, Ranged = 30, Cavalry = 20;   // 90명: 어린진(약 25명 덩어리)이 방진과 구분되게
        private static readonly Color MeleeColor = new(0.91f, 0.91f, 0.88f), RangedColor = new(0.62f, 0.85f, 0.54f), CavalryColor = new(0.91f, 0.78f, 0.38f);
        private static readonly Color Edge = new(0.08f, 0.07f, 0.05f, 1f);
        private static readonly Dictionary<FormationKind, Texture2D> _cache = new();

        public static Texture2D Of(FormationKind kind)
        {
            if (_cache.TryGetValue(kind, out var tex) && tex != null) return tex;
            return _cache[kind] = Draw(kind);
        }

        private static Texture2D Draw(FormationKind kind)
        {
            var roles = Enumerable.Repeat(FormationRole.Melee, Melee).Concat(Enumerable.Repeat(FormationRole.Ranged, Ranged))
                .Concat(Enumerable.Repeat(FormationRole.Cavalry, Cavalry)).ToList();
            var forward = new float2(0, 1);
            var slots = Formation.Slots(kind, roles.Count, 1f, forward);
            var assign = Formation.Assign(kind, slots, roles, slots, forward, 1f);

            // 맞춤: 가로세로 비를 지키며 가운데 54픽셀 안에
            float2 min = new(float.MaxValue), max = new(float.MinValue);
            foreach (var s in slots) { min = math.min(min, s); max = math.max(max, s); }
            float span = math.max(math.cmax(max - min), 1f);
            float scale = 50f / span;
            float dot = math.clamp(scale * 0.42f, 1.8f, 4.2f);
            float2 center = (min + max) * 0.5f;

            var px = new Color[Size * Size];
            var dots = new List<(float2 At, Color Color)>();
            for (int i = 0; i < roles.Count; i++)
            {
                var c = roles[i] switch { FormationRole.Ranged => RangedColor, FormationRole.Cavalry => CavalryColor, _ => MeleeColor };
                dots.Add(((slots[assign[i]] - center) * scale + Size * 0.5f, c));
            }
            // 테두리 먼저, 그 위에 점 (가장자리를 부드럽게)
            foreach (var pass in new[] { 0, 1 })
                foreach (var (at, color) in dots)
                {
                    float r = pass == 0 ? dot + 1.2f : dot;
                    var col = pass == 0 ? Edge : color;
                    for (int y = (int)(at.y - r - 1); y <= (int)(at.y + r + 1); y++)
                        for (int x = (int)(at.x - r - 1); x <= (int)(at.x + r + 1); x++)
                        {
                            if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                            float a = math.saturate(r + 0.5f - math.distance(new float2(x + 0.5f, y + 0.5f), at));
                            if (a <= 0f) continue;
                            ref var p = ref px[y * Size + x];
                            p = Color.Lerp(p, col, a);
                            p.a = math.max(p.a, a);
                        }
                }
            // 진행 방향 표시: 위쪽 가운데 작은 삼각
            for (int y = 0; y < 4; y++)
                for (int x = -3 + y; x <= 3 - y; x++)
                    px[(Size - 4 + y) * Size + Size / 2 + x] = new Color(0.95f, 0.95f, 0.95f, 0.9f);

            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = $"PJ1 Formation {kind}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(px);
            tex.Apply(false, false);   // 미리보기 그림으로 저장할 수 있게 읽기 가능 유지 (64×64 × 7장)
            return tex;
        }
    }
}
