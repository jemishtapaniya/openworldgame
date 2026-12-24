using System.Collections.Generic;
using BusGame.Core;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Controls roadside streetlights globally across all loaded map tiles at dusk/night:
    /// - Keeps ONLY the closest real Point lights near the player enabled (global budget = 4)
    ///   so URP mobile keeps 2+ slots reserved for the bus's real headlamp spotlights and stays >= 30 FPS!
    /// - Toggles lightweight warm radial ground light pools within 190m of the camera.
    /// </summary>
    public class NightStreetLightGroup : MonoBehaviour
    {
        private const int GlobalMaxActiveStreetLights = 4;
        private const float RealLightRadiusSq = 85f * 85f;
        private const float PoolVisibleRadiusSq = 190f * 190f;

        private static readonly List<Light> AllLights = new List<Light>();
        private static readonly List<GameObject> AllPools = new List<GameObject>();
        private static float _lastBudgetTime = -1f;
        private static Transform _camTransform;

        private Light[] _lights;
        private GameObject[] _glowPools;
        private bool _registered;

        public void Bind(Light[] lights, GameObject[] glowPools = null)
        {
            Unregister();
            _lights = lights;
            _glowPools = glowPools;
            Register();
            ForceRefresh();
        }

        private void OnEnable()
        {
            Register();
        }

        private void OnDisable()
        {
            Unregister();
        }

        private void OnDestroy()
        {
            Unregister();
        }

        private void Register()
        {
            if (_registered) return;
            _registered = true;
            if (_lights != null)
            {
                for (int i = 0; i < _lights.Length; i++)
                    if (_lights[i] != null) AllLights.Add(_lights[i]);
            }
            if (_glowPools != null)
            {
                for (int i = 0; i < _glowPools.Length; i++)
                    if (_glowPools[i] != null) AllPools.Add(_glowPools[i]);
            }
        }

        private void Unregister()
        {
            if (!_registered) return;
            _registered = false;
            if (_lights != null)
            {
                for (int i = 0; i < _lights.Length; i++)
                {
                    if (_lights[i] != null)
                    {
                        _lights[i].enabled = false;
                        AllLights.Remove(_lights[i]);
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
        }

        private void Update()
        {
            // One shared global pass every 0.30s keeps all tiles coordinated within URP's light budget
            if (Time.unscaledTime - _lastBudgetTime < 0.30f) return;
            _lastBudgetTime = Time.unscaledTime;
            ForceRefresh();
        }

        private static void ForceRefresh()
        {
            bool isNight = EnvironmentManager.CurrentNightFactor > 0.25f;

            // Prune destroyed references
            for (int i = AllLights.Count - 1; i >= 0; i--)
                if (AllLights[i] == null) AllLights.RemoveAt(i);
            for (int i = AllPools.Count - 1; i >= 0; i--)
                if (AllPools[i] == null) AllPools.RemoveAt(i);

            if (!isNight)
            {
                for (int i = 0; i < AllLights.Count; i++) AllLights[i].enabled = false;
                for (int i = 0; i < AllPools.Count; i++) AllPools[i].SetActive(false);
                return;
            }

            if (_camTransform == null && Camera.main != null) _camTransform = Camera.main.transform;
            Vector3 camPos = _camTransform != null ? _camTransform.position : Vector3.zero;

            // Toggle warm ground pools within 190m
            for (int i = 0; i < AllPools.Count; i++)
            {
                GameObject pool = AllPools[i];
                bool show = (pool.transform.position - camPos).sqrMagnitude <= PoolVisibleRadiusSq;
                if (pool.activeSelf != show) pool.SetActive(show);
            }

            // Pick ONLY the closest GlobalMaxActiveStreetLights real Point lights within 85m
            int[] bestIdx = new int[GlobalMaxActiveStreetLights];
            float[] bestDistSq = new float[GlobalMaxActiveStreetLights];
            for (int k = 0; k < GlobalMaxActiveStreetLights; k++)
            {
                bestIdx[k] = -1;
                bestDistSq[k] = RealLightRadiusSq;
            }

            for (int i = 0; i < AllLights.Count; i++)
            {
                Light l = AllLights[i];
                l.enabled = false;
                float dSq = (l.transform.position - camPos).sqrMagnitude;
                if (dSq > RealLightRadiusSq) continue;

                // Insert into sorted top-K closest list
                for (int k = 0; k < GlobalMaxActiveStreetLights; k++)
                {
                    if (dSq < bestDistSq[k])
                    {
                        for (int m = GlobalMaxActiveStreetLights - 1; m > k; m--)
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

            for (int k = 0; k < GlobalMaxActiveStreetLights; k++)
            {
                if (bestIdx[k] >= 0) AllLights[bestIdx[k]].enabled = true;
            }
        }
    }
}
