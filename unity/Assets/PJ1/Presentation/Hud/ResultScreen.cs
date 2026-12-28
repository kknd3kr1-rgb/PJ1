using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>결과 화면 표의 한 줄 (팀 하나). 시뮬레이션 통계를 읽어 만든다.</summary>
    public struct ResultRow
    {
        public byte Team;
        public string Name;        // "팀 1 파랑 (나)" / "팀 2 빨강 (보통)"
        public Color Color;
        public string Outcome;     // 승리·패배·무승부
        public int Trained, Lost, Kills, Built, Peak;
        public float Food, Wood, Stone;
        public int Melee, Cavalry, Ranged;   // 연구 단계 (보병·기병·궁병)
        public IReadOnlyList<int> Points;    // 전투 병력 그래프 점
        public float PointSeconds;           // 점 하나의 시간 (초)
    }

    /// <summary>
    /// 게임 끝 결과 화면 (사용자 결정 2026-12-26, docs/game-design.md 13-19): 승패가 나면 게임을 멈추고 띄운다.
    /// 단추 "첫 화면으로"(장면을 다시 열어 첫 화면 메뉴), "계속 보기"(결과 화면을 닫고 판을 둘러봄, 명령 불가 — 위쪽 "결과 보기" 로 다시 연다).
    /// 표·그래프는 <see cref="Battlefield.StatsOf"/>·<see cref="TeamEconomy"/> 를 읽기만 한다.
    /// </summary>
    public sealed class ResultScreen
    {
        public enum View { None, Open, Watching }

        /// <summary>"계속 보기" 를 눌렀는지 (판이 끝나기 전에는 뜻 없음).</summary>
        public bool Dismissed { get; private set; }

        /// <summary>지금 보일 화면: 판이 안 끝났으면 None, 끝났으면 결과 창(Open) 또는 둘러보기(Watching).</summary>
        public View ViewFor(bool gameOver) => !gameOver ? View.None : Dismissed ? View.Watching : View.Open;

        /// <summary>결과 창이 나타나는 시간 (초).</summary>
        public const float ShowSeconds = 0.3f;
        private bool _wasOpen;

        /// <summary>결과 창이 나타난 정도 (0~1). <see cref="Advance"/> 를 부르지 않으면 늘 1.</summary>
        public float Shown { get; private set; } = 1f;

        /// <summary>프레임마다 한 번: 창이 새로 열리면 0 에서 시작해 나타나게 한다.</summary>
        public void Advance(bool gameOver, float dt)
        {
            bool open = ViewFor(gameOver) == View.Open;
            if (open && !_wasOpen) Shown = 0f;
            else if (open) Shown = Mathf.Min(1f, Shown + Mathf.Min(dt, FadeState.MaxStep) / ShowSeconds);
            _wasOpen = open;
        }

        public void Dismiss() => Dismissed = true;
        public void Reopen() => Dismissed = false;

        /// <summary>판이 끝난 뒤 게임을 멈추기까지의 여유 (초): 진 팀 유닛·건물이 사라지는 틱까지는 돌린다.</summary>
        public const float FreezeDelaySeconds = 1f;

        /// <summary>게임을 멈출 때인지 (판이 끝나고 <see cref="FreezeDelaySeconds"/> 가 지남).</summary>
        public static bool ShouldFreeze(Battlefield f, float gameTime) => f.GameOver && gameTime >= f.GameOverTime + FreezeDelaySeconds;

        /// <summary>팀별 표 (경제를 시작한 팀만, 팀 번호 순).</summary>
        public static List<ResultRow> Rows(PlaySession session, byte me)
        {
            var f = session.Battlefield;
            var rows = new List<ResultRow>();
            for (int t = 0; t < session.Teams; t++)
            {
                byte team = (byte)t;
                var e = f.EconomyOf(team);
                if (e == null) continue;
                var s = f.StatsOf(team);
                var ai = session.Ais.FirstOrDefault(a => a.Team == team);
                string who = team == me ? Lang.T("나") : ai != null ? DifficultyName(ai.Difficulty) : Lang.T("사람");
                var color = t < UnitRenderer.TeamColors.Length ? UnitRenderer.TeamColors[t] : Color.gray;
                rows.Add(new ResultRow
                {
                    Team = team,
                    Name = Lang.F($"팀 {t + 1} {ColorName(color)} ({who})"),
                    Color = color,
                    Outcome = f.Winner < 0 ? (f.IsDefeated(team) ? Lang.T("패배") : Lang.T("무승부")) : f.Winner == t ? Lang.T("승리") : Lang.T("패배"),
                    Trained = e.UnitsTrained,
                    Lost = e.UnitsLost,
                    Kills = s?.Kills ?? 0,
                    Food = e.Produced,
                    Wood = s?.WoodGathered ?? 0f,
                    Stone = s?.StoneGathered ?? 0f,
                    Built = s?.BuildingsBuilt ?? 0,
                    Melee = f.ResearchLevel(team, FormationRole.Melee),
                    Cavalry = f.ResearchLevel(team, FormationRole.Cavalry),
                    Ranged = f.ResearchLevel(team, FormationRole.Ranged),
                    Peak = s?.PeakArmy ?? 0,
                    Points = s?.ArmyPoints ?? new List<int>(),
                    PointSeconds = s?.PointSeconds ?? GameStatsRules.SampleSeconds,
                });
            }
            return rows;
        }

        public static string DifficultyName(AiDifficulty d) => d switch { AiDifficulty.Easy => Lang.T("쉬움"), AiDifficulty.Hard => Lang.T("어려움"), AiDifficulty.VeryHard => Lang.T("매우 어려움"), _ => Lang.T("보통") };

        /// <summary>팀 색에 가장 가까운 팔레트 이름.</summary>
        public static string ColorName(Color c)
        {
            string best = "";
            float bestD = float.MaxValue;
            foreach (var (name, color) in UnitRenderer.Palette)
            {
                float d = (color.r - c.r) * (color.r - c.r) + (color.g - c.g) * (color.g - c.g) + (color.b - c.b) * (color.b - c.b);
                if (d < bestD) { bestD = d; best = name; }
            }
            return Lang.T(best);
        }

        // ── 그리기 ──────────────────────────────────────────

        private List<ResultRow> _rows;
        private Texture2D _graph;
        private float _builtFor = -1f;
        private int _graphMax;
        private float _graphTotal;   // 그래프 가로 끝 (초)
        private const int GraphW = 900, GraphH = 210, GraphPad = 6;

        /// <summary>가로축 눈금 간격 (초): 10분까지 1분, 30분까지 5분, 그 뒤 10분.</summary>
        public static float GridStep(float totalSeconds) => totalSeconds <= 600f ? 60f : totalSeconds <= 1800f ? 300f : 600f;
        private GUIStyle _title, _label, _small, _button, _cell;
        private float _styleScale = -1f;

        /// <summary>결과 창을 그린다. 단추를 누르면 그 동작을 돌려준다 (0 없음, 1 첫 화면으로, 2 계속 보기).</summary>
        public int Draw(PlaySession session, byte me, float scale, int screenW, int screenH)
        {
            var f = session.Battlefield;
            if (_rows == null || !Mathf.Approximately(_builtFor, f.GameOverTime))
            {
                _builtFor = f.GameOverTime;
                _rows = Rows(session, me);
                BuildGraph(_rows, f.GameOverTime);
            }
            Styles(scale);
            GUI.depth = -50;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f * Shown);
            GUI.DrawTexture(new Rect(0, 0, screenW, screenH), Texture2D.whiteTexture);
            GUI.color = new Color(old.r, old.g, old.b, old.a * Shown);

            float w = Mathf.Min(1180f * scale, screenW - 20f), rowH = 30f * scale;
            float graphH = 210f * scale;
            float h = 20f * scale + 44f * scale + 28f * scale + rowH * (1 + _rows.Count) + 16f * scale + 22f * scale + graphH + 20f * scale + 18f * scale + 44f * scale + 20f * scale;
            var box = new Rect((screenW - w) * 0.5f, (screenH - h) * 0.5f, w, h);
            HudArt.Panel(box, scale);
            float x = box.x + 20f * scale, y = box.y + 20f * scale, cw = w - 40f * scale;

            string title = f.Winner < 0 ? Lang.T("무승부") : f.Winner == me ? Lang.F($"<color={HudMotion.Tint("#ffd060", Shown)}>승리</color>") : Lang.F($"<color={HudMotion.Tint("#ff7060", Shown)}>패배</color>");
            GUI.Label(new Rect(x, y, cw, 44f * scale), title, _title);
            y += 44f * scale;
            int secs = (int)f.GameOverTime;
            GUI.Label(new Rect(x, y, cw, 28f * scale), Lang.F($"게임 시간 {secs / 60:00}:{secs % 60:00}"), _label);
            y += 28f * scale;

            // 표: 팀 | 결과 | 만든 | 잃은 | 죽인 | 식량 | 나무 | 돌 | 건물 | 연구(보·기·궁) | 최대 병력
            string[] heads = { Lang.T("팀"), Lang.T("결과"), Lang.T("만든 병력"), Lang.T("잃은 병력"), Lang.T("죽인 병력"), Lang.T("모은 식량"), Lang.T("나무"), Lang.T("돌"), Lang.T("지은 건물"), Lang.T("연구 보·기·궁"), Lang.T("최대 병력") };
            float[] widths = { 0.21f, 0.07f, 0.075f, 0.075f, 0.075f, 0.08f, 0.07f, 0.07f, 0.075f, 0.11f, 0.08f };
            DrawRow(x, y, cw, rowH, heads, widths, _small, null);
            y += rowH;
            foreach (var r in _rows)
            {
                string outcome = r.Outcome == Lang.T("승리") ? Lang.F($"<color={HudMotion.Tint("#ffd060", Shown)}>승리</color>") : r.Outcome == Lang.T("패배") ? Lang.F($"<color={HudMotion.Tint("#ff7060", Shown)}>패배</color>") : r.Outcome;
                DrawRow(x, y, cw, rowH, new[]
                {
                    r.Name, outcome, $"{r.Trained}", $"{r.Lost}", $"{r.Kills}", $"{r.Food:0}", $"{r.Wood:0}", $"{r.Stone:0}", $"{r.Built}",
                    $"{r.Melee}·{r.Cavalry}·{r.Ranged}", $"{r.Peak}",
                }, widths, _cell, r.Color);
                y += rowH;
            }
            y += 16f * scale;

            GUI.Label(new Rect(x, y, cw, 22f * scale), Lang.F($"전투 병력 (최대 {_graphMax}기, 가로 = 게임 시간 분)"), _small);
            y += 22f * scale;
            if (_graph != null)
            {
                var g = new Rect(x, y, cw, graphH);
                GUI.DrawTexture(g, _graph);
                DrawAxes(g, scale);
            }
            y += graphH + 18f * scale + 20f * scale;

            float bw = 220f * scale, bh = 44f * scale;
            int action = 0;
            if (GUI.Button(new Rect(box.center.x - bw - 10f * scale, y, bw, bh), Lang.T("첫 화면으로"), _button)) action = 1;
            if (GUI.Button(new Rect(box.center.x + 10f * scale, y, bw, bh), Lang.T("계속 보기"), _button)) action = 2;
            GUI.color = old;
            return action;
        }

        /// <summary>그래프 눈금 글자: 아래 = 분 (세로 줄 자리), 왼쪽 안쪽 = 병력 (가로 줄 자리, 0 은 뺌).</summary>
        private void DrawAxes(Rect g, float scale)
        {
            float inner = (GraphW - 2f * GraphPad) / GraphW * g.width, left = g.x + GraphPad / (float)GraphW * g.width;
            float lw = 40f * scale, lh = 18f * scale;
            var minuteStyle = new GUIStyle(_small) { alignment = TextAnchor.UpperCenter, clipping = TextClipping.Overflow };
            float step = GridStep(_graphTotal);
            for (float m = 0f; m <= _graphTotal + 0.5f; m += step)
            {
                float gx = left + m / _graphTotal * inner;
                GUI.Label(new Rect(gx - lw * 0.5f, g.yMax + 1f * scale, lw, lh), $"{Mathf.RoundToInt(m / 60f)}", minuteStyle);
            }
            var countStyle = new GUIStyle(_small) { alignment = TextAnchor.MiddleLeft };
            float bottom = g.yMax - GraphPad / (float)GraphH * g.height, height = (GraphH - 2f * GraphPad) / GraphH * g.height;
            for (int k = 1; k <= 4; k++)
            {
                float gy = bottom - k / 4f * height;
                GUI.Label(new Rect(g.x + 4f * scale, gy - (k == 4 ? 0f : lh), 80f * scale, lh), $"{Mathf.RoundToInt(_graphMax * k / 4f)}", countStyle);
            }
        }

        /// <summary>둘러보는 중: 위쪽 가운데 "결과 보기" 단추 (누르면 true).</summary>
        public bool DrawReopen(float scale, int screenW, float top)
        {
            Styles(scale);
            string text = Lang.T("결과 보기 (판 끝남)");
            float bw = Mathf.Max(200f * scale, _button.CalcSize(new GUIContent(text)).x + 16f * scale), bh = 34f * scale;
            return GUI.Button(new Rect((screenW - bw) * 0.5f, top, bw, bh), text, _button);
        }

        private static void DrawRow(float x, float y, float cw, float rowH, string[] cells, float[] widths, GUIStyle style, Color? swatch)
        {
            float cx = x;
            for (int i = 0; i < cells.Length; i++)
            {
                float cwi = widths[i] * cw;
                var rect = new Rect(cx, y, cwi, rowH);
                if (i == 0 && swatch is Color c)
                {
                    var old = GUI.color;
                    GUI.color = new Color(c.r, c.g, c.b, c.a * old.a);
                    GUI.DrawTexture(new Rect(cx, y + rowH * 0.25f, rowH * 0.5f, rowH * 0.5f), Texture2D.whiteTexture);
                    GUI.color = old;
                    rect.xMin += rowH * 0.7f;
                }
                GUI.Label(rect, cells[i], style);
                cx += cwi;
            }
        }

        /// <summary>그래프 그림을 한 번 만든다: 눈금(<see cref="GridStep"/>)마다 세로 줄, 팀 색 꺾은선 (두 픽셀 굵기).</summary>
        private void BuildGraph(List<ResultRow> rows, float endSeconds)
        {
            const int W = GraphW, H = GraphH, Pad = GraphPad;
            if (_graph == null) _graph = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[W * H];
            var bg = new Color32(18, 16, 12, 200);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            _graphMax = Mathf.Max(10, rows.Count == 0 ? 0 : rows.Max(r => r.Points.Count == 0 ? 0 : r.Points.Max()));
            // 가로 끝 = 판 길이와 점이 덮는 길이 중 긴 쪽 (점이 오른쪽 끝에 몰리지 않게)
            float total = Mathf.Max(endSeconds, GameStatsRules.SampleSeconds);
            foreach (var r in rows) total = Mathf.Max(total, r.Points.Count * r.PointSeconds);
            _graphTotal = total;
            var grid = new Color32(70, 64, 52, 255);
            float step = GridStep(total);
            for (float m = step; m < total; m += step)   // 눈금마다 세로 줄
            {
                int gx = Pad + Mathf.RoundToInt(m / total * (W - 2 * Pad));
                for (int gy = 0; gy < H; gy++) px[gy * W + gx] = grid;
            }
            for (int gy = Pad; gy < H; gy += (H - 2 * Pad) / 4)   // 가로 4칸
                for (int gx = 0; gx < W; gx++) px[gy * W + gx] = grid;
            foreach (var r in rows)
            {
                Color32 c = r.Color;
                c.a = 255;
                Vector2? prev = new Vector2(Pad, Pad);   // 0초 = 0기
                for (int i = 0; i < r.Points.Count; i++)
                {
                    float t = Mathf.Min(total, (i + 1) * r.PointSeconds);
                    var p = new Vector2(Pad + t / total * (W - 2 * Pad), Pad + (float)r.Points[i] / _graphMax * (H - 2 * Pad));
                    Line(px, W, H, prev.Value, p, c);
                    prev = p;
                }
            }
            _graph.SetPixels32(px);
            _graph.Apply();
        }

        private static void Line(Color32[] px, int w, int h, Vector2 a, Vector2 b, Color32 c)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b)));
            for (int s = 0; s <= steps; s++)
            {
                var p = Vector2.Lerp(a, b, (float)s / steps);
                int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
                for (int dy = 0; dy <= 1; dy++)
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx >= 0 && xx < w && yy >= 0 && yy < h) px[yy * w + xx] = c;
                    }
            }
        }

        private void Styles(float scale)
        {
            if (_title != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(34f * scale), fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleCenter };
            _title.normal.textColor = Color.white;
            _label = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(18f * scale), alignment = TextAnchor.MiddleCenter, richText = true };
            _label.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _small = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(14f * scale), alignment = TextAnchor.MiddleLeft, richText = true, wordWrap = false };
            _small.normal.textColor = new Color(0.85f, 0.8f, 0.68f);
            _cell = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(16f * scale), alignment = TextAnchor.MiddleLeft, richText = true, wordWrap = false };
            _cell.normal.textColor = Color.white;
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(18f * scale), alignment = TextAnchor.MiddleCenter });
        }
    }
}
