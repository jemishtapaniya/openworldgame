using System.Collections.Generic;
using BusGame.Core;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Coordinates roadside &amp; bridge streetlights globally across all streamed tiles from dusk to sunrise:
    /// - EVERY lamp keeps its emissive LED lens, soft halo, and warm ground pool visible out to 420m
    ///   (including newly loaded roads and bridges) with smooth dusk/sunrise alpha fade.
    /// - Real-time Point lights are reserved for the closest fixtures near the player and smoothly fade
    ///   by distance so there is ZERO visible popping while staying within URP mobile light budgets.
    /// </summary>
    public class NightStreetLightGroup : MonoBehaviour
    {
        private const float BaseLightIntensity = 6.5f;
        private const float FullIntensityDist = 52f;
        private const float FadeOutDist = 96f;
        private const float FadeOutDistSq = FadeOutDist * FadeOutDist;
        private const float PoolVisibleRadiusSq = 420f * 420f;
        private const float RefreshInterval = 0.14f;

        private static readonly List<Light> AllLights = new List<Light>();
        private static readonly List<GameObject> AllPools = new List<GameObject>();
        private static readonly List<GameObject> AllHalos = new List<GameObject>();
        private static readonly Dictionary<Light, float> LightCurrentIntensity = new Dictionary<Light, float>();
        private static float _lastBudgetTime = -10f;
        private static float _lastRefreshTime = -10f;
        private static NightStreetLightGroup _driver;

        private Light[] _lights;
        private GameObject[] _glowPools;
        private GameObject[] _halos;
        private bool _registered;

        public void Bind(Light[] lights, GameObject[] glowPools = null, GameObject[] halos = null)
        {
            Unregister();
            _lights = lights;
            _glowPools = glowPools;
            _halos = halos;
            Register();
            ForceRefresh(0.16f);
        }

        private void OnEnable()
        {
            Register();
            ForceRefresh(0.16f);
        }

        private void OnDisable()
        {
            Unregister();
        }

        private void OnDestroy()
        {
            Unregister();
            if (_driver == this) _driver = null;
        }

        private void Register()
        {
            if (_registered) return;
            _registered = true;
            if (_lights != null)
            {
                for (int i = 0; i < _lights.Length; i++)
                {
                    if (_lights[i] != null)
                    {
                        _lights[i].enabled = false;
                        _lights[i].intensity = 0f;
                        AllLights.Add(_lights[i]);
                        LightCurrentIntensity[_lights[i]] = 0f;
                    }
                }
            }
            if (_glowPools != null)
            {
                for (int i = 0; i < _glowPools.Length; i++)
                    if (_glowPools[i] != null) AllPools.Add(_glowPools[i]);
            }
            if (_halos != null)
            {
                for (int i = 0; i < _halos.Length; i++)
                    if (_halos[i] != null) AllHalos.Add(_halos[i]);
            }
            if (_driver == null) _driver = this;
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;
            if (_lights != null)
            {
                for (int i = 0; i < _lights.Length; i++)
                {
                    Light l = _lights[i];
                    if (l != null)
                    {
                        l.enabled = false;
                        l.intensity = 0f;
                        AllLights.Remove(l);
                        LightCurrentIntensity.Remove(l);
                    }
                }
            }
            if (_glowPools != null)
            {
                for (int i = 0; i < _glowPools.Length; i++)
                {
                    if (_glowPools[i] != null)
                    {
                        _glowPools[i].SetActive(false);
                        AllPools.Remove(_glowPools[i]);
                    }
                }
            }
            if (_halos != null)
            {
                for (int i = 0; i < _halos.Length; i++)
                {
                    if (_halos[i] != null)
                    {
                        _halos[i].SetActive(false);
                        AllHalos.Remove(_halos[i]);
                    }
                }
            }
        }

        private void Update()
        {
            // Keep one active global driver instance so work is NEVER duplicated per tile
            if (_driver == null) _driver = this;
            if (_driver != this) return;

            float now = Time.unscaledTime;
            if (now - _lastBudgetTime < RefreshInterval) return;
            float dt = _lastRefreshTime > 0f ? Mathf.Clamp(now - _lastRefreshTime, 0.02f, 0.5f) : RefreshInterval;
            _lastBudgetTime = now;
            _lastRefreshTime = now;
            ForceRefresh(dt);
        }

        private static int GetGlobalRealLightBudget()
        {
            // Leave headroom inside URP's per-object additional light limit for the bus's 2 real headlamps + brake glow
            var preset = GameSettings.Current != null ? GameSettings.Current.qualityPreset : QualityPreset.Medium;
            return preset == QualityPreset.Low ? 2 : 5;
        }

        private static float SmoothRange(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static void ForceRefresh(float dt = 0.16f)
        {
            float duskFade = SmoothRange(0.12f, 0.56f, EnvironmentManager.CurrentNightFactor);
            bool lightsOn = duskFade > 0.01f;

            // Prune destroyed references from unloaded chunks
            for (int i = AllLights.Count - 1; i >= 0; i--)
            {
                if (AllLights[i] == null) AllLights.RemoveAt(i);
            }
            for (int i = AllPools.Count - 1; i >= 0; i--)
                if (AllPools[i] == null) AllPools.RemoveAt(i);
            for (int i = AllHalos.Count - 1; i >= 0; i--)
                if (AllHalos[i] == null) AllHalos.RemoveAt(i);

            if (!lightsOn)
            {
                for (int i = 0; i < AllLights.Count; i++)
                {
                    Light l = AllLights[i];
                    l.intensity = 0f;
                    l.enabled = false;
                    LightCurrentIntensity[l] = 0f;
                }
                for (int i = 0; i < AllPools.Count; i++) if (AllPools[i].activeSelf) AllPools[i].SetActive(false);
                for (int i = 0; i < AllHalos.Count; i++) if (AllHalos[i].activeSelf) AllHalos[i].SetActive(false);
                return;
            }

            Camera mainCam = Camera.main;
            Vector3 camPos = mainCam != null ? mainCam.transform.position : Vector3.zero;

            // Keep warm ground pools & lamp-head halos visible across the full loaded road network (up to 420m)
            for (int i = 0; i < AllPools.Count; i++)
            {
                GameObject pool = AllPools[i];
                bool show = (pool.transform.position - camPos).sqrMagnitude <= PoolVisibleRadiusSq;
                if (pool.activeSelf != show) pool.SetActive(show);
            }
            for (int i = 0; i < AllHalos.Count; i++)
            {
                GameObject halo = AllHalos[i];
                bool show = (halo.transform.position - camPos).sqrMagnitude <= PoolVisibleRadiusSq;
                if (halo.activeSelf != show) halo.SetActive(show);
            }

            // Pick closest real Point lights within FadeOutDist and smoothly ramp intensity (ZERO popping!)
            int budget = GetGlobalRealLightBudget();
            int[] bestIdx = new int[budget];
            float[] bestDistSq = new float[budget];
            for (int k = 0; k < budget; k++)
            {
                bestIdx[k] = -1;
                bestDistSq[k] = FadeOutDistSq;
            }

            for (int i = 0; i < AllLights.Count; i++)
            {
                float dSq = (AllLights[i].transform.position - camPos).sqrMagnitude;
                if (dSq > FadeOutDistSq) continue;

                for (int k = 0; k < budget; k++)
                {
                    if (dSq < bestDistSq[k])
                    {
                        for (int m = budget - 1; m > k; m--)
                        {
                            bestIdx[m] = bestIdx[m - 1];
                            bestDistSq[m] = bestDistSq[m - 1];
                        }
                        bestIdx[k] = i;
                        bestDistSq[k] = dSq;
                        break;
                    }
                }
            }

            var chosen = new HashSet<int>();
            for (int k = 0; k < budget; k++)
            {
                if (bestIdx[k] >= 0) chosen.Add(bestIdx[k]);
            }

            float fadeRate = dt * 5.5f;
            for (int i = 0; i < AllLights.Count; i++)
            {
                Light l = AllLights[i];
                float target = 0f;
                if (chosen.Contains(i))
                {
                    float dist = (l.transform.position - camPos).magnitude;
                    float distFade = 1f - SmoothRange(FullIntensityDist, FadeOutDist, dist);
                    target = BaseLightIntensity * duskFade * distFade;
                }

                float cur = LightCurrentIntensity.TryGetValue(l, out float prev) ? prev : 0f;
                float next = Mathf.MoveTowards(cur, target, BaseLightIntensity * fadeRate);
                LightCurrentIntensity[l] = next;
                l.intensity = next;
                l.enabled = next > 0.05f;
            }
        }
    }
}
