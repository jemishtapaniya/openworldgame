using System;
using BusGame.Core;
using UnityEngine;

namespace BusGame.Vehicle
{
    /// <summary>
    /// Aggregates player controls from touch UI (on-screen wheel/buttons, tilt accelerometer, pedals)
    /// and keyboard/gamepad inputs for seamless testing in Unity Editor and on Android devices.
    /// </summary>
    public class BusInputProvider : MonoBehaviour
    {
        public float SteerInput { get; private set; }      // -1..1
        public float ThrottleInput { get; private set; }   // 0..1
        public float BrakeInput { get; private set; }      // 0..1
        public bool HandbrakeActive { get; private set; }
        public bool HornHeld { get; private set; }

        // Touch UI state injected by HUD controls
        private float _uiSteer;
        private float _uiThrottle;
        private float _uiBrake;
        private bool _uiHorn;
        private float _tiltZeroOffset;

        public event Action OnGearCyclePressed;
        public event Action<int> OnGearSelectRequested; // -1=R, 0=N, 1=D
        public event Action OnLeftIndicatorPressed;
        public event Action OnRightIndicatorPressed;
        public event Action OnHazardPressed;
        public event Action OnHeadlightsPressed;
        public event Action OnDoorsPressed;
        public event Action OnCameraCyclePressed;

        public void SetUiSteering(float value) => _uiSteer = Mathf.Clamp(value, -1f, 1f);
        public void SetUiThrottle(float value) => _uiThrottle = Mathf.Clamp01(value);
        public void SetUiBrake(float value) => _uiBrake = Mathf.Clamp01(value);
        public void SetUiHorn(bool held) => _uiHorn = held;
        public void ToggleHandbrake() => HandbrakeActive = !HandbrakeActive;
        public void SetHandbrake(bool active) => HandbrakeActive = active;

        public void TriggerGearCycle() => OnGearCyclePressed?.Invoke();
        public void TriggerGearSelect(int mode) => OnGearSelectRequested?.Invoke(mode);
        public void TriggerLeftIndicator() => OnLeftIndicatorPressed?.Invoke();
        public void TriggerRightIndicator() => OnRightIndicatorPressed?.Invoke();
        public void TriggerHazard() => OnHazardPressed?.Invoke();
        public void TriggerHeadlights() => OnHeadlightsPressed?.Invoke();
        public void TriggerDoors() => OnDoorsPressed?.Invoke();
        public void TriggerCameraCycle() => OnCameraCyclePressed?.Invoke();

        public void CalibrateTilt()
        {
            _tiltZeroOffset = Input.acceleration.x;
        }

        private void Update()
        {
            float keySteer = 0f;
            float keyVert = 0f;
            try
            {
                keySteer = Input.GetAxis("Horizontal");
                keyVert = Input.GetAxis("Vertical");
            }
            catch
            {
                // Headless CI builds may not define legacy InputManager axes; touch controls continue working.
            }

            float keyThrottle = Mathf.Max(0f, keyVert);
            float keyBrake = Mathf.Max(0f, -keyVert);

            float tiltSteer = 0f;
            if (GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer && SystemInfo.supportsAccelerometer)
            {
                float rawTilt = (Input.acceleration.x - _tiltZeroOffset) * 2.2f;
                tiltSteer = Mathf.Clamp(rawTilt, -1f, 1f);
                if (Mathf.Abs(tiltSteer) < 0.05f) tiltSteer = 0f;
            }

            float sensitivity = Mathf.Clamp(GameSettings.Current.steeringSensitivity, 0.5f, 2.0f);
            float combinedSteer = Mathf.Abs(keySteer) > 0.01f
                ? keySteer
                : (GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer ? tiltSteer : _uiSteer);

            SteerInput = Mathf.Clamp(combinedSteer * sensitivity, -1f, 1f);
            ThrottleInput = Mathf.Max(_uiThrottle, keyThrottle);
            BrakeInput = Mathf.Max(_uiBrake, keyBrake);
            HornHeld = _uiHorn || Input.GetKey(KeyCode.H);

            if (Input.GetKeyDown(KeyCode.Space)) ToggleHandbrake();
            if (Input.GetKeyDown(KeyCode.G)) TriggerGearCycle();
            if (Input.GetKeyDown(KeyCode.Q)) TriggerLeftIndicator();
            if (Input.GetKeyDown(KeyCode.E)) TriggerRightIndicator();
            if (Input.GetKeyDown(KeyCode.Z)) TriggerHazard();
            if (Input.GetKeyDown(KeyCode.L)) TriggerHeadlights();
            if (Input.GetKeyDown(KeyCode.F)) TriggerDoors();
            if (Input.GetKeyDown(KeyCode.C)) TriggerCameraCycle();
        }
    }
}
