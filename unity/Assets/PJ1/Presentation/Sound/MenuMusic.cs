using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>첫 화면 음악. 메뉴가 사라지면(판 시작) 스스로 잦아들고 없어진다. 그사이 판에서 쓸 곡도 미리 만든다.</summary>
    public sealed class MenuMusic : MonoBehaviour
    {
        const float InSeconds = 2f, OutSeconds = 2f;

        MainMenu _menu;
        AudioSource _source;
        float _gain;

        public static void Begin(Camera cam, MainMenu menu)
        {
            if (FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();   // 카메라는 판에서도 그대로 쓴다
            var music = new GameObject("Menu Music").AddComponent<MenuMusic>();
            music._menu = menu;
            music._source = music.gameObject.AddComponent<AudioSource>();
            music._source.playOnAwake = false;
            music._source.loop = true;
            music._source.spatialBlend = 0f;
            music._source.volume = 0f;
            MusicBank.Prepare(Tune.Menu, Tune.Peace, Tune.Battle);
        }

        void Update()
        {
            bool open = _menu != null;
            if (_source.clip == null)
            {
                if (!open) { Destroy(gameObject); return; }
                _source.clip = MusicBank.Get(Tune.Menu);
                if (_source.clip == null) return;
                _source.Play();
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, FadeState.MaxStep);   // 판을 차리느라 멈춘 프레임에 뚝 끊기지 않게
            _gain = Mathf.MoveTowards(_gain, open ? 1f : 0f, dt / (open ? InSeconds : OutSeconds));
            _source.volume = _gain * SoundOptions.Master * SoundOptions.Music;
            if (!open && _gain <= 0f) Destroy(gameObject);
        }
    }
}
