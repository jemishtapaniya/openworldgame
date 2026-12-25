using BusGame.Map;
using BusGame.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BusGame.Core
{
    public enum WeatherType
    {
        Clear = 0,
        Rain = 1,
        Fog = 2
    }

    /// <summary>
    /// Controls the 24-hour day/night cycle, procedural skybox, dynamic weather (Clear, Rain, Fog),
    /// wet asphalt reflections, and URP post-processing (Bloom + Color Grading).
    /// </summary>
    public class EnvironmentManager : MonoBehaviour
    {
        [Header("Time of Day")]
        [Range(0f, 24f)]
        [SerializeField] private float timeOfDayHours = 10.5f;
        [SerializeField] private float dayLengthMinutes = 18f;
        [SerializeField] private bool autoAdvanceTime = true;

        [Header("Weather")]
        [SerializeField] private WeatherType currentWeather = WeatherType.Clear;
        [SerializeField] private bool autoCycleWeather = true;
        [SerializeField] private float weatherSwitchIntervalSeconds = 180f;

        private Light _sunLight;
        private Light _moonLight;
        private Material _proceduralSky;
        private ParticleSystem _rainParticles;
        private AudioSource _rainAudio;
        private ReflectionProbe _reflectionProbe;
        private Volume _postVolume;
        private MapChunkManager _mapManager;
        private Transform _followTarget;

        private float _weatherTimer;
        private float _rainBlend;
        private float _fogBlend;

        public float TimeOfDayHours => timeOfDayHours;
        public WeatherType CurrentWeather => currentWeather;
        public static float CurrentNightFactor { get; private set; }

        public void Initialize(MapChunkManager mapManager, Transform followTarget)
        {
            _mapManager = mapManager;
            _followTarget = followTarget;
            EnsureLightingAndSky();
            EnsurePostProcessingVolume();
            EnsureRainSystem();
            EnsureReflectionProbe();
        }

        public void SetTimeOfDay(float hour0To24)
        {
            timeOfDayHours = Mathf.Repeat(hour0To24, 24f);
            UpdateDayNightLighting();
            NightStreetLightGroup.ForceRefresh(1.0f);
            if (_reflectionProbe != null) _reflectionProbe.RenderProbe();
        }

        public string TimePresetLabel =>
            (timeOfDayHours >= 6.5f && timeOfDayHours < 17f) ? "DAY" :
            ((timeOfDayHours >= 17f && timeOfDayHours < 19.5f) ? "DUSK" : "NIGHT");

        public void CycleTimePreset()
        {
            if (timeOfDayHours >= 6.5f && timeOfDayHours < 17f)
                SetTimeOfDay(18.25f); // Sunset / Dusk
            else if (timeOfDayHours >= 17f && timeOfDayHours < 19.5f)
                SetTimeOfDay(22.5f);  // Night (streetlights ON!)
            else
                SetTimeOfDay(10.5f);  // Crisp morning Day
        }

        public void SetWeather(WeatherType weather)
        {
            currentWeather = weather;
            _weatherTimer = 0f;
            if (_reflectionProbe != null) _reflectionProbe.RenderProbe();
        }

        public void CycleWeather()
        {
            SetWeather((WeatherType)(((int)currentWeather + 1) % 3));
        }

        private void EnsureLightingAndSky()
        {
            if (_sunLight == null)
            {
                GameObject sunGo = GameObject.Find("Directional Light");
                if (sunGo == null)
                {
                    sunGo = new GameObject("Directional Light");
                    _sunLight = sunGo.AddComponent<Light>();
                    _sunLight.type = LightType.Directional;
                }
                else
                {
                    _sunLight = sunGo.GetComponent<Light>();
                }
                _sunLight.shadows = LightShadows.Soft;
                _sunLight.shadowStrength = 0.78f;
            }

            if (_moonLight == null)
            {
                GameObject moonGo = new GameObject("Moon Directional Light");
                moonGo.transform.SetParent(transform, false);
                moonGo.transform.rotation = Quaternion.Euler(40f, -35f, 0f);
                _moonLight = moonGo.AddComponent<Light>();
                _moonLight.type = LightType.Directional;
                _moonLight.color = new Color(0.56f, 0.68f, 0.92f);
                _moonLight.shadows = LightShadows.None; // Cheap soft moonlight for 30+ FPS mobile
                _moonLight.intensity = 0f;
            }

            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                _proceduralSky = new Material(skyShader);
                _proceduralSky.SetFloat("_SunSize", 0.020f);
                _proceduralSky.SetFloat("_AtmosphereThickness", 0.85f);
                if (_proceduralSky.HasProperty("_GroundColor"))
                    _proceduralSky.SetColor("_GroundColor", new Color(0.34f, 0.35f, 0.37f));
                RenderSettings.skybox = _proceduralSky;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
        }

        private void EnsurePostProcessingVolume()
        {
            if (_postVolume != null) return;

            GameObject volGo = new GameObject("GlobalPostProcessVolume");
            volGo.transform.SetParent(transform, false);
            _postVolume = volGo.AddComponent<Volume>();
            _postVolume.isGlobal = true;

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();

            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.value = 1.02f;
            bloom.intensity.value = 0.24f;
            bloom.scatter.value = 0.56f;

            Tonemapping tonemap = profile.Add<Tonemapping>(true);
            tonemap.mode.value = TonemappingMode.ACES;

            ColorAdjustments colorAdj = profile.Add<ColorAdjustments>(true);
            colorAdj.postExposure.value = 0.14f;
            colorAdj.contrast.value = 20f;
            colorAdj.saturation.value = 10f;
            colorAdj.colorFilter.value = new Color(1.0f, 0.99f, 0.96f);

            Vignette vig = profile.Add<Vignette>(true);
            vig.intensity.value = 0.10f;

            _postVolume.profile = profile;
        }

        private void EnsureRainSystem()
        {
            if (_rainParticles != null) return;

            GameObject rainGo = new GameObject("RainSystem");
            rainGo.transform.SetParent(transform, false);
            _rainParticles = rainGo.AddComponent<ParticleSystem>();

            var main = _rainParticles.main;
            main.loop = true;
            main.startLifetime = 0.85f;
            main.startSpeed = 24f;
            main.startSize = 0.06f;
            main.maxParticles = 900;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = new Color(0.75f, 0.82f, 0.90f, 0.45f);

            var emission = _rainParticles.emission;
            emission.rateOverTime = 0f;

            var shape = _rainParticles.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(45f, 1f, 45f);

            var renderer = _rainParticles.GetComponent<ParticleSystemRenderer>();
            Shader particleShader = UnityCompat.FindParticleShader();
            if (particleShader != null)
            {
                Material rainMat = UnityCompat.CreateSafeMaterial(particleShader);
                rainMat.color = new Color(0.8f, 0.88f, 0.96f, 0.4f);
                renderer.sharedMaterial = rainMat;
            }
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.06f;

            // Rain ambient audio
            _rainAudio = rainGo.AddComponent<AudioSource>();
            _rainAudio.loop = true;
            _rainAudio.spatialBlend = 0f;
            _rainAudio.volume = 0f;
            _rainAudio.clip = GenerateRainLoopClip();
            _rainAudio.Play();
        }

        private void EnsureReflectionProbe()
        {
            if (_reflectionProbe != null) return;
            GameObject probeGo = new GameObject("VehicleReflectionProbe");
            probeGo.transform.SetParent(transform, false);
            _reflectionProbe = probeGo.AddComponent<ReflectionProbe>();
            _reflectionProbe.mode = ReflectionProbeMode.Realtime;
            // NEVER use EveryFrame + AllFacesAtOnce on Android (renders 6 extra full passes per frame and freezes the phone!)
            _reflectionProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _reflectionProbe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            _reflectionProbe.size = new Vector3(120f, 60f, 120f);
            _reflectionProbe.resolution = 64;
            _reflectionProbe.RenderProbe();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (autoAdvanceTime && dayLengthMinutes > 0.1f)
            {
                timeOfDayHours = (timeOfDayHours + (24f / (dayLengthMinutes * 60f)) * dt) % 24f;
            }

            if (autoCycleWeather)
            {
                _weatherTimer += dt;
                if (_weatherTimer >= weatherSwitchIntervalSeconds)
                {
                    CycleWeather();
                }
            }

            UpdateDayNightLighting();
            UpdateWeather(dt);

            if (_followTarget != null)
            {
                Vector3 p = _followTarget.position;
                if (_rainParticles != null)
                    _rainParticles.transform.position = p + new Vector3(0f, 18f, 0f);
                if (_reflectionProbe != null)
                    _reflectionProbe.transform.position = p + new Vector3(0f, 3f, 0f);
            }
        }

        private void UpdateDayNightLighting()
        {
            if (_sunLight == null) return;

            float sunProgress = (timeOfDayHours - 6f) / 24f; // 6am sunrise, 12pm zenith, 6pm sunset
            float sunAngle = sunProgress * 360f;
            _sunLight.transform.rotation = Quaternion.Euler(sunAngle, 155f, 0f);

            float dayFactor = Mathf.Clamp01(Mathf.Sin(sunProgress * Mathf.PI * 2f) * 1.4f + 0.15f);
            float nightFactor = 1f - dayFactor;
            CurrentNightFactor = nightFactor;

            Color noonSun = new Color(1f, 0.96f, 0.90f);
            Color duskSun = new Color(1f, 0.56f, 0.30f);
            float horizonFactor = 1f - Mathf.Abs(dayFactor - 0.5f) * 2f;

            _sunLight.color = Color.Lerp(noonSun, duskSun, horizonFactor * 0.65f);
            _sunLight.intensity = Mathf.Lerp(0.0f, 1.68f, dayFactor) * Mathf.Lerp(1f, 0.58f, _rainBlend);
            _sunLight.enabled = dayFactor > 0.03f;

            if (_moonLight != null)
            {
                // Dedicated soft cool-blue moonlight angled from above at dusk/night
                float mt = Mathf.Clamp01((nightFactor - 0.18f) / 0.67f);
                float moonFade = mt * mt * (3f - 2f * mt);
                _moonLight.intensity = moonFade * 0.44f * Mathf.Lerp(1f, 0.62f, _rainBlend);
                _moonLight.enabled = _moonLight.intensity > 0.01f;
            }

            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.08f, 0.11f, 0.18f), new Color(0.56f, 0.70f, 0.90f), dayFactor);
            RenderSettings.ambientEquatorColor = Color.Lerp(new Color(0.05f, 0.06f, 0.10f), new Color(0.42f, 0.46f, 0.52f), dayFactor);
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.03f, 0.03f, 0.04f), new Color(0.24f, 0.23f, 0.20f), dayFactor);

            if (_proceduralSky != null)
            {
                _proceduralSky.SetFloat("_Exposure", Mathf.Lerp(0.20f, 1.08f, dayFactor) * Mathf.Lerp(1f, 0.65f, _rainBlend));
                _proceduralSky.SetColor("_SkyTint", Color.Lerp(new Color(0.10f, 0.14f, 0.26f), new Color(0.38f, 0.56f, 0.85f), dayFactor));
                if (_proceduralSky.HasProperty("_GroundColor"))
                    _proceduralSky.SetColor("_GroundColor", Color.Lerp(new Color(0.05f, 0.06f, 0.09f), new Color(0.38f, 0.38f, 0.40f), dayFactor));
            }

            if (_mapManager?.Materials != null)
            {
                _mapManager.Materials.SetBuildingNightEmission(nightFactor);
            }
        }

        private void UpdateWeather(float dt)
        {
            float targetRain = currentWeather == WeatherType.Rain ? 1f : 0f;
            float targetFog = currentWeather == WeatherType.Fog ? 1f : (currentWeather == WeatherType.Rain ? 0.35f : 0f);

            _rainBlend = Mathf.MoveTowards(_rainBlend, targetRain, dt * 0.35f);
            _fogBlend = Mathf.MoveTowards(_fogBlend, targetFog, dt * 0.25f);

            if (_rainParticles != null)
            {
                var emission = _rainParticles.emission;
                emission.rateOverTime = _rainBlend * 650f;
            }

            if (_rainAudio != null)
            {
                _rainAudio.volume = _rainBlend * 0.38f * GameSettings.Current.environmentVolume * GameSettings.Current.masterVolume;
            }

            if (_mapManager?.Materials != null)
            {
                _mapManager.Materials.SetRoadWetness(_rainBlend);
            }

            float dayFactor = Mathf.Clamp01(Mathf.Sin(((timeOfDayHours - 6f) / 24f) * Mathf.PI * 2f) * 1.4f + 0.15f);
            Color clearFog = Color.Lerp(new Color(0.05f, 0.07f, 0.12f), new Color(0.68f, 0.77f, 0.88f), dayFactor);
            Color thickFog = Color.Lerp(new Color(0.10f, 0.12f, 0.16f), new Color(0.70f, 0.73f, 0.76f), dayFactor);
            RenderSettings.fogColor = Color.Lerp(clearFog, thickFog, _fogBlend);
            RenderSettings.fogDensity = Mathf.Lerp(0.00085f, 0.015f, _fogBlend);
        }

        private static AudioClip GenerateRainLoopClip()
        {
            const int sr = 16000;
            const int len = sr * 2;
            float[] data = new float[len];
            var rng = new System.Random(77);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp + 0.18f * (white - lp);
                data[i] = lp * 0.45f;
            }
            AudioClip clip = AudioClip.Create("ProceduralRain", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
