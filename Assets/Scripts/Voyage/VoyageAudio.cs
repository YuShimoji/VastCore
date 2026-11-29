using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.Voyage
{
    public enum AudioBus
    {
        Music,
        Ambience,
        Effects,
        Interface,
        Voice,
    }

    public enum VoyageReverbKind
    {
        OpenAir,
        ShipInterior,
        Cave,
    }

    /// <summary>
    /// 音の再生の窓口。音は名前（cue）で呼び、次の順で探す:
    /// Resources/GameAudioLocal/&lt;cue&gt;（手持ち・Pixabay など公開リポジトリに置けない音。git に入れない）、
    /// Resources/GameAudio/&lt;cue&gt;（CC0）。どちらにも「&lt;cue&gt;_01」〜「_16」の連番があれば、鳴らす度に選び分ける。
    /// どこにも無い音は鳴らさない（コードで作る仮の効果音は使わない）。
    /// 音楽と環境音は、場面に合わせて重みを変え、途切れずに切り替える。
    /// </summary>
    [DefaultExecutionOrder(-180)]
    public sealed class VoyageAudio : MonoBehaviour
    {
        public static VoyageAudio Instance { get; private set; }

        private const int OneShotVoices = 24;
        private const float MusicFade = 4.5f;
        private const float AmbienceFade = 2.5f;

        private sealed class VoiceSlot
        {
            public AudioSource Source;
            public AudioBus Bus;
            public float StartedAt;
        }

        private static readonly string[] Roots = { "GameAudioLocal/", "GameAudio/" };
        private readonly Dictionary<string, AudioClip[]> _clips = new Dictionary<string, AudioClip[]>();
        private readonly Dictionary<string, int> _lastPick = new Dictionary<string, int>();
        private readonly Dictionary<string, float> _cueCooldowns = new Dictionary<string, float>();
        private readonly List<VoiceSlot> _voices = new List<VoiceSlot>();
        private int _nextVoice;

        private VoyageSettings _settings;
        private AudioListener _listener;
        private AudioLowPassFilter _muffle;
        private AudioReverbFilter _reverb;
        private float _muffleTarget = 22000f;
        private VoyageReverbKind _reverbKind = VoyageReverbKind.OpenAir;

        // 音楽: 2 本を交互に使って重ねて切り替える
        private AudioSource _musicA;
        private AudioSource _musicB;
        private float _musicFracA;
        private float _musicFracB;
        private bool _musicOnA = true;
        private string _musicCue;
        private float _musicLevel = 1f;

        // 環境音: cue ごとに 1 本。目標の重みへ近づける（空き Source はプールする）
        private sealed class Bed
        {
            public AudioSource Source;
            public float Weight;
            public float Target;
        }

        private readonly Dictionary<string, Bed> _beds = new Dictionary<string, Bed>();
        private readonly Stack<AudioSource> _bedPool = new Stack<AudioSource>();
        private readonly Dictionary<string, float> _ambienceTargets = new Dictionary<string, float>();
        private readonly List<string> _scratch = new List<string>();
        private static AnimationCurve s_rolloffCurve;

        /// <summary>聞く位置（毎フレーム、この Transform の位置と向きへ AudioListener を移す）。</summary>
        public Func<Transform> ListenerTarget;

        public static VoyageAudio Create(Transform parent, VoyageSettings settings)
        {
            var go = new GameObject("Voyage Audio");
            go.transform.SetParent(parent, false);
            var audio = go.AddComponent<VoyageAudio>();
            audio._settings = settings;
            return audio;
        }

        private void Awake()
        {
            Instance = this;
            var listenerGo = new GameObject("Voyage Listener");
            listenerGo.transform.SetParent(transform, false);
            _listener = listenerGo.AddComponent<AudioListener>();
            _muffle = listenerGo.AddComponent<AudioLowPassFilter>();
            _muffle.cutoffFrequency = 22000f;
            _reverb = listenerGo.AddComponent<AudioReverbFilter>();
            _reverb.reverbPreset = AudioReverbPreset.Off;
            _reverb.enabled = false;
            _musicA = CreateSource("Music A", false);
            _musicB = CreateSource("Music B", false);
            _musicA.loop = _musicB.loop = true;
            _musicA.bypassListenerEffects = _musicB.bypassListenerEffects = true;
            _musicA.ignoreListenerPause = _musicB.ignoreListenerPause = true;
            for (int i = 0; i < OneShotVoices; i++)
                _voices.Add(new VoiceSlot { Source = CreateSource("Voice " + i, false) });
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public VoyageSettings Settings
        {
            get { return _settings; }
            set { _settings = value; }
        }

        public static void ConfigureSpatialRolloff(AudioSource source, float minDistance, float maxDistance)
        {
            if (s_rolloffCurve == null)
            {
                s_rolloffCurve = new AnimationCurve(
                    new Keyframe(0f, 1f, 0f, -1.8f),
                    new Keyframe(0.08f, 0.72f, -1.5f, -1.1f),
                    new Keyframe(0.25f, 0.35f, -0.8f, -0.55f),
                    new Keyframe(0.6f, 0.1f, -0.32f, -0.22f),
                    new Keyframe(1f, 0f, -0.18f, 0f));
            }
            source.rolloffMode = AudioRolloffMode.Custom;
            source.minDistance = minDistance;
            source.maxDistance = Mathf.Max(minDistance + 0.5f, maxDistance);
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, s_rolloffCurve);
        }

        private AudioSource CreateSource(string name, bool spatial)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = spatial ? 1f : 0f;
            source.dopplerLevel = 0f;
            ConfigureSpatialRolloff(source, 1.5f, 40f);
            return source;
        }

        public float BusVolume(AudioBus bus)
        {
            VoyageSettings s = _settings ?? new VoyageSettings();
            float b;
            switch (bus)
            {
                case AudioBus.Music: b = s.MusicVolume; break;
                case AudioBus.Ambience: b = s.AmbienceVolume; break;
                case AudioBus.Interface: b = s.InterfaceVolume; break;
                case AudioBus.Voice: b = s.VoiceVolume; break;
                default: b = s.EffectsVolume; break;
            }
            return Mathf.Clamp01(s.MasterVolume) * Mathf.Clamp01(b);
        }

        // ---- 音の素材 ----

        /// <summary>cue の音（連番があれば全部）。無ければ空の配列。</summary>
        public AudioClip[] Clips(string cue)
        {
            AudioClip[] found;
            if (string.IsNullOrEmpty(cue)) return Array.Empty<AudioClip>();
            if (_clips.TryGetValue(cue, out found)) return found;
            var list = new List<AudioClip>();
            for (int r = 0; r < Roots.Length && list.Count == 0; r++)
            {
                AudioClip single = Resources.Load<AudioClip>(Roots[r] + cue);
                if (single != null) list.Add(single);
                for (int i = 1; i <= 16; i++)
                {
                    AudioClip numbered = Resources.Load<AudioClip>(Roots[r] + cue + "_" + i.ToString("00"));
                    if (numbered == null)
                    {
                        if (i > 1) break;
                        continue;
                    }
                    list.Add(numbered);
                }
            }
            found = list.ToArray();
            _clips[cue] = found;
            return found;
        }

        public bool Has(string cue)
        {
            return Clips(cue).Length > 0;
        }

        /// <summary>連番から、直前と違う 1 つを選ぶ。</summary>
        public AudioClip Pick(string cue)
        {
            AudioClip[] clips = Clips(cue);
            if (clips.Length == 0) return null;
            if (clips.Length == 1) return clips[0];
            int last;
            if (!_lastPick.TryGetValue(cue, out last)) last = -1;
            int index = last >= 0 ? UnityEngine.Random.Range(0, clips.Length - 1) : UnityEngine.Random.Range(0, clips.Length);
            if (last >= 0 && index >= last) index++;
            _lastPick[cue] = index;
            return clips[index];
        }

        /// <summary>最初に見つかった cue（候補を順に試す）。</summary>
        public string FirstAvailable(params string[] cues)
        {
            for (int i = 0; i < cues.Length; i++)
                if (Has(cues[i])) return cues[i];
            return null;
        }

        // ---- 1 回鳴らす音 ----

        /// <summary>画面の音・会話の音など、位置を持たない音。</summary>
        public AudioSource Play(string cue, AudioBus bus, float volume = 1f, float pitchJitter = 0.04f, float minInterval = 0f)
        {
            return PlayAt(cue, bus, null, volume, pitchJitter, 30f, minInterval);
        }

        /// <summary>位置のある音（足音・機械の音）。position が null なら位置を持たない。</summary>
        public AudioSource PlayAt(string cue, AudioBus bus, Vector3? position, float volume = 1f, float pitchJitter = 0.04f, float maxDistance = 30f, float minInterval = 0f)
        {
            if (string.IsNullOrEmpty(cue)) return null;
            float now = Time.unscaledTime;
            if (minInterval > 0f && _cueCooldowns.TryGetValue(cue, out float nextAllowed) && now < nextAllowed)
                return null;
            AudioClip clip = Pick(cue);
            if (clip == null) return null;
            if (minInterval > 0f) _cueCooldowns[cue] = now + minInterval;

            VoiceSlot slot = NextVoice(bus);
            AudioSource source = slot.Source;
            slot.Bus = bus;
            slot.StartedAt = now;
            source.clip = clip;
            source.volume = Mathf.Clamp01(volume) * BusVolume(bus);
            source.pitch = 1f + UnityEngine.Random.Range(-pitchJitter, pitchJitter);
            source.bypassListenerEffects = bus == AudioBus.Interface;
            source.ignoreListenerPause = bus == AudioBus.Interface;
            if (position.HasValue)
            {
                source.spatialBlend = 1f;
                ConfigureSpatialRolloff(source, Mathf.Clamp(maxDistance * 0.08f, 1.0f, 3.0f), maxDistance);
                source.transform.position = position.Value;
            }
            else
            {
                source.spatialBlend = 0f;
                source.transform.localPosition = Vector3.zero;
            }
            source.Play();
            return source;
        }

        private static int BusPriority(AudioBus bus)
        {
            switch (bus)
            {
                case AudioBus.Interface: return 4;
                case AudioBus.Voice: return 3;
                case AudioBus.Music: return 3;
                case AudioBus.Effects: return 2;
                default: return 1;
            }
        }

        private VoiceSlot NextVoice(AudioBus incomingBus)
        {
            for (int i = 0; i < _voices.Count; i++)
            {
                VoiceSlot s = _voices[(_nextVoice + i) % _voices.Count];
                if (!s.Source.isPlaying)
                {
                    _nextVoice = (_nextVoice + i + 1) % _voices.Count;
                    return s;
                }
            }
            // 再生中から優先度が最も低く、最も古い声を選ぶ
            int incomingPrio = BusPriority(incomingBus);
            VoiceSlot victim = _voices[_nextVoice];
            int victimPrio = int.MaxValue;
            float victimTime = float.MaxValue;
            for (int i = 0; i < _voices.Count; i++)
            {
                VoiceSlot candidate = _voices[i];
                int prio = BusPriority(candidate.Bus);
                if (prio < victimPrio || (prio == victimPrio && candidate.StartedAt < victimTime))
                {
                    victim = candidate;
                    victimPrio = prio;
                    victimTime = candidate.StartedAt;
                }
            }
            _nextVoice = (_voices.IndexOf(victim) + 1) % _voices.Count;
            if (victimPrio <= incomingPrio) victim.Source.Stop();
            return victim;
        }

        public void Ui(UiSound sound)
        {
            switch (sound)
            {
                case UiSound.Move: Play(FirstAvailable("ui_move", "ui_move_soft"), AudioBus.Interface, 0.55f, 0.02f); break;
                case UiSound.Confirm: Play(FirstAvailable("ui_confirm"), AudioBus.Interface, 0.8f, 0.01f); break;
                case UiSound.Back: Play(FirstAvailable("ui_back", "ui_confirm"), AudioBus.Interface, 0.7f, 0.01f); break;
                case UiSound.Adjust: Play(FirstAvailable("ui_adjust", "ui_move"), AudioBus.Interface, 0.5f, 0.03f); break;
                case UiSound.Open: Play(FirstAvailable("ui_open", "ui_confirm"), AudioBus.Interface, 0.75f, 0.01f); break;
                case UiSound.Close: Play(FirstAvailable("ui_close", "ui_back"), AudioBus.Interface, 0.7f, 0.01f); break;
            }
        }

        // ---- 音楽 ----

        /// <summary>音楽を cue へ切り替える（候補を順に試し、最初にある曲）。同じ曲なら何もしない。null で無音へ。</summary>
        public void SetMusic(params string[] candidates)
        {
            string cue = candidates == null || candidates.Length == 0 ? null : FirstAvailable(candidates);
            if (cue == _musicCue) return;
            _musicCue = cue;
            AudioSource incoming = _musicOnA ? _musicB : _musicA;
            _musicOnA = !_musicOnA;
            if (_musicOnA) _musicFracA = 0f;
            else _musicFracB = 0f;
            AudioClip clip = cue != null ? Pick(cue) : null;
            if (clip != null)
            {
                incoming.clip = clip;
                incoming.volume = 0f;
                // 同じ曲を最初から始めると「切り替わった」と分かりやすすぎる。途中の位置から入る
                incoming.time = clip.length > 60f ? UnityEngine.Random.Range(0f, clip.length * 0.6f) : 0f;
                incoming.Play();
            }
            else
            {
                incoming.Stop();
                incoming.clip = null;
            }
        }

        /// <summary>音響空間（屋外・船内・洞窟）を聞き手のリバーブへ反映する。</summary>
        public void SetReverb(VoyageReverbKind kind)
        {
            if (_reverb == null || _reverbKind == kind) return;
            _reverbKind = kind;
            switch (kind)
            {
                case VoyageReverbKind.ShipInterior:
                    _reverb.enabled = true;
                    _reverb.dryLevel = 0f;
                    _reverb.room = -1500f;
                    _reverb.roomHF = -800f;
                    _reverb.decayTime = 0.68f;
                    _reverb.reflectionsLevel = -950f;
                    _reverb.reverbLevel = -1100f;
                    _reverb.diffusion = 75f;
                    break;
                case VoyageReverbKind.Cave:
                    _reverb.enabled = true;
                    _reverb.dryLevel = -50f;
                    _reverb.room = -450f;
                    _reverb.roomHF = -600f;
                    _reverb.decayTime = 2.4f;
                    _reverb.reflectionsLevel = -350f;
                    _reverb.reverbLevel = -250f;
                    _reverb.diffusion = 95f;
                    break;
                default:
                    _reverb.enabled = false;
                    break;
            }
        }

        public string MusicCue { get { return _musicCue; } }

        /// <summary>音楽を一時的に下げる（会話・一時停止の間）。1 が通常。</summary>
        public float MusicLevel
        {
            get { return _musicLevel; }
            set { _musicLevel = Mathf.Clamp01(value); }
        }

        // ---- 環境音 ----

        /// <summary>今の場面の環境音の重み（cue → 0〜1）。ここに無い cue は 0 へ下げて止める。</summary>
        public void SetAmbience(IDictionary<string, float> weights)
        {
            _ambienceTargets.Clear();
            if (weights == null) return;
            foreach (KeyValuePair<string, float> pair in weights)
                if (pair.Value > 0.001f && Has(pair.Key)) _ambienceTargets[pair.Key] = Mathf.Clamp01(pair.Value);
        }

        /// <summary>一時停止中は、効果音と環境音をこもらせる。</summary>
        public bool Muffled
        {
            set { _muffleTarget = value ? 900f : 22000f; }
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            Transform target = ListenerTarget != null ? ListenerTarget() : null;
            if (target != null)
                _listener.transform.SetPositionAndRotation(target.position, target.rotation);

            _muffle.cutoffFrequency = Mathf.Lerp(_muffle.cutoffFrequency, _muffleTarget, 1f - Mathf.Exp(-dt * 6f));

            // 音楽の重ね合わせ（等パワー: bus=0 でもフェード位相が壊れないよう明示比率で進める）
            float music = BusVolume(AudioBus.Music) * _musicLevel;
            float step = dt / MusicFade;
            _musicFracA = Mathf.MoveTowards(_musicFracA, _musicOnA && _musicA.clip != null ? 1f : 0f, step);
            _musicFracB = Mathf.MoveTowards(_musicFracB, !_musicOnA && _musicB.clip != null ? 1f : 0f, step);
            SetFade(_musicA, _musicFracA, music);
            SetFade(_musicB, _musicFracB, music);
            if (!_musicOnA && _musicFracA <= 0f && _musicA.isPlaying) _musicA.Stop();
            if (_musicOnA && _musicFracB <= 0f && _musicB.isPlaying) _musicB.Stop();

            // 環境音（空き AudioSource をプールして GC / 生成を抑える）
            foreach (KeyValuePair<string, float> pair in _ambienceTargets)
            {
                Bed bed;
                if (!_beds.TryGetValue(pair.Key, out bed))
                {
                    AudioClip clip = Pick(pair.Key);
                    if (clip == null) continue;
                    AudioSource src = _bedPool.Count > 0 ? _bedPool.Pop() : CreateSource("Ambience " + pair.Key, false);
                    src.gameObject.SetActive(true);
                    src.name = "Ambience " + pair.Key;
                    src.clip = clip;
                    src.loop = true;
                    src.volume = 0f;
                    src.time = UnityEngine.Random.Range(0f, clip.length * 0.9f);
                    src.Play();
                    bed = new Bed { Source = src };
                    _beds[pair.Key] = bed;
                }
                bed.Target = pair.Value;
            }
            float ambience = BusVolume(AudioBus.Ambience);
            _scratch.Clear();
            foreach (KeyValuePair<string, Bed> pair in _beds)
            {
                Bed bed = pair.Value;
                if (!_ambienceTargets.ContainsKey(pair.Key)) bed.Target = 0f;
                bed.Weight = Mathf.MoveTowards(bed.Weight, bed.Target, dt / AmbienceFade);
                bed.Source.volume = bed.Weight * ambience;
                if (bed.Weight <= 0f && bed.Target <= 0f) _scratch.Add(pair.Key);
            }
            for (int i = 0; i < _scratch.Count; i++)
            {
                Bed bed = _beds[_scratch[i]];
                bed.Source.Stop();
                bed.Source.clip = null;
                bed.Source.gameObject.SetActive(false);
                _bedPool.Push(bed.Source);
                _beds.Remove(_scratch[i]);
            }
        }

        private static void SetFade(AudioSource source, float fraction, float bus)
        {
            if (source.clip == null) return;
            source.volume = Mathf.Sin(Mathf.Clamp01(fraction) * Mathf.PI * 0.5f) * bus;
        }
    }

    /// <summary>
    /// 鳴り続ける位置のある音（エンジン・換気・料理の音）。音が無ければ何もしない。
    /// </summary>
    public sealed class VoyageLoop : MonoBehaviour
    {
        public string Cue;
        public AudioBus Bus = AudioBus.Effects;
        public float Volume = 1f;
        public float Pitch = 1f;
        public float MaxDistance = 25f;
        public float MinDistance = 1.5f;
        /// <summary>0〜1。外から変える（バギーの回転数・料理の最中など）。</summary>
        public float Level = 1f;
        public bool PauseWithTimeScale = true;

        private AudioSource _source;
        private float _shown;
        private bool _pausedByScale;

        public static VoyageLoop Attach(GameObject host, string cue, AudioBus bus, float volume, float maxDistance)
        {
            var loop = host.AddComponent<VoyageLoop>();
            loop.Cue = cue;
            loop.Bus = bus;
            loop.Volume = volume;
            loop.MaxDistance = maxDistance;
            return loop;
        }

        private void Start()
        {
            VoyageAudio audio = VoyageAudio.Instance;
            AudioClip clip = audio != null ? audio.Pick(Cue) : null;
            if (clip == null) return;
            _source = gameObject.AddComponent<AudioSource>();
            _source.clip = clip;
            _source.loop = true;
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            VoyageAudio.ConfigureSpatialRolloff(_source, MinDistance, MaxDistance);
            _source.dopplerLevel = 0f;
            _source.volume = 0f;
            _source.time = UnityEngine.Random.Range(0f, clip.length * 0.9f);
            _source.Play();
        }

        private void Update()
        {
            if (_source == null) return;
            bool shouldPause = PauseWithTimeScale && Time.timeScale <= 0.0001f;
            if (shouldPause)
            {
                if (!_pausedByScale && _source.isPlaying)
                {
                    _source.Pause();
                    _pausedByScale = true;
                }
                return;
            }
            if (_pausedByScale)
            {
                _source.UnPause();
                _pausedByScale = false;
            }
            VoyageAudio audio = VoyageAudio.Instance;
            float bus = audio != null ? audio.BusVolume(Bus) : 1f;
            _shown = Mathf.MoveTowards(_shown, Mathf.Clamp01(Level), Time.unscaledDeltaTime * 2f);
            _source.volume = _shown * Volume * bus;
            _source.pitch = Pitch;
        }

        private void OnEnable()
        {
            if (_source != null && !_source.isPlaying) _source.Play();
        }

        private void OnDestroy()
        {
            if (_source != null) Destroy(_source);
        }
    }
}
