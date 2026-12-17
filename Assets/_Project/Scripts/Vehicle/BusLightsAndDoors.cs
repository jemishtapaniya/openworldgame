using System;
using UnityEngine;

namespace BusGame.Vehicle
{
    public enum IndicatorState
    {
        Off,
        Left,
        Right,
        Hazard
    }

    /// <summary>
    /// Controls exterior headlights, brake lights, reverse lights, blinking turn indicators,
    /// interior dome light, and animated folding/sliding passenger doors.
    /// </summary>
    public class BusLightsAndDoors : MonoBehaviour
    {
        [Header("Lights & Renderers")]
        [SerializeField] private Light[] headlightSpots;
        [SerializeField] private Light cabinDomeLight;
        [SerializeField] private Renderer[] headlightMeshes;
        [SerializeField] private Renderer[] brakeLightMeshes;
        [SerializeField] private Renderer[] reverseLightMeshes;
        [SerializeField] private Renderer[] leftIndicatorMeshes;
        [SerializeField] private Renderer[] rightIndicatorMeshes;

        [Header("Passenger Doors")]
        [SerializeField] private Transform frontDoorLeafA;
        [SerializeField] private Transform frontDoorLeafB;
        [SerializeField] private float doorSlideDistance = 0.85f;
        [SerializeField] private float doorAnimSpeed = 2.8f;

        private BusInputProvider _input;
        private bool _headlightsOn;
        private bool _brakeOn;
        private bool _reverseOn;
        private bool _doorsOpen;
        private float _doorOpenProgress;
        private IndicatorState _indicatorState = IndicatorState.Off;
        private float _blinkTimer;
        private bool _blinkPhase;

        private Vector3 _doorAClosedPos;
        private Vector3 _doorBClosedPos;
        private bool _doorsInitialized;

        public bool HeadlightsOn => _headlightsOn;
        public bool DoorsOpen => _doorsOpen;
        public IndicatorState Indicators => _indicatorState;
        public bool IndicatorBlinkOn => _blinkPhase;

        public event Action<bool> OnDoorsToggled;
        public event Action<bool> OnIndicatorTick;

        public void BindParts(
            Light[] spots, Light dome,
            Renderer[] headMeshes, Renderer[] brakeMeshes, Renderer[] revMeshes,
            Renderer[] leftIndMeshes, Renderer[] rightIndMeshes,
            Transform doorA, Transform doorB,
            BusInputProvider input)
        {
            headlightSpots = spots;
            cabinDomeLight = dome;
            headlightMeshes = headMeshes;
            brakeLightMeshes = brakeMeshes;
            reverseLightMeshes = revMeshes;
            leftIndicatorMeshes = leftIndMeshes;
            rightIndicatorMeshes = rightIndMeshes;
            frontDoorLeafA = doorA;
            frontDoorLeafB = doorB;
            _input = input;
            CacheDoorRestPoses();
            HookInputs();
        }

        private void Awake()
        {
            if (_input == null) _input = GetComponent<BusInputProvider>();
            CacheDoorRestPoses();
            HookInputs();
        }

        private void CacheDoorRestPoses()
        {
            if (_doorsInitialized) return;
            if (frontDoorLeafA != null) _doorAClosedPos = frontDoorLeafA.localPosition;
            if (frontDoorLeafB != null) _doorBClosedPos = frontDoorLeafB.localPosition;
            _doorsInitialized = frontDoorLeafA != null || frontDoorLeafB != null;
        }

        private void HookInputs()
        {
            if (_input == null) return;
            _input.OnHeadlightsPressed -= ToggleHeadlights;
            _input.OnLeftIndicatorPressed -= ToggleLeftIndicator;
            _input.OnRightIndicatorPressed -= ToggleRightIndicator;
            _input.OnHazardPressed -= ToggleHazard;
            _input.OnDoorsPressed -= ToggleDoors;

            _input.OnHeadlightsPressed += ToggleHeadlights;
            _input.OnLeftIndicatorPressed += ToggleLeftIndicator;
            _input.OnRightIndicatorPressed += ToggleRightIndicator;
            _input.OnHazardPressed += ToggleHazard;
            _input.OnDoorsPressed += ToggleDoors;
        }

