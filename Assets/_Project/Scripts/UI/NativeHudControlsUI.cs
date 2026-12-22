using System;
using BusGame.Core;
using BusGame.Map;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Bus Simulator Indonesia (BUSSID) style native Android HUD & control layout.
    /// Uses cached textures/styles, circular translucent icon buttons, metallic slotted Brake/Gas pedals,
    /// D/R gear toggles, rotating steering wheel, bottom-center telemetry strip, Cruise Control,
    /// 3 horn buttons, Hazard, Headlights, Doors, Reset/Tow, Camera, Weather, and Pause/Settings.
    /// </summary>
    public class NativeHudControlsUI : MonoBehaviour
    {
        private GameStateManager _stateManager;
        private BusController _bus;
        private BusInputProvider _input;
        private BusLightsAndDoors _lights;
        private BusCameraController _camera;
        private MapChunkManager _map;

        public Action OnResetBusToRoadRequested;
        public Action OnRefillFuelRequested;
        public Action OnCycleWeatherRequested;
        public Action OnCycleTimePresetRequested;
        public Action<QualityPreset> OnQualityPresetChanged;
        private Func<string> _getTimeLabel;

        public void BindTimePreset(Action onCycle, Func<string> getLabel)
        {
            OnCycleTimePresetRequested = onCycle;
            _getTimeLabel = getLabel;
        }

        private bool _showSettings;
        private bool _cruiseActive;
        private float _cruiseTargetKmh = 40f;

        private int _steerFingerId = -1;
        private float _steerAngleDeg;
        private float _lastWheelTouchAngle;
        private bool _hasLastWheelTouchAngle;
        private float _steerHoldTimer;
        private float _steerHoldDir;
        private float _gasHoldTimer;
        private float _brakeHoldTimer;
        private float _hornHoldTimer;
        private const float MaxSteerWheelDeg = 180f;
        private const float HoldPersistSeconds = 0.16f;

        private string _mapStatusText = "";

        private const float RefW = 1280f;
        private const float RefH = 720f;

        // Textures
        private Texture2D _texCircleDark;
        private Texture2D _texCircleAmber;
        private Texture2D _texCircleBlue;
        private Texture2D _texCircleRed;
        private Texture2D _texDarkBox;
        private Texture2D _texGreen;
        private Texture2D _texRed;
        private Texture2D _texBlue;
        private Texture2D _texAmber;
        private Texture2D _texActive;
        private Texture2D _texWheel;
        private Texture2D _texBrakePedal;
        private Texture2D _texGasPedal;
        private Texture2D _texCard;
        private Texture2D _texOverlay;
        private Texture2D _texClear;
        private Texture2D _texFuelFill;
        private Texture2D _texFuelBg;

        private GUIStyle _textStyle;
        private GUIStyle _smallTextStyle;
        private GUIStyle _speedStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _invisibleBtnStyle;
        private bool _stylesReady;

        // BUSSID-inspired layout (virtual 1280x720)
        // Top-left Pause + Left utility column
        private readonly Rect _rectPause = new Rect(18f, 16f, 54f, 54f);
        private readonly Rect _rectTow = new Rect(18f, 128f, 52f, 52f);
        private readonly Rect _rectLit = new Rect(18f, 188f, 52f, 52f);
        private readonly Rect _rectHazard = new Rect(78f, 188f, 52f, 52f);
        private readonly Rect _rectHorn1 = new Rect(18f, 248f, 52f, 52f);
        private readonly Rect _rectHorn2 = new Rect(78f, 248f, 52f, 52f);
        private readonly Rect _rectHorn3 = new Rect(138f, 248f, 52f, 52f);
        private readonly Rect _rectIndL = new Rect(18f, 308f, 52f, 52f);
        private readonly Rect _rectIndR = new Rect(78f, 308f, 52f, 52f);

        // Bottom-left Steering Wheel / Steer Buttons
        private readonly Rect _rectWheel = new Rect(30f, 444f, 240f, 240f);
        private readonly Rect _rectSteerL = new Rect(30f, 548f, 114f, 114f);
        private readonly Rect _rectSteerR = new Rect(160f, 548f, 114f, 114f);

        // Right-side utility cluster (under top-right minimap)
        private readonly Rect _rectCam = new Rect(1196f, 214f, 56f, 56f);
        private readonly Rect _rectPark = new Rect(1068f, 214f, 56f, 56f);
        private readonly Rect _rectSky = new Rect(1132f, 214f, 56f, 56f);
        private readonly Rect _rectCruise = new Rect(1068f, 278f, 56f, 56f);
        private readonly Rect _rectDoor = new Rect(1196f, 278f, 56f, 56f);
        private readonly Rect _rectGearCycle = new Rect(1132f, 278f, 56f, 56f);
        private readonly Rect _rectTime = new Rect(1004f, 214f, 56f, 56f);

        // Bottom-right D / R switch + metallic slotted pedals
        private readonly Rect _rectGearD = new Rect(1108f, 404f, 64f, 48f);
        private readonly Rect _rectGearR = new Rect(1182f, 404f, 64f, 48f);
        private readonly Rect _rectBrake = new Rect(938f, 514f, 154f, 156f);
        private readonly Rect _rectGas = new Rect(1122f, 468f, 128f, 214f);

        public void Initialize(
            GameStateManager stateManager,
            BusController bus,
            BusInputProvider input,
            BusLightsAndDoors lights,
            BusCameraController cam,
            MapChunkManager map)
        {
            _stateManager = stateManager;
            _bus = bus;
            _input = input;
            _lights = lights;
            _camera = cam;
            _map = map;

            _texCircleDark = CreateCircleTexture(new Color(0.08f, 0.10f, 0.15f, 0.78f), new Color(0.88f, 0.90f, 0.95f, 0.55f));
            _texCircleAmber = CreateCircleTexture(new Color(0.88f, 0.56f, 0.08f, 0.90f), new Color(1f, 0.88f, 0.52f, 0.95f));
            _texCircleBlue = CreateCircleTexture(new Color(0.14f, 0.46f, 0.82f, 0.90f), new Color(0.65f, 0.85f, 1f, 0.95f));
            _texCircleRed = CreateCircleTexture(new Color(0.78f, 0.16f, 0.16f, 0.90f), new Color(1f, 0.60f, 0.60f, 0.95f));

            _texDarkBox = MakeSolid(new Color(0.07f, 0.09f, 0.14f, 0.76f));
            _texGreen = MakeSolid(new Color(0.14f, 0.62f, 0.34f, 0.92f));
            _texRed = MakeSolid(new Color(0.76f, 0.20f, 0.18f, 0.92f));
            _texBlue = MakeSolid(new Color(0.19f, 0.44f, 0.76f, 0.92f));
            _texAmber = MakeSolid(new Color(0.88f, 0.60f, 0.12f, 0.92f));
            _texActive = MakeSolid(new Color(0.22f, 0.68f, 0.92f, 0.95f));
            _texCard = MakeSolid(new Color(0.08f, 0.11f, 0.17f, 0.96f));
            _texOverlay = MakeSolid(new Color(0f, 0f, 0f, 0.65f));
            _texClear = MakeSolid(new Color(0f, 0f, 0f, 0f));
            _texFuelBg = MakeSolid(new Color(0.20f, 0.24f, 0.30f, 0.9f));
            _texFuelFill = MakeSolid(new Color(0.22f, 0.84f, 0.46f, 1f));

            _texWheel = CreateWheelTexture();
            _texBrakePedal = CreateBrakePedalTexture();
            _texGasPedal = CreateGasPedalTexture();
        }

        public void SetWorldLoading(bool loading, string statusMessage = "")
        {
            _mapStatusText = statusMessage;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _textStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _textStyle.normal.textColor = Color.white;

            _smallTextStyle = new GUIStyle(_textStyle) { fontSize = 12 };

            _speedStyle = new GUIStyle(_textStyle)
            {
                fontSize = 30,
                alignment = TextAnchor.MiddleCenter
            };

            _labelStyle = new GUIStyle(_textStyle) { fontSize = 14 };
            _titleStyle = new GUIStyle(_textStyle) { fontSize = 26 };

            _invisibleBtnStyle = new GUIStyle(GUI.skin.button);
            _invisibleBtnStyle.normal.background = _texClear;
            _invisibleBtnStyle.hover.background = _texClear;
            _invisibleBtnStyle.active.background = _texClear;
            _invisibleBtnStyle.focused.background = _texClear;
        }

        private void GetVirtualTransform(out float scale, out float offX, out float offY)
        {
            scale = Mathf.Min(Screen.width / RefW, Screen.height / RefH);
            offX = (Screen.width - RefW * scale) * 0.5f;
            offY = (Screen.height - RefH * scale) * 0.5f;
        }

        private Vector2 ScreenToVirtualGui(Vector2 screenPosBottomLeft)
        {
            GetVirtualTransform(out float scale, out float offX, out float offY);
            float guiY = Screen.height - screenPosBottomLeft.y;
            return new Vector2((screenPosBottomLeft.x - offX) / scale, (guiY - offY) / scale);
        }

        private void Update()
        {
            if (_stateManager == null || _input == null) return;
            if (_stateManager.CurrentState != GameState.Playing)
            {
                _gasHoldTimer = _brakeHoldTimer = _hornHoldTimer = _steerHoldTimer = 0f;
                _steerHoldDir = 0f;
                _input.SetUiThrottle(0f);
                _input.SetUiBrake(0f);
                _input.SetUiHorn(false);
                _input.SetUiSteering(0f);
                _steerFingerId = -1;
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _gasHoldTimer = Mathf.Max(0f, _gasHoldTimer - dt);
            _brakeHoldTimer = Mathf.Max(0f, _brakeHoldTimer - dt);
            _hornHoldTimer = Mathf.Max(0f, _hornHoldTimer - dt);
            _steerHoldTimer = Mathf.Max(0f, _steerHoldTimer - dt);

            float touchThrottle = 0f;
            float touchBrake = 0f;
            bool touchHorn = false;
            float touchSteerDir = 0f;
            bool wheelFingerHeld = false;

            bool useWheel = GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel;
            bool useButtons = GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons;

            int count = Input.touchCount;
            if (count > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    Touch t = Input.GetTouch(i);
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) continue;

                    Vector2 p = ScreenToVirtualGui(t.position);
                    if (_rectGas.Contains(p)) touchThrottle = 1f;
                    if (_rectBrake.Contains(p)) touchBrake = 1f;
                    if (_rectHorn1.Contains(p) || _rectHorn2.Contains(p) || _rectHorn3.Contains(p)) touchHorn = true;

                    if (useButtons)
                    {
                        if (_rectSteerL.Contains(p)) touchSteerDir = -1f;
                        if (_rectSteerR.Contains(p)) touchSteerDir = 1f;
                    }
                    else if (useWheel)
                    {
                        if (t.phase == TouchPhase.Began && _rectWheel.Contains(p) && _steerFingerId == -1)
                        {
                            _steerFingerId = t.fingerId;
                            _hasLastWheelTouchAngle = false;
                        }
                        if (t.fingerId == _steerFingerId)
                        {
                            wheelFingerHeld = true;
                            UpdateWheelAngle(p);
                        }
                    }
                }
            }

            if (!wheelFingerHeld)
            {
                _steerFingerId = -1;
                _hasLastWheelTouchAngle = false;
            }

            float finalBrake = Mathf.Max(touchBrake, _brakeHoldTimer > 0f ? 1f : 0f);
            if (finalBrake > 0.1f) _cruiseActive = false;

            float finalThrottle = Mathf.Max(touchThrottle, _gasHoldTimer > 0f ? 1f : 0f);
            if (_cruiseActive && _bus != null && _bus.CurrentDriveMode == DriveMode.Drive && finalBrake < 0.05f)
            {
                float diff = _cruiseTargetKmh - _bus.SpeedKmh;
                if (diff > 0.5f) finalThrottle = Mathf.Max(finalThrottle, Mathf.Clamp01(diff / 12f));
            }

            _input.SetUiThrottle(finalThrottle);
            _input.SetUiBrake(finalBrake);
            _input.SetUiHorn(touchHorn || _hornHoldTimer > 0f);

            float activeSteerDir = Mathf.Abs(touchSteerDir) > 0.01f
                ? touchSteerDir
                : (_steerHoldTimer > 0f ? _steerHoldDir : 0f);

            if (useWheel)
            {
                if (!wheelFingerHeld)
                {
                    if (Mathf.Abs(activeSteerDir) > 0.01f)
                        _steerAngleDeg = Mathf.MoveTowards(_steerAngleDeg, activeSteerDir * MaxSteerWheelDeg, dt * 360f);
                    else
                        _steerAngleDeg = Mathf.MoveTowards(_steerAngleDeg, 0f, dt * 320f);
                }
                _input.SetUiSteering(_steerAngleDeg / MaxSteerWheelDeg);
            }
            else if (useButtons)
            {
                _input.SetUiSteering(activeSteerDir);
            }
        }

        private void UpdateWheelAngle(Vector2 virtualPt)
        {
            Vector2 delta = virtualPt - _rectWheel.center;
            if (delta.sqrMagnitude < 25f) return;

            float currentAngle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            if (!_hasLastWheelTouchAngle)
            {
                _lastWheelTouchAngle = currentAngle;
                _hasLastWheelTouchAngle = true;
                return;
            }

            // Use DeltaAngle so crossing +/-180 deg never snaps full-left straight to full-right!
            float deltaDeg = Mathf.DeltaAngle(_lastWheelTouchAngle, currentAngle);
            _lastWheelTouchAngle = currentAngle;
            _steerAngleDeg = Mathf.Clamp(_steerAngleDeg + deltaDeg, -MaxSteerWheelDeg, MaxSteerWheelDeg);
        }

        private void OnGUI()
        {
            if (_stateManager == null) return;
            if (_stateManager.CurrentState != GameState.Playing && _stateManager.CurrentState != GameState.Paused)
                return;

            GUI.depth = -10;
            EnsureStyles();
            GetVirtualTransform(out float scale, out float offX, out float offY);
            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(offX, offY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            if (_stateManager.CurrentState == GameState.Playing)
            {
                try
                {
                    DrawBussidHud();
                }
                catch (Exception ex)
                {
                    GUI.Label(new Rect(200f, 20f, 700f, 80f), "HUD Err: " + ex.Message, _smallTextStyle);
                }
            }
            else
            {
                DrawPauseOrSettingsMenu();
            }

            GUI.matrix = prev;
        }

        private void DrawBussidHud()
        {
            // Top-left Pause & Left Column circular controls (matching BUSSID photo layout)
            if (CircleTap(_rectPause, "||", _texCircleDark)) { _showSettings = false; _stateManager.TogglePause(); }
            if (CircleTap(_rectTow, "TOW", _texCircleDark)) OnResetBusToRoadRequested?.Invoke();

            bool litOn = _lights != null && _lights.HeadlightsOn;
            bool hazOn = _lights != null && _lights.Indicators == IndicatorState.Hazard;
            bool leftOn = _lights != null && (_lights.Indicators == IndicatorState.Left || hazOn);
            bool rightOn = _lights != null && (_lights.Indicators == IndicatorState.Right || hazOn);
            bool doorOn = _lights != null && _lights.DoorsOpen;
            bool parkOn = _bus != null && _bus.IsHandbrakeOn;

            string litLabel = _lights != null ? _lights.HeadlightLabel : "LIT";
            if (CircleTap(_rectLit, litLabel, litOn ? (_lights != null && _lights.CurrentHeadlightMode == HeadlightMode.HighBeam ? _texCircleAmber : _texCircleBlue) : _texCircleDark))
                _input?.TriggerHeadlights();
            if (CircleTap(_rectHazard, "/!\\", hazOn ? _texCircleAmber : _texCircleDark)) _input?.TriggerHazard();

            if (CircleHold(_rectHorn1, "H1", _texCircleDark)) _hornHoldTimer = HoldPersistSeconds;
            if (CircleHold(_rectHorn2, "H2", _texCircleDark)) _hornHoldTimer = HoldPersistSeconds;
            if (CircleHold(_rectHorn3, "H3", _texCircleDark)) _hornHoldTimer = HoldPersistSeconds;

            if (CircleTap(_rectIndL, "<-", leftOn ? _texCircleAmber : _texCircleDark)) _input?.TriggerLeftIndicator();
            if (CircleTap(_rectIndR, "->", rightOn ? _texCircleAmber : _texCircleDark)) _input?.TriggerRightIndicator();

            // Right-side circular cluster under top-right minimap
            string camLabel = _camera == null ? "CAM" :
                (_camera.CurrentMode == BusCameraMode.ChaseView ? "3/4" :
                (_camera.CurrentMode == BusCameraMode.CabinView ? "CAB" : "FREE"));

            string timeLabel = _getTimeLabel != null ? _getTimeLabel() : "DAY";
            bool isNight = timeLabel == "NIGHT";
            if (CircleTap(_rectTime, timeLabel, isNight ? _texCircleBlue : _texCircleDark))
                OnCycleTimePresetRequested?.Invoke();

            if (CircleTap(_rectPark, "(P)", parkOn ? _texCircleRed : _texCircleDark)) _input?.ToggleHandbrake();
            if (CircleTap(_rectSky, "SKY", _texCircleDark)) OnCycleWeatherRequested?.Invoke();
            if (CircleTap(_rectCam, camLabel, _texCircleDark)) _camera?.CycleCameraMode();

            if (CircleTap(_rectCruise, _cruiseActive ? "CC\nON" : "CC", _cruiseActive ? _texCircleBlue : _texCircleDark))
            {
                _cruiseActive = !_cruiseActive;
                if (_cruiseActive && _bus != null) _cruiseTargetKmh = Mathf.Max(20f, _bus.SpeedKmh);
            }
            if (CircleTap(_rectGearCycle, "N", _bus != null && _bus.CurrentDriveMode == DriveMode.Neutral ? _texCircleAmber : _texCircleDark))
                _input?.TriggerGearSelect(0);
            if (CircleTap(_rectDoor, "DOOR", doorOn ? _texCircleBlue : _texCircleDark)) _input?.TriggerDoors();

            // Bottom-center translucent BUSSID telemetry strip
            Rect strip = new Rect(390f, 616f, 460f, 84f);
            GUI.DrawTexture(strip, _texDarkBox);
            string gearTxt = _bus != null ? _bus.GearDisplayString : "D1";
            int speedInt = _bus != null ? Mathf.RoundToInt(_bus.SpeedKmh) : 0;
            float fuel01 = _bus != null ? _bus.FuelNormalized : 1f;

            GUI.DrawTexture(new Rect(strip.x + 14f, strip.y + 16f, 48f, 48f), _bus != null && _bus.CurrentDriveMode == DriveMode.Reverse ? _texAmber : _texBlue);
            GUI.Label(new Rect(strip.x + 14f, strip.y + 16f, 48f, 48f), gearTxt, _textStyle);

            GUI.Label(new Rect(strip.x + 74f, strip.y + 10f, 150f, 52f), $"{speedInt:000}", _speedStyle);
            GUI.Label(new Rect(strip.x + 74f, strip.y + 52f, 150f, 24f), "km/h", _smallTextStyle);

            GUI.Label(new Rect(strip.x + 240f, strip.y + 14f, 196f, 22f),
                string.IsNullOrEmpty(_mapStatusText) ? "FREE ROAM" : _mapStatusText, _smallTextStyle);

            Rect fBg = new Rect(strip.x + 246f, strip.y + 44f, 184f, 16f);
            GUI.DrawTexture(fBg, _texFuelBg);
            GUI.DrawTexture(new Rect(fBg.x, fBg.y, fBg.width * fuel01, fBg.height), _texFuelFill);

            // Bottom-right D / R instant buttons + realistic metallic slotted Brake & Gas pedals
            bool isD = _bus == null || _bus.CurrentDriveMode == DriveMode.Drive;
            bool isR = _bus != null && _bus.CurrentDriveMode == DriveMode.Reverse;
            if (BoxTap(_rectGearD, "D", isD ? _texBlue : _texDarkBox)) _input?.TriggerGearSelect(1);
            if (BoxTap(_rectGearR, "R", isR ? _texAmber : _texDarkBox)) _input?.TriggerGearSelect(-1);

            if (PedalHold(_rectBrake, _texBrakePedal)) _brakeHoldTimer = HoldPersistSeconds;
            if (PedalHold(_rectGas, _texGasPedal)) _gasHoldTimer = HoldPersistSeconds;

            // Bottom-left realistic Steering Wheel / Buttons
            if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel)
            {
                Rect leftHalf = new Rect(_rectWheel.x, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);
                Rect rightHalf = new Rect(_rectWheel.x + _rectWheel.width * 0.5f, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);

                if (HoldInvisible(leftHalf)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                else if (HoldInvisible(rightHalf)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }

                // Rotate strictly around _rectWheel.center in the active virtual 1280x720 GUI.matrix
                // (GUIUtility.RotateAroundPivot ignores the outer matrix scale/offset and makes the wheel fly!)
                Matrix4x4 prevM = GUI.matrix;
                Vector3 pivot = new Vector3(_rectWheel.center.x, _rectWheel.center.y, 0f);
                GUI.matrix = prevM
                    * Matrix4x4.Translate(pivot)
                    * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, _steerAngleDeg))
                    * Matrix4x4.Translate(-pivot);
                GUI.DrawTexture(_rectWheel, _texWheel);
                GUI.matrix = prevM;
            }
            else if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons)
            {
                if (BoxHold(_rectSteerL, "<<", _texDarkBox)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                if (BoxHold(_rectSteerR, ">>", _texDarkBox)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }
            }
        }

        private void DrawPauseOrSettingsMenu()
        {
            GUI.DrawTexture(new Rect(0f, 0f, RefW, RefH), _texOverlay);
            Rect card = new Rect(400f, 110f, 480f, 500f);
            GUI.DrawTexture(card, _texCard);

            if (!_showSettings)
            {
                GUI.Label(new Rect(card.x, card.y + 22f, card.width, 46f), "PAUSED", _titleStyle);
                if (BoxTap(new Rect(card.x + 70f, card.y + 92f, 340f, 56f), "Resume Drive", _texGreen))
                    _stateManager.SetState(GameState.Playing);
                if (BoxTap(new Rect(card.x + 70f, card.y + 162f, 340f, 52f), "Reset Bus to Nearest Road", _texBlue))
                { OnResetBusToRoadRequested?.Invoke(); _stateManager.SetState(GameState.Playing); }
                if (BoxTap(new Rect(card.x + 70f, card.y + 228f, 340f, 52f), "Refill Diesel Tank", _texBlue))
                { OnRefillFuelRequested?.Invoke(); _stateManager.SetState(GameState.Playing); }
                if (BoxTap(new Rect(card.x + 70f, card.y + 294f, 340f, 52f), "Settings (Controls / Quality)", _texDarkBox))
                    _showSettings = true;
                if (BoxTap(new Rect(card.x + 70f, card.y + 360f, 340f, 52f), "Change Map Location", _texAmber))
                    _stateManager.SetState(GameState.LocationSelect);
            }
            else
            {
                GUI.Label(new Rect(card.x, card.y + 22f, card.width, 46f), "SETTINGS", _titleStyle);
                GUI.Label(new Rect(card.x + 20f, card.y + 88f, card.width - 40f, 28f), "Steering Controls", _labelStyle);
                if (BoxTap(new Rect(card.x + 36f, card.y + 122f, 128f, 48f), "Wheel",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel ? _texActive : _texDarkBox))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenWheel; GameSettings.Save(); }
                if (BoxTap(new Rect(card.x + 176f, card.y + 122f, 128f, 48f), "Buttons",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons ? _texActive : _texDarkBox))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenButtons; GameSettings.Save(); }
                if (BoxTap(new Rect(card.x + 316f, card.y + 122f, 128f, 48f), "Tilt",
                    GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer ? _texActive : _texDarkBox))
                { GameSettings.Current.steeringMode = SteeringInputMode.TiltAccelerometer; GameSettings.Save(); }

                GUI.Label(new Rect(card.x + 20f, card.y + 190f, card.width - 40f, 28f), "Graphics Quality", _labelStyle);
                if (BoxTap(new Rect(card.x + 36f, card.y + 224f, 128f, 48f), "Low (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Low ? _texActive : _texDarkBox))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Low); GameSettings.Save(); }
                if (BoxTap(new Rect(card.x + 176f, card.y + 224f, 128f, 48f), "Med (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Medium ? _texActive : _texDarkBox))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Medium); GameSettings.Save(); }
                if (BoxTap(new Rect(card.x + 316f, card.y + 224f, 128f, 48f), "High (60)",
                    GameSettings.Current.qualityPreset == QualityPreset.High ? _texActive : _texDarkBox))
                { OnQualityPresetChanged?.Invoke(QualityPreset.High); GameSettings.Save(); }

                if (BoxTap(new Rect(card.x + 70f, card.y + 300f, 340f, 50f),
                    $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}", _texBlue))
                { GameSettings.Current.rightHandTraffic = !GameSettings.Current.rightHandTraffic; GameSettings.Save(); }

                if (BoxTap(new Rect(card.x + 90f, card.y + 390f, 300f, 54f), "Back", _texGreen))
                    _showSettings = false;
            }
        }

        private bool CircleTap(Rect r, string label, Texture2D circleTex)
        {
            GUI.DrawTexture(r, circleTex);
            GUI.Label(r, label, _smallTextStyle);
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool CircleHold(Rect r, string label, Texture2D circleTex)
        {
            GUI.DrawTexture(r, circleTex);
            GUI.Label(r, label, _smallTextStyle);
            return HoldInvisible(r);
        }

        private bool BoxTap(Rect r, string label, Texture2D bg)
        {
            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, _textStyle);
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool BoxHold(Rect r, string label, Texture2D bg)
        {
            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, _textStyle);
            return HoldInvisible(r);
        }

        private bool PedalHold(Rect r, Texture2D pedalTex)
        {
            GUI.DrawTexture(r, pedalTex);
            return HoldInvisible(r);
        }

        private bool HoldInvisible(Rect r)
        {
            // Pure GUI.Button + Event.current pointer tracking (no GUI.RepeatButton, no Input.GetMouseButton inside OnGUI).
            bool pressed = GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
            Event e = Event.current;
            if (e != null && r.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag)
                {
                    pressed = true;
                }
            }
            return pressed;
        }

        private static Texture2D MakeSolid(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private static Texture2D CreateCircleTexture(Color fill, Color border)
        {
            const int s = 96;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            float c = s * 0.5f;
            float rOuter = s * 0.46f;
            float rInner = s * 0.40f;

            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    if (d <= rInner) px[y * s + x] = fill;
                    else if (d <= rOuter) px[y * s + x] = border;
                    else px[y * s + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateBrakePedalTexture()
        {
            const int w = 128, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            Color plate = new Color(0.86f, 0.87f, 0.89f, 0.90f);
            Color slot = new Color(0.20f, 0.22f, 0.26f, 0.85f);
            Color rim = new Color(0.45f, 0.47f, 0.50f, 0.95f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool inside = x >= 8 && x <= w - 9 && y >= 10 && y <= h - 11;
                    bool border = inside && (x < 13 || x > w - 14 || y < 15 || y > h - 16);
                    bool inSlot = x >= 24 && x <= w - 25 && ((y >= 26 && y <= 38) || (y >= 58 && y <= 70) || (y >= 90 && y <= 102));
                    if (!inside) px[y * w + x] = Color.clear;
                    else if (border) px[y * w + x] = rim;
                    else if (inSlot) px[y * w + x] = slot;
                    else px[y * w + x] = plate;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateGasPedalTexture()
        {
            const int w = 112, h = 180;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            Color plate = new Color(0.88f, 0.89f, 0.91f, 0.92f);
            Color slot = new Color(0.20f, 0.22f, 0.26f, 0.85f);
            Color rim = new Color(0.45f, 0.47f, 0.50f, 0.95f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool inside = x >= 8 && x <= w - 9 && y >= 8 && y <= h - 9;
                    bool border = inside && (x < 13 || x > w - 14 || y < 13 || y > h - 14);
                    bool inSlot = x >= 24 && x <= w - 25 && (y % 26 >= 8 && y % 26 <= 16) && y > 22 && y < h - 22;
                    if (!inside) px[y * w + x] = Color.clear;
                    else if (border) px[y * w + x] = rim;
                    else if (inSlot) px[y * w + x] = slot;
                    else px[y * w + x] = plate;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateWheelTexture()
        {
            const int size = 192;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] px = new Color[size * size];
            float c = size * 0.5f;
            float rOuter = size * 0.46f;
            float rInner = size * 0.35f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - c;
                    float dy = y - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    bool inRim = dist <= rOuter && dist >= rInner;
                    bool inHub = dist <= 26f;
                    bool inSpoke = Mathf.Abs(dy) < 12f && dist < rInner;
                    bool inBotSpoke = Mathf.Abs(dx) < 12f && dy < 0f && dist < rInner;
                    bool rimGrip = inRim && (dist > rOuter - 5f || dist < rInner + 4f);
                    bool topMark = inRim && dy > rOuter * 0.72f && Mathf.Abs(dx) < 9f;

                    if (topMark) px[y * size + x] = new Color(0.95f, 0.74f, 0.14f, 1f);
                    else if (rimGrip) px[y * size + x] = new Color(0.28f, 0.30f, 0.34f, 0.96f);
                    else if (inRim || inHub || inSpoke || inBotSpoke) px[y * size + x] = new Color(0.10f, 0.12f, 0.15f, 0.96f);
                    else px[y * size + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
