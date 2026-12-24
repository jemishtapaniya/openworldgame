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
    public enum HeadlightMode
    {
        Off = 0,
        LowBeam = 1,
        HighBeam = 2
    }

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

        private GameObject[] _headlightBeamCones;
        private Light _brakeGlowLight;
        private Light _leftIndGlowLight;
        private Light _rightIndGlowLight;

        [Header("Passenger Doors")]
        [SerializeField] private Transform frontDoorLeafA;
        [SerializeField] private Transform frontDoorLeafB;
        [SerializeField] private float doorSlideDistance = 0.85f;
        [SerializeField] private float doorAnimSpeed = 2.8f;

        private BusInputProvider _input;
        private HeadlightMode _headlightMode = HeadlightMode.Off;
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

        public bool HeadlightsOn => _headlightMode != HeadlightMode.Off;
        public HeadlightMode CurrentHeadlightMode => _headlightMode;
        public string HeadlightLabel => _headlightMode == HeadlightMode.Off ? "LIT" : (_headlightMode == HeadlightMode.LowBeam ? "LOW" : "HIGH");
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

        public void BindGlowExtras(GameObject[] beamCones, Light brakeGlow, Light leftIndGlow, Light rightIndGlow)
        {
            _headlightBeamCones = beamCones;
            _brakeGlowLight = brakeGlow;
            _leftIndGlowLight = leftIndGlow;
            _rightIndGlowLight = rightIndGlow;
        }

        public void ToggleHeadlights()
        {
            _headlightMode = (HeadlightMode)(((int)_headlightMode + 1) % 3);
            bool on = _headlightMode != HeadlightMode.Off;
            bool high = _headlightMode == HeadlightMode.HighBeam;

            if (headlightSpots != null)
            {
                for (int i = 0; i < headlightSpots.Length; i++)
                {
                    if (headlightSpots[i] == null) continue;
                    headlightSpots[i].enabled = on;
                    headlightSpots[i].range = high ? 140f : 80f;
                    headlightSpots[i].intensity = high ? 20f : 11f;
                    headlightSpots[i].spotAngle = high ? 78f : 62f;
                }
            }

            if (_headlightBeamCones != null)
            {
                for (int i = 0; i < _headlightBeamCones.Length; i++)
                {
                    if (_headlightBeamCones[i] == null) continue;
                    _headlightBeamCones[i].SetActive(on);
                    _headlightBeamCones[i].transform.localScale = high
                        ? new Vector3(1.25f, 1.0f, 1.85f)
                        : new Vector3(1.0f, 0.85f, 1.0f);
                }
            }

            if (cabinDomeLight != null) cabinDomeLight.enabled = on || _doorsOpen || true;
            SetEmissive(headlightMeshes, on,
                onBase: new Color(1f, 0.99f, 0.92f),
                offBase: new Color(0.76f, 0.78f, 0.80f),
                emission: new Color(1f, 0.96f, 0.85f) * (high ? 6.0f : 3.4f));

            RefreshBrakeAndTailLights();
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
            if (cabinDomeLight != null) cabinDomeLight.enabled = HeadlightsOn || _doorsOpen;
            OnDoorsToggled?.Invoke(_doorsOpen);
        }

        public void SetBrakeLights(bool active)
        {
            if (_brakeOn == active) return;
            _brakeOn = active;
            RefreshBrakeAndTailLights();
        }

        private void RefreshBrakeAndTailLights()
        {
            bool lit = _brakeOn || HeadlightsOn;
            if (_brakeGlowLight != null)
            {
                _brakeGlowLight.enabled = lit;
                _brakeGlowLight.intensity = _brakeOn ? 6.5f : 2.0f;
                _brakeGlowLight.range = _brakeOn ? 11f : 5.5f;
            }
            SetEmissive(brakeLightMeshes, lit,
                onBase: _brakeOn ? new Color(1f, 0.08f, 0.05f) : new Color(0.75f, 0.06f, 0.05f),
                offBase: new Color(0.42f, 0.04f, 0.04f),
                emission: new Color(1f, 0.06f, 0.04f) * (_brakeOn ? 5.5f : 1.6f));
        }

        public void SetReverseLights(bool active)
        {
            if (_reverseOn == active) return;
            _reverseOn = active;
            SetEmissive(reverseLightMeshes, active,
                onBase: new Color(1f, 1f, 0.96f),
                offBase: new Color(0.58f, 0.58f, 0.56f),
                emission: new Color(1f, 1f, 0.92f) * 3.0f);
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
            Color amberEmit = new Color(1f, 0.56f, 0.02f) * 6.0f;
            Color amberOnBase = new Color(1f, 0.72f, 0.06f);
            Color amberOffBase = new Color(0.55f, 0.30f, 0.04f);

            SetEmissive(leftIndicatorMeshes, leftOn, amberOnBase, amberOffBase, amberEmit);
            SetEmissive(rightIndicatorMeshes, rightOn, amberOnBase, amberOffBase, amberEmit);

            if (_leftIndGlowLight != null) _leftIndGlowLight.enabled = leftOn;
            if (_rightIndGlowLight != null) _rightIndGlowLight.enabled = rightOn;
        }

        private static void SetEmissive(Renderer[] renderers, bool on, Color emission)
        {
            SetEmissive(renderers, on, on ? Color.white : new Color(0.6f, 0.6f, 0.6f), new Color(0.5f, 0.5f, 0.5f), emission);
        }

        private static void SetEmissive(Renderer[] renderers, bool on, Color onBase, Color offBase, Color emission)
        {
            if (renderers == null) return;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                Material mat = renderers[i].material;
                Color baseCol = on ? onBase : offBase;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
                mat.color = baseCol;
                if (on)
                {
                    mat.EnableKeyword("_EMISSION");
                    if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emission);
                }
                else
                {
                    if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                }
            }
        }
    }
}
