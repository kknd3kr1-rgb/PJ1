using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>소리 크기 (ESC 옵션창 소리 탭, 0~1). PlayerPrefs 에 저장한다. 전투 소음은 효과음 크기를 따른다.</summary>
    public static class SoundOptions
    {
        public static float Master { get; private set; } = PlayerPrefs.GetFloat(OptionPrefs.SoundMaster, 0.8f);
        public static float Effects { get; private set; } = PlayerPrefs.GetFloat(OptionPrefs.SoundEffects, 0.8f);
        public static float Music { get; private set; } = PlayerPrefs.GetFloat(OptionPrefs.SoundMusic, 0.5f);

        public static void Set(float master, float effects, float music)
        {
            master = Mathf.Clamp01(master); effects = Mathf.Clamp01(effects); music = Mathf.Clamp01(music);
            if (master == Master && effects == Effects && music == Music) return;
            Master = master; Effects = effects; Music = music;
            PlayerPrefs.SetFloat(OptionPrefs.SoundMaster, master);
            PlayerPrefs.SetFloat(OptionPrefs.SoundEffects, effects);
            PlayerPrefs.SetFloat(OptionPrefs.SoundMusic, music);
        }
    }
}