        public void ToggleHeadlights()
        {
            _headlightsOn = !_headlightsOn;
            if (headlightSpots != null)
            {
                for (int i = 0; i < headlightSpots.Length; i++)
                {
                    if (headlightSpots[i] != null) headlightSpots[i].enabled = _headlightsOn;
                }
            }
            if (cabinDomeLight != null) cabinDomeLight.enabled = _headlightsOn || _doorsOpen;
            SetEmissive(headlightMeshes, _headlightsOn, new Color(1f, 0.96f, 0.85f) * 2.5f);
        }

        public void ToggleLeftIndicator()
        {
            _indicatorState = _indicatorState == IndicatorState.Left ? IndicatorState.Off : IndicatorState.Left;
            ResetBlink();
        }

        public void ToggleRightIndicator()
        {
            _indicatorState = _indicatorState == IndicatorState.Right ? IndicatorState.Off : IndicatorState.Right;
            ResetBlink();
        }

        public void ToggleHazard()
        {
            _indicatorState = _indicatorState == IndicatorState.Hazard ? IndicatorState.Off : IndicatorState.Hazard;
            ResetBlink();
        }

        public void ToggleDoors()
        {
            _doorsOpen = !_doorsOpen;
            if (cabinDomeLight != null) cabinDomeLight.enabled = _headlightsOn || _doorsOpen;
            OnDoorsToggled?.Invoke(_doorsOpen);
        }

        public void SetBrakeLights(bool active)
        {
            if (_brakeOn == active) return;
            _brakeOn = active;
            SetEmissive(brakeLightMeshes, active, new Color(1f, 0.08f, 0.05f) * 3.0f);
        }

        public void SetReverseLights(bool active)
        {
            if (_reverseOn == active) return;
            _reverseOn = active;
            SetEmissive(reverseLightMeshes, active, new Color(1f, 1f, 0.92f) * 2.2f);
        }

        private void ResetBlink()
        {
            _blinkTimer = 0f;
            _blinkPhase = _indicatorState != IndicatorState.Off;
            ApplyIndicatorEmissive();
            if (_blinkPhase) OnIndicatorTick?.Invoke(true);
        }

        private void Update()
        {
            // Indicator blink cycle (~1.4 Hz)
            if (_indicatorState != IndicatorState.Off)
            {
                _blinkTimer += Time.deltaTime;
                if (_blinkTimer >= 0.36f)
                {
                    _blinkTimer = 0f;
                    _blinkPhase = !_blinkPhase;
                    ApplyIndicatorEmissive();
                    OnIndicatorTick?.Invoke(_blinkPhase);
                }
            }
            else if (_blinkPhase)
            {
                _blinkPhase = false;
                ApplyIndicatorEmissive();
            }

            // Smooth passenger door animation
            float target = _doorsOpen ? 1f : 0f;
            if (!Mathf.Approximately(_doorOpenProgress, target))
            {
                _doorOpenProgress = Mathf.MoveTowards(_doorOpenProgress, target, Time.deltaTime * doorAnimSpeed);
                if (frontDoorLeafA != null)
                    frontDoorLeafA.localPosition = _doorAClosedPos + new Vector3(0.08f * _doorOpenProgress, 0f, -doorSlideDistance * _doorOpenProgress);
                if (frontDoorLeafB != null)
                    frontDoorLeafB.localPosition = _doorBClosedPos + new Vector3(0.08f * _doorOpenProgress, 0f, doorSlideDistance * _doorOpenProgress);
            }
        }

        private void ApplyIndicatorEmissive()
        {
            bool leftOn = _blinkPhase && (_indicatorState == IndicatorState.Left || _indicatorState == IndicatorState.Hazard);
            bool rightOn = _blinkPhase && (_indicatorState == IndicatorState.Right || _indicatorState == IndicatorState.Hazard);
            Color amber = new Color(1f, 0.55f, 0.05f) * 3.0f;

            SetEmissive(leftIndicatorMeshes, leftOn, amber);
            SetEmissive(rightIndicatorMeshes, rightOn, amber);
        }

        private static void SetEmissive(Renderer[] renderers, bool on, Color emission)
        {
            if (renderers == null) return;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                Material mat = renderers[i].material;
                if (on)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", emission);
                }
                else
                {
                    mat.SetColor("_EmissionColor", Color.black);
                }
            }
        }
    }
}
