using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// HUD 설명 상자 (마우스를 올린 버튼): 굵은 이름 + 단축키, 자원 소모량(아이콘·모자라면 빨강), 짧은 설명 줄.
    /// 버튼에는 아이콘·이름·단축키만 두고 비용·설명은 여기로 옮겨 패널을 정돈한다 (사용자 요청 2026-12-17).
    /// </summary>
    public sealed class HudTip
    {
        public string Title;
        public string Key;
        public Cost? Cost;
        public string CostSuffix;   // "칸당" 등 비용 뒤에 붙는 말
        public readonly List<string> Lines = new();

        public HudTip(string title, string key = null) { Title = title; Key = key; }
        public HudTip Line(string text) { if (!string.IsNullOrEmpty(text)) Lines.Add(text); return this; }
        public HudTip WithCost(Cost cost, string suffix = null) { Cost = cost; CostSuffix = suffix; return this; }

        /// <summary>시험·미리보기용 한 줄 글 ("이름 (키) · 식량 60 · 나무 30 · 설명…").</summary>
        public override string ToString()
        {
            var parts = new List<string> { Key != null ? $"{Title} ({Key})" : Title };
            if (Cost is { } c) parts.Add((CostSuffix != null ? CostSuffix + " " : "") + c);
            parts.AddRange(Lines);
            return string.Join(" · ", parts);
        }

        // ── 내용 만들기 (게임 데이터에서만, 지어낸 수치 없음) ──

        public static HudTip ForBuilding(BuildingType b, string key)
        {
            var t = new HudTip(b.Name, key).WithCost(b.Cost).Line(Lang.F($"짓는 시간 {b.BuildSeconds:0}초"));
            if (b.FoodPerSecond > 0f) t.Line(Lang.F($"식량 생산 초당 {b.FoodPerSecond:0.##}"));
            if (b.WoodPerSecond > 0f) t.Line(Lang.F($"나무 생산 초당 {b.WoodPerSecond:0.##} · 숲 가까이에만"));
            if (b.StonePerSecond > 0f) t.Line(Lang.F($"돌 생산 초당 {b.StonePerSecond:0.##} · 산 가까이에만"));
            if (b.Kind == BuildingKind.Lodge) t.Line(Lang.F($"숙소 수만큼 건물을 동시에 지음 (최대 {EconomyRules.MaxLodges}개)"));
            if (b.Kind == BuildingKind.CommandCenter) t.Line(Lang.F($"병사에게서 받는 피해 ×{SiegeRules.CommandCenterTaken:0.##}"));   // 완성된 뒤, 공성 병기는 그대로
            if (b.Capacity > 0f) t.Line(Lang.F($"식량 보유량 +{b.Capacity:0}"));
            float supply = EconomyRules.SupplyRadiusOf(b.Kind, 1);   // 성은 목책 반경에서 나온다 (증설하면 넓어짐)
            if (supply > 0f) t.Line(Lang.F($"보급 범위 {supply:0}m"));
            if (b.MinMountainLevel > 0) t.Line(Lang.F($"고지(높이 {b.MinMountainLevel}단 이상)에만 지을 수 있음"));
            if (EconomyRules.IsFort(b.Kind)) t.Line(Lang.F($"목책 안 병력이 받는 피해 ×{b.GarrisonDamageTaken:0.##} ({EconomyRules.Fortress(1).Garrison}기까지)"));
            if (b.Kind == BuildingKind.PlainFort) t.Line(Lang.F($"목책 안 밭 생산 ×{EconomyRules.PlainFortFarmBonus:0.#}"));
            return t;
        }

        public static HudTip ForUnit(UnitType u, string key)
        {
            var s = u.Stats;
            int batch = EconomyRules.BatchCount(u);
            var t = new HudTip(batch > 1 ? $"{u.Name} ×{batch}" : u.Name, key).WithCost(EconomyRules.BatchPrice(u))
                .Line(batch > 1 ? Lang.F($"한 번에 {batch}기 · 훈련 시간 {EconomyRules.UnitCost(u).Seconds:0}초") : Lang.F($"훈련 시간 {EconomyRules.UnitCost(u).Seconds:0}초"))
                .Line(Lang.F($"체력 {s.MaxHp} · 공격 {s.Damage:0.#}") + (s.IsRanged ? Lang.F($" · 사거리 {s.AttackRange:0}m") : ""));
            if (!string.IsNullOrEmpty(u.Strength)) t.Line(Lang.F($"<color=#9be08a>강함:</color> {u.Strength}"));
            if (!string.IsNullOrEmpty(u.Weakness)) t.Line(Lang.F($"<color=#f08a7a>약함:</color> {u.Weakness}"));
            return t;
        }

        /// <summary>
        /// 한 줄 글을 칸 너비에 맞춰 그린다: 넘치면 글자 크기를 줄이고(원래의 70% 까지), 그래도 넘치면 끝을 "…" 로.
        /// 버튼 글자가 두 줄로 쪼개지거나 잘리던 문제(사용자 "글자가 짤리네") 대응.
        /// </summary>
        static readonly Dictionary<GUIStyle, GUIStyle> _fitStyles = new();

        public static void FitLabel(Rect r, string text, GUIStyle style)
        {
            if (!_fitStyles.TryGetValue(style, out var fitted))
                _fitStyles[style] = fitted = new GUIStyle(style) { wordWrap = false, clipping = TextClipping.Overflow };
            int size = style.fontSize > 0 ? style.fontSize : 12, min = Mathf.Max(8, Mathf.RoundToInt(size * 0.7f));
            fitted.fontSize = size;
            var content = new GUIContent(text);
            while (fitted.fontSize > min && fitted.CalcSize(content).x > r.width) fitted.fontSize--;
            if (fitted.CalcSize(content).x > r.width)
            {
                string t = text;
                while (t.Length > 1 && fitted.CalcSize(new GUIContent(t + "…")).x > r.width) t = t.Substring(0, t.Length - 1);
                content = new GUIContent(t + "…");
            }
            GUI.Label(r, content, fitted);
        }

        // ── 그리기 ──

        static GUIStyle _title, _body, _cost;
        static Texture2D _white;

        /// <summary>
        /// 설명 상자를 그린다. anchor(버튼이 있는 패널) 위쪽에 붙이고, 가로는 마우스 가까이, 화면 밖으로 나가지 않게.
        /// economy 가 있으면 모자란 자원은 빨강.
        /// </summary>
        public static void Draw(HudTip tip, Rect anchor, Vector2 mouse, float scale, TeamEconomy economy)
        {
            if (tip == null) return;
            Styles(scale);
            float pad = 8f * scale, width = 280f * scale, inner = width - 2f * pad;
            string title = tip.Key != null ? $"<b>{tip.Title}</b>  <color=#c8c090>({tip.Key})</color>" : $"<b>{tip.Title}</b>";
            float h = pad + _title.CalcHeight(new GUIContent(title), inner);
            float costH = tip.Cost != null ? 22f * scale : 0f;
            h += costH;
            var lineHeights = new List<float>();
            foreach (var l in tip.Lines) { float lh = _body.CalcHeight(new GUIContent(l), inner); lineHeights.Add(lh); h += lh; }
            h += pad;

            float x = Mathf.Clamp(mouse.x - width * 0.5f, 4f, GameHud.ScreenWidth - width - 4f);
            float y = anchor.y - h - 6f * scale;
            if (y < 34f * scale) y = Mathf.Min(anchor.yMax + 6f * scale, GameHud.ScreenHeight - h - 4f);   // 위가 모자라면 아래로
            var box = new Rect(x, y, width, h);

            var old = GUI.color;
            GUI.color = new Color(0.03f, 0.03f, 0.025f, 0.94f);
            GUI.DrawTexture(box, _white);
            GUI.color = new Color(0.78f, 0.66f, 0.38f, 0.9f);   // 금빛 테두리
            float t = Mathf.Max(1f, 1.5f * scale);
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, t), _white);
            GUI.DrawTexture(new Rect(box.x, box.yMax - t, box.width, t), _white);
            GUI.DrawTexture(new Rect(box.x, box.y, t, box.height), _white);
            GUI.DrawTexture(new Rect(box.xMax - t, box.y, t, box.height), _white);
            GUI.color = old;

            float cy = box.y + pad;
            float th = _title.CalcHeight(new GUIContent(title), inner);
            GUI.Label(new Rect(box.x + pad, cy, inner, th), title, _title);
            cy += th;
            if (tip.Cost is { } c)
            {
                float cx = box.x + pad, icon = 18f * scale;
                if (tip.CostSuffix != null)
                {
                    var size = _body.CalcSize(new GUIContent(tip.CostSuffix));
                    GUI.Label(new Rect(cx, cy + 1f * scale, size.x, icon), tip.CostSuffix, _cost);
                    cx += size.x + 4f * scale;
                }
                bool any = false;
                void Part(Texture2D tex, float need, float have)
                {
                    if (need <= 0f) return;
                    any = true;
                    GUI.DrawTexture(new Rect(cx, cy + 1f * scale, icon, icon), tex);
                    string text = need > have ? $"<color=#ff7060>{need:0}</color>" : $"{need:0}";
                    var size = _body.CalcSize(new GUIContent($"{need:0}"));
                    GUI.Label(new Rect(cx + icon + 3f * scale, cy + 1f * scale, size.x + 4f, icon), text, _cost);
                    cx += icon + size.x + 14f * scale;
                }
                Part(HudIcons.Food, c.Food, economy?.Food ?? float.MaxValue);
                Part(HudIcons.Wood, c.Wood, economy?.Wood ?? float.MaxValue);
                Part(HudIcons.Stone, c.Stone, economy?.Stone ?? float.MaxValue);
                if (!any) GUI.Label(new Rect(cx, cy + 1f * scale, inner, icon), Lang.T("비용 없음"), _cost);
                cy += costH;
            }
            for (int i = 0; i < tip.Lines.Count; i++)
            {
                GUI.Label(new Rect(box.x + pad, cy, inner, lineHeights[i]), tip.Lines[i], _body);
                cy += lineHeights[i];
            }
        }

        static float _styleScale = -1f;
        static void Styles(float scale)
        {
            if (_white == null) _white = Texture2D.whiteTexture;
            if (_title != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(17f * scale), richText = true, wordWrap = true };
            _title.normal.textColor = new Color(1f, 0.93f, 0.75f);
            _body = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(14f * scale), richText = true, wordWrap = true };
            _body.normal.textColor = new Color(0.88f, 0.88f, 0.84f);
            _cost = new GUIStyle(_body) { wordWrap = false, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow };   // 비용 줄은 칸이 낮아 작은 화면에서 숫자 아래가 잘렸다
        }
    }
}
