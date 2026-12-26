using System.Linq;
using PJ1.Simulation;
using Steamworks;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 안 도전과제(판정·기록은 게임 쪽)를 스팀에 알린다. <see cref="SteamLink"/> 가 연결된 뒤에만 만든다 → 스팀이 없으면 아무것도 하지 않는다.
    /// 규칙은 <see cref="SteamAchievementSync"/>, 여기는 진짜 스팀 함수를 잇기만 한다.
    /// 시험용 앱 번호(480)로는 보내지 않는다: 우리 도전과제가 없고, 이름이 같으면 Spacewar 기록을 건드린다.
    /// </summary>
    public sealed class SteamAchievements : MonoBehaviour, ISteamStats
    {
        /// <summary>"전장의 지배자" 진행 막대에 잇는 스팀 통계 이름 (파트너 사이트에 등록할 이름, docs/achievements-plan.md 6장).</summary>
        public const string KillsStat = "KILLS_TOTAL";

        private SteamAchievementSync _sync;
        private AchievementRecord _record;
        private int _sentKills;
        private Callback<UserStatsStored_t> _stored;

        private void Awake()
        {
            _sync = new SteamAchievementSync(this, m => Debug.LogWarning(m));
            _stored = Callback<UserStatsStored_t>.Create(OnStored);
            _record = AchievementStore.Record;
            _record.Unlocked += OnUnlocked;
            _record.Changed += OnChanged;
            SendKills();
            int added = _sync.Begin(_record.UnlockedKeys.Where(k => Achievements.Find(k) != null));   // 나중 버전의 모르는 이름은 뺀다
            _sync.Flush();
            if (added > 0) Debug.Log($"[스팀] 게임에서 땄던 도전과제 {added}개를 올림");
        }

        private void Update() { if (SteamLink.Connected) _sync.Update(Time.unscaledDeltaTime); }

        private void OnDestroy()
        {
            _stored?.Dispose();
            if (_record == null) return;
            _record.Unlocked -= OnUnlocked;
            _record.Changed -= OnChanged;
        }

        private void OnUnlocked(Achievement a) => _sync.Unlock(a.Key);

        /// <summary>누적 처치는 본 게임이 끝날 때만 바뀐다 → 바뀌면 바로 보낸다.</summary>
        private void OnChanged() { if (SendKills()) _sync.Flush(); }

        private bool SendKills()
        {
            int kills = _record.Progress(Achievements.FieldMaster);
            if (kills == _sentKills) return false;
            _sentKills = kills;
            _sync.Stat(KillsStat, kills);
            return true;
        }

        private void OnStored(UserStatsStored_t r)
        {
            // 값이 거절된 것(InvalidParam)은 다시 보내도 같으므로 알리기만 한다
            if (r.m_eResult == EResult.k_EResultOK) return;
            Debug.LogWarning($"[스팀] 도전과제 저장 실패: {r.m_eResult}");
            if (r.m_eResult != EResult.k_EResultInvalidParam) _sync.StoreFailed();
        }

        bool ISteamStats.TryGet(string id, out bool achieved)
        {
            achieved = false;
            return SteamLink.Connected && SteamUserStats.GetAchievement(id, out achieved);
        }
        bool ISteamStats.Set(string id) => SteamLink.Connected && SteamUserStats.SetAchievement(id);
        // 스팀 값이 더 크면 그대로 둔다 (기록 파일을 잃어도 진행이 줄지 않게)
        bool ISteamStats.SetStat(string name, int value)
            => SteamLink.Connected && SteamUserStats.GetStat(name, out int now) && (now >= value || SteamUserStats.SetStat(name, value));
        bool ISteamStats.Store() => SteamLink.Connected && SteamUserStats.StoreStats();
    }
}
