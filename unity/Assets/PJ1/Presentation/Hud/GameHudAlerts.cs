using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>경고 알림 화면 (설계 13-15): 위 가운데 글자 줄, 미니맵 2초 깜빡임, Space 로 최근 경고 자리 이동.</summary>
    public sealed partial class GameHud
    {
        private const float AlertTextSeconds = 5f, BlinkSeconds = 2f;
        private float _alertAge = 99f;

        public TeamAlerts Alerts { get; private set; }

        private void AttachAlerts()
        {
            Alerts?.Dispose();
            Alerts = new TeamAlerts(Field, _game.PlayerTeam) { SquadName = KeyBindings.SquadName };
            Alerts.Raised += _ => _alertAge = 0f;
        }

        /// <summary>Space: 마지막 경고 자리로, 다시 누르면 그 앞 경고로. 옮겼으면 true.</summary>
        public bool JumpToAlert()
        {
            if (Alerts?.NextJump() is not { } alert) return false;
            _rts?.CenterOn(alert.Position);
            return true;
        }

        private void DrawAlert()
        {
            if (Alerts == null || Alerts.Recent.Count == 0 || _alertAge > AlertTextSeconds) return;
            var a = Alerts.Recent[0];
            // 사령부 없음 경고(DrawVictory)가 바로 위 줄을 쓴다
            HudArt.FloatingLabel(new Rect(ScreenWidth * 0.5f - 260f * Scale, TopRect.height + 32f * Scale, 520f * Scale, 26f * Scale),
                $"<color={(a.IsDanger ? "#ff9060" : "#a0e0a0")}>{a.Text}</color>  <color=#b0b0b0>(Space: 그 자리로)</color>", _lineCenter);
        }

        /// <summary>요충지 점령 승리 (13-1 C): 지키는 수, 누가 절반 넘게 지키면 이기기까지 남은 시간.</summary>
        private void DrawPointVictory()
        {
            var f = Field;
            if (!f.PointVictoryOn || f.GameOver || f.StrategicHolders.Length < PointVictoryRules.MinPoints) return;
            byte me = _game.PlayerTeam;
            string text = $"요충지 {f.PointsHeldBy(me)}/{f.StrategicHolders.Length}";
            if (f.PointLeader >= 0)
            {
                int left = Mathf.CeilToInt(Mathf.Max(0f, PointVictoryRules.HoldSeconds - f.PointHeldSeconds));
                bool mine = f.PointLeader == me;
                text += $"   <color={(mine ? "#ffd060" : "#ff7060")}>{(mine ? "내가" : $"팀 {f.PointLeader + 1}이(가)")} 절반 넘게 점령: {left / 60}:{left % 60:00} 뒤 승리</color>";
            }
            HudArt.FloatingLabel(new Rect(10f * Scale, TopRect.height + 6f * Scale, 600f * Scale, 26f * Scale), text, _label);
        }

        private void DrawAlertBlink(Rect minimap)
        {
            if (Alerts == null || Mathf.Repeat(_alertAge, 0.4f) > 0.25f) return;
            float now = _game.Session.GameTime;
            var old = GUI.color;
            foreach (var a in Alerts.Recent)
            {
                if (now - a.Time > BlinkSeconds) continue;
                float2 uv = math.saturate((a.Position + new float2(_game.Map.HalfWidth, _game.Map.HalfHeight)) / new float2(2f * _game.Map.HalfWidth, 2f * _game.Map.HalfHeight));
                float s = 9f * Scale;
                GUI.color = a.IsDanger ? new Color(1f, 0.25f, 0.15f) : new Color(0.5f, 1f, 0.5f);
                GUI.DrawTexture(new Rect(minimap.xMin + uv.x * minimap.width - s / 2f, minimap.yMax - uv.y * minimap.height - s / 2f, s, s), _white);
            }
            GUI.color = old;
        }
    }
}
