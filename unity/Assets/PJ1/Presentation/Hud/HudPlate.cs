using System.Collections.Generic;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 잘 바뀌지 않는 네모 칠하기 여러 번을 그림 한 장으로 묶는다 (부대 카드 줄 1ms 이하, 2026-12-27).
    /// 화면 픽셀 자리에 맞춰 만들어 하나씩 칠한 것과 같은 모습이다. 자리·색·상태(key)가 같으면 만들어 둔 그림을 다시 쓴다.
    /// 첫 칠은 불투명해야 한다.
    /// </summary>
    public static class HudPlate
    {
        const int Max = 64;
        static readonly Dictionary<(Rect, Color, float, int), (Texture2D Tex, Rect At)> _plates = new();
        static readonly List<(Rect R, Color C)> _fills = new();
        static bool _bake;
        static Rect _area;

        public static bool TryDraw((Rect, Color, float, int) key)
        {
            if (!_plates.TryGetValue(key, out var p) || p.Tex == null) return false;
            GUI.DrawTexture(p.At, p.Tex);
            return true;
        }

        /// <summary>칠하기를 모으기 시작한다. bake 가 거짓이면 모으지 않고 바로 칠한다.</summary>
        public static void Begin(bool bake, Rect area)
        {
            _bake = bake;
            _area = area;
            _fills.Clear();
        }

        public static void Fill(Rect r, Color c)
        {
            if (_bake) _fills.Add((r, c));
            else SquadCardView.Fill(r, c);
        }

        public static void End((Rect, Color, float, int) key)
        {
            if (!_bake) return;
            if (_plates.Count >= Max) Clear();   // 화면 크기나 고름이 자주 바뀌어 쌓이면 비운다
            var (x0, x1) = Pixels(_area.xMin, _area.xMax);
            var (y0, y1) = Pixels(_area.yMin, _area.yMax);
            int w = Mathf.Max(1, x1 - x0), h = Mathf.Max(1, y1 - y0);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "PJ1 Hud Plate", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels(Compose(_fills, x0, y0, w, h));
            tex.Apply(false, true);
            var p = (tex, new Rect(x0, y0, w, h));
            _plates[key] = p;
            GUI.DrawTexture(p.Item2, tex);
        }

        /// <summary>가운데가 구간 안에 드는 픽셀들 [from, to).</summary>
        public static (int From, int To) Pixels(float min, float max) => (Mathf.CeilToInt(min - 0.5f), Mathf.CeilToInt(max - 0.5f));

        /// <summary>칠을 차례로 겹친 색 (텍스처 순서: 맨 아랫줄부터).</summary>
        public static Color[] Compose(IReadOnlyList<(Rect R, Color C)> fills, int x0, int y0, int w, int h)
        {
            var px = new Color[w * h];
            foreach (var (r, c) in fills)
            {
                var (fx, tx) = Pixels(r.xMin, r.xMax);
                var (fy, ty) = Pixels(r.yMin, r.yMax);
                for (int y = Mathf.Max(fy, y0); y < Mathf.Min(ty, y0 + h); y++)
                    for (int x = Mathf.Max(fx, x0); x < Mathf.Min(tx, x0 + w); x++)
                    {
                        int i = (h - 1 - (y - y0)) * w + x - x0;
                        var under = px[i];
                        var o = Color.Lerp(under, c, c.a);
                        o.a = c.a + under.a * (1f - c.a);
                        px[i] = o;
                    }
            }
            return px;
        }

        static void Clear()
        {
            foreach (var p in _plates.Values)
                if (p.Tex != null) { if (Application.isPlaying) Object.Destroy(p.Tex); else Object.DestroyImmediate(p.Tex); }
            _plates.Clear();
        }
    }
}
