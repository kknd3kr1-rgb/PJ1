using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 소리 (사용자 결정 2026-12-23, 설계 13-7): 전투 소음 층 4개(화면 안 교전 강도), 개별 효과음 최대 16개, 음악 2곡 섞기.
    /// AudioSource 22개를 이 오브젝트 하나에 둔다. 시뮬레이션은 읽기만 한다. 소리는 <see cref="SoundSynth"/> 가 다른 스레드에서 만들고, 음악은 <see cref="MusicBank"/> 에서 받는다.
    /// </summary>
    public sealed class GameSound : MonoBehaviour
    {
        public static GameSound Current { get; private set; }

        /// <summary>효과음 하나. 화면이 없거나(시험) 아직 소리를 만드는 중이면 아무것도 안 한다.</summary>
        public static void Play(SoundKind kind, float gain = 1f) { if (Current != null) Current.PlayNow(kind, gain); }

        const float WatchEvery = 0.5f;
        const float MusicInSeconds = 3f;
        const int SquadLostMin = 5;   // 이보다 작던 부대가 사라진 것은 알리지 않는다

        sealed class Bank { public float[][] Effects, Loops; }

        PlayGame _game;
        Battlefield _source;
        TeamAlerts _alerts;
        Task<Bank> _making;
        AudioClip[] _effects;
        readonly List<AudioClip> _clips = new();
        readonly AudioSource[] _voices = new AudioSource[SoundRules.MaxVoices];
        readonly AudioSource[] _layers = new AudioSource[SoundRules.LayerCount];
        readonly AudioSource[] _music = new AudioSource[2];
        readonly float[] _hits = new float[SoundRules.LayerCount], _level = new float[SoundRules.LayerCount];
        readonly float[] _lastPlayed = new float[Enum.GetValues(typeof(SoundKind)).Length];
        readonly Dictionary<Entity, bool> _complete = new();
        readonly List<int> _squadCounts = new();
        int _nextVoice, _unitsLost;
        float _battle, _watchTimer, _musicGain;
        bool _watched, _countdown, _hungry;

        /// <summary>소리를 다 만들어 틀기 시작했는지 (시험용).</summary>
        public bool Ready => _effects != null;
        /// <summary>평시·전투 음악을 틀기 시작했는지 (시험용).</summary>
        public bool MusicReady => _music[0] != null && _music[0].clip != null;
        public int SourceCount => _voices.Length + _layers.Length + _music.Length;
        public float BattleLevel => _battle;
        public int Played { get; private set; }

        public void Init(PlayGame game)
        {
            _game = game;
            _source = game.Battlefield;
            _source.Ticked += Collect;
            for (int i = 0; i < _lastPlayed.Length; i++) _lastPlayed[i] = -100f;
            for (int i = 0; i < _voices.Length; i++) _voices[i] = Source(false);
            for (int i = 0; i < _layers.Length; i++) _layers[i] = Source(true);
            for (int i = 0; i < _music.Length; i++) _music[i] = Source(true);
            if (FindAnyObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
            _making = Task.Run(Make);
            MusicBank.Prepare(Tune.Peace, Tune.Battle);
            Current = this;
        }

        AudioSource Source(bool loop)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = loop; s.spatialBlend = 0f; s.volume = loop ? 0f : 1f;
            return s;
        }

        static Bank Make()
        {
            var bank = new Bank { Effects = new float[Enum.GetValues(typeof(SoundKind)).Length][], Loops = new float[SoundRules.LayerCount][] };
            for (int i = 0; i < bank.Effects.Length; i++) bank.Effects[i] = SoundSynth.Effect((SoundKind)i);
            for (int i = 0; i < bank.Loops.Length; i++) bank.Loops[i] = SoundSynth.Loop((NoiseLayer)i);
            return bank;
        }

        AudioClip Clip(string name, float[] data)
        {
            var clip = AudioClip.Create("PJ1 " + name, data.Length, 1, SoundSynth.Rate, false);
            clip.SetData(data, 0);
            _clips.Add(clip);
            return clip;
        }

        void OnDestroy()
        {
            if (_source != null) _source.Ticked -= Collect;
            if (_alerts != null) _alerts.Raised -= OnAlert;
            foreach (var c in _clips) if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
            if (Current == this) Current = null;
        }

        /// <summary>소리를 다 만들 때까지 기다렸다가 튼다 (시험용, 게임은 Update 가 기다리지 않고 받는다).</summary>
        public void FinishLoading()
        {
            StartMusic(wait: true);
            if (_making == null) return;
            try { _making.Wait(); } catch (AggregateException) { }   // 오류는 Load 가 남긴다
            Load();
        }

        /// <summary>두 곡이 다 되면 함께 튼다 (박이 맞아야 섞을 때 어긋나지 않는다).</summary>
        void StartMusic(bool wait = false)
        {
            if (MusicReady) return;
            AudioClip peace = MusicBank.Get(Tune.Peace, wait), battle = MusicBank.Get(Tune.Battle, wait);
            if (peace == null || battle == null) return;
            _music[0].clip = peace;
            _music[1].clip = battle;
            foreach (var m in _music) m.Play();
        }

        void Load()
        {
            var making = _making;
            _making = null;
            if (making.IsFaulted) { Debug.LogException(making.Exception); return; }
            var bank = making.Result;
            for (int i = 0; i < _layers.Length; i++) { _layers[i].clip = Clip(((NoiseLayer)i).ToString(), bank.Loops[i]); _layers[i].Play(); }
            var effects = new AudioClip[bank.Effects.Length];
            for (int i = 0; i < effects.Length; i++) effects[i] = Clip(((SoundKind)i).ToString(), bank.Effects[i]);
            _effects = effects;
        }

        void PlayNow(SoundKind kind, float gain)
        {
            float now = Time.unscaledTime, volume = gain * SoundOptions.Master * SoundOptions.Effects;
            if (_effects == null || volume <= 0f || now - _lastPlayed[(int)kind] < SoundRules.MinGap(kind)) return;
            _lastPlayed[(int)kind] = now;
            var voice = _voices[_nextVoice];   // 돌아가며 쓰므로 가장 오래된 소리가 밀려난다 → 동시에 16개까지
            _nextVoice = (_nextVoice + 1) % _voices.Length;
            voice.clip = _effects[(int)kind];
            voice.volume = volume;
            voice.Play();
            Played++;
        }

        /// <summary>틱마다: 화면 안 보이는 맞음을 층별로 세고, 무너진 건물 소리를 낸다. 때린 자리만 보므로 엔티티를 찾지 않는다.</summary>
        void Collect()
        {
            if (this == null) { _source.Ticked -= Collect; return; }   // 에디터 시험에서는 OnDestroy 가 안 불린다
            var cam = _game.Selection != null ? _game.Selection.Camera : Camera.main;
            if (cam == null) return;
            var vision = _source.VisionOf(_game.PlayerTeam);
            var hits = _source.HitsThisTick;
            int step = 1 + hits.Count / SoundRules.MaxHitSamples;
            for (int i = 0; i < hits.Count; i += step)
            {
                var h = hits[i];
                if (h.AttackerType < 0 || !Seen(cam, vision, h.AttackerPosition)) continue;
                _hits[(int)SoundRules.LayerOf(h.AttackerType)] += step;
                _hits[(int)NoiseLayer.Shout] += step * 0.6f;
            }
            var gone = _source.DestroyedBuildingsThisTick;
            for (int i = 0; i < gone.Count; i++)
                if (Seen(cam, vision, gone[i].Position)) PlayNow(SoundKind.Destroyed, 1f);
                else if (gone[i].Team == _game.PlayerTeam) PlayNow(SoundKind.Destroyed, 0.5f);   // 멀리서 무너진 우리 건물
        }

        static bool Seen(Camera cam, VisionMap vision, float2 p)
        {
            var v = cam.WorldToViewportPoint(new Vector3(p.x, 0f, p.y));
            return v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f && (vision == null || vision.IsVisible(p));
        }

        void Update()
        {
            if (_making != null && _making.IsCompleted) Load();
            StartMusic();
            AttachAlerts();
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f || _source == null || _game.Session == null) return;
            bool paused = Time.timeScale == 0f;
            var cam = _game.Selection != null ? _game.Selection.Camera : Camera.main;
            float zoom = cam != null ? SoundRules.ZoomGain(cam.orthographicSize, 12f, 40f) : 1f;
            float effects = SoundOptions.Master * SoundOptions.Effects, all = 0f;
            for (int i = 0; i < _layers.Length; i++)
            {
                float target = paused ? 0f : _hits[i] / dt;   // 이번 프레임에 모인 맞음 → 초당
                _hits[i] = 0f;
                _level[i] = SoundRules.Approach(_level[i], target, dt, 0.4f, 1.2f);
                if (i != (int)NoiseLayer.Shout) all += _level[i];
                _layers[i].volume = SoundRules.Intensity(_level[i]) * zoom * 0.7f * effects;
            }
            if (!paused) _battle = SoundRules.Approach(_battle, SoundRules.Intensity(all), dt, 2f, 8f);
            var mix = SoundRules.MusicMix(_battle);
            float step = Mathf.Min(dt, FadeState.MaxStep);
            if (ScreenFade.Darkening) _musicGain = Mathf.MoveTowards(_musicGain, 0f, step / ScreenFade.OutSeconds);   // 첫 화면으로: 화면과 함께 잦아든다
            else if (MusicReady) _musicGain = Mathf.MoveTowards(_musicGain, 1f, step / MusicInSeconds);   // 첫 화면 음악이 잦아드는 동안 커진다
            float music = _musicGain * SoundOptions.Master * SoundOptions.Music * (paused ? 0.4f : 1f);
            _music[0].volume = mix.x * music;
            _music[1].volume = mix.y * music;

            _watchTimer -= dt;
            if (_watchTimer > 0f || paused) return;
            _watchTimer = WatchEvery;
            Watch();
        }

        /// <summary>경고 알림(13-15)은 HUD 가 만들므로, 생기거나 바뀌면 다시 붙는다.</summary>
        void AttachAlerts()
        {
            var alerts = GameHud.Instance != null ? GameHud.Instance.Alerts : null;
            if (ReferenceEquals(alerts, _alerts)) return;
            if (_alerts != null) _alerts.Raised -= OnAlert;
            _alerts = alerts;
            if (_alerts != null) _alerts.Raised += OnAlert;
        }

        void OnAlert(TeamAlert alert)
        {
            if (alert.IsDanger) PlayNow(SoundKind.Warning, alert.Kind == AlertKind.BaseAttacked ? 1f : 0.6f);
        }

        /// <summary>0.5초마다: 우리 건물 완성, 부대 전멸, 사령부 없음·식량 바닥. 첫 번은 지금 상태만 적는다.</summary>
        void Watch()
        {
            byte team = _game.PlayerTeam;
            foreach (var e in _source.BuildingsOf(team))
            {
                bool complete = _source.BuildingOf(e).Complete;
                if (_watched && complete && _complete.TryGetValue(e, out bool was) && !was) PlayNow(SoundKind.Built, 1f);
                _complete[e] = complete;
            }
            var economy = _source.EconomyOf(team);
            int lost = economy?.UnitsLost ?? 0;
            var squads = _source.SquadsOf(team).Squads;
            for (int i = 0; i < squads.Count; i++)
            {
                if (i >= _squadCounts.Count) _squadCounts.Add(0);
                // 편성을 바꿔 빈 것과 가르려고, 그사이 죽은 유닛이 있을 때만
                if (_watched && squads[i].Count == 0 && _squadCounts[i] >= SquadLostMin && lost > _unitsLost) PlayNow(SoundKind.SquadLost, 1f);
                _squadCounts[i] = squads[i].Count;
            }
            _unitsLost = lost;
            bool countdown = _source.DefeatCountdown(team).HasValue;
            bool hungry = economy != null && economy.Food <= 0f;
            if (_watched && ((countdown && !_countdown) || (hungry && !_hungry))) PlayNow(SoundKind.Warning, 1f);
            _countdown = countdown;
            _hungry = hungry;
            _watched = true;
        }
    }
}
