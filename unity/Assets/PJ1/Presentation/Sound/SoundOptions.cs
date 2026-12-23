using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>소리 크기 (ESC 옵션창 소리 탭, 0~1). PlayerPrefs 에 저장한다. 전투 소음은 효과음 크기를 따른다.</summary>
    public static class SoundOptions
    {
        public static float Master { get; private set; } = PlayerPrefs.GetFloat("pj1.sound.master", 0.8f);
        public static float Effects { get; private set; } = PlayerPrefs.GetFloat("pj1.sound.effects", 0.8f);
        public static float Music { get; private set; } = PlayerPrefs.GetFloat("pj1.sound.music", 0.5f);

        public static void Set(float master, float effects, float music)
        {
            master = Mathf.Clamp01(master); effects = Mathf.Clamp01(effects); music = Mathf.Clamp01(music);
            if (master == Master && effects == Effects && music == Music) return;
            Master = master; Effects = effects; Music = music;
            PlayerPrefs.SetFloat("pj1.sound.master", master);
            PlayerPrefs.SetFloat("pj1.sound.effects", effects);
            PlayerPrefs.SetFloat("pj1.sound.music", music);
        }
    }
}
