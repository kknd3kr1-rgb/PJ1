using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 중 ESC 메뉴 (사용자 결정 2026-12-27): 이어하기·일시정지·저장·불러오기·도움말·설정·첫 화면으로·게임 나가기.
    /// 하위 화면에서 ESC 나 "뒤로" 를 누르면 이 메뉴로 돌아온다. 판을 떠나는 셋(불러오기·첫 화면으로·나가기)은 확인을 한 번 거친다.
    /// </summary>
    public sealed partial class OptionsMenu
    {
        private enum Leave { None, Load, MainMenu, Quit }

        private const float MenuW = 460f, MenuH = 610f;
        private Leave _leave;
        private SaveEntry _leaveTo;   // 불러올 저장

        /// <summary>도움말 창을 닫으면 메뉴로 돌아온다.</summary>
        internal static void OpenMenu()
        {
            if (!IsOpen) Toggle();
            _instance._tab = 0;
        }

        /// <summary>메뉴 단추들. 확인 창이 떠 있으면 그것을 대신 그린다.</summary>
        private void DrawMenu()
        {
            float w = MenuW * K, h = MenuH * K;
            var r = new Rect(Mathf.Round((GameHud.ScreenWidth - w) / 2f), Mathf.Round((GameHud.ScreenHeight - h) / 2f), w, h);
            HudArt.Panel(r, K);
            float pad = 34f * K, x = r.x + pad, cw = w - 2f * pad, rowH = 44f * K, step = rowH + 11f * K, y = r.y + 20f * K;
            GUI.Label(new Rect(x, y, cw, 40f * K), Lang.T("메뉴"), _menuTitle);
            y += 54f * K;
            if (_leave != Leave.None) { DrawLeave(x, y, cw, r.yMax - pad, rowH); return; }

            var game = PlayGame.Current;
            bool over = game == null || game.Session == null || game.Battlefield.GameOver;
            if (Item(Lang.T("이어하기"))) _open = false;
            if (GUI.Button(new Rect(x, y, cw, rowH), Paused ? Lang.T("일시정지 풀기") : Lang.T("일시정지"), Paused ? _on : _button)) SetPaused(!Paused);
            y += step;
            GUI.enabled = !over && game.Session.Mission == 0;   // 연습 미션은 짧은 판이라 저장하지 않는다
            if (Item(Lang.T("저장"))) OpenSaves(saving: true);
            GUI.enabled = true;
            if (Item(Lang.T("불러오기"))) OpenSaves(saving: false);
            GUI.enabled = !over;   // 판이 끝나면 결과 화면을 가리지 않게
            if (Item(Lang.T("도움말"))) { _open = false; HelpOverlay.Open(); }
            GUI.enabled = true;
            if (Item(Lang.T("설정"))) _tab = 1;
            if (Item(Lang.T("첫 화면으로"))) { if (over) PresentationBootstrap.ReturnToMenu(); else _leave = Leave.MainMenu; }
            if (Item(Lang.T("게임 나가기"))) { if (over) Quit(); else _leave = Leave.Quit; }
            string note = !over && game.Session.Mission > 0 ? Lang.T("연습 미션은 저장되지 않습니다") : Lang.T("5분마다 자동 저장됩니다");
            GUI.Label(new Rect(x, y - 4f * K, cw, 30f * K), note, HudArt.Fit(_smallCenter, note, cw));

            bool Item(string text)
            {
                bool hit = GUI.Button(new Rect(x, y, cw, rowH), text, HudArt.Fit(_button, text, cw - 12f * K));
                y += step;
                return hit;
            }
        }

        private void OpenSaves(bool saving)
        {
            _saving = true;
            _loading = !saving;
            _saves.Open(saving);
        }

        /// <summary>판을 떠나기 전 확인.</summary>
        private void DrawLeave(float x, float y, float cw, float bottom, float rowH)
        {
            string ask = _leave switch
            {
                Leave.Load => Lang.F($"\"{_leaveTo.Title}\" 저장을 불러올까요?"),
                Leave.MainMenu => Lang.T("첫 화면으로 돌아갈까요?"),
                _ => Lang.T("게임을 끝낼까요?"),
            };
            GUI.Label(new Rect(x, y + 40f * K, cw, 70f * K), ask, _ask);
            GUI.Label(new Rect(x, y + 120f * K, cw, 70f * K), Lang.T("마지막으로 저장한 뒤의 진행은 사라집니다"), _askSmall);
            float bw = (cw - 14f * K) / 2f, by = bottom - rowH;
            if (GUI.Button(new Rect(x, by, bw, rowH), Lang.T("취소"), _button)) { _leave = Leave.None; return; }
            string yes = _leave switch { Leave.Load => Lang.T("불러오기"), Leave.MainMenu => Lang.T("첫 화면으로"), _ => Lang.T("게임 나가기") };
            if (!GUI.Button(new Rect(x + bw + 14f * K, by, bw, rowH), yes, HudArt.Fit(_button, yes, bw - 12f * K))) return;
            var (leave, slot) = (_leave, _leaveTo);
            _leave = Leave.None;
            _open = false;
            if (leave == Leave.Load) PresentationBootstrap.LoadFromGame(slot);
            else if (leave == Leave.MainMenu) PresentationBootstrap.ReturnToMenu();
            else Quit();
        }

        /// <summary>마우스 탭: 화면 이동·돌리기·확대 속도, 가장자리 이동.</summary>
        private void MouseTab(float x, float y, float cw, float rowH)
        {
            float colW = Mathf.Min(cw, 680f * K), cx = x + (cw - colW) / 2f;
            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("화면 속도"), K);
            y += 42f * K;
            float Speed(string name, float now) => CameraOptions.FromSlider(Slider(name, CameraOptions.ToSlider(now), v => Percent(CameraOptions.FromSlider(v)), cx, ref y, colW, rowH));
            float pan = Speed(Lang.T("화면 이동"), CameraOptions.Pan);
            float rotate = Speed(Lang.T("화면 돌리기"), CameraOptions.Rotate);
            float zoom = Speed(Lang.T("확대·축소"), CameraOptions.Zoom);
            CameraOptions.Set(pan, rotate, zoom);
            y += 8f * K;
            HudArt.Section(new Rect(cx, y, colW, 30f * K), Lang.T("화면 가장자리"), K);
            y += 42f * K;
            Choice2(cx, y, 170f * K, colW - 170f * K, rowH, Lang.T("가장자리로 이동"), Lang.T("켜기"), Lang.T("끄기"), CameraOptions.EdgeScroll,
                () => CameraOptions.SetEdgeScroll(true), () => CameraOptions.SetEdgeScroll(false));
            y += rowH + 12f * K;
            GUI.Label(new Rect(cx, y, colW, 80f * K), Lang.T("켜면 마우스를 화면 끝에 댔을 때 화면이 움직입니다. 꺼도 방향키와 미니맵으로 움직일 수 있습니다\n마우스 화살표의 빠르기는 윈도우 설정에서 바꿉니다"), _help);
        }

        private static void ResetMouse()
        {
            CameraOptions.Set(1f, 1f, 1f);
            CameraOptions.SetEdgeScroll(true);
        }

        private static string Percent(float value) => $"{Mathf.RoundToInt(value * 100f)}%";
    }
}
