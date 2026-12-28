using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 노는 생산 건물 알림 (2026-12-27 기획 결정): 미니맵 바로 위에 노는 병영·기마병영 수를 보이고,
    /// 단추나 단축키(<see cref="GameKey.IdleProducer"/>, 기본 ".")로 하나씩 차례로 골라 화면을 옮긴다.
    /// 무엇이 노는지는 시뮬레이션의 <see cref="Battlefield.IdleProducers"/> 가 정한다 (읽기만 함).
    /// </summary>
    public sealed partial class GameHud
    {
        private const float IdleRefreshSeconds = 0.5f;
        private float _idleAge = 99f;
        private List<(Entity Building, IdleProduction Reason)> _idle = new List<(Entity, IdleProduction)>();
        private int _idleCursor = -1;

        /// <summary>지금 노는 생산 건물 (0.5초마다 새로 센다).</summary>
        public IReadOnlyList<(Entity Building, IdleProduction Reason)> IdleProducers => _idle;

        private void RefreshIdle(bool now = false)
        {
            _idleAge += Time.unscaledDeltaTime;
            if (!now && _idleAge < IdleRefreshSeconds) return;
            _idleAge = 0f;
            _idle = Field.GameOver ? new List<(Entity, IdleProduction)>() : Field.IdleProducers(_game.PlayerTeam);
        }

        private bool ShowsIdle => _idle.Count > 0 && Field != null && !Field.GameOver;

        /// <summary>미니맵 바로 위 한 줄.</summary>
        private Rect IdleRect { get { var mm = MinimapRect; float h = 30f * Scale; return new Rect(mm.x - 3f, mm.y - h - 10f * Scale, mm.width + 6f, h); } }

        /// <summary>노는 생산 건물을 하나씩 차례로 고르고 그 자리로 화면을 옮긴다. 옮겼으면 true.</summary>
        public bool JumpToIdleProducer()
        {
            RefreshIdle(now: true);
            if (_idle.Count == 0) return false;
            _idleCursor = (_idleCursor + 1) % _idle.Count;
            var b = _idle[_idleCursor].Building;
            Selection?.ClearSelection();
            _building = b;
            _rts?.GlideTo(Field.PositionOf(b));
            return true;
        }

        private void DrawIdleProducers()
        {
            if (!ShowsIdle) return;
            var r = IdleRect;
            int empty = _idle.Count(i => i.Reason == IdleProduction.Empty), full = _idle.Count - empty;
            string text = (empty > 0 ? Lang.F($"노는 생산 건물 {empty}") : "")
                + (empty > 0 && full > 0 ? "  " : "")
                + (full > 0 ? Lang.F($"<color=#ffb060>부대 가득 {full}</color>") : "");
            string key = KeyBindings.Label(GameKey.IdleProducer);
            if (GUI.Button(r, GUIContent.none, _button)) JumpToIdleProducer();
            float icon = r.height - 6f * Scale;
            GUI.DrawTexture(new Rect(r.x + 4f * Scale, r.y + 3f * Scale, icon, icon), HudIcons.Building(BuildingKind.Barracks));
            float tx = r.x + icon + 10f * Scale, tw = r.width - icon - 14f * Scale;
            string line = $"{text}  <color=#b0b0b0>({key})</color>";
            GUI.Label(new Rect(tx, r.y, tw, r.height), line, HudArt.Fit(_label, line, tw));
            if (r.Contains(Event.current.mousePosition))   // 설명은 줄 바로 위에
            {
                string hint = Lang.T("누르면 노는 병영·기마병영을 하나씩 고릅니다 (부대 가득: 편입 부대에 자리가 없어 새 병력이 다른 부대로 감)");
                float hw = Mathf.Min(_label.CalcSize(new GUIContent(hint)).x + 12f * Scale, ScreenWidth - r.x - 8f * Scale);   // 글 길이에 맞게 (영어는 길다), 화면 밖으로는 줄여서
                HudArt.FloatingLabel(new Rect(r.x, r.y - 30f * Scale, hw, 26f * Scale), hint, HudArt.Fit(_label, hint, hw));
            }
        }
    }
}
