using System;
using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 저장 목록 (사용자 결정 2026-12-26): 첫 화면 "불러오기" 와 게임 중 옵션창 "저장" 이 함께 쓴다. 최근 저장이 위.
    /// 못 여는 저장은 흐리게 하고 까닭을 한 줄로 적는다. 지우기·덮어쓰기는 확인 창을 거친다. 확인 창이 떠 있는 동안 ESC 는 그 창만 닫는다.
    /// </summary>
    public sealed class SaveListPanel
    {
        private enum Ask { None, Delete, Overwrite, Rename, NewSlot }

        private List<SaveEntry> _items = new();
        private bool _saving, _wasWriting, _saved;   // _saved: 이번에 연 뒤 저장했는지
        private string _picked, _message;
        private Ask _ask;
        private int _polledFrame = -1;
        private Vector2 _scroll;
        private readonly NameField _field = new();
        private GUIStyle _row, _rowOn, _name, _date, _info, _button, _head, _text, _box;
        private float _styleScale = -1f;

        private SaveEntry Picked => _items.FirstOrDefault(e => e.Path == _picked);

        /// <summary>목록을 다시 읽고 연다. saving = 게임 중 저장하는 쪽.</summary>
        public void Open(bool saving, string message = null) => Show(SaveFiles.List(), saving, message);

        /// <summary>주어진 목록으로 연다 (미리보기 도구도 쓴다).</summary>
        public void Show(List<SaveEntry> items, bool saving, string message = null)
        {
            Cancel();
            _saving = saving;
            _items = saving ? SaveList.ForSaving(items) : items;   // 자동·비상 저장 칸은 덮어쓸 수 없으니 저장할 때는 뺀다
            _message = message;
            _saved = false;
            _picked = (saving ? null : _items.FirstOrDefault(e => e.Problem == null)?.Path);
            _scroll = Vector2.zero;
        }

        /// <summary>떠 있는 확인 창을 닫는다. 닫을 것이 있었으면 true.</summary>
        public bool Cancel()
        {
            _field.End();
            if (_ask == Ask.None) return false;
            _ask = Ask.None;
            return true;
        }

        /// <summary>
        /// 목록(area)과 아래 단추(foot: 1 = 주된 단추 자리, 2·3 = 그 왼쪽)를 그린다. 열기로 한 저장을 돌려준다 (없으면 null).
        /// </summary>
        public SaveEntry Draw(Rect area, Func<int, Rect> foot, float scale, PlaySession session)
        {
            Styles(scale);
            bool writing = SaveFiles.Writing;
            if (_wasWriting && !writing) Reload();   // 다 썼으면 목록에 나타나게
            _wasWriting = writing;

            SaveEntry open = null;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && _ask == Ask.None;   // 확인 창 뒤의 단추가 눌리지 않게
            float line = 26f * scale;
            List(new Rect(area.x, area.y, area.width, area.height - line - 6f * scale), scale);
            bool full = _saving && SaveList.Full(_items);
            string say = _message ?? (_saved ? SaveFiles.LastResult : null);
            if (full && !writing) say = (say == null ? "" : say + " · ") + Lang.T("저장 칸이 가득 찼습니다. 지우거나 덮어써 주세요");
            say ??= (_saving ? Lang.T("새 칸에 저장하거나, 칸을 골라 덮어씁니다. 5분마다 자동 저장도 됩니다.") : "");
            GUI.Label(new Rect(area.x, area.yMax - line, area.width, line), say, HudArt.Fit(_info, say, area.width));

            var picked = Picked;
            bool idle = GUI.enabled;
            if (_saving)
            {
                bool canSave = idle && !writing && session != null && !session.Battlefield.GameOver;
                GUI.enabled = canSave && !full;
                if (GUI.Button(foot(2), Lang.T("새 칸에 저장"), _button)) { _field.Begin(SaveList.NewName(_items)); Begin(Ask.NewSlot); }
                GUI.enabled = canSave && picked != null;
                if (GUI.Button(foot(1), Lang.T("덮어쓰기"), _button)) Begin(Ask.Overwrite);
            }
            else
            {
                GUI.enabled = idle && picked != null && picked.Problem == null;
                if (GUI.Button(foot(1), Lang.T("열기"), _button)) open = picked;
                GUI.enabled = idle && picked != null && !picked.Auto && !picked.Emergency;
                if (GUI.Button(foot(2), Lang.T("이름 바꾸기"), _button)) { _field.Begin(picked.Title); Begin(Ask.Rename); }
            }
            GUI.enabled = idle && picked != null && !(_saving && writing);   // 저장하는 쪽에서도 지워서 칸을 비울 수 있게
            if (GUI.Button(foot(3), Lang.T("지우기"), _button)) Begin(Ask.Delete);
            GUI.enabled = enabled;
            if (_ask != Ask.None) Dialog(area, scale, picked, session);
            return open;
        }

        private void Begin(Ask ask) { _ask = ask; _message = null; _polledFrame = Time.frameCount; }

        private void Reload()
        {
            var items = SaveFiles.List();
            _items = _saving ? SaveList.ForSaving(items) : items;
        }

        private void List(Rect r, float scale)
        {
            Fill(r, new Color(0f, 0f, 0f, 0.35f));
            if (_items.Count == 0)
            {
                GUI.Label(r, _saving ? Lang.T("아직 저장한 칸이 없습니다") : Lang.T("저장한 게임이 없습니다"), _text);
                return;
            }
            float rowH = 62f * scale, pad = 12f * scale, bar = Mathf.Max(18f, 18f * scale);   // 세로 막대는 화면이 작아도 폭이 그대로라, 더 좁게 비우면 가로 막대까지 생긴다
            var inside = new Rect(0, 0, r.width - bar, rowH * _items.Count);
            _scroll = GUI.BeginScrollView(r, _scroll, inside);
            for (int i = 0; i < _items.Count; i++)
            {
                var row = new Rect(0, i * rowH, inside.width, rowH - 3f * scale);
                if (row.yMax < _scroll.y || row.y > _scroll.y + r.height) continue;   // 보이는 줄만
                var e = _items[i];
                if (GUI.Button(row, GUIContent.none, e.Path == _picked ? _rowOn : _row)) { _picked = e.Path; _message = null; }
                var old = GUI.color;
                if (e.Problem != null) GUI.color = new Color(1f, 1f, 1f, 0.5f);   // 못 여는 저장은 흐리게
                string date = SaveList.Date(e.Info.SavedAtUtc.ToLocalTime(), DateTime.Now), details = e.Problem ?? SaveList.Details(e.Info);
                float dateW = 230f * scale, nameW = row.width - dateW - 3f * pad;
                GUI.Label(new Rect(pad, row.y + 4f * scale, nameW, 28f * scale), e.Title, HudArt.Fit(_name, e.Title, nameW));
                GUI.Label(new Rect(row.width - pad - dateW, row.y + 4f * scale, dateW, 28f * scale), date, _date);
                GUI.Label(new Rect(pad, row.y + 31f * scale, row.width - 2f * pad, 24f * scale), details, HudArt.Fit(_info, details, row.width - 2f * pad));
                GUI.color = old;
            }
            GUI.EndScrollView();
        }

        /// <summary>확인 창 (지우기·덮어쓰기)과 이름 창 (새 칸·이름 바꾸기). 떠 있는 동안 게임이 키를 받지 않는다.</summary>
        private void Dialog(Rect area, float scale, SaveEntry picked, PlaySession session)
        {
            bool naming = _ask is Ask.Rename or Ask.NewSlot;
            if (_ask != Ask.NewSlot && picked == null) { Cancel(); return; }
            KeyBindings.HoldKeys();
            bool enter = false;
            if (_polledFrame != Time.frameCount)   // OnGUI 는 한 프레임에 여러 번 불리므로 키는 한 번만 본다
            {
                _polledFrame = Time.frameCount;
                var kb = Keyboard.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame) { Cancel(); return; }
                if (naming) enter = _field.Poll();
            }

            Fill(area, new Color(0f, 0f, 0f, 0.5f));
            float w = Mathf.Min(560f * scale, area.width), h = 220f * scale, pad = 24f * scale;
            var r = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
            HudArt.Panel(r, scale);
            Fill(new Rect(r.x + 5f * scale, r.y + 5f * scale, r.width - 10f * scale, r.height - 10f * scale), new Color(0.09f, 0.07f, 0.05f, 0.9f));
            float cw = w - 2f * pad;
            string title = _ask switch { Ask.Delete => Lang.T("저장 지우기"), Ask.Overwrite => Lang.T("덮어쓰기"), Ask.Rename => Lang.T("이름 바꾸기"), _ => Lang.T("새 칸에 저장") };
            GUI.Label(new Rect(r.x + pad, r.y + 14f * scale, cw, 34f * scale), title, _head);
            string problem = null;
            if (naming)
            {
                var box = new Rect(r.x + pad, r.y + 60f * scale, cw, 42f * scale);
                GUI.Box(box, GUIContent.none, _box);
                string caret = Mathf.Repeat(Time.unscaledTime, 1f) < 0.55f ? "|" : "";
                var inner = new Rect(box.x + 12f * scale, box.y, box.width - 24f * scale, box.height);
                GUI.Label(inner, _field.Shown + caret, HudArt.Fit(_name, _field.Shown + "|", inner.width));
                _field.PlaceIme(new Vector2(box.x, box.yMax));
                problem = SaveList.NameProblem(_field.Shown, _items, _ask == Ask.Rename ? picked : null);
                GUI.Label(new Rect(box.x, box.yMax + 6f * scale, cw, 26f * scale), problem ?? Lang.F($"{SaveList.MaxName}자까지 쓸 수 있습니다"), _info);
            }
            else
            {
                string ask = _ask == Ask.Delete ? Lang.F($"\"{picked.Title}\" 저장을 지울까요?\n지우면 되살릴 수 없습니다.") : Lang.F($"\"{picked.Title}\" 에 지금 판을 덮어쓸까요?\n전에 저장한 내용은 사라집니다.");
                GUI.Label(new Rect(r.x + pad, r.y + 54f * scale, cw, 84f * scale), ask, _text);
            }

            float bw = 150f * scale, bh = 42f * scale, by = r.yMax - pad * 0.7f - bh;
            if (GUI.Button(new Rect(r.x + pad, by, bw, bh), Lang.T("취소"), _button)) { Cancel(); return; }
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && problem == null;
            string yes = _ask switch { Ask.Delete => Lang.T("지우기"), Ask.Overwrite => Lang.T("덮어쓰기"), Ask.Rename => Lang.T("바꾸기"), _ => Lang.T("저장") };
            if (GUI.Button(new Rect(r.xMax - pad - bw, by, bw, bh), yes, _button) || (enter && problem == null)) Confirm(picked, session);
            GUI.enabled = enabled;
        }

        private void Confirm(SaveEntry picked, PlaySession session)
        {
            var ask = _ask;
            string name = SaveList.CleanName(_field.Shown);
            Cancel();
            switch (ask)
            {
                case Ask.Delete: _message = SaveFiles.Delete(picked) ?? Lang.F($"\"{picked.Title}\" 저장을 지웠습니다"); Reload(); break;
                case Ask.Rename: _message = SaveFiles.Rename(picked, name) ?? Lang.T("이름을 바꿨습니다"); Reload(); break;
                case Ask.Overwrite: SaveFiles.SaveOver(session, picked); _saved = _wasWriting = true; break;
                case Ask.NewSlot: _picked = SaveFiles.SaveNew(session, name); _saved = _wasWriting = true; break;
            }
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = HudArt.Gui(c);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Styles(float scale)
        {
            if (_row != null && Mathf.Approximately(_styleScale, scale)) return;
            _styleScale = scale;
            int F(float px) => Mathf.Max(10, Mathf.RoundToInt(px * scale));
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(19), alignment = TextAnchor.MiddleCenter, wordWrap = false });
            _row = _button;
            _rowOn = HudArt.Selected(_button);
            // 저장 이름에 <b> 같은 글이 있어도 그대로 보이게 richText 를 끈다
            _name = new GUIStyle(GUI.skin.label) { fontSize = F(20), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false, richText = false };
            _name.normal.textColor = new Color(1f, 0.92f, 0.75f);
            _date = new GUIStyle(_name) { fontSize = F(16), fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleRight };
            _date.normal.textColor = new Color(0.93f, 0.9f, 0.82f);
            _info = new GUIStyle(_date) { fontSize = F(15), alignment = TextAnchor.MiddleLeft };
            _info.normal.textColor = new Color(0.86f, 0.82f, 0.72f);
            _text = new GUIStyle(_date) { fontSize = F(18), alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _head = new GUIStyle(_name) { fontSize = F(23) };
            _box = new GUIStyle { border = _button.border };
            _box.normal.background = _button.normal.background;
        }
    }
}
