using System;
using System.Collections.Generic;

namespace PJ1.Presentation
{
    /// <summary>스팀의 도전과제·통계 함수 (<see cref="SteamAchievements"/> 가 진짜 스팀으로, 시험은 가짜로 채운다).</summary>
    public interface ISteamStats
    {
        /// <summary>false = 스팀에 그 이름이 없거나 아직 게시하지 않음.</summary>
        bool TryGet(string id, out bool achieved);
        bool Set(string id);
        bool SetStat(string name, int value);
        /// <summary>바꾼 것을 서버로 보낸다. 알림도 이때 뜬다. false = 보내지 못함.</summary>
        bool Store();
    }

    /// <summary>
    /// 게임 기록을 스팀에 맞추는 규칙. 방향은 게임 → 스팀 하나뿐이다 (스팀에만 있는 것은 건드리지 않는다).
    /// 보내지 못하면 조금 뒤 다시 보낸다. 스팀에 없는 이름은 한 번만 알리고 넘어간다.
    /// </summary>
    public sealed class SteamAchievementSync
    {
        /// <summary>보내기에 실패한 뒤 다시 해 보기까지 (초). 스팀은 자주 부르지 말라고 한다 (초가 아니라 분 단위).</summary>
        public const float RetrySeconds = 60f;

        private readonly ISteamStats _steam;
        private readonly Action<string> _log;
        private readonly HashSet<string> _unknown = new HashSet<string>();
        private bool _dirty;
        private float _wait;

        public SteamAchievementSync(ISteamStats steam, Action<string> log) { _steam = steam; _log = log; }

        /// <summary>보내지 못한 것이 남아 있는지.</summary>
        public bool Pending => _dirty;

        /// <summary>시작할 때: 게임에서 땄는데 스팀에 없는 것을 올린다. 올린 수를 돌려준다.</summary>
        public int Begin(IEnumerable<string> unlocked)
        {
            int added = 0;
            foreach (string id in unlocked) if (Raise(id)) added++;
            Send();
            return added;
        }

        /// <summary>게임에서 새로 땄을 때. 바로 보내 스팀 알림이 뜨게 한다.</summary>
        public void Unlock(string id)
        {
            if (Raise(id)) Send();
        }

        /// <summary>진행 막대용 통계. 여기서는 적어 두기만 하고 보내기는 <see cref="Flush"/> 나 다음 달성 때 한다.</summary>
        public void Stat(string name, int value)
        {
            if (_unknown.Contains(name)) return;
            if (_steam.SetStat(name, value)) { if (!_dirty) { _dirty = true; _wait = RetrySeconds; } }
            else Unknown(name);
        }

        /// <summary>적어 둔 것이 있으면 지금 보낸다 (판이 끝났을 때 등).</summary>
        public void Flush() { if (_dirty) Send(); }

        /// <summary>프레임마다: 남은 것이 있으면 <see cref="RetrySeconds"/> 마다 보낸다.</summary>
        public void Update(float seconds)
        {
            if (!_dirty) return;
            _wait -= seconds;
            if (_wait <= 0f) Send();
        }

        /// <summary>서버가 저장하지 못했다고 알려 왔을 때.</summary>
        public void StoreFailed() { _dirty = true; _wait = RetrySeconds; }

        private bool Raise(string id)
        {
            if (_unknown.Contains(id)) return false;
            if (!_steam.TryGet(id, out bool achieved)) { Unknown(id); return false; }
            if (achieved) return false;
            if (!_steam.Set(id)) { Unknown(id); return false; }
            return _dirty = true;
        }

        private void Send()
        {
            if (!_dirty) return;
            if (_steam.Store()) _dirty = false;
            else _wait = RetrySeconds;
        }

        private void Unknown(string name)
        {
            if (_unknown.Add(name)) _log($"[스팀] '{name}' 이(가) 스팀에 없음 (등록·게시 전이거나 이름이 다름)");
        }
    }
}
