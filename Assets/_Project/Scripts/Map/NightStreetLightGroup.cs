using BusGame.Core;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Automatically turns a tile's roadside Point lights ON at dusk/night and OFF during daylight
    /// to keep Android frame rates high while illuminating streets realistically at night.
    /// </summary>
    public class NightStreetLightGroup : MonoBehaviour
    {
        private Light[] _lights;
        private bool _lastEnabled;

        public void Bind(Light[] lights)
        {
            _lights = lights;
            Apply(EnvironmentManager.CurrentNightFactor > 0.35f, force: true);
        }

        private void Update()
        {
            Apply(EnvironmentManager.CurrentNightFactor > 0.35f, force: false);
        }

        private void Apply(bool shouldEnable, bool force)
        {
            if (_lights == null || (!force && shouldEnable == _lastEnabled)) return;
            _lastEnabled = shouldEnable;
            for (int i = 0; i < _lights.Length; i++)
            {
                if (_lights[i] != null) _lights[i].enabled = shouldEnable;
            }
        }
    }
}
