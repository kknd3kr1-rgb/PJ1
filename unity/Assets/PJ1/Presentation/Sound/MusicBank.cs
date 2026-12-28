using System;
using System.Threading.Tasks;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 배경 음악을 한 번만 만들어 게임을 끌 때까지 둔다 (메뉴 → 판 → 메뉴를 오가도 다시 만들지 않는다).
    /// 다른 스레드 하나에서 차례로 만든다. 부르는 쪽은 모두 메인 스레드다.
    /// </summary>
    public static class MusicBank
    {
        static readonly int Count = Enum.GetValues(typeof(Tune)).Length;
        static readonly AudioClip[] Clips = new AudioClip[Count];
        static readonly Task<float[]>[] Making = new Task<float[]>[Count];
        static readonly bool[] Failed = new bool[Count];
        static Task _last = Task.CompletedTask;

        /// <summary>적은 차례로 만들기 시작한다. 이미 있거나 만드는 중인 곡은 건너뛴다.</summary>
        public static void Prepare(params Tune[] tunes)
        {
            foreach (var tune in tunes)
            {
                int i = (int)tune;
                if (Clips[i] != null || Making[i] != null || Failed[i]) continue;
                _last = Making[i] = _last.ContinueWith(_ => SoundSynth.Music(tune), TaskScheduler.Default);
            }
        }

        /// <summary>다 만든 곡. 아직이면 null (wait 이면 기다린다, 시험용).</summary>
        public static AudioClip Get(Tune tune, bool wait = false)
        {
            int i = (int)tune;
            if (Clips[i] != null) return Clips[i];
            Prepare(tune);
            var making = Making[i];
            if (making == null) return null;   // 만들다 실패한 곡: 음악 없이 간다
            if (wait) try { making.Wait(); } catch (AggregateException) { }   // 오류는 아래에서 남긴다
            if (!making.IsCompleted) return null;
            Making[i] = null;
            if (making.IsFaulted) { Failed[i] = true; Debug.LogException(making.Exception); return null; }
            var data = making.Result;
            var clip = AudioClip.Create("PJ1 음악 " + tune, data.Length, 1, SoundSynth.Rate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;   // 장면을 다시 열어도 남는다
            clip.SetData(data, 0);
            return Clips[i] = clip;
        }
    }
}
