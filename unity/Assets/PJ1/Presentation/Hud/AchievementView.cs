using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>도전과제 한 줄에 보일 것 (docs/achievements-plan.md). 판정과 기록은 규칙 쪽이 하고 화면은 읽기만 한다.</summary>
    public readonly struct AchievementRow
    {
        public readonly string Key, Name, Text;
        public readonly bool Hidden, Unlocked;
        /// <summary>쌓인 수와 목표 (목표가 0 이면 진행 막대가 없다).</summary>
        public readonly int Progress, Goal;

        public AchievementRow(string key, string name, string text, bool hidden, bool unlocked, int progress = 0, int goal = 0)
        {
            Key = key;
            Name = name;
            Text = text;
            Hidden = hidden;
            Unlocked = unlocked;
            Progress = progress;
            Goal = goal;
        }

        public static AchievementRow Of(Achievement a, bool unlocked, int progress) => new AchievementRow(a.Key, Lang.IsEnglish ? a.NameEn : a.Name, Lang.IsEnglish ? a.TextEn : a.Text, a.Hidden, unlocked, progress, a.Goal);

        /// <summary>정해진 순서의 모든 도전과제와 지금 기록.</summary>
        public static List<AchievementRow> All(AchievementRecord record)
            => Achievements.All.Select(a => Of(a, record.IsUnlocked(a.Key), record.Progress(a.Key))).ToList();

        /// <summary>숨김 도전과제는 달성하기 전까지 이름과 조건을 보이지 않는다.</summary>
        public bool Secret => Hidden && !Unlocked;
        public string Title => Secret ? "???" : Name;
        public string Body => Secret ? Lang.T("숨겨진 도전과제입니다. 달성하면 내용이 보입니다.") : Text;

        /// <summary>그림 이름 (Resources). 숨은 것은 그림으로도 드러나지 않게 null.</summary>
        public string Icon => Secret ? null : $"PJ1/Achievements/{Key.ToLowerInvariant()}{(Unlocked ? "" : "_off")}";

        /// <summary>진행 막대를 그리는지 (달성했거나 숨은 것은 그리지 않는다).</summary>
        public bool HasBar => Goal > 0 && !Unlocked && !Secret;
        public float Fraction => Goal > 0 ? Mathf.Clamp01((float)Progress / Goal) : 0f;
        public string BarText => $"{Mathf.Clamp(Progress, 0, Goal):N0} / {Goal:N0}";
    }

    /// <summary>달성 알림의 차례: 한꺼번에 여러 개를 달성해도 하나씩 보여 준다.</summary>
    public sealed class AchievementQueue
    {
        public const float ShowSeconds = 5f, FadeSeconds = 0.35f;

        private readonly Queue<AchievementRow> _waiting = new();
        private readonly HashSet<string> _seen = new();
        private float _age;

        /// <summary>지금 보이는 알림 (없으면 null).</summary>
        public AchievementRow? Current { get; private set; }

        /// <summary>같은 도전과제는 한 번만 알린다.</summary>
        public void Add(AchievementRow row)
        {
            if (_seen.Add(row.Key)) _waiting.Enqueue(row);
        }

        /// <summary>시간을 보낸다. 새 알림이 막 나타났으면 true (소리를 낼 때).</summary>
        public bool Advance(float dt)
        {
            if (Current != null && (_age += dt) >= ShowSeconds) Current = null;
            if (Current != null || _waiting.Count == 0) return false;
            Current = _waiting.Dequeue();
            _age = 0f;
            return true;
        }

        /// <summary>나타나고 사라지는 진하기 (0~1).</summary>
        public float Alpha => Current == null ? 0f : Mathf.Clamp01(Mathf.Min(_age, ShowSeconds - _age) / FadeSeconds);
    }

    /// <summary>첫 화면 "도전과제" 목록 (두 줄기, 넘치면 굴려 본다).</summary>
    public sealed class AchievementPanel
    {
        private Vector2 _scroll;
        private GUIStyle _name, _text, _count, _off;
        private float _styleScale = -1f;

        public void Draw(Rect area, IReadOnlyList<AchievementRow> rows, float scale)
        {
            Styles(scale);
            string summary = Lang.F($"{rows.Count(r => r.Unlocked)} / {rows.Count} 달성");
            GUI.Label(new Rect(area.x, area.y, area.width, 28f * scale), summary, _count);
            var view = new Rect(area.x, area.y + 52f * scale, area.width, area.height - 52f * scale);   // 제목 아래에 틈을 둔다 (불러오기 화면과 같은 자리)
            float gap = 12f * scale, bar = Mathf.Max(18f, 18f * scale) /* 세로 막대 폭은 화면이 작아도 그대로 */, rowH = 84f * scale, colW = (view.width - bar - gap) / 2f;
            int lines = (rows.Count + 1) / 2;
            _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, view.width - bar, lines * rowH));
            for (int i = 0; i < rows.Count; i++)
                Row(new Rect(i / lines * (colW + gap), i % lines * rowH, colW, rowH - 8f * scale), rows[i], scale);
            GUI.EndScrollView();
        }

        private void Row(Rect r, AchievementRow row, float scale)
        {
            Fill(r, row.Unlocked ? new Color(0.34f, 0.25f, 0.1f, 0.7f) : new Color(0f, 0f, 0f, 0.42f));
            float pad = 12f * scale, medal = 56f * scale;
            Icon(new Rect(r.x + pad, r.center.y - medal / 2f, medal, medal), row, scale);
            float x = r.x + medal + 2f * pad, w = r.xMax - pad - x;
            float barW = row.HasBar ? 170f * scale : row.Unlocked ? Mathf.Max(60f * scale, _count.CalcSize(new GUIContent(Lang.T("달성"))).x + 4f * scale) : 0f;
            GUI.Label(new Rect(x, r.y + 6f * scale, w - barW, 26f * scale), row.Title, HudArt.Fit(row.Unlocked ? _name : _off, row.Title, w - barW));
            GUI.Label(new Rect(x, r.y + 32f * scale, w, r.height - 34f * scale), row.Body, _text);
            if (row.Unlocked) GUI.Label(new Rect(r.xMax - pad - barW, r.y + 6f * scale, barW, 26f * scale), Lang.T("달성"), _count);
            if (!row.HasBar) return;
            var bar = new Rect(r.xMax - pad - barW, r.y + 10f * scale, barW, 20f * scale);
            Fill(bar, new Color(0f, 0f, 0f, 0.6f));
            Fill(new Rect(bar.x, bar.y, bar.width * row.Fraction, bar.height), new Color(0.62f, 0.46f, 0.18f));
            GUI.Label(bar, row.BarText, new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, wordWrap = false });
        }

        /// <summary>읽어 둔 그림 (없는 이름은 null 로 기억). Resources 에서 읽은 것이라 지우지 않는다.</summary>
        private static readonly Dictionary<string, Texture2D> _icons = new();

        /// <summary>도전과제 그림. 그림이 없거나 숨은 도전과제면 메달 모양.</summary>
        internal static void Icon(Rect r, AchievementRow row, float scale)
        {
            string name = row.Icon;
            Texture2D icon = null;
            if (name != null && !_icons.TryGetValue(name, out icon)) _icons[name] = icon = Resources.Load<Texture2D>(name);
            if (icon != null) GUI.DrawTexture(r, icon, ScaleMode.ScaleToFit, true);
            else Medal(r, row.Unlocked, scale);
        }

        /// <summary>그림 대신 그리는 메달: 달성하면 금빛, 아니면 어두운 네모.</summary>
        private static void Medal(Rect r, bool on, float scale)
        {
            float edge = Mathf.Max(1f, 2f * scale), inset = r.width * 0.3f;
            Fill(r, on ? new Color(0.95f, 0.76f, 0.34f) : new Color(0.4f, 0.33f, 0.22f));
            Fill(new Rect(r.x + edge, r.y + edge, r.width - 2f * edge, r.height - 2f * edge), on ? new Color(0.42f, 0.28f, 0.08f) : new Color(0.1f, 0.08f, 0.06f));
            Fill(new Rect(r.x + inset, r.y + inset, r.width - 2f * inset, r.height - 2f * inset), on ? new Color(1f, 0.86f, 0.5f) : new Color(0.2f, 0.17f, 0.13f));
        }

        /// <summary>지금 GUI.color 의 투명도를 곱해 칠한다 (알림이 서서히 사라질 때).</summary>
        internal static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            c = HudArt.Gui(c);
            c.a *= old.a;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Styles(float scale)
        {
            if (_name != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            int F(float px) => Mathf.Max(10, Mathf.RoundToInt(px * scale));
            _name = new GUIStyle(GUI.skin.label) { clipping = TextClipping.Overflow, fontSize = F(19), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _name.normal.textColor = new Color(1f, 0.88f, 0.55f);
            _off = new GUIStyle(_name);
            _off.normal.textColor = new Color(0.8f, 0.78f, 0.72f);
            _text = new GUIStyle(_name) { fontSize = F(15), fontStyle = FontStyle.Normal, alignment = TextAnchor.UpperLeft, wordWrap = true };
            _text.normal.textColor = new Color(0.86f, 0.83f, 0.76f);
            _count = new GUIStyle(_name) { fontSize = F(16), alignment = TextAnchor.MiddleRight };
        }
    }
}
