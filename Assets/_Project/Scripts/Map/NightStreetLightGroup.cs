using BusGame.Core;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Automatically activates a tile's roadside Point lights AND additive golden ground light pools
    /// at dusk/night, dynamically keeping only the closest lights enabled to stay well within URP mobile limits.
    /// </summary>
    public class NightStreetLightGroup : MonoBehaviour
    {
        private Light[] _lights;
        private GameObject[] _glowPools;
        private bool _lastNightState;
        private float _updateTimer;
        private Transform _camTransform;

        public void Bind(Light[] lights, GameObject[] glowPools = null)
        {
            _lights = lights;
            _glowPools = glowPools;
            Apply(EnvironmentManager.CurrentNightFactor > 0.28f, force: true);
        }

        private void Update()
        {
            bool isNight = EnvironmentManager.CurrentNightFactor > 0.28f;
            if (isNight != _lastNightState)
            {
                Apply(isNight, force: false);
            }

            if (!isNight || _lights == null || _lights.Length == 0) return;

            _updateTimer += Time.deltaTime;
            if (_updateTimer >= 0.45f)
            {
                _updateTimer = 0f;
                EnableClosestPointLights(maxActive: 8);
            }
        }

        private void Apply(bool shouldEnable, bool force)
        {
            if (!force && shouldEnable == _lastNightState) return;
            _lastNightState = shouldEnable;

            if (_glowPools != null)
            {
                for (int i = 0; i < _glowPools.Length; i++)
                {
                    if (_glowPools[i] != null) _glowPools[i].SetActive(shouldEnable);
                }
            }

            if (!shouldEnable && _lights != null)
            {
                for (int i = 0; i < _lights.Length; i++)
                {
                    if (_lights[i] != null) _lights[i].enabled = false;
                }
            }
            else if (shouldEnable)
            {
                EnableClosestPointLights(maxActive: 8);
            }
        }

        private void EnableClosestPointLights(int maxActive)
        {
            if (_lights == null) return;
            if (_camTransform == null && Camera.main != null) _camTransform = Camera.main.transform;
            if (_camTransform == null)
            {
                for (int i = 0; i < _lights.Length; i++)
                    if (_lights[i] != null) _lights[i].enabled = i < maxActive;
                return;
            }

            Vector3 camPos = _camTransform.position;
            const float activeDistSq = 110f * 110f;
            int enabledCount = 0;

            for (int i = 0; i < _lights.Length; i++)
            {
                Light l = _lights[i];
                if (l == null) continue;
                float dSq = (l.transform.position - camPos).sqrMagnitude;
                bool turnOn = dSq <= activeDistSq && enabledCount < maxActive;
                l.enabled = turnOn;
                if (turnOn) enabledCount++;
            }
        }
    }
}
