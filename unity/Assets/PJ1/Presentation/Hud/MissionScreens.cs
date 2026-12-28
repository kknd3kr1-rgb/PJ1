using System;
using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>연습 미션 하나를 화면에 보일 글 (docs/tutorial-missions.md). 번호는 1부터.</summary>
    public sealed class MissionInfo
    {
        public int Number { get; private set; }
        public string Title { get; private set; }
        /// <summary>고르는 화면의 설명 한 줄.</summary>
        public string Teaches { get; private set; }
        public string Minutes { get; private set; }
        /// <summary>이겼을 때 보일 배운 것 세 줄.</summary>
        public string[] Lessons { get; private set; }
        /// <summary>이겼을 때 덧붙일 도움말 (없으면 null).</summary>
        public string Tip { get; private set; }

        public const int Count = TutorialMissions.Count;

        /// <summary>미션 네 개 (지금 언어로 새로 만든다). 글은 시뮬레이션의 <see cref="TutorialMissions"/> 한 곳에만 있고 여기서는 읽기만 한다.</summary>
        public static MissionInfo[] All()
        {
            var list = new MissionInfo[Count];
            for (int n = 1; n <= Count; n++)
                list[n - 1] = new MissionInfo
                {
                    Number = n, Title = TutorialMissions.Title(n), Minutes = TutorialMissions.Minutes(n), Teaches = TutorialMissions.Teaches(n),
                    Lessons = TutorialMissions.Lessons(n), Tip = TutorialMissions.Tip(n),
                };
            return list;
        }
    }

    /// <summary>마친 연습 미션 기억하기 (설정과 같은 곳, 번호마다 한 자리).</summary>
    public static class MissionProgress
    {
        public const string Key = "pj1.missions_done";

        public static bool IsDone(int bits, int number) => (bits >> (number - 1) & 1) != 0;
        public static int With(int bits, int number) => bits | 1 << (number - 1);

        public static int Load() => PlayerPrefs.GetInt(Key, 0);

        public static void MarkDone(int number)
        {
            int before = Load(), after = With(before, number);
            if (after == before) return;
            PlayerPrefs.SetInt(Key, after);
            PlayerPrefs.Save();
        }

        /// <summary>고르는 화면에서 권할 미션: 아직 안 마친 첫 번째. 모두 마쳤으면 0.</summary>
        public static int Next(int bits)
        {
            for (int n = 1; n <= MissionInfo.Count; n++) if (!IsDone(bits, n)) return n;
            return 0;
        }
    }

    /// <summary>미션 끝 화면에서 누른 단추.</summary>
    public enum MissionEndAction : byte { None, Next, FirstGame, Retry, Title }

    /// <summary>
    /// 미션 끝 화면: 이기면 배운 것 세 줄과 "다음 미션"(마지막이면 "처음 하기"), 지면 까닭 한 줄. 둘 다 "다시 하기"·"첫 화면으로".
    /// 팀별 표를 보이는 <see cref="ResultScreen"/> 대신 띄운다. 그리기만 하고, 무엇을 할지는 부르는 쪽이 정한다.
    /// </summary>
    public sealed class MissionEndScreen
    {
        /// <summary>창이 나타난 정도 (0~1). <see cref="Advance"/> 를 부르지 않으면 늘 1.</summary>
        public float Shown { get; private set; } = 1f;
        private bool _wasOpen;

        /// <summary>프레임마다 한 번: 새로 열리면 0 에서 시작해 나타난다.</summary>
        public void Advance(bool open, float dt)
        {
            if (open) Shown = _wasOpen ? Mathf.Min(1f, Shown + Mathf.Min(dt, FadeState.MaxStep) / ResultScreen.ShowSeconds) : 0f;
            _wasOpen = open;
        }

        /// <summary>보일 단추와 순서 (앞이 주된 단추).</summary>
        public static MissionEndAction[] Actions(int number, bool won)
            => !won ? new[] { MissionEndAction.Retry, MissionEndAction.Title }
             : new[] { number < MissionInfo.Count ? MissionEndAction.Next : MissionEndAction.FirstGame, MissionEndAction.Retry, MissionEndAction.Title };

        public static string Caption(MissionEndAction a) => a switch
        {
            MissionEndAction.Next => Lang.T("다음 미션"),
            MissionEndAction.FirstGame => Lang.T("처음 하기"),
            MissionEndAction.Retry => Lang.T("다시 하기"),
            _ => Lang.T("첫 화면으로"),
        };

        private GUIStyle _title, _name, _line, _button, _main;
        private float _styleScale = -1f;

        /// <summary>창을 그리고 누른 단추를 돌려준다. lostWhy 는 졌을 때의 까닭 한 줄 (예: "투석기를 모두 잃었습니다").</summary>
        public MissionEndAction Draw(MissionInfo mission, bool won, string lostWhy, float scale, int screenW, int screenH)
        {
            Styles(scale);
            GUI.depth = -50;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f * Shown);
            GUI.DrawTexture(new Rect(0, 0, screenW, screenH), Texture2D.whiteTexture);
            GUI.color = new Color(old.r, old.g, old.b, old.a * Shown);

            bool last = mission.Number == MissionInfo.Count;
            string note = !won ? null : last ? Lang.T("연습 미션을 모두 마쳤습니다. 이제 \"처음 하기\" 로 쉬운 상대와 한 판을 해 보세요.") : null;
            float pad = 28f * scale, row = 34f * scale, w = Mathf.Min(720f * scale, screenW - 20f), cw = w - 2f * pad;
            int lines = won ? mission.Lessons.Length + (mission.Tip != null ? 1 : 0) : 1;
            var small = new GUIStyle(_line) { wordWrap = true, fontSize = Mathf.RoundToInt(16f * scale) };
            float noteH = note != null ? small.CalcHeight(new GUIContent(note), cw) + 12f * scale : 0f;
            float headH = won ? 40f * scale : 0f, bh = 48f * scale;
            float h = pad + 48f * scale + 32f * scale + 14f * scale + headH + lines * row + noteH + 22f * scale + bh + pad;
            var box = new Rect((screenW - w) * 0.5f, (screenH - h) * 0.5f, w, h);
            HudArt.Panel(box, scale);
            float x = box.x + pad, y = box.y + pad;

            GUI.Label(new Rect(x, y, cw, 48f * scale), won ? Lang.F($"<color={HudMotion.Tint("#ffd060", Shown)}>미션 성공</color>") : Lang.F($"<color={HudMotion.Tint("#ff7060", Shown)}>미션 실패</color>"), _title);
            y += 48f * scale;
            GUI.Label(new Rect(x, y, cw, 32f * scale), Lang.F($"미션 {mission.Number}. {mission.Title}"), _name);
            y += 46f * scale;
            if (won)
            {
                HudArt.Section(new Rect(x, y, cw, 28f * scale), Lang.T("배운 것"), scale);
                y += headH;
                foreach (string lesson in mission.Lessons) Line(ref y, "·  " + lesson);
                if (mission.Tip != null) Line(ref y, "·  " + mission.Tip);
            }
            else
            {
                var style = new GUIStyle(HudArt.Fit(_line, lostWhy ?? "", cw)) { alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(x, y, cw, row), lostWhy ?? "", style);
                y += row;
            }
            if (note != null) GUI.Label(new Rect(x, y + 8f * scale, cw, noteH), note, small);
            y = box.yMax - pad - bh;

            var actions = Actions(mission.Number, won);
            float gap = 14f * scale, bw = Mathf.Min(210f * scale, (cw - 2f * gap) / 3f), bx = box.center.x - (actions.Length * bw + (actions.Length - 1) * gap) * 0.5f;
            var pressed = MissionEndAction.None;
            for (int i = 0; i < actions.Length; i++)
            {
                string text = Caption(actions[i]);
                if (GUI.Button(new Rect(bx + i * (bw + gap), y, bw, bh), text, HudArt.Fit(i == 0 ? _main : _button, text, bw - 16f * scale))) pressed = actions[i];
            }
            GUI.color = old;
            return Shown < 1f ? MissionEndAction.None : pressed;   // 나타나는 중에 싸우던 클릭이 단추를 누르지 않게

            void Line(ref float at, string text)
            {
                GUI.Label(new Rect(x + 8f * scale, at, cw - 8f * scale, row), text, HudArt.Fit(_line, text, cw - 8f * scale));
                at += row;
            }
        }

        private void Styles(float scale)
        {
            if (_title != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            int F(float px) => Mathf.RoundToInt(px * scale);
            _title = new GUIStyle(GUI.skin.label) { fontSize = F(34f), fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            _title.normal.textColor = Color.white;
            _name = new GUIStyle(GUI.skin.label) { fontSize = F(18f), alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            _name.normal.textColor = new Color(0.85f, 0.8f, 0.68f);
            _line = new GUIStyle(GUI.skin.label) { fontSize = F(19f), alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
            _line.normal.textColor = new Color(0.94f, 0.93f, 0.88f);
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(19f), alignment = TextAnchor.MiddleCenter });
            _main = HudArt.Selected(_button);
        }
    }

    /// <summary>
    /// 연습 미션 고르는 목록 (첫 화면의 "연습 미션"): 미션마다 번호·이름·배우는 것·시간·시작 단추 한 줄. 모두 처음부터 열려 있고,
    /// 아직 안 마친 첫 미션의 단추만 금색으로 권한다. 창 틀과 "뒤로" 는 <see cref="MainMenu"/> 가 그린다.
    /// </summary>
    public sealed class MissionPanel
    {
        private GUIStyle _number, _name, _text, _button, _main, _done;
        private float _styleScale = -1f;

        /// <summary>목록을 그리고, 시작할 미션 번호를 돌려준다 (0 = 안 누름).</summary>
        public int Draw(Rect area, IReadOnlyList<MissionInfo> missions, int doneBits, float scale)
        {
            Styles(scale);
            int next = MissionProgress.Next(doneBits), pressed = 0;
            string head = next == 0 ? Lang.T("모두 마쳤습니다. 이제 첫 화면의 \"처음 하기\" 로 쉬운 상대와 한 판을 해 보세요.") : Lang.T("차례대로 하기를 권하지만, 어느 것부터 해도 됩니다.");
            GUI.Label(new Rect(area.x, area.y, area.width, 30f * scale), head, HudArt.Fit(_text, head, area.width));
            float gap = 14f * scale, top = area.y + 46f * scale, rowH = Mathf.Min(116f * scale, (area.yMax - top - (missions.Count - 1) * gap) / missions.Count);
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i];
                bool done = MissionProgress.IsDone(doneBits, m.Number);
                var r = new Rect(area.x, top + i * (rowH + gap), area.width, rowH);
                AchievementPanel.Fill(r, done ? new Color(0.34f, 0.25f, 0.1f, 0.7f) : new Color(0f, 0f, 0f, 0.42f));
                float pad = 18f * scale, nw = 56f * scale, bw = 170f * scale, bh = 50f * scale;
                GUI.Label(new Rect(r.x + pad, r.y, nw, rowH), m.Number.ToString(), _number);
                float x = r.x + pad + nw, w = r.xMax - pad - bw - pad - x, mid = r.center.y;
                float nameW = Mathf.Min(_name.CalcSize(new GUIContent(m.Title)).x, w * 0.6f);
                GUI.Label(new Rect(x, mid - 36f * scale, nameW + 4f, 34f * scale), m.Title, HudArt.Fit(_name, m.Title, nameW + 1f));
                string side = done ? Lang.F($"{m.Minutes}분 · 마침") : Lang.F($"{m.Minutes}분");
                GUI.Label(new Rect(x + nameW + 18f * scale, mid - 36f * scale, w - nameW - 18f * scale, 34f * scale), side, _done);
                GUI.Label(new Rect(x, mid + 2f * scale, w, 30f * scale), m.Teaches, HudArt.Fit(_text, m.Teaches, w));
                string start = done ? Lang.T("다시 하기") : Lang.T("시작");
                if (GUI.Button(new Rect(r.xMax - pad - bw, mid - bh * 0.5f, bw, bh), start, HudArt.Fit(m.Number == next ? _main : _button, start, bw - 16f * scale))) pressed = m.Number;
            }
            return pressed;
        }

        private void Styles(float scale)
        {
            if (_name != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            int F(float px) => Mathf.RoundToInt(px * scale);
            var one = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
            _number = new GUIStyle(one) { fontSize = F(40f), fontStyle = FontStyle.Bold };
            _number.normal.textColor = new Color(0.85f, 0.72f, 0.45f);
            _name = new GUIStyle(one) { fontSize = F(23f), fontStyle = FontStyle.Bold };
            _name.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _text = new GUIStyle(one) { fontSize = F(17f) };
            _text.normal.textColor = new Color(0.88f, 0.87f, 0.82f);
            _done = new GUIStyle(one) { fontSize = F(16f) };
            _done.normal.textColor = new Color(0.85f, 0.72f, 0.45f);
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(20f), alignment = TextAnchor.MiddleCenter });
            _main = HudArt.Selected(_button);
        }
    }
}
