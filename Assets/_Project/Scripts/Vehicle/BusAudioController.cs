using BusGame.Core;
using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Manages realistic bus audio: diesel engine RPM pitch/volume modulation,
    /// air-brake release hiss, pneumatic door hiss, relay indicator clicks, and dual-tone horn.
    /// Automatically synthesizes procedural AudioClips if external clips are not assigned.
    /// </summary>
    public class BusAudioController : MonoBehaviour
    {
        [Header("Optional External Clips (Procedural fallback if null)")]
        [SerializeField] private AudioClip engineLoopClip;
        [SerializeField] private AudioClip hornLoopClip;
        [SerializeField] private AudioClip airBrakeClip;
        [SerializeField] private AudioClip doorPneumaticClip;
        [SerializeField] private AudioClip indicatorClickClip;

        private AudioSource _engineSource;
        private AudioSource _hornSource;
        private AudioSource _sfxSource;

        private BusController _bus;
        private BusInputProvider _input;
        private BusLightsAndDoors _lights;
        private bool _wasBraking;

        private void Awake()
        {
            _bus = GetComponent<BusController>();
            _input = GetComponent<BusInputProvider>();
            _lights = GetComponent<BusLightsAndDoors>();

            EnsureProceduralClips();

            _engineSource = CreateSource("EngineAudio", engineLoopClip, loop: true, spatial: 0.75f);
            _hornSource = CreateSource("HornAudio", hornLoopClip, loop: true, spatial: 0.85f);
            _sfxSource = CreateSource("SfxAudio", null, loop: false, spatial: 0.6f);

            _engineSource.Play();

            if (_lights != null)
            {
                _lights.OnDoorsToggled += HandleDoorsToggled;
                _lights.OnIndicatorTick += HandleIndicatorTick;
            }
        }

        private void OnDestroy()
        {
            if (_lights != null)
            {
                _lights.OnDoorsToggled -= HandleDoorsToggled;
                _lights.OnIndicatorTick -= HandleIndicatorTick;
            }
        }

        private AudioSource CreateSource(string childName, AudioClip clip, bool loop, float spatial)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = loop;
            src.spatialBlend = spatial;
            src.minDistance = 4f;
            src.maxDistance = 80f;
            src.playOnAwake = false;
            return src;
        }

        private void Update()
        {
            float master = GameSettings.Current.masterVolume;
            float engineMult = GameSettings.Current.engineVolume * master;

            if (_bus != null && _engineSource != null)
            {
                float rpmNorm = _bus.NormalizedRpm;
                float throttle = _input != null ? _input.ThrottleInput : 0f;
                _engineSource.pitch = Mathf.Lerp(0.75f, 1.85f, rpmNorm);
                _engineSource.volume = Mathf.Lerp(0.28f, 0.75f, Mathf.Max(rpmNorm, throttle * 0.7f)) * engineMult;
            }

            if (_input != null && _hornSource != null)
            {
                if (_input.HornHeld && !_hornSource.isPlaying)
                {
                    _hornSource.volume = 0.7f * master;
                    _hornSource.Play();
                }
                else if (!_input.HornHeld && _hornSource.isPlaying)
                {
                    _hornSource.Stop();
                }
            }

            if (_bus != null)
            {
                bool brakingNow = _bus.IsBraking && _bus.SpeedKmh > 2f;
                if (_wasBraking && !brakingNow && _bus.SpeedKmh < 8f)
                {
                    PlayOneShot(airBrakeClip, 0.55f * master);
                }
                _wasBraking = brakingNow;
            }
        }

        private void HandleDoorsToggled(bool open)
        {
            PlayOneShot(doorPneumaticClip, 0.65f * GameSettings.Current.masterVolume);
        }

        private void HandleIndicatorTick(bool on)
        {
            PlayOneShot(indicatorClickClip, (on ? 0.38f : 0.26f) * GameSettings.Current.masterVolume);
        }

        private void PlayOneShot(AudioClip clip, float volume)
        {
            if (_sfxSource != null && clip != null && volume > 0.001f)
            {
                _sfxSource.PlayOneShot(clip, volume);
            }
        }

        private void EnsureProceduralClips()
        {
            if (engineLoopClip == null) engineLoopClip = GenerateDieselEngineClip();
            if (hornLoopClip == null) hornLoopClip = GenerateBusHornClip();
            if (airBrakeClip == null) airBrakeClip = GenerateAirHissClip(0.32f, 2400f);
            if (doorPneumaticClip == null) doorPneumaticClip = GenerateAirHissClip(0.55f, 1600f);
            if (indicatorClickClip == null) indicatorClickClip = GenerateClickClip();
        }

        private static AudioClip GenerateDieselEngineClip()
        {
            const int sr = 22050;
            const int len = sr * 1; // 1s seamless loop
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float f1 = Mathf.Sin(2f * Mathf.PI * 52f * t) * 0.45f;
                float f2 = Mathf.Sin(2f * Mathf.PI * 104f * t) * 0.28f;
                float f3 = Mathf.Sin(2f * Mathf.PI * 156f * t) * 0.14f;
                float pulse = Mathf.Sin(2f * Mathf.PI * 26f * t) * 0.25f;
                data[i] = Mathf.Clamp(f1 + f2 + f3 + pulse, -0.9f, 0.9f);
            }
            AudioClip clip = AudioClip.Create("ProceduralDiesel", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip GenerateBusHornClip()
        {
            const int sr = 22050;
            int len = sr / 2;
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                // Dual-tone European/City bus horn (F4 + A4 minor/major chord blend)
                float toneA = Mathf.Sin(2f * Mathf.PI * 349.23f * t) + 0.35f * Mathf.Sin(2f * Mathf.PI * 698.46f * t);
                float toneB = Mathf.Sin(2f * Mathf.PI * 440.00f * t) + 0.30f * Mathf.Sin(2f * Mathf.PI * 880.00f * t);
                data[i] = Mathf.Clamp((toneA + toneB) * 0.28f, -0.9f, 0.9f);
            }
            AudioClip clip = AudioClip.Create("ProceduralBusHorn", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip GenerateAirHissClip(float duration, float cutoffApprox)
        {
            const int sr = 22050;
            int len = Mathf.Max(256, Mathf.RoundToInt(sr * duration));
            float[] data = new float[len];
            var rng = new System.Random(1337);
            float lp = 0f;
            float alpha = Mathf.Clamp01(cutoffApprox / sr);

            for (int i = 0; i < len; i++)
            {
                float env = 1f - (i / (float)len);
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp + alpha * (white - lp);
                data[i] = lp * env * 0.65f;
            }
            AudioClip clip = AudioClip.Create("ProceduralAirHiss", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip GenerateClickClip()
        {
            const int sr = 22050;
            int len = Mathf.RoundToInt(sr * 0.035f);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float env = Mathf.Exp(-i / (sr * 0.006f));
                data[i] = Mathf.Sin(2f * Mathf.PI * 1100f * (i / (float)sr)) * env * 0.7f;
            }
            AudioClip clip = AudioClip.Create("ProceduralRelayClick", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
