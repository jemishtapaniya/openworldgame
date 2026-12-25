using BusGame.Core;
using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Animates the physical interior cockpit gauges (Speedometer &amp; RPM needles)
    /// and twin windshield wipers mounted cleanly to the bus windscreen.
    /// </summary>
    public class BusDashboardDials : MonoBehaviour
    {
        private BusController _bus;
        private EnvironmentManager _env;
        private Transform _speedNeedle;
        private Transform _rpmNeedle;
        private Transform _wiperPivotL;
        private Transform _wiperPivotR;
        private float _wiperPhase;

        public void Bind(
            BusController bus,
            Transform speedNeedle,
            Transform rpmNeedle,
            Transform wiperPivotL,
            Transform wiperPivotR)
        {
            _bus = bus;
            _speedNeedle = speedNeedle;
            _rpmNeedle = rpmNeedle;
            _wiperPivotL = wiperPivotL;
            _wiperPivotR = wiperPivotR;
        }

        private void Update()
        {
            if (_bus != null)
            {
                if (_speedNeedle != null)
                {
                    float tSpd = Mathf.Clamp01(_bus.SpeedKmh / 120f);
                    float zDeg = Mathf.Lerp(125f, -125f, tSpd);
                    _speedNeedle.localRotation = Quaternion.Euler(0f, 0f, zDeg);
                }

                if (_rpmNeedle != null)
                {
                    float tRpm = Mathf.Clamp01(_bus.EngineRpm / 3000f);
                    float zDeg = Mathf.Lerp(125f, -125f, tRpm);
                    _rpmNeedle.localRotation = Quaternion.Euler(0f, 0f, zDeg);
                }
            }

            if (_wiperPivotL != null || _wiperPivotR != null)
            {
                if (_env == null) _env = BusGame.Utils.UnityCompat.FindFirstObject<EnvironmentManager>();
                bool raining = _env != null && _env.CurrentWeather == WeatherType.Rain;

                if (raining)
                {
                    _wiperPhase += Time.deltaTime * 3.6f;
                    float sweep = Mathf.Sin(_wiperPhase) * 0.5f + 0.5f; // 0..1
                    float angleL = Mathf.Lerp(-8f, 66f, sweep);
                    float angleR = Mathf.Lerp(8f, -66f, sweep);
                    if (_wiperPivotL != null) _wiperPivotL.localRotation = Quaternion.Euler(8f, 0f, angleL);
                    if (_wiperPivotR != null) _wiperPivotR.localRotation = Quaternion.Euler(8f, 0f, angleR);
                }
                else
                {
                    // Park neatly at lower edge of windscreen when dry
                    if (_wiperPivotL != null) _wiperPivotL.localRotation = Quaternion.Lerp(_wiperPivotL.localRotation, Quaternion.Euler(8f, 0f, -8f), Time.deltaTime * 5f);
                    if (_wiperPivotR != null) _wiperPivotR.localRotation = Quaternion.Lerp(_wiperPivotR.localRotation, Quaternion.Euler(8f, 0f, 8f), Time.deltaTime * 5f);
                }
            }
        }
    }
}
