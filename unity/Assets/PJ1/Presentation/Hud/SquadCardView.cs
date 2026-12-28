using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Entities;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>부대 카드 한 장에 그릴 내용.</summary>
    public struct SquadCard
    {
        public string Title;          // "F1", "대기"
        public string Name;           // 프리셋 이름 (없으면 null)
        public UnitType Lead;         // 대표 병종 (가장 많은 병종), 비었으면 null
        public int Count, Capacity;   // 남은 수 / 정원 (정원 0 이면 남은 수만)
        public float Health;          // 부대 체력 0~1 (살아 있는 병사 체력 합 ÷ 최대 체력 합), 음수면 막대 없음
        public float Food;            // 식량 0~1, 음수면 막대 없음
        public FormationKind? Formation;
        public bool Selected, Starving, InCombat;
        public float Changing;        // 고름이 막 바뀌었으면 1 → 0 (CardGlow), 0 이면 다 바뀜
        public float RearHit;         // 뒤에서 맞은 뒤 테두리 주황 세기 1 → 0 (0.5초, RearHitMarks.SquadFlash)
        public int HillGuard;         // 언덕 지킴 보너스 자리에 있는 근접 병사 수 (UnitStrategy.HillGuard, 사용자 결정 2026-12-26)
        public bool HillFighting;     // 그 가운데 싸우는 병사가 있어 보너스가 실제로 걸리는 중
        public byte Starvation;       // 굶주림 단계 0·1·2 (Squad.StarvationStage, 사용자 결정 2026-12-18: 1단계 공격 속도 ×0.9, 2단계 ×0.8)

        /// <summary>표시할 굶주림 단계 (단계가 안 채워졌는데 굶주리면 1).</summary>
        public int Stage => Starvation > 0 ? Starvation : Starving ? 1 : 0;
    }

    /// <summary>
    /// 부대 카드 (graphics-plan 7단계 17번): 카드 한 장 = 부대 하나. 위에 대표 병종 초상(내 스킨 3D, <see cref="UnitIcons"/>),
    /// 오른쪽 위 F 번호, 왼쪽 위 진형 아이콘, 아래 "남은 수/정원"과 체력·식량 막대 두 줄.
    /// 테두리: 고름 금색, 굶주림 1단계 노랑·2단계 빨강 (초상 아래에 "굶주림"·"심한 굶주림" 띠). 교전 중이면 칼 표시, 언덕 지킴 보너스면 진형 아이콘 아래 방패(싸우는 중 금색, 준비 중 흐림). 병종별 인원은 마우스를 올린 설명 상자로.
    /// 부대 체력·교전은 <see cref="SquadCardCache"/> 가 몇 프레임마다 모아 둔다 (9부대 × 200기를 매 프레임 돌지 않게).
    /// </summary>
    public static class SquadCardView
    {
        static readonly Color Back = HudArt.Gui(new Color(0.13f, 0.115f, 0.095f, 0.96f)), EmptyBack = HudArt.Gui(new Color(0.1f, 0.095f, 0.085f, 0.8f));   // 선형 색 공간 보정 (패널 나무색과 맞춤)
        static readonly Color Edge = HudArt.Gui(new Color(0.42f, 0.34f, 0.2f)), Gold = new(0.98f, 0.78f, 0.3f), Red = new(0.92f, 0.28f, 0.22f);
        /// <summary>굶주림 단계 색: 1단계 노랑, 2단계 빨강 (주황은 후방 피격 표시).</summary>
        public static readonly Color Hunger1 = new(1f, 0.86f, 0.18f), Hunger2 = new(0.92f, 0.2f, 0.16f);
        public static Color HungerColor(int stage) => stage >= 2 ? Hunger2 : Hunger1;
        public static string HungerName(int stage) => stage >= 2 ? Lang.T("심한 굶주림") : Lang.T("굶주림");
        static GUIStyle _title, _count, _name, _empty, _hunger;
        static float _styleScale = -1f;
        static Texture2D _swords;

        public static void Draw(Rect r, in SquadCard c, float scale)
        {
            if (Event.current.type != EventType.Repaint) return;   // 누르는 자리는 부르는 쪽(GameHud)이 만든다
            Styles(scale);
            bool empty = c.Count == 0;
            // 테두리 색으로 칠하고 안쪽을 바탕색으로 (그리기 두 번)
            int stage = c.Stage;
            float on = c.Selected ? 1f - c.Changing : c.Changing;   // 고른 정도 0~1
            var edge = stage > 0 ? HungerColor(stage) : Color.Lerp(Edge, Gold, on);
            if (c.RearHit > 0f) edge = Color.Lerp(edge, HudArt.Gui(RearHitMarks.Orange), c.RearHit);   // 후방 피격 0.5초 주황
            float t = (stage > 0 || c.RearHit > 0f ? 2.5f : Mathf.Lerp(1.2f, 2.5f, on)) * scale;
            float pad = 3f * scale;
            var inner = new Rect(r.x + pad, r.y + pad, r.width - 2 * pad, r.height - 2 * pad);
            float barH = 4f * scale, gap = 2f * scale;
            bool food = c.Food >= 0f, health = c.Health >= 0f;
            int bars = empty ? 0 : (food ? 1 : 0) + (health ? 1 : 0);
            // 테두리·바탕·막대 바탕은 그림 한 장으로 (색이 프레임마다 바뀌는 후방 피격·막 고른 짧은 동안만 하나씩 칠한다)
            bool baked = c.RearHit <= 0f && c.Changing <= 0f;
            var key = (r, edge, t, (empty ? 8 : 0) + bars);
            if (!baked || !HudPlate.TryDraw(key))
            {
                HudPlate.Begin(baked, r);
                HudPlate.Fill(r, edge);
                HudPlate.Fill(new Rect(r.x + t, r.y + t, r.width - 2 * t, r.height - 2 * t), empty ? EmptyBack : Back);
                if (bars > 0)
                {
                    float total = bars * barH + (bars - 1) * gap;
                    HudPlate.Fill(new Rect(inner.x, inner.yMax - total, inner.width, total), new Color(0f, 0f, 0f, 0.65f));
                }
                HudPlate.End(key);
            }
            if (empty)
            {
                Text(new Rect(inner.x, inner.y - 1f * scale, inner.width, 18f * scale), c.Title, _title);
                Text(new Rect(inner.x, inner.y + 14f * scale, inner.width, inner.height - 14f * scale), Lang.T("비어 있음"), _empty);
                return;
            }
            float fi = 18f * scale;

            // 아래: 막대 두 줄, 그 위 "남은/정원"
            float y = inner.yMax;
            if (food) { y -= barH; Fill(new Rect(inner.x, y, inner.width * Mathf.Clamp01(c.Food), barH), new Color(0.95f, 0.78f, 0.25f)); y -= gap; }
            if (health) { y -= barH; Fill(new Rect(inner.x, y, inner.width * Mathf.Clamp01(c.Health), barH), HealthColor(c.Health)); y -= gap; }
            float countH = 17f * scale;
            y -= countH;

            // 세로 초상 카드: 대표 병종 초상이 카드 위쪽을 다 채우고, 번호·진형·인원을 그 위에 얹는다 (사용자 요청 2026-12-20)
            var pic = new Rect(inner.x, inner.y, inner.width, y + countH - inner.y);
            if (c.Lead != null && pic.height > 4f)
            {
                // 아이콘(96px, 정사각)은 둘레가 비어 있으므로 가운데를 칸 비율대로 잘라 크게 (말 탄 병종은 조금 덜 자른다)
                float kh = c.Lead.Stats.Mounted ? 0.62f : 0.66f, kw = kh * pic.width / pic.height;
                var uv = new Rect(0.5f - kw / 2f, 0.5f - kh / 2f + (c.Lead.Stats.Mounted ? 0.04f : 0.02f), kw, kh);
                GUI.DrawTextureWithTexCoords(pic, UnitIcons.For(c.Lead), uv);
            }
            Fill(new Rect(inner.x, y, inner.width, countH), new Color(0f, 0f, 0f, 0.55f));   // 인원 글자 바탕 (초상 위에서도 읽히게)
            Text(new Rect(inner.x, y, inner.width, countH), CountText(c.Count, c.Capacity), _count);
            // 오른쪽 위 F 번호, 왼쪽 위 진형 아이콘 (초상 위에)
            Text(new Rect(inner.x, inner.y - 1f * scale, inner.width - 2f * scale, 18f * scale), c.Title, _title);
            if (c.Formation is FormationKind f) GUI.DrawTexture(new Rect(inner.x, inner.y, fi, fi), FormationIcons.Of(f));
            if (c.HillGuard > 0)   // 진형 아이콘 바로 아래
            {
                float s = 19f * scale;
                DrawHillGuard(new Rect(inner.x, inner.y + fi, s, s), c.HillFighting);
            }
            if (stage > 0)   // 식량 막대 바로 위, 초상 아래쪽에 단계 띠
            {
                float hh = 14f * scale;
                var band = new Rect(inner.x, y - hh, inner.width, hh);
                Fill(band, new Color(0f, 0f, 0f, 0.72f));
                _hunger.normal.textColor = HungerColor(stage);
                Text(band, HungerName(stage), _hunger);
            }
            if (c.InCombat)
            {
                float s = 20f * scale;
                GUI.DrawTexture(new Rect(inner.xMax - s, inner.y + 15f * scale, s, s), Swords);
            }
            if (c.Selected && c.Changing > 0f) Fill(inner, new Color(1f, 0.92f, 0.7f, 0.3f * c.Changing));   // 막 고른 카드가 잠깐 밝아짐 (바뀌는 카드에만 그린다)
        }

        // "142/200" 글자를 매 프레임 새로 만들지 않게 (카드 줄 그리기 1ms 이하)
        static readonly Dictionary<(int, int), string> _countTexts = new();
        static Language _countLanguage;
        static string CountText(int count, int capacity)
        {
            if (_countLanguage != Lang.Current) { _countTexts.Clear(); _countLanguage = Lang.Current; }
            if (_countTexts.TryGetValue((count, capacity), out var t)) return t;
            if (_countTexts.Count > 4096) _countTexts.Clear();
            return _countTexts[(count, capacity)] = capacity > 0 ? $"{count}/{capacity}" : Lang.F($"{count}기");
        }

        /// <summary>마우스를 올린 카드의 설명: 이름·병종별 인원·체력·식량·진형.</summary>
        public static HudTip Tip(in SquadCard c, Squad squad)
        {
            var tip = new HudTip(string.IsNullOrEmpty(c.Name) ? c.Title : $"{c.Title} {c.Name}");
            if (c.Count == 0) return tip.Line(Lang.T("비어 있음 — 병영에서 훈련하면 여기로 들어옴"));
            if (squad != null)
            {
                var parts = new List<string>();
                foreach (var t in UnitCatalog.All)
                    if (squad.CountsByType.TryGetValue(t.Key, out int n) && n > 0)
                    {
                        string color = t.Stats.Mounted ? "#e8c860" : t.Stats.IsRanged ? "#9ed88a" : "#e8e8e0";
                        parts.Add($"<color={color}>{t.Name} {n}</color>");
                    }
                tip.Line(string.Join(" · ", parts));
            }
            tip.Line(c.Capacity > 0 ? Lang.F($"인원 {c.Count}/{c.Capacity}") : Lang.F($"인원 {c.Count}"));
            if (squad != null)   // 부대 숙련 (13-6 A): 단계마다 공격 +5%·받는 피해 −5%
                tip.Line(squad.Veterancy > 0
                    ? Lang.F($"<color=#ffd060>숙련 {squad.Veterancy}단계</color> — 공격 +{squad.Veterancy * 5}%, 받는 피해 −{squad.Veterancy * 5}% (처치 {squad.Kills}")
                      + (squad.Veterancy < SquadRules.MaxVeterancy ? Lang.F($", 다음 단계 {SquadRules.NextVeterancyKills(squad.Veterancy, squad.Count)})") : ")")
                    : Lang.F($"처치 {squad.Kills} — {SquadRules.NextVeterancyKills(0, squad.Count)} 처치하면 숙련 1단계"));
            if (c.Health >= 0f) tip.Line(Lang.F($"체력 {c.Health * 100f:0}%"));
            if (c.Food >= 0f) tip.Line(c.Stage switch
            {
                0 => Lang.F($"식량 {c.Food * 100f:0}%"),
                1 => Lang.F($"<color=#ffd830>굶주림</color> — 공격 속도 ×0.9 (식량 {c.Food * 100f:0}%)"),
                _ => Lang.F($"<color=#ff5040>심한 굶주림</color> — 공격 속도 ×0.8 (식량 {c.Food * 100f:0}%)"),
            });
            if (c.Formation is FormationKind f) tip.Line(Lang.F($"진형 {Formation.Name(f)}"));
            if (c.HillGuard > 0)
                tip.Line(Lang.F($"<color=#ffd060>언덕 지킴</color> — 근접 병력이 주는 피해 +{(HillGuardRules.Bonus - 1f) * 100f:0}%, 받는 피해 −{(1f - 1f / HillGuardRules.Bonus) * 100f:0}% ")
                         + (c.HillFighting ? Lang.F($"({c.HillGuard}기 적용 중)") : Lang.F($"({c.HillGuard}기 준비, 싸우면 적용)")));
            if (c.InCombat) tip.Line(Lang.T("<color=#ff9070>교전 중</color>"));
            return tip;
        }

        /// <summary>남은 체력 비율: 막대 색 (초록 → 노랑 → 빨강).</summary>
        public static Color HealthColor(float f) => SelectionRenderer.HealthColor(f);

        /// <summary>색 칠하기. GUI.color 를 바꿨다 되돌리지 않고 색을 바로 넘긴다 (카드 줄에서 수십 번 불린다).</summary>
        internal static void Fill(Rect r, Color c) => GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);

        static readonly GUIContent _content = new();

        /// <summary>글자. GUI.Label 과 같은 모양이고 그리는 때(Repaint)에만 부른다.</summary>
        internal static void Text(Rect r, string text, GUIStyle style)
        {
            _content.text = text;
            style.Draw(r, _content, false, false, false, false);
        }

        /// <summary>교전 표시: 엇갈린 칼 두 자루 (32px, 코드로 그림).</summary>
        static Texture2D Swords
        {
            get
            {
                if (_swords != null) return _swords;
                const int n = 32;
                var px = new Color32[n * n];
                var blade = new Color32(235, 235, 240, 255);
                var hilt = new Color32(200, 70, 50, 255);
                void Dot(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < n && y < n) px[y * n + x] = c; }
                for (int i = 4; i < 28; i++)
                    for (int w = -1; w <= 1; w++)
                    {
                        var c = i < 9 ? hilt : blade;
                        Dot(i + w, i, c);           // ↗ 칼
                        Dot(n - 1 - i + w, i, c);   // ↖ 칼
                    }
                for (int w = -3; w <= 3; w++) { Dot(8 + w, 8 - w, hilt); Dot(n - 9 + w, 8 + w, hilt); }   // 가로막이
                _swords = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "PJ1 Card Swords", filterMode = FilterMode.Bilinear };
                _swords.SetPixels32(px);
                _swords.Apply();
                return _swords;
            }
        }

        /// <summary>언덕 지킴 표시 (부대 카드·전장 깃발 공통): 싸우는 중이면 밝은 금색, 준비 중이면 흐린 회색.</summary>
        public static void DrawHillGuard(Rect r, bool fighting)
        {
            var old = GUI.color;
            GUI.color = HudArt.Gui(fighting ? new Color(1f, 0.82f, 0.25f) : new Color(0.72f, 0.75f, 0.78f, 0.75f));
            GUI.DrawTexture(r, HillShield);
            GUI.color = old;
        }

        static Texture2D _hillShield;

        /// <summary>산봉우리를 새긴 방패 (48px, 코드로 그림): 흰 바탕에 검은 테두리라 GUI.color 로 색을 입힌다.</summary>
        static Texture2D HillShield
        {
            get
            {
                if (_hillShield != null) return _hillShield;
                const int n = 48;
                const float rim = 3f;
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float gx = Mathf.Abs(x + 0.5f - n / 2f), gy = y + 0.5f;   // 아래가 0
                        // 방패: 위는 곧고 아래로 갈수록 좁아져 뾰족하게
                        float half = gy > 26f ? 18f : 18f * Mathf.Pow(Mathf.Clamp01((gy - 3f) / 23f), 0.6f);
                        float d = Mathf.Max(gx - half, gy - 44f);
                        // 방패 안의 산봉우리 둘 (검게 파냄)
                        float peak = Mathf.Max(30f - Mathf.Abs(x + 0.5f - 20f) * 1.25f, 24f - Mathf.Abs(x + 0.5f - 31f) * 1.25f);
                        float hill = Mathf.Clamp01(peak - gy + 0.5f) * Mathf.Clamp01(gy - 14.5f);
                        float fill = Mathf.Clamp01(0.5f - d) * (1f - hill);
                        px[y * n + x] = new Color(fill, fill, fill, Mathf.Clamp01(rim + 0.5f - d));
                    }
                _hillShield = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "PJ1 Hill Guard", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                _hillShield.SetPixels(px);
                _hillShield.Apply(true, true);
                return _hillShield;
            }
        }

        static void Styles(float scale)
        {
            if (_title != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            var baseStyle = GUI.skin.label;
            _title = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(15f * scale), alignment = TextAnchor.UpperRight, richText = false, wordWrap = false, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
            _title.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _count = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(14f * scale), alignment = TextAnchor.MiddleCenter, richText = false, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
            _count.normal.textColor = new Color(0.95f, 0.95f, 0.9f);
            _name = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(10f * scale), alignment = TextAnchor.LowerLeft, richText = false, clipping = TextClipping.Clip };
            _name.normal.textColor = new Color(0.78f, 0.75f, 0.66f);
            _empty = new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(13f * scale), alignment = TextAnchor.MiddleCenter, richText = false, wordWrap = true };
            _empty.normal.textColor = new Color(0.5f, 0.5f, 0.47f);
            _hunger = new GUIStyle(baseStyle) { fontSize = Mathf.Max(9, Mathf.RoundToInt(11f * scale)), alignment = TextAnchor.MiddleCenter, richText = false, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
        }
    }

    /// <summary>
    /// 부대 체력·교전 상태를 몇 프레임마다 모아 둔다 (카드 줄 그리기 1ms 이하 목표).
    /// </summary>
    public sealed class SquadCardCache
    {
        readonly Dictionary<int, (float Health, bool InCombat, int HillGuard, bool HillFighting)> _values = new();
        readonly Dictionary<int, bool> _selected = new();
        int _selectionVersion = -1, _next = -1, _cursor, _calls;
        bool _selectionDirty = true;

        /// <summary>카드 줄을 한 번 그릴 때마다 먼저 부른다. 고른 유닛이 바뀌었으면 true (고름 표시를 다시 센다).</summary>
        public bool Begin(int selectionVersion, int squadCount)
        {
            _selectionDirty = selectionVersion != _selectionVersion;
            _selectionVersion = selectionVersion;
            // 이번 그리기에서 체력·교전을 다시 셀 부대: 3번 그릴 때마다 한 부대씩 돌아가며 (9부대면 약 0.5초에 한 바퀴)
            if (squadCount > 0 && ++_calls % 3 == 0) { _cursor = (_cursor + 1) % squadCount; _next = _cursor; }
            else _next = -1;
            return _selectionDirty;
        }

        /// <summary>key(부대 번호)의 체력·교전·언덕 지킴·전원 고름. 체력·교전·언덕 지킴은 차례가 온 부대(또는 처음 보는 부대)만 다시 센다.</summary>
        public (float Health, bool InCombat, int HillGuard, bool HillFighting, bool Selected) Get(EntityManager em, int key, IReadOnlyList<Entity> units, HashSet<Entity> selected)
        {
            if (key == _next || !_values.TryGetValue(key, out var v))
                _values[key] = v = SquadCardMath.Measure(em, units);
            if (_selectionDirty || !_selected.TryGetValue(key, out bool all))
            {
                all = units.Count > 0;
                for (int i = 0; i < units.Count && all; i++)
                    if (!selected.Contains(units[i]) && em.Exists(units[i])) all = false;
                _selected[key] = all;
            }
            return (v.Health, v.InCombat, v.HillGuard, v.HillFighting, all);
        }
    }

    /// <summary>카드 숫자 계산 (시험 가능하게 따로).</summary>
    public static class SquadCardMath
    {
        /// <summary>부대 체력: 살아 있는 병사 체력 합 ÷ 그 병사들의 최대 체력 합. 아무도 없으면 0.</summary>
        public static float HealthFraction(EntityManager em, IReadOnlyList<Entity> units)
        {
            double hp = 0, max = 0;
            for (int i = 0; i < units.Count; i++)
            {
                var e = units[i];
                if (!em.Exists(e) || !em.HasComponent<Health>(e) || !em.HasComponent<UnitCore>(e)) continue;
                float h = em.GetComponentData<Health>(e).Value;
                if (h <= 0f) continue;
                hp += h;
                max += em.GetComponentData<UnitCore>(e).Stats.MaxHp;
            }
            return max > 0 ? (float)(hp / max) : 0f;
        }

        /// <summary>체력 비율·교전·언덕 지킴(병사 수, 그 가운데 싸우는 병사가 있는지)을 한 번에 (병사마다 컴포넌트 서너 번 읽기 — 카드 줄용).</summary>
        public static (float Health, bool InCombat, int HillGuard, bool HillFighting) Measure(EntityManager em, IReadOnlyList<Entity> units)
        {
            double hp = 0, max = 0;
            bool combat = false, hillFighting = false;
            int hill = 0;
            for (int i = 0; i < units.Count; i++)
            {
                var e = units[i];
                if (!em.Exists(e)) continue;
                float h = em.GetComponentData<Health>(e).Value;
                if (h <= 0f) continue;
                hp += h;
                max += em.GetComponentData<UnitCore>(e).Stats.MaxHp;
                bool guard = em.GetComponentData<UnitStrategy>(e).HillGuard;
                if (guard) hill++;
                if (!combat || (guard && !hillFighting))
                {
                    bool fights = Fights(em, e);
                    combat |= fights;
                    hillFighting |= guard && fights;
                }
            }
            return (max > 0 ? (float)(hp / max) : 0f, combat, hill, hillFighting);
        }

        static bool Fights(EntityManager em, Entity e)
        {
            var c = em.GetComponentData<UnitCombat>(e);
            return c.Target != Entity.Null && c.TimeSinceAttack < 2f;
        }

        /// <summary>전장 깃발용 언덕 지킴 상태: 0 없음, 1 준비 중, 2 싸우는 중. 싸우는 병사를 찾으면 바로 끝낸다.</summary>
        public static int HillGuardState(EntityManager em, IReadOnlyList<Entity> units)
        {
            int state = 0;
            for (int i = 0; i < units.Count; i++)
            {
                var e = units[i];
                if (!em.Exists(e) || em.GetComponentData<Health>(e).Value <= 0f || !em.GetComponentData<UnitStrategy>(e).HillGuard) continue;
                if (Fights(em, e)) return 2;
                state = 1;
            }
            return state;
        }

        /// <summary>교전 중: 병사 하나라도 적을 노리고 최근 2초 안에 공격했으면.</summary>
        public static bool InCombat(EntityManager em, IReadOnlyList<Entity> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                var e = units[i];
                if (!em.Exists(e) || !em.HasComponent<UnitCombat>(e)) continue;
                var c = em.GetComponentData<UnitCombat>(e);
                if (c.Target != Entity.Null && c.TimeSinceAttack < 2f) return true;
            }
            return false;
        }

        /// <summary>가장 많은 병종 (같으면 병종 순서 앞쪽).</summary>
        public static UnitType Lead(IReadOnlyDictionary<string, int> counts)
        {
            UnitType best = null;
            int bestN = 0;
            foreach (var t in UnitCatalog.All)
                if (counts.TryGetValue(t.Key, out int n) && n > bestN) { best = t; bestN = n; }
            return best;
        }
    }
}
