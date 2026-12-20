using System;
using BusGame.Core;
using BusGame.Map;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Native multi-touch + Event.current HUD controls and Pause/Settings menu.
    /// Uses cached GUIStyles, explicit background textures, and timer-backed hold states
    /// so every button (SKY, CAM, ||, indicators, LIT, DOOR, GAS, BRAKE, HORN, GEAR, PARK, steering)
    /// renders brightly and responds reliably across all Android devices and screen sizes.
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
        public Action<QualityPreset> OnQualityPresetChanged;

        private bool _showSettings;
        private int _steerFingerId = -1;
        private float _steerAngleDeg;
        private float _steerHoldTimer;
        private float _steerHoldDir;
        private float _gasHoldTimer;
        private float _brakeHoldTimer;
        private float _hornHoldTimer;
        private const float MaxSteerWheelDeg = 140f;
        private const float HoldPersistSeconds = 0.14f;

        private string _mapStatusText = "";

        private const float RefW = 1280f;
        private const float RefH = 720f;

        private Texture2D _texDark;
        private Texture2D _texGreen;
        private Texture2D _texRed;
        private Texture2D _texBlue;
        private Texture2D _texAmber;
        private Texture2D _texActive;
        private Texture2D _texWheel;
        private Texture2D _texCard;
        private Texture2D _texOverlay;
        private Texture2D _texClear;

        private GUIStyle _textStyle;
        private GUIStyle _bigTextStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _invisibleBtnStyle;
        private bool _stylesReady;

        // Control rectangles in virtual 1280x720 space
        private readonly Rect _rectWheel = new Rect(28f, 478f, 204f, 204f);
        private readonly Rect _rectSteerL = new Rect(28f, 560f, 108f, 108f);
        private readonly Rect _rectSteerR = new Rect(150f, 560f, 108f, 108f);

        private readonly Rect _rectGas = new Rect(1134f, 492f, 118f, 190f);
        private readonly Rect _rectBrake = new Rect(1002f, 524f, 118f, 158f);
        private readonly Rect _rectHorn = new Rect(1134f, 424f, 118f, 54f);
        private readonly Rect _rectGear = new Rect(880f, 524f, 108f, 70f);
        private readonly Rect _rectPark = new Rect(880f, 610f, 108f, 70f);

        private readonly Rect _rectPause = new Rect(1192f, 18f, 70f, 50f);
        private readonly Rect _rectCam = new Rect(1106f, 18f, 78f, 50f);
        private readonly Rect _rectSky = new Rect(1020f, 18f, 78f, 50f);
        private readonly Rect _rectIndL = new Rect(952f, 78f, 70f, 46f);
        private readonly Rect _rectIndR = new Rect(1030f, 78f, 70f, 46f);
        private readonly Rect _rectLit = new Rect(1108f, 78f, 72f, 46f);
        private readonly Rect _rectDoor = new Rect(1188f, 78f, 74f, 46f);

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

            _texDark = MakeSolid(new Color(0.11f, 0.14f, 0.21f, 0.90f));
            _texGreen = MakeSolid(new Color(0.14f, 0.62f, 0.34f, 0.92f));
            _texRed = MakeSolid(new Color(0.76f, 0.20f, 0.18f, 0.92f));
            _texBlue = MakeSolid(new Color(0.19f, 0.44f, 0.76f, 0.92f));
            _texAmber = MakeSolid(new Color(0.88f, 0.60f, 0.12f, 0.92f));
            _texActive = MakeSolid(new Color(0.22f, 0.68f, 0.92f, 0.95f));
            _texCard = MakeSolid(new Color(0.08f, 0.11f, 0.17f, 0.96f));
            _texOverlay = MakeSolid(new Color(0f, 0f, 0f, 0.65f));
            _texClear = MakeSolid(new Color(0f, 0f, 0f, 0f));
            _texWheel = CreateWheelTexture();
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
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _textStyle.normal.textColor = Color.white;

            _bigTextStyle = new GUIStyle(_textStyle) { fontSize = 19 };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _labelStyle.normal.textColor = Color.white;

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
                _gasHoldTimer = 0f;
                _brakeHoldTimer = 0f;
                _hornHoldTimer = 0f;
                _steerHoldTimer = 0f;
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
                    if (_rectHorn.Contains(p)) touchHorn = true;

                    if (useButtons)
                    {
                        if (_rectSteerL.Contains(p)) touchSteerDir = -1f;
                        if (_rectSteerR.Contains(p)) touchSteerDir = 1f;
                    }
                    else if (useWheel)
                    {
                        if (t.phase == TouchPhase.Began && _rectWheel.Contains(p) && _steerFingerId == -1)
                            _steerFingerId = t.fingerId;
                        if (t.fingerId == _steerFingerId)
                        {
                            wheelFingerHeld = true;
                            UpdateWheelAngle(p);
                        }
                    }
                }
            }

            if (!wheelFingerHeld) _steerFingerId = -1;

            float finalThrottle = Mathf.Max(touchThrottle, _gasHoldTimer > 0f ? 1f : 0f);
            float finalBrake = Mathf.Max(touchBrake, _brakeHoldTimer > 0f ? 1f : 0f);
            bool finalHorn = touchHorn || _hornHoldTimer > 0f;

            _input.SetUiThrottle(finalThrottle);
            _input.SetUiBrake(finalBrake);
            _input.SetUiHorn(finalHorn);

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
            if (delta.sqrMagnitude < 16f) return;
            float angle = Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg;
            _steerAngleDeg = Mathf.Clamp(angle, -MaxSteerWheelDeg, MaxSteerWheelDeg);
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
                DrawPlayingControls();
            }
            else if (_stateManager.CurrentState == GameState.Paused)
            {
                DrawPauseOrSettingsMenu();
            }

            GUI.matrix = prev;
        }

        private void DrawPlayingControls()
        {
            // Map status pill near top-left under minimap
            if (!string.IsNullOrEmpty(_mapStatusText))
            {
                GUI.DrawTexture(new Rect(18f, 224f, 184f, 28f), _texDark);
                GUI.Label(new Rect(18f, 224f, 184f, 28f), _mapStatusText, _labelStyle);
            }

            // Top-right utility buttons (explicit texture + label + invisible GUI.Button hit zone)
            string camLabel = _camera == null ? "CAM" :
                (_camera.CurrentMode == BusCameraMode.ChaseView ? "CHASE" :
                (_camera.CurrentMode == BusCameraMode.CabinView ? "CABIN" : "FREE"));

            if (TapButton(_rectSky, "SKY", _texDark)) OnCycleWeatherRequested?.Invoke();
            if (TapButton(_rectCam, camLabel, _texDark)) _camera?.CycleCameraMode();
            if (TapButton(_rectPause, "||", _texDark)) { _showSettings = false; _stateManager.TogglePause(); }

            bool leftOn = _lights != null && (_lights.Indicators == IndicatorState.Left || _lights.Indicators == IndicatorState.Hazard);
            bool rightOn = _lights != null && (_lights.Indicators == IndicatorState.Right || _lights.Indicators == IndicatorState.Hazard);
            bool litOn = _lights != null && _lights.HeadlightsOn;
            bool doorOn = _lights != null && _lights.DoorsOpen;

            if (TapButton(_rectIndL, "<|", leftOn ? _texAmber : _texDark)) _input?.TriggerLeftIndicator();
            if (TapButton(_rectIndR, "|>", rightOn ? _texAmber : _texDark)) _input?.TriggerRightIndicator();
            if (TapButton(_rectLit, "LIT", litOn ? _texActive : _texDark)) _input?.TriggerHeadlights();
            if (TapButton(_rectDoor, "DOOR", doorOn ? _texActive : _texDark)) _input?.TriggerDoors();

            // Right-side pedals & switches
            if (HoldButton(_rectGas, "GAS", _texGreen, big: true)) _gasHoldTimer = HoldPersistSeconds;
            if (HoldButton(_rectBrake, "BRAKE", _texRed, big: true)) _brakeHoldTimer = HoldPersistSeconds;
            if (HoldButton(_rectHorn, "HORN", _texAmber, big: false)) _hornHoldTimer = HoldPersistSeconds;
            if (TapButton(_rectGear, _bus != null ? $"GEAR\n{_bus.GearDisplayString}" : "GEAR", _texBlue)) _input?.TriggerGearCycle();
            if (TapButton(_rectPark, _bus != null && _bus.IsHandbrakeOn ? "PARK\nON" : "PARK\nOFF",
                _bus != null && _bus.IsHandbrakeOn ? _texRed : _texDark)) _input?.ToggleHandbrake();

            // Left-side steering
            if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel)
            {
                Rect leftHalf = new Rect(_rectWheel.x, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);
                Rect rightHalf = new Rect(_rectWheel.x + _rectWheel.width * 0.5f, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);

                if (HoldInvisible(leftHalf)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                else if (HoldInvisible(rightHalf)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }

                Matrix4x4 prevM = GUI.matrix;
                GUIUtility.RotateAroundPivot(_steerAngleDeg, _rectWheel.center);
                GUI.DrawTexture(_rectWheel, _texWheel);
                GUI.matrix = prevM;
            }
            else if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons)
            {
                if (HoldButton(_rectSteerL, "<<", _texDark, big: true)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                if (HoldButton(_rectSteerR, ">>", _texDark, big: true)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }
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

                if (TapButton(new Rect(card.x + 70f, card.y + 92f, 340f, 56f), "Resume Drive", _texGreen))
                    _stateManager.SetState(GameState.Playing);

                if (TapButton(new Rect(card.x + 70f, card.y + 162f, 340f, 52f), "Reset Bus to Nearest Road", _texBlue))
                {
                    OnResetBusToRoadRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }

                if (TapButton(new Rect(card.x + 70f, card.y + 228f, 340f, 52f), "Refill Diesel Tank", _texBlue))
                {
                    OnRefillFuelRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }

                if (TapButton(new Rect(card.x + 70f, card.y + 294f, 340f, 52f), "Settings (Controls / Quality)", _texDark))
                    _showSettings = true;

                if (TapButton(new Rect(card.x + 70f, card.y + 360f, 340f, 52f), "Change Map Location", _texAmber))
                    _stateManager.SetState(GameState.LocationSelect);
            }
            else
            {
                GUI.Label(new Rect(card.x, card.y + 22f, card.width, 46f), "SETTINGS", _titleStyle);

                GUI.Label(new Rect(card.x + 20f, card.y + 88f, card.width - 40f, 28f), "Steering Controls", _labelStyle);
                if (TapButton(new Rect(card.x + 36f, card.y + 122f, 128f, 48f), "Wheel",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenWheel; GameSettings.Save(); }
                if (TapButton(new Rect(card.x + 176f, card.y + 122f, 128f, 48f), "Buttons",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenButtons; GameSettings.Save(); }
                if (TapButton(new Rect(card.x + 316f, card.y + 122f, 128f, 48f), "Tilt",
                    GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.TiltAccelerometer; GameSettings.Save(); }

                GUI.Label(new Rect(card.x + 20f, card.y + 190f, card.width - 40f, 28f), "Graphics Quality", _labelStyle);
                if (TapButton(new Rect(card.x + 36f, card.y + 224f, 128f, 48f), "Low (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Low ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Low); GameSettings.Save(); }
                if (TapButton(new Rect(card.x + 176f, card.y + 224f, 128f, 48f), "Med (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Medium ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Medium); GameSettings.Save(); }
                if (TapButton(new Rect(card.x + 316f, card.y + 224f, 128f, 48f), "High (60)",
                    GameSettings.Current.qualityPreset == QualityPreset.High ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.High); GameSettings.Save(); }

                if (TapButton(new Rect(card.x + 70f, card.y + 300f, 340f, 50f),
                    $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}", _texBlue))
                {
                    GameSettings.Current.rightHandTraffic = !GameSettings.Current.rightHandTraffic;
                    GameSettings.Save();
                }

                if (TapButton(new Rect(card.x + 90f, card.y + 390f, 300f, 54f), "Back", _texGreen))
                    _showSettings = false;
            }
        }

        private bool TapButton(Rect r, string label, Texture2D bg)
        {
            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, _textStyle);
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool HoldButton(Rect r, string label, Texture2D bg, bool big)
        {
            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, big ? _bigTextStyle : _textStyle);
            return HoldInvisible(r);
        }

        private bool HoldInvisible(Rect r)
        {
            bool held = GUI.RepeatButton(r, GUIContent.none, _invisibleBtnStyle);
            Event e = Event.current;
            if (e != null && (e.type == EventType.MouseDown || e.type == EventType.MouseDrag ||
                (Input.GetMouseButton(0) && e.type == EventType.Repaint)))
            {
                if (r.Contains(e.mousePosition)) held = true;
            }
            return held;
        }

        private static Texture2D MakeSolid(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private static Texture2D CreateWheelTexture()
        {
            const int size = 160;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] px = new Color[size * size];
            float c = size * 0.5f;
            float rOuter = size * 0.46f;
            float rInner = size * 0.34f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - c;
                    float dy = y - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    bool inRim = dist <= rOuter && dist >= rInner;
                    bool inHub = dist <= 22f;
                    bool inSpoke = Mathf.Abs(dy) < 9f && dist < rInner;
                    bool inBotSpoke = Mathf.Abs(dx) < 9f && dy < 0f && dist < rInner;
                    bool topMark = inRim && dy > rOuter * 0.72f && Mathf.Abs(dx) < 10f;

                    if (topMark) px[y * size + x] = new Color(0.95f, 0.72f, 0.14f, 1f);
                    else if (inRim || inHub || inSpoke || inBotSpoke) px[y * size + x] = new Color(0.16f, 0.19f, 0.24f, 0.94f);
                    else px[y * size + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
