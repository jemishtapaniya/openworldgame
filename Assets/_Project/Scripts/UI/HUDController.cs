using BusGame.Core;
using BusGame.Map;
using BusGame.Utils;
using BusGame.Vehicle;
using UnityEngine;
using UnityEngine.UI;

namespace BusGame.UI
{
    /// <summary>
    /// Minimal driving HUD displaying speedometer, gear, fuel gauge, blinking indicators,
    /// headlight/handbrake status, live OSM minimap, and steering mode container toggling.
    /// </summary>
    public class HUDController : MonoBehaviour
    {
        private BusController _bus;
        private BusInputProvider _input;
        private BusLightsAndDoors _lights;
        private MapChunkManager _map;
        private WorldOriginShifter _shifter;

        private Text _speedText;
        private Text _gearText;
        private Text _coordsText;
        private Image _fuelFill;
        private Image _leftIndIcon;
        private Image _rightIndIcon;
        private Image _headlightIcon;
        private Image _handbrakeIcon;
        private GameObject _wheelContainer;
        private GameObject _buttonsContainer;

        public void Bind(
            BusController bus, BusInputProvider input, BusLightsAndDoors lights,
            MapChunkManager map, WorldOriginShifter shifter,
            Text speedText, Text gearText, Text coordsText,
            Image fuelFill, Image leftInd, Image rightInd, Image headIcon, Image handbrakeIcon,
            GameObject wheelContainer, GameObject buttonsContainer)
        {
            _bus = bus;
            _input = input;
            _lights = lights;
            _map = map;
            _shifter = shifter;
            _speedText = speedText;
            _gearText = gearText;
            _coordsText = coordsText;
            _fuelFill = fuelFill;
            _leftIndIcon = leftInd;
            _rightIndIcon = rightInd;
            _headlightIcon = headIcon;
            _handbrakeIcon = handbrakeIcon;
            _wheelContainer = wheelContainer;
            _buttonsContainer = buttonsContainer;

            RefreshControlMode();
            GameSettings.OnSettingsChanged += _ => RefreshControlMode();
        }

        public void RefreshControlMode()
        {
            SteeringInputMode mode = GameSettings.Current.steeringMode;
            if (_wheelContainer != null) _wheelContainer.SetActive(mode == SteeringInputMode.OnScreenWheel);
            if (_buttonsContainer != null) _buttonsContainer.SetActive(mode == SteeringInputMode.OnScreenButtons);
        }

        private void Update()
        {
            if (_bus == null) return;

            if (_speedText != null)
                _speedText.text = $"{Mathf.RoundToInt(_bus.SpeedKmh):000}\n<size=14>KM/H</size>";

            if (_gearText != null)
                _gearText.text = _bus.GearDisplayString;

            if (_fuelFill != null)
                _fuelFill.fillAmount = _bus.FuelNormalized;

            if (_coordsText != null && _map != null)
            {
                Vector3 originPos = _bus.transform.position + (_shifter != null ? _shifter.AccumulatedOffset : Vector3.zero);
                var (lat, lon) = GeoUtils.WorldToLatLon(originPos, _map.OriginLat, _map.OriginLon);
                _coordsText.text = $"{lat:F4}, {lon:F4}";
            }

            if (_lights != null)
            {
                bool blink = _lights.IndicatorBlinkOn;
                bool leftOn = blink && (_lights.Indicators == IndicatorState.Left || _lights.Indicators == IndicatorState.Hazard);
                bool rightOn = blink && (_lights.Indicators == IndicatorState.Right || _lights.Indicators == IndicatorState.Hazard);

                if (_leftIndIcon != null) _leftIndIcon.color = leftOn ? new Color(0.2f, 0.95f, 0.3f) : new Color(0.35f, 0.38f, 0.42f, 0.45f);
                if (_rightIndIcon != null) _rightIndIcon.color = rightOn ? new Color(0.2f, 0.95f, 0.3f) : new Color(0.35f, 0.38f, 0.42f, 0.45f);
                if (_headlightIcon != null) _headlightIcon.color = _lights.HeadlightsOn ? new Color(0.35f, 0.8f, 1f) : new Color(0.35f, 0.38f, 0.42f, 0.45f);
            }

            if (_handbrakeIcon != null)
            {
                _handbrakeIcon.color = _bus.IsHandbrakeOn ? new Color(0.95f, 0.25f, 0.25f) : new Color(0.35f, 0.38f, 0.42f, 0.45f);
            }
        }
    }
}
