using System;
using System.Collections.Generic;
using BusGame.Core;
using BusGame.Map;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Realistic semi-transparent bus dashboard HUD & multi-touch controls.
    /// UI-only redesign: keeps all existing bus, map, camera, environment, minimap,
    /// and driving logic intact while upgrading icons, glow states, press animation,
    /// haptic/audio feedback, safe-area landscape scaling, and UI safety guards.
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

        // Menu / dialog states
        private bool _showSettings;
        private bool _showTowConfirm;
        private bool _showHornPicker;
        private int _selectedHorn = 1; // 1, 2, or 3 (stored locally; existing horn clip remains connected)

        // Cruise & driving hold states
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
        private float _hornPressDuration;
        private bool _hornPickerTriggeredThisHold;
        private bool _gasVisualPressed;
        private bool _brakeVisualPressed;
        private bool _hornVisualPressed;

        private const float MaxSteerWheelDeg = 180f;
        private const float HoldPersistSeconds = 0.16f;
        private const float HornLongPressSeconds = 0.55f;
        private const float GearShiftMaxSpeedKmh = 3.5f;
        private const float DoorToggleMaxSpeedKmh = 2.5f;

        // UI-only indicator auto-cancel after completing a real turn
        private IndicatorState _lastIndState = IndicatorState.Off;
        private float _indStartYaw;
        private bool _indSawTurn;

        // Toast & tactile feedback
        private string _toastText = "";
        private float _toastTimer;
        private string _mapStatusText = "";
        private readonly Dictionary<string, float> _pressPulse = new Dictionary<string, float>();

        // Audio + light Android vibration
        private AudioSource _uiAudio;
        private AudioClip _clickClip;
        private AudioClip _warnClip;
#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaObject _vibrator;
        private AndroidJavaClass _vibrationEffectClass;
        private int _androidSdkInt;
        private bool _vibratorReady;
#endif

        // Cached safe-area layout metrics
        private float _scale = 1f;
        private float _offX;
        private float _offY;
        private float _vw = 1280f;
        private float _vh = 720f;
        private const float RefW = 1280f;
        private const float RefH = 720f;

        // Dynamic rects (updated for safe area & aspect ratio each frame)
        private Rect _rectPause;
        private Rect _rectHeadlight;
        private Rect _rectHorn;
        private Rect _rectHornPopup;
        private Rect _rectHornOpt1;
        private Rect _rectHornOpt2;
        private Rect _rectHornOpt3;
        private Rect _rectIndL;
        private Rect _rectHazard;
        private Rect _rectIndR;
        private Rect _rectWheel;
        private Rect _rectSteerL;
        private Rect _rectSteerR;
        private Rect _rectCam;
        private Rect _rectCruise;
        private Rect _rectDoor;
        private Rect _rectPark;
        private Rect _rectGearD;
        private Rect _rectGearN;
        private Rect _rectGearR;
        private Rect _rectBrake;
        private Rect _rectGas;
        private Rect _rectSpeedPod;

        // Cached dashboard textures
        private Texture2D _texDiscDark;
        private Texture2D _texDiscPressed;
        private Texture2D _texGlowGreen;
        private Texture2D _texGlowRed;
        private Texture2D _texGlowBlue;
        private Texture2D _texGlowAmber;
        private Texture2D _texRoundedDark;
        private Texture2D _texRoundedBlue;
        private Texture2D _texRoundedAmber;
        private Texture2D _texRoundedRed;
        private Texture2D _texRoundedGreen;
        private Texture2D _texCard;
        private Texture2D _texOverlay;
        private Texture2D _texClear;
        private Texture2D _texFuelBg;
        private Texture2D _texFuelGreen;
        private Texture2D _texFuelAmber;
        private Texture2D _texFuelRed;

        // Cached steering wheel & pedals
        private Texture2D _texWheel;
        private Texture2D _texBrakePedal;
        private Texture2D _texBrakePedalDown;
        private Texture2D _texGasPedal;
        private Texture2D _texGasPedalDown;

        // Cached crisp icons (white on transparent)
        private Texture2D _icoPause;
        private Texture2D _icoArrowL;
        private Texture2D _icoArrowR;
        private Texture2D _icoHazard;
        private Texture2D _icoHeadOff;
        private Texture2D _icoHeadLow;
        private Texture2D _icoHeadHigh;
        private Texture2D _icoHorn;
        private Texture2D _icoTow;
        private Texture2D _icoPark;
        private Texture2D _icoCruise;
        private Texture2D _icoDoor;
        private Texture2D _icoCamera;
        private Texture2D _icoSunMoon;
        private Texture2D _icoCloud;
        private Texture2D _icoFuel;
        private Texture2D _icoSettings;
        private Texture2D _icoExit;

        // Cached styles
        private GUIStyle _textStyle;
        private GUIStyle _smallTextStyle;
        private GUIStyle _tinyTextStyle;
        private GUIStyle _speedStyle;
        private GUIStyle _gearStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _invisibleBtnStyle;
        private bool _stylesReady;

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

            _selectedHorn = Mathf.Clamp(PlayerPrefs.GetInt("BusGame_SelectedHorn", 1), 1, 3);

            InitUiAudio();
            InitAndroidHaptics();
            BuildTextures();
            ComputeLayout();
        }

        public void SetWorldLoading(bool loading, string statusMessage = "")
        {
            _mapStatusText = statusMessage;
        }

        private void InitUiAudio()
        {
            if (_uiAudio != null) return;
            _uiAudio = gameObject.AddComponent<AudioSource>();
            _uiAudio.playOnAwake = false;
            _uiAudio.spatialBlend = 0f;
            _clickClip = GenerateUiClickClip(1050f, 0.028f);
            _warnClip = GenerateUiClickClip(310f, 0.09f);
        }

        private void InitAndroidHaptics()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    _androidSdkInt = version.GetStatic<int>("SDK_INT");

                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    _vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                    if (_androidSdkInt >= 26)
                        _vibrationEffectClass = new AndroidJavaClass("android.os.VibrationEffect");
                    _vibratorReady = _vibrator != null;
                }
            }
            catch
            {
                _vibratorReady = false;
            }
#endif
        }

        private void TriggerFeedback(string key, bool warning = false)
        {
            _pressPulse[key] = 1f;

            float vol = Mathf.Clamp01(GameSettings.Current.masterVolume) * (warning ? 0.35f : 0.24f);
            if (_uiAudio != null && vol > 0.01f)
            {
                AudioClip clip = warning ? _warnClip : _clickClip;
                if (clip != null) _uiAudio.PlayOneShot(clip, vol);
            }

            TriggerLightHaptic(warning ? 32 : 16);
        }

        private void TriggerLightHaptic(long milliseconds)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_vibratorReady) return;
            try
            {
                if (_androidSdkInt >= 26 && _vibrationEffectClass != null)
                {
                    using (var effect = _vibrationEffectClass.CallStatic<AndroidJavaObject>("createOneShot", milliseconds, -1))
                    {
                        _vibrator.Call("vibrate", effect);
                    }
                }
                else
                {
                    _vibrator.Call("vibrate", milliseconds);
                }
            }
            catch
            {
                // Device may deny vibration permission; fail silently.
            }
#endif
        }

        private void ShowToast(string msg, float seconds = 2.0f)
        {
            _toastText = msg;
            _toastTimer = seconds;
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

            _smallTextStyle = new GUIStyle(_textStyle) { fontSize = 12 };
            _tinyTextStyle = new GUIStyle(_textStyle) { fontSize = 10, fontStyle = FontStyle.Bold };
            _speedStyle = new GUIStyle(_textStyle) { fontSize = 36, alignment = TextAnchor.MiddleCenter };
            _gearStyle = new GUIStyle(_textStyle) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            _labelStyle = new GUIStyle(_textStyle) { fontSize = 14 };
            _titleStyle = new GUIStyle(_textStyle) { fontSize = 24 };

            _invisibleBtnStyle = new GUIStyle(GUI.skin.button);
            _invisibleBtnStyle.normal.background = _texClear;
            _invisibleBtnStyle.hover.background = _texClear;
            _invisibleBtnStyle.active.background = _texClear;
            _invisibleBtnStyle.focused.background = _texClear;
        }

        private void ComputeLayout()
        {
            Rect safe = Screen.safeArea;
            if (safe.width < 100f || safe.height < 100f)
                safe = new Rect(0f, 0f, Screen.width, Screen.height);

            // Scale to fit virtual 1280x720 inside the safe area while spanning wide landscape edges
            _scale = Mathf.Min(safe.width / RefW, safe.height / RefH);
            if (_scale <= 0.01f) _scale = 1f;

            _vw = safe.width / _scale;
            _vh = safe.height / _scale;
            _offX = safe.xMin;
            // Convert Screen.safeArea (bottom-left origin) to GUI (top-left origin)
            _offY = Screen.height - safe.yMax;

            // Enforce minimum 48dp touch target on high-DPI phones
            float dpi = Screen.dpi > 40f ? Screen.dpi : 320f;
            float minPx = 48f * (dpi / 160f);
            float btnSz = Mathf.Clamp(minPx / _scale, 64f, 74f);

            float L = 16f;
            float R = _vw - 16f;
            float B = _vh - 16f;

            // Top-left Pause
            _rectPause = new Rect(L, 14f, btnSz, btnSz);

            // Bottom-left Steering Wheel (240px target, clamped safely on short screens)
            float wheelSz = Mathf.Clamp(236f, 200f, _vh * 0.34f);
            _rectWheel = new Rect(L + 4f, B - wheelSz, wheelSz, wheelSz);
            _rectSteerL = new Rect(L + 4f, B - 126f, 114f, 112f);
            _rectSteerR = new Rect(L + 130f, B - 126f, 114f, 112f);

            // Indicator row directly ABOVE steering wheel: Left Arrow | Red Hazard Triangle | Right Arrow
            float indW = Mathf.Max(64f, btnSz);
            float indH = Mathf.Max(60f, btnSz * 0.92f);
            float indY = _rectWheel.y - indH - 14f;
            _rectIndL = new Rect(L + 4f, indY, indW, indH);
            _rectHazard = new Rect(_rectIndL.xMax + 10f, indY, indW * 0.96f, indH);
            _rectIndR = new Rect(_rectHazard.xMax + 10f, indY, indW, indH);

            // Left utility column above indicators: Headlight + Single Horn (with long-press picker)
            float hornY = indY - btnSz - 28f;
            float headY = hornY - btnSz - 14f;
            headY = Mathf.Max(_rectPause.yMax + 18f, headY);
            hornY = Mathf.Max(headY + btnSz + 12f, hornY);
            _rectHeadlight = new Rect(L, headY, btnSz, btnSz);
            _rectHorn = new Rect(L, hornY, btnSz, btnSz);

            // Long-press horn 1/2/3 popup beside horn button
            _rectHornPopup = new Rect(_rectHorn.xMax + 12f, _rectHorn.y - 2f, 204f, btnSz + 4f);
            _rectHornOpt1 = new Rect(_rectHornPopup.x + 8f, _rectHornPopup.y + 6f, 58f, _rectHornPopup.height - 12f);
            _rectHornOpt2 = new Rect(_rectHornOpt1.xMax + 7f, _rectHornPopup.y + 6f, 58f, _rectHornPopup.height - 12f);
            _rectHornOpt3 = new Rect(_rectHornOpt2.xMax + 7f, _rectHornPopup.y + 6f, 58f, _rectHornPopup.height - 12f);

            // Top-right Camera directly BELOW the untouched uGUI MinimapBox (1280x720 match=0.5f, 184x184 at -18,-14)
            float canvasScale = Mathf.Pow(Screen.width / 1280f, 0.5f) * Mathf.Pow(Screen.height / 720f, 0.5f);
            float minimapBottomScreenPx = (14f + 184f) * canvasScale;
            float minimapBottomVirtualY = (minimapBottomScreenPx - _offY) / _scale;
            float camY = Mathf.Max(14f, minimapBottomVirtualY + 12f);
            _rectCam = new Rect(R - btnSz, camY, btnSz, btnSz);

            // Right utility buttons (Door & Cruise Control)
            float utilY = _rectCam.yMax + 16f;
            _rectDoor = new Rect(R - btnSz, utilY, btnSz, btnSz);
            _rectCruise = new Rect(_rectDoor.x - btnSz - 12f, utilY, btnSz, btnSz);

            // Bottom-right Accelerator (tall) & Wide Brake pedal (left of accelerator)
            float gasW = 128f;
            float gasH = Mathf.Clamp(212f, 168f, _vh * 0.30f);
            float brakeW = 160f;
            float brakeH = Mathf.Clamp(156f, 128f, _vh * 0.22f);
            _rectGas = new Rect(R - gasW, B - gasH, gasW, gasH);
            _rectBrake = new Rect(_rectGas.x - brakeW - 18f, B - brakeH - 8f, brakeW, brakeH);

            // D-N-R selector + (P) Parking Brake right ABOVE pedals
            float dnrH = 54f;
            float dnrY = Mathf.Min(_rectGas.y, _rectBrake.y) - dnrH - 16f;
            dnrY = Mathf.Max(utilY + btnSz + 16f, dnrY);
            float dnrBtnW = 66f;
            _rectGearR = new Rect(R - dnrBtnW, dnrY, dnrBtnW, dnrH);
            _rectGearN = new Rect(_rectGearR.x - dnrBtnW - 6f, dnrY, dnrBtnW, dnrH);
            _rectGearD = new Rect(_rectGearN.x - dnrBtnW - 6f, dnrY, dnrBtnW, dnrH);
            _rectPark = new Rect(_rectGearD.x - btnSz - 14f, dnrY - (btnSz - dnrH) * 0.5f, btnSz, btnSz);

            // Bottom-center Speedometer pod (clear center, snug between wheel & wide brake pedal)
            float podW = Mathf.Clamp(390f, 320f, Mathf.Max(320f, _rectBrake.x - _rectWheel.xMax - 40f));
            float podH = 92f;
            _rectSpeedPod = new Rect((_vw - podW) * 0.5f, B - podH, podW, podH);
        }

        private Vector2 ScreenToVirtualGui(Vector2 screenPosBottomLeft)
        {
            float guiY = Screen.height - screenPosBottomLeft.y;
            return new Vector2((screenPosBottomLeft.x - _offX) / _scale, (guiY - _offY) / _scale);
        }

        private void Update()
        {
            ComputeLayout();

            float dt = Time.unscaledDeltaTime;
            if (_toastTimer > 0f) _toastTimer = Mathf.Max(0f, _toastTimer - dt);

            // Decay button press pulse animations
            if (_pressPulse.Count > 0)
            {
                var keys = new List<string>(_pressPulse.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    string k = keys[i];
                    float v = Mathf.Max(0f, _pressPulse[k] - dt * 5.8f);
                    if (v <= 0.001f) _pressPulse.Remove(k);
                    else _pressPulse[k] = v;
                }
            }

            if (_stateManager == null || _input == null) return;
            if (_stateManager.CurrentState != GameState.Playing)
            {
                _gasHoldTimer = _brakeHoldTimer = _hornHoldTimer = _steerHoldTimer = 0f;
                _hornPressDuration = 0f;
                _hornPickerTriggeredThisHold = false;
                _gasVisualPressed = _brakeVisualPressed = _hornVisualPressed = false;
                _steerHoldDir = 0f;
                _steerFingerId = -1;
                _input.SetUiThrottle(0f);
                _input.SetUiBrake(0f);
                _input.SetUiHorn(false);
                _input.SetUiSteering(0f);
                return;
            }

            UpdateIndicatorAutoCancel();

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

            if (!wheelFingerHeld)
            {
                _steerFingerId = -1;
                _hasLastWheelTouchAngle = false;
            }

            bool hornActive = touchHorn || _hornHoldTimer > 0f;
            _hornVisualPressed = hornActive;
            if (hornActive)
            {
                _hornPressDuration += dt;
                if (_hornPressDuration >= HornLongPressSeconds && !_hornPickerTriggeredThisHold)
                {
                    _hornPickerTriggeredThisHold = true;
                    _showHornPicker = true;
                    TriggerLightHaptic(24);
                }
            }
            else
            {
                _hornPressDuration = 0f;
                _hornPickerTriggeredThisHold = false;
            }

            float finalBrake = Mathf.Max(touchBrake, _brakeHoldTimer > 0f ? 1f : 0f);
            _brakeVisualPressed = finalBrake > 0.1f;
            if (_brakeVisualPressed && _cruiseActive)
            {
                _cruiseActive = false;
                ShowToast("Cruise cancelled");
            }

            float rawThrottle = Mathf.Max(touchThrottle, _gasHoldTimer > 0f ? 1f : 0f);
            _gasVisualPressed = rawThrottle > 0.1f;

            // UI-only safety rule: bus cannot be driven while doors are open
            bool doorsOpen = _lights != null && _lights.DoorsOpen;
            float finalThrottle = rawThrottle;
            if (doorsOpen)
            {
                finalThrottle = 0f;
                _cruiseActive = false;
                if (_gasVisualPressed && _toastTimer <= 0.1f)
                    ShowToast("Close doors to drive", 1.2f);
            }
            else if (_cruiseActive && _bus != null && _bus.CurrentDriveMode == DriveMode.Drive && finalBrake < 0.05f)
            {
                float diff = _cruiseTargetKmh - _bus.SpeedKmh;
                if (diff > 0.5f) finalThrottle = Mathf.Max(finalThrottle, Mathf.Clamp01(diff / 12f));
            }

            _input.SetUiThrottle(finalThrottle);
            _input.SetUiBrake(finalBrake);
            _input.SetUiHorn(hornActive);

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

        private void UpdateIndicatorAutoCancel()
        {
            if (_lights == null || _bus == null) return;
            IndicatorState cur = _lights.Indicators;

            if (cur != _lastIndState)
            {
                _lastIndState = cur;
                _indStartYaw = _bus.transform.eulerAngles.y;
                _indSawTurn = false;
                return;
            }

            if (cur != IndicatorState.Left && cur != IndicatorState.Right) return;

            float deltaYaw = Mathf.DeltaAngle(_indStartYaw, _bus.transform.eulerAngles.y);
            float expectedSign = cur == IndicatorState.Right ? 1f : -1f;
            float turnedInDirection = deltaYaw * expectedSign;

            if (turnedInDirection >= 38f)
                _indSawTurn = true;

            if (_indSawTurn && Mathf.Abs(_bus.NormalizedSteer) < 0.20f)
            {
                _indSawTurn = false;
                if (cur == IndicatorState.Left) _input?.TriggerLeftIndicator();
                else _input?.TriggerRightIndicator();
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
            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(_offX, _offY, 0f), Quaternion.identity, new Vector3(_scale, _scale, 1f));

            if (_stateManager.CurrentState == GameState.Playing)
            {
                try
                {
                    DrawDashboardHud();
                }
                catch (Exception ex)
                {
                    GUI.Label(new Rect(180f, 16f, 680f, 64f), "HUD Err: " + ex.Message, _smallTextStyle);
                }
            }
            else
            {
                DrawPauseOrSettingsMenu();
            }

            GUI.matrix = prev;
        }

        private void DrawDashboardHud()
        {
            bool hazOn = _lights != null && _lights.Indicators == IndicatorState.Hazard;
            bool blinkPhase = _lights != null && _lights.IndicatorBlinkOn;
            bool leftActive = _lights != null && (_lights.Indicators == IndicatorState.Left || hazOn);
            bool rightActive = _lights != null && (_lights.Indicators == IndicatorState.Right || hazOn);
            bool leftLit = leftActive && blinkPhase;
            bool rightLit = rightActive && blinkPhase;
            bool hazLit = hazOn && blinkPhase;
            bool doorOn = _lights != null && _lights.DoorsOpen;
            bool parkOn = _bus != null && _bus.IsHandbrakeOn;
            HeadlightMode headMode = _lights != null ? _lights.CurrentHeadlightMode : HeadlightMode.Off;
            float speedKmh = _bus != null ? _bus.SpeedKmh : 0f;

            // 1. Top-Left Pause button
            if (IconCircleTap("pause", _rectPause, _texDiscDark, _icoPause, Color.white))
            {
                TriggerFeedback("pause");
                _showSettings = false;
                _showTowConfirm = false;
                _showHornPicker = false;
                _stateManager.TogglePause();
            }

            // 2. Left Column: Headlight (Off -> Low -> High) & Single Horn (hold + long-press 1/2/3 picker)
            Texture2D headBg = headMode == HeadlightMode.Off ? _texDiscDark :
                (headMode == HeadlightMode.LowBeam ? _texGlowBlue : _texGlowAmber);
            Texture2D headIcon = headMode == HeadlightMode.Off ? _icoHeadOff :
                (headMode == HeadlightMode.LowBeam ? _icoHeadLow : _icoHeadHigh);
            if (IconCircleTap("head", _rectHeadlight, headBg, headIcon, Color.white))
            {
                TriggerFeedback("head");
                _input?.TriggerHeadlights();
                HeadlightMode next = _lights != null ? _lights.CurrentHeadlightMode : HeadlightMode.Off;
                ShowToast(next == HeadlightMode.Off ? "Lights Off" : (next == HeadlightMode.LowBeam ? "Low Beam" : "High Beam"), 1.3f);
            }

            Texture2D hornBg = (_hornVisualPressed || _showHornPicker) ? _texGlowAmber : _texDiscDark;
            if (IconCircleHold("horn", _rectHorn, hornBg, _icoHorn, Color.white, _hornVisualPressed))
                _hornHoldTimer = HoldPersistSeconds;
            DrawHornPips(_rectHorn, _selectedHorn);

            if (_showHornPicker)
            {
                DrawHornPickerPopup();
            }

            // 3. Above Steering Wheel: Green blinking arrows + Red Hazard triangle between them
            if (IconCircleTap("indL", _rectIndL, leftLit ? _texGlowGreen : _texDiscDark, _icoArrowL,
                leftLit ? new Color(0.55f, 1f, 0.62f) : (leftActive ? new Color(0.32f, 0.72f, 0.40f) : Color.white)))
            {
                TriggerFeedback("indL");
                _input?.TriggerLeftIndicator();
            }

            if (IconCircleTap("hazard", _rectHazard, hazLit ? _texGlowRed : _texDiscDark, _icoHazard,
                hazLit ? new Color(1f, 0.45f, 0.42f) : new Color(0.96f, 0.28f, 0.24f)))
            {
                TriggerFeedback("hazard");
                _input?.TriggerHazard();
            }

            if (IconCircleTap("indR", _rectIndR, rightLit ? _texGlowGreen : _texDiscDark, _icoArrowR,
                rightLit ? new Color(0.55f, 1f, 0.62f) : (rightActive ? new Color(0.32f, 0.72f, 0.40f) : Color.white)))
            {
                TriggerFeedback("indR");
                _input?.TriggerRightIndicator();
            }

            // 4. Top-Right below Minimap: Camera button (existing Chase / Driver Seat / Free views)
            if (IconCircleTap("cam", _rectCam, _texDiscDark, _icoCamera, Color.white))
            {
                TriggerFeedback("cam");
                _camera?.CycleCameraMode();
                string camName = _camera == null ? "Camera" :
                    (_camera.CurrentMode == BusCameraMode.ChaseView ? "Chase View" :
                    (_camera.CurrentMode == BusCameraMode.CabinView ? "Driver Seat" : "Free View"));
                ShowToast(camName, 1.3f);
            }

            // 5. Right Utility: Cruise Control & Bus Door
            if (IconCircleTap("cruise", _rectCruise, _cruiseActive ? _texGlowGreen : _texDiscDark, _icoCruise,
                _cruiseActive ? new Color(0.7f, 1f, 0.76f) : Color.white))
            {
                TriggerFeedback("cruise");
                _cruiseActive = !_cruiseActive;
                if (_cruiseActive && _bus != null)
                {
                    _cruiseTargetKmh = Mathf.Max(20f, _bus.SpeedKmh);
                    ShowToast($"Cruise {_cruiseTargetKmh:F0} km/h", 1.6f);
                }
                else
                {
                    ShowToast("Cruise Off", 1.2f);
                }
            }

            if (IconCircleTap("door", _rectDoor, doorOn ? _texGlowAmber : _texDiscDark, _icoDoor, Color.white))
            {
                if (speedKmh >= DoorToggleMaxSpeedKmh)
                {
                    TriggerFeedback("door", warning: true);
                    ShowToast("Stop bus to use door");
                }
                else
                {
                    TriggerFeedback("door");
                    _input?.TriggerDoors();
                    bool nowOpen = _lights != null && _lights.DoorsOpen;
                    ShowToast(nowOpen ? "Doors Open" : "Doors Closed", 1.4f);
                }
            }

            // 6. Parking Brake (P) & D-N-R Gear Selector right above pedals
            if (IconCircleTap("park", _rectPark, parkOn ? _texGlowRed : _texDiscDark, _icoPark, Color.white))
            {
                TriggerFeedback("park");
                _input?.ToggleHandbrake();
            }

            DriveMode dm = _bus != null ? _bus.CurrentDriveMode : DriveMode.Drive;
            if (GearButtonTap("gearD", _rectGearD, "D", dm == DriveMode.Drive, _texRoundedBlue))
                TryShiftGear(1, speedKmh);
            if (GearButtonTap("gearN", _rectGearN, "N", dm == DriveMode.Neutral, _texRoundedGreen))
                TryShiftGear(0, speedKmh);
            if (GearButtonTap("gearR", _rectGearR, "R", dm == DriveMode.Reverse, _texRoundedAmber))
                TryShiftGear(-1, speedKmh);

            // 7. Realistic Metallic Wide Brake Pedal & Accelerator Pedal
            if (PedalHold(_rectBrake, _brakeVisualPressed ? _texBrakePedalDown : _texBrakePedal, _brakeVisualPressed))
                _brakeHoldTimer = HoldPersistSeconds;
            if (PedalHold(_rectGas, _gasVisualPressed ? _texGasPedalDown : _texGasPedal, _gasVisualPressed))
                _gasHoldTimer = HoldPersistSeconds;

            // 8. Bottom-Center Speedometer Pod (speed, gear, fuel bar, status/toast)
            DrawSpeedometerPod(leftLit, rightLit, headMode, parkOn, doorOn);

            // 9. Bottom-Left Steering Wheel / Buttons
            if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel)
            {
                Rect leftHalf = new Rect(_rectWheel.x, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);
                Rect rightHalf = new Rect(_rectWheel.x + _rectWheel.width * 0.5f, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);

                if (HoldInvisible(leftHalf)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                else if (HoldInvisible(rightHalf)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }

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
                if (IconBoxHold(_rectSteerL, _texRoundedDark, _icoArrowL)) { _steerHoldDir = -1f; _steerHoldTimer = HoldPersistSeconds; }
                if (IconBoxHold(_rectSteerR, _texRoundedDark, _icoArrowR)) { _steerHoldDir = 1f; _steerHoldTimer = HoldPersistSeconds; }
            }
        }

        private void DrawHornPips(Rect hornRect, int selected)
        {
            float pipSz = 7f;
            float gap = 5f;
            float totalW = pipSz * 3f + gap * 2f;
            float startX = hornRect.center.x - totalW * 0.5f;
            float y = hornRect.yMax - 15f;
            Color prev = GUI.color;
            for (int i = 1; i <= 3; i++)
            {
                GUI.color = i == selected ? new Color(1f, 0.85f, 0.25f, 1f) : new Color(1f, 1f, 1f, 0.35f);
                GUI.DrawTexture(new Rect(startX + (i - 1) * (pipSz + gap), y, pipSz, pipSz), _texRoundedGreen);
            }
            GUI.color = prev;
        }

        private void DrawHornPickerPopup()
        {
            GUI.DrawTexture(_rectHornPopup, _texRoundedDark);
            if (BoxTap("horn1", _rectHornOpt1, "1", _selectedHorn == 1 ? _texRoundedAmber : _texDiscDark))
            { SelectHorn(1); }
            if (BoxTap("horn2", _rectHornOpt2, "2", _selectedHorn == 2 ? _texRoundedAmber : _texDiscDark))
            { SelectHorn(2); }
            if (BoxTap("horn3", _rectHornOpt3, "3", _selectedHorn == 3 ? _texRoundedAmber : _texDiscDark))
            { SelectHorn(3); }
        }

        private void SelectHorn(int index)
        {
            _selectedHorn = index;
            PlayerPrefs.SetInt("BusGame_SelectedHorn", index);
            _showHornPicker = false;
            TriggerFeedback("hornOpt");
            ShowToast($"Horn {index} selected", 1.5f);
        }

        private void TryShiftGear(int targetMode, float speedKmh)
        {
            DriveMode cur = _bus != null ? _bus.CurrentDriveMode : DriveMode.Drive;
            if ((int)cur == targetMode) return;

            if (speedKmh >= GearShiftMaxSpeedKmh)
            {
                TriggerFeedback("gear", warning: true);
                ShowToast("Stop bus to shift gear");
                return;
            }

            TriggerFeedback("gear");
            _input?.TriggerGearSelect(targetMode);
        }

        private void DrawSpeedometerPod(bool leftLit, bool rightLit, HeadlightMode headMode, bool parkOn, bool doorOn)
        {
            GUI.DrawTexture(_rectSpeedPod, _texRoundedDark);

            string gearTxt = _bus != null ? _bus.GearDisplayString : "D1";
            int speedInt = _bus != null ? Mathf.RoundToInt(_bus.SpeedKmh) : 0;
            float fuel01 = _bus != null ? _bus.FuelNormalized : 1f;

            // Gear tile
            Texture2D gearBg = _bus != null && _bus.CurrentDriveMode == DriveMode.Reverse ? _texRoundedAmber :
                (_bus != null && _bus.CurrentDriveMode == DriveMode.Neutral ? _texRoundedGreen : _texRoundedBlue);
            Rect gearRect = new Rect(_rectSpeedPod.x + 14f, _rectSpeedPod.y + 18f, 54f, 56f);
            GUI.DrawTexture(gearRect, gearBg);
            GUI.Label(gearRect, gearTxt, _gearStyle);

            // Digital speed
            Rect spdRect = new Rect(gearRect.xMax + 10f, _rectSpeedPod.y + 8f, 118f, 54f);
            GUI.Label(spdRect, $"{speedInt:000}", _speedStyle);
            GUI.Label(new Rect(spdRect.x, _rectSpeedPod.y + 58f, spdRect.width, 22f), "km/h", _tinyTextStyle);

            // Status / Toast + tiny dashboard telltale icons + fuel bar
            float rightX = spdRect.xMax + 10f;
            float rightW = _rectSpeedPod.xMax - rightX - 14f;

            string statusTxt = _toastTimer > 0f && !string.IsNullOrEmpty(_toastText)
                ? _toastText
                : (string.IsNullOrEmpty(_mapStatusText) ? "FREE ROAM" : _mapStatusText);
            Color prevCol = GUI.color;
            GUI.color = _toastTimer > 0f ? new Color(1f, 0.88f, 0.42f) : new Color(0.84f, 0.88f, 0.94f);
            GUI.Label(new Rect(rightX, _rectSpeedPod.y + 12f, rightW, 20f), statusTxt, _tinyTextStyle);
            GUI.color = prevCol;

            // Telltale mini icons (Left, Headlight, Park, Door, Right)
            float iconY = _rectSpeedPod.y + 34f;
            float iconS = 18f;
            DrawTelltale(new Rect(rightX, iconY, iconS, iconS), _icoArrowL, leftLit ? new Color(0.28f, 0.96f, 0.44f) : new Color(1f, 1f, 1f, 0.22f));
            DrawTelltale(new Rect(rightX + 26f, iconY, iconS, iconS), headMode == HeadlightMode.HighBeam ? _icoHeadHigh : _icoHeadLow,
                headMode == HeadlightMode.Off ? new Color(1f, 1f, 1f, 0.20f) : (headMode == HeadlightMode.HighBeam ? new Color(1f, 0.80f, 0.24f) : new Color(0.45f, 0.82f, 1f)));
            DrawTelltale(new Rect(rightX + 52f, iconY, iconS, iconS), _icoPark, parkOn ? new Color(1f, 0.30f, 0.28f) : new Color(1f, 1f, 1f, 0.20f));
            DrawTelltale(new Rect(rightX + 78f, iconY, iconS, iconS), _icoDoor, doorOn ? new Color(1f, 0.72f, 0.20f) : new Color(1f, 1f, 1f, 0.20f));
            DrawTelltale(new Rect(rightX + 104f, iconY, iconS, iconS), _icoArrowR, rightLit ? new Color(0.28f, 0.96f, 0.44f) : new Color(1f, 1f, 1f, 0.22f));

            // Fuel pump icon + fuel bar
            DrawTelltale(new Rect(rightX, _rectSpeedPod.y + 60f, 16f, 16f), _icoFuel, new Color(0.86f, 0.90f, 0.95f));
            Rect fBg = new Rect(rightX + 22f, _rectSpeedPod.y + 62f, Mathf.Max(60f, rightW - 24f), 12f);
            GUI.DrawTexture(fBg, _texFuelBg);
            Texture2D fCol = fuel01 > 0.35f ? _texFuelGreen : (fuel01 > 0.15f ? _texFuelAmber : _texFuelRed);
            GUI.DrawTexture(new Rect(fBg.x, fBg.y, fBg.width * fuel01, fBg.height), fCol);
        }

        private void DrawTelltale(Rect r, Texture2D tex, Color tint)
        {
            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(r, tex);
            GUI.color = prev;
        }

        private void DrawPauseOrSettingsMenu()
        {
            GUI.DrawTexture(new Rect(0f, 0f, _vw, _vh), _texOverlay);
            float cardW = 520f;
            float cardH = 540f;
            Rect card = new Rect((_vw - cardW) * 0.5f, (_vh - cardH) * 0.5f, cardW, cardH);
            GUI.DrawTexture(card, _texCard);

            if (_showTowConfirm)
            {
                GUI.Label(new Rect(card.x, card.y + 42f, card.width, 40f), "TOW TRUCK", _titleStyle);
                DrawTelltale(new Rect(card.center.x - 42f, card.y + 102f, 84f, 84f), _icoTow, new Color(1f, 0.80f, 0.25f));
                GUI.Label(new Rect(card.x + 48f, card.y + 206f, card.width - 96f, 70f),
                    "Place the bus upright on the nearest road?", _textStyle);

                if (BoxTap("towYes", new Rect(card.x + 68f, card.y + 318f, 384f, 58f), "Confirm Tow", _texRoundedAmber))
                {
                    TriggerFeedback("towYes");
                    _showTowConfirm = false;
                    OnResetBusToRoadRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }
                if (BoxTap("towNo", new Rect(card.x + 68f, card.y + 394f, 384f, 54f), "Cancel", _texRoundedDark))
                {
                    TriggerFeedback("towNo");
                    _showTowConfirm = false;
                }
                return;
            }

            if (!_showSettings)
            {
                GUI.Label(new Rect(card.x, card.y + 18f, card.width, 42f), "PAUSED", _titleStyle);

                if (MenuIconRowTap("resume", new Rect(card.x + 56f, card.y + 72f, 408f, 54f), _icoArrowR, "Resume", _texRoundedGreen))
                {
                    TriggerFeedback("resume");
                    _stateManager.SetState(GameState.Playing);
                }

                // Moved here per spec: Tow truck (with confirmation), Sun/Moon (Time), Cloud (Sky/Weather)
                if (MenuIconRowTap("tow", new Rect(card.x + 56f, card.y + 136f, 408f, 52f), _icoTow, "Tow Truck (Nearest Road)", _texRoundedBlue))
                {
                    TriggerFeedback("tow");
                    _showTowConfirm = true;
                }

                string timeLabel = _getTimeLabel != null ? _getTimeLabel() : "DAY";
                if (MenuIconRowTap("time", new Rect(card.x + 56f, card.y + 198f, 198f, 52f), _icoSunMoon, $"Time: {timeLabel}", _texRoundedDark))
                {
                    TriggerFeedback("time");
                    OnCycleTimePresetRequested?.Invoke();
                }

                if (MenuIconRowTap("sky", new Rect(card.x + 266f, card.y + 198f, 198f, 52f), _icoCloud, "Sky / Weather", _texRoundedDark))
                {
                    TriggerFeedback("sky");
                    OnCycleWeatherRequested?.Invoke();
                }

                if (MenuIconRowTap("fuel", new Rect(card.x + 56f, card.y + 260f, 198f, 52f), _icoFuel, "Refill Diesel", _texRoundedDark))
                {
                    TriggerFeedback("fuel");
                    OnRefillFuelRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }

                if (MenuIconRowTap("settings", new Rect(card.x + 266f, card.y + 260f, 198f, 52f), _icoSettings, "Settings", _texRoundedDark))
                {
                    TriggerFeedback("settings");
                    _showSettings = true;
                }

                if (BoxTap("mapLoc", new Rect(card.x + 56f, card.y + 324f, 408f, 50f), "Change Map Location", _texRoundedAmber))
                {
                    TriggerFeedback("mapLoc");
                    _stateManager.SetState(GameState.LocationSelect);
                }

                if (MenuIconRowTap("exit", new Rect(card.x + 56f, card.y + 392f, 408f, 52f), _icoExit, "Exit Game", _texRoundedRed))
                {
                    TriggerFeedback("exit");
                    Application.Quit();
                }

                GUI.Label(new Rect(card.x, card.y + 464f, card.width, 40f),
                    "Tip: Hold Horn to choose Horn 1, 2 or 3.", _tinyTextStyle);
            }
            else
            {
                GUI.Label(new Rect(card.x, card.y + 20f, card.width, 44f), "SETTINGS", _titleStyle);
                GUI.Label(new Rect(card.x + 20f, card.y + 84f, card.width - 40f, 28f), "Steering Controls", _labelStyle);
                if (BoxTap("sWheel", new Rect(card.x + 42f, card.y + 118f, 138f, 52f), "Wheel",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("sWheel"); GameSettings.Current.steeringMode = SteeringInputMode.OnScreenWheel; GameSettings.Save(); }
                if (BoxTap("sBtn", new Rect(card.x + 191f, card.y + 118f, 138f, 52f), "Buttons",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("sBtn"); GameSettings.Current.steeringMode = SteeringInputMode.OnScreenButtons; GameSettings.Save(); }
                if (BoxTap("sTilt", new Rect(card.x + 340f, card.y + 118f, 138f, 52f), "Tilt",
                    GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("sTilt"); GameSettings.Current.steeringMode = SteeringInputMode.TiltAccelerometer; GameSettings.Save(); }

                GUI.Label(new Rect(card.x + 20f, card.y + 192f, card.width - 40f, 28f), "Graphics Quality", _labelStyle);
                if (BoxTap("qLow", new Rect(card.x + 42f, card.y + 226f, 138f, 52f), "Low (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Low ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("qLow"); OnQualityPresetChanged?.Invoke(QualityPreset.Low); GameSettings.Save(); }
                if (BoxTap("qMed", new Rect(card.x + 191f, card.y + 226f, 138f, 52f), "Med (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Medium ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("qMed"); OnQualityPresetChanged?.Invoke(QualityPreset.Medium); GameSettings.Save(); }
                if (BoxTap("qHigh", new Rect(card.x + 340f, card.y + 226f, 138f, 52f), "High (60)",
                    GameSettings.Current.qualityPreset == QualityPreset.High ? _texRoundedBlue : _texRoundedDark))
                { TriggerFeedback("qHigh"); OnQualityPresetChanged?.Invoke(QualityPreset.High); GameSettings.Save(); }

                if (BoxTap("tSide", new Rect(card.x + 70f, card.y + 308f, 380f, 52f),
                    $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}", _texRoundedBlue))
                { TriggerFeedback("tSide"); GameSettings.Current.rightHandTraffic = !GameSettings.Current.rightHandTraffic; GameSettings.Save(); }

                if (BoxTap("sBack", new Rect(card.x + 90f, card.y + 412f, 340f, 56f), "Back", _texRoundedGreen))
                { TriggerFeedback("sBack"); _showSettings = false; }
            }
        }

        private float GetPressScale(string key, bool held = false)
        {
            float pulse = _pressPulse.TryGetValue(key, out float p) ? p : 0f;
            float s = 1f - pulse * 0.11f;
            if (held) s = Mathf.Min(s, 0.92f);
            return s;
        }

        private bool IconCircleTap(string key, Rect r, Texture2D bg, Texture2D icon, Color iconTint)
        {
            float sc = GetPressScale(key);
            Matrix4x4 prevM = GUI.matrix;
            if (sc < 0.999f)
            {
                Vector3 piv = new Vector3(r.center.x, r.center.y, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(sc, sc, 1f)) * Matrix4x4.Translate(-piv);
            }

            GUI.DrawTexture(r, bg);
            float pad = r.width * 0.22f;
            Color prevC = GUI.color;
            GUI.color = iconTint;
            GUI.DrawTexture(new Rect(r.x + pad, r.y + pad, r.width - pad * 2f, r.height - pad * 2f), icon);
            GUI.color = prevC;
            GUI.matrix = prevM;

            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool IconCircleHold(string key, Rect r, Texture2D bg, Texture2D icon, Color iconTint, bool held)
        {
            float sc = GetPressScale(key, held);
            Matrix4x4 prevM = GUI.matrix;
            if (sc < 0.999f)
            {
                Vector3 piv = new Vector3(r.center.x, r.center.y, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(sc, sc, 1f)) * Matrix4x4.Translate(-piv);
            }

            GUI.DrawTexture(r, held ? _texDiscPressed : bg);
            float pad = r.width * 0.21f;
            Color prevC = GUI.color;
            GUI.color = iconTint;
            GUI.DrawTexture(new Rect(r.x + pad, r.y + pad - 3f, r.width - pad * 2f, r.height - pad * 2f), icon);
            GUI.color = prevC;
            GUI.matrix = prevM;

            return HoldInvisible(r);
        }

        private bool IconBoxHold(Rect r, Texture2D bg, Texture2D icon)
        {
            GUI.DrawTexture(r, bg);
            float pad = 24f;
            GUI.DrawTexture(new Rect(r.x + pad, r.y + pad, r.width - pad * 2f, r.height - pad * 2f), icon);
            return HoldInvisible(r);
        }

        private bool GearButtonTap(string key, Rect r, string label, bool active, Texture2D activeTex)
        {
            float sc = GetPressScale(key);
            Matrix4x4 prevM = GUI.matrix;
            if (sc < 0.999f)
            {
                Vector3 piv = new Vector3(r.center.x, r.center.y, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(sc, sc, 1f)) * Matrix4x4.Translate(-piv);
            }

            GUI.DrawTexture(r, active ? activeTex : _texRoundedDark);
            GUI.Label(r, label, _gearStyle);
            GUI.matrix = prevM;
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool MenuIconRowTap(string key, Rect r, Texture2D icon, string label, Texture2D bg)
        {
            float sc = GetPressScale(key);
            Matrix4x4 prevM = GUI.matrix;
            if (sc < 0.999f)
            {
                Vector3 piv = new Vector3(r.center.x, r.center.y, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(sc, sc, 1f)) * Matrix4x4.Translate(-piv);
            }

            GUI.DrawTexture(r, bg);
            float ic = 28f;
            GUI.DrawTexture(new Rect(r.x + 14f, r.center.y - ic * 0.5f, ic, ic), icon);
            GUI.Label(new Rect(r.x + 50f, r.y, r.width - 58f, r.height), label, _textStyle);
            GUI.matrix = prevM;
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool BoxTap(string key, Rect r, string label, Texture2D bg)
        {
            float sc = GetPressScale(key);
            Matrix4x4 prevM = GUI.matrix;
            if (sc < 0.999f)
            {
                Vector3 piv = new Vector3(r.center.x, r.center.y, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(sc, sc, 1f)) * Matrix4x4.Translate(-piv);
            }

            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, _textStyle);
            GUI.matrix = prevM;
            return GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
        }

        private bool PedalHold(Rect r, Texture2D pedalTex, bool pressed)
        {
            Matrix4x4 prevM = GUI.matrix;
            if (pressed)
            {
                Vector3 piv = new Vector3(r.center.x, r.yMax - 12f, 0f);
                GUI.matrix = prevM * Matrix4x4.Translate(piv) * Matrix4x4.Scale(new Vector3(0.95f, 0.92f, 1f)) * Matrix4x4.Translate(-piv);
            }
            GUI.DrawTexture(r, pedalTex);
            GUI.matrix = prevM;
            return HoldInvisible(r);
        }

        private bool HoldInvisible(Rect r)
        {
            bool pressed = GUI.Button(r, GUIContent.none, _invisibleBtnStyle);
            Event e = Event.current;
            if (e != null && r.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag)
                    pressed = true;
            }
            return pressed;
        }

        private void BuildTextures()
        {
            _texDiscDark = CreateGlowCircle(new Color(0.06f, 0.08f, 0.12f, 0.78f), new Color(0.84f, 0.88f, 0.96f, 0.45f), Color.clear);
            _texDiscPressed = CreateGlowCircle(new Color(0.14f, 0.18f, 0.25f, 0.88f), new Color(1f, 1f, 1f, 0.80f), Color.clear);
            _texGlowGreen = CreateGlowCircle(new Color(0.08f, 0.28f, 0.14f, 0.88f), new Color(0.32f, 1f, 0.48f, 0.95f), new Color(0.18f, 0.96f, 0.36f, 0.52f));
            _texGlowRed = CreateGlowCircle(new Color(0.34f, 0.07f, 0.07f, 0.90f), new Color(1f, 0.36f, 0.32f, 0.98f), new Color(1f, 0.18f, 0.14f, 0.58f));
            _texGlowBlue = CreateGlowCircle(new Color(0.08f, 0.22f, 0.38f, 0.90f), new Color(0.45f, 0.84f, 1f, 0.96f), new Color(0.24f, 0.68f, 1f, 0.56f));
            _texGlowAmber = CreateGlowCircle(new Color(0.34f, 0.22f, 0.04f, 0.90f), new Color(1f, 0.80f, 0.25f, 0.98f), new Color(1f, 0.64f, 0.08f, 0.58f));

            _texRoundedDark = CreateRoundedBox(96, 64, 14f, new Color(0.06f, 0.08f, 0.12f, 0.80f), new Color(0.75f, 0.80f, 0.90f, 0.36f));
            _texRoundedBlue = CreateRoundedBox(96, 64, 14f, new Color(0.14f, 0.46f, 0.84f, 0.92f), new Color(0.62f, 0.86f, 1f, 0.85f));
            _texRoundedGreen = CreateRoundedBox(96, 64, 14f, new Color(0.14f, 0.58f, 0.30f, 0.92f), new Color(0.50f, 0.96f, 0.62f, 0.85f));
            _texRoundedAmber = CreateRoundedBox(96, 64, 14f, new Color(0.84f, 0.54f, 0.08f, 0.94f), new Color(1f, 0.88f, 0.48f, 0.90f));
            _texRoundedRed = CreateRoundedBox(96, 64, 14f, new Color(0.72f, 0.14f, 0.14f, 0.92f), new Color(1f, 0.54f, 0.52f, 0.88f));

            _texCard = CreateRoundedBox(128, 128, 22f, new Color(0.07f, 0.10f, 0.15f, 0.96f), new Color(0.60f, 0.70f, 0.85f, 0.38f));
            _texOverlay = MakeSolid(new Color(0f, 0f, 0f, 0.66f));
            _texClear = MakeSolid(new Color(0f, 0f, 0f, 0f));
            _texFuelBg = MakeSolid(new Color(0.18f, 0.22f, 0.28f, 0.95f));
            _texFuelGreen = MakeSolid(new Color(0.24f, 0.86f, 0.46f, 1f));
            _texFuelAmber = MakeSolid(new Color(1f, 0.72f, 0.18f, 1f));
            _texFuelRed = MakeSolid(new Color(0.96f, 0.24f, 0.20f, 1f));

            _texWheel = CreateWheelTexture();
            _texBrakePedal = CreateBrakePedalTexture(false);
            _texBrakePedalDown = CreateBrakePedalTexture(true);
            _texGasPedal = CreateGasPedalTexture(false);
            _texGasPedalDown = CreateGasPedalTexture(true);

            // Procedural crisp 96x96 white icons
            _icoPause = CreatePauseIcon();
            _icoArrowL = CreateArrowIcon(left: true);
            _icoArrowR = CreateArrowIcon(left: false);
            _icoHazard = CreateHazardIcon();
            _icoHeadOff = CreateHeadlightIcon(0);
            _icoHeadLow = CreateHeadlightIcon(1);
            _icoHeadHigh = CreateHeadlightIcon(2);
            _icoHorn = CreateHornIcon();
            _icoTow = CreateTowIcon();
            _icoPark = CreateParkIcon();
            _icoCruise = CreateCruiseIcon();
            _icoDoor = CreateDoorIcon();
            _icoCamera = CreateCameraIcon();
            _icoSunMoon = CreateSunMoonIcon();
            _icoCloud = CreateCloudIcon();
            _icoFuel = CreateFuelIcon();
            _icoSettings = CreateSettingsIcon();
            _icoExit = CreateExitIcon();
        }

        private static AudioClip GenerateUiClickClip(float freq, float duration)
        {
            const int sr = 16000;
            int len = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float env = Mathf.Exp(-i / (len * 0.28f));
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * (i / (float)sr)) * env * 0.6f;
            }
            AudioClip clip = AudioClip.Create("HudClick", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Texture2D MakeSolid(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private static Texture2D CreateGlowCircle(Color fill, Color border, Color glow)
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            float c = s * 0.5f;
            float rCore = s * 0.37f;
            float rRing = s * 0.41f;
            float rGlow = s * 0.49f;

            for (int y = 0; y < s; y++)
            {
                float topLight = Mathf.Clamp01((y / (float)s - 0.5f) * 0.16f);
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    if (d <= rCore)
                    {
                        Color col = fill;
                        col.r = Mathf.Clamp01(col.r + topLight);
                        col.g = Mathf.Clamp01(col.g + topLight);
                        col.b = Mathf.Clamp01(col.b + topLight);
                        px[y * s + x] = col;
                    }
                    else if (d <= rRing)
                    {
                        px[y * s + x] = border;
                    }
                    else if (d <= rGlow && glow.a > 0.01f)
                    {
                        float t = 1f - (d - rRing) / (rGlow - rRing);
                        px[y * s + x] = new Color(glow.r, glow.g, glow.b, glow.a * t * t);
                    }
                    else
                    {
                        px[y * s + x] = Color.clear;
                    }
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateRoundedBox(int w, int h, float radius, Color fill, Color border)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Abs(x - (w - 1) * 0.5f) - (w * 0.5f - radius - 2f));
                    float dy = Mathf.Max(0f, Mathf.Abs(y - (h - 1) * 0.5f) - (h * 0.5f - radius - 2f));
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d <= radius - 2f) px[y * w + x] = fill;
                    else if (d <= radius) px[y * w + x] = border;
                    else px[y * w + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateBrakePedalTexture(bool pressed)
        {
            const int w = 148, h = 140;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            Color plate = pressed ? new Color(0.68f, 0.70f, 0.74f, 0.96f) : new Color(0.84f, 0.86f, 0.89f, 0.92f);
            Color slot = new Color(0.12f, 0.14f, 0.18f, 0.94f);
            Color rim = pressed ? new Color(0.95f, 0.24f, 0.20f, 0.98f) : new Color(0.32f, 0.35f, 0.40f, 0.95f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool inside = x >= 8 && x <= w - 9 && y >= 8 && y <= h - 9;
                    bool border = inside && (x < 14 || x > w - 15 || y < 14 || y > h - 15);
                    bool rib = x >= 24 && x <= w - 25 && ((y >= 26 && y <= 38) || (y >= 54 && y <= 66) || (y >= 82 && y <= 94) || (y >= 110 && y <= 120));
                    if (!inside) px[y * w + x] = Color.clear;
                    else if (border) px[y * w + x] = rim;
                    else if (rib) px[y * w + x] = slot;
                    else px[y * w + x] = plate;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateGasPedalTexture(bool pressed)
        {
            const int w = 120, h = 196;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            Color plate = pressed ? new Color(0.70f, 0.74f, 0.72f, 0.96f) : new Color(0.86f, 0.88f, 0.91f, 0.92f);
            Color slot = new Color(0.12f, 0.14f, 0.18f, 0.92f);
            Color rim = pressed ? new Color(0.22f, 0.92f, 0.46f, 0.98f) : new Color(0.32f, 0.35f, 0.40f, 0.95f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool inside = x >= 8 && x <= w - 9 && y >= 8 && y <= h - 9;
                    bool border = inside && (x < 14 || x > w - 15 || y < 14 || y > h - 15);
                    bool rib = x >= 24 && x <= w - 25 && (y % 26 >= 7 && y % 26 <= 15) && y > 22 && y < h - 22;
                    if (!inside) px[y * w + x] = Color.clear;
                    else if (border) px[y * w + x] = rim;
                    else if (rib) px[y * w + x] = slot;
                    else px[y * w + x] = plate;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateWheelTexture()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color[size * size];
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
                    bool inHub = dist <= 38f;
                    bool hubRing = dist <= 30f && dist >= 26f;
                    bool inSpoke = Mathf.Abs(dy + 4f) < 15f && dist < rInner;
                    bool inBotSpoke = Mathf.Abs(dx) < 16f && dy < 0f && dist < rInner;
                    bool rimEdge = inRim && (dist > rOuter - 6f || dist < rInner + 5f);
                    bool topMark = inRim && dy > rOuter * 0.72f && Mathf.Abs(dx) < 11f;
                    bool silverAccent = (inSpoke && Mathf.Abs(dy + 4f) < 5f && Mathf.Abs(dx) > 42f && dist < rInner - 8f);

                    if (topMark) px[y * size + x] = new Color(0.96f, 0.76f, 0.14f, 1f);
                    else if (hubRing || silverAccent) px[y * size + x] = new Color(0.72f, 0.76f, 0.82f, 0.96f);
                    else if (rimEdge) px[y * size + x] = new Color(0.28f, 0.31f, 0.36f, 0.96f);
                    else if (inRim || inHub || inSpoke || inBotSpoke) px[y * size + x] = new Color(0.09f, 0.11f, 0.15f, 0.96f);
                    else px[y * size + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        // -------- Crisp 96x96 White Dashboard Icons --------
        private static Texture2D NewIcon(out Color[] px, out int s)
        {
            s = 96;
            px = new Color[s * s];
            return new Texture2D(s, s, TextureFormat.RGBA32, false);
        }

        private static Texture2D FinishIcon(Texture2D t, Color[] px)
        {
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        private static void PaintRect(Color[] px, int s, float x0, float y0, float x1, float y1)
        {
            for (int y = Mathf.Max(0, (int)y0); y <= Mathf.Min(s - 1, (int)y1); y++)
                for (int x = Mathf.Max(0, (int)x0); x <= Mathf.Min(s - 1, (int)x1); x++)
                    px[y * s + x] = Color.white;
        }

        private static void PaintCircle(Color[] px, int s, float cx, float cy, float rOuter, float rInner = 0f)
        {
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d <= rOuter && d >= rInner) px[y * s + x] = Color.white;
                }
        }

        private static void PaintLine(Color[] px, int s, Vector2 a, Vector2 b, float thick)
        {
            Vector2 ab = b - a;
            float lenSq = Mathf.Max(0.001f, ab.sqrMagnitude);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
                    if ((p - (a + ab * t)).magnitude <= thick) px[y * s + x] = Color.white;
                }
        }

        private static Texture2D CreatePauseIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 24, 18, 40, 78);
            PaintRect(px, s, 56, 18, 72, 78);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateArrowIcon(bool left)
        {
            var t = NewIcon(out var px, out int s);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float nx = left ? x : (s - 1 - x);
                    float dy = Mathf.Abs(y - 48f);
                    bool head = nx >= 12 && nx <= 50 && dy <= (nx - 12f) * 0.92f;
                    bool stem = nx >= 46 && nx <= 84 && dy <= 13f;
                    if (head || stem) px[y * s + x] = Color.white;
                }
            }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateHazardIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintLine(px, s, new Vector2(48, 82), new Vector2(12, 16), 5f);
            PaintLine(px, s, new Vector2(48, 82), new Vector2(84, 16), 5f);
            PaintLine(px, s, new Vector2(12, 16), new Vector2(84, 16), 5f);
            PaintLine(px, s, new Vector2(48, 62), new Vector2(28, 26), 3.2f);
            PaintLine(px, s, new Vector2(48, 62), new Vector2(68, 26), 3.2f);
            PaintLine(px, s, new Vector2(28, 26), new Vector2(68, 26), 3.2f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateHeadlightIcon(int mode)
        {
            var t = NewIcon(out var px, out int s);
            // D-shaped lamp housing on right
            for (int y = 24; y <= 72; y++)
            {
                for (int x = 44; x <= 82; x++)
                {
                    float d = Mathf.Sqrt((x - 48f) * (x - 48f) + (y - 48f) * (y - 48f));
                    if ((x >= 44 && x <= 50) || (x >= 48 && d <= 26f && d >= 20f))
                        px[y * s + x] = Color.white;
                }
            }
            if (mode == 1) // Low beam (angled down rays)
            {
                for (int i = 0; i < 4; i++)
                {
                    float y = 28 + i * 13;
                    PaintLine(px, s, new Vector2(12, y - 8), new Vector2(36, y), 3f);
                }
            }
            else if (mode == 2) // High beam (straight rays)
            {
                for (int i = 0; i < 4; i++)
                {
                    float y = 28 + i * 13;
                    PaintLine(px, s, new Vector2(10, y), new Vector2(36, y), 3.2f);
                }
            }
            else // Off (tiny slash indicator)
            {
                PaintLine(px, s, new Vector2(16, 22), new Vector2(34, 42), 3f);
                PaintLine(px, s, new Vector2(16, 42), new Vector2(34, 22), 3f);
            }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateHornIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 16, 44, 34, 58);
            PaintLine(px, s, new Vector2(32, 51), new Vector2(72, 74), 5f);
            PaintLine(px, s, new Vector2(32, 51), new Vector2(72, 28), 5f);
            PaintLine(px, s, new Vector2(72, 28), new Vector2(72, 74), 5f);
            PaintCircle(px, s, 72, 51, 16f, 12f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateTowIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 12, 34, 62, 46);
            PaintRect(px, s, 56, 34, 82, 60);
            PaintLine(px, s, new Vector2(18, 46), new Vector2(48, 72), 4.5f);
            PaintLine(px, s, new Vector2(48, 72), new Vector2(48, 56), 3.2f);
            PaintCircle(px, s, 26, 26, 10f, 3f);
            PaintCircle(px, s, 70, 26, 10f, 3f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateParkIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintCircle(px, s, 48, 48, 32f, 25f);
            PaintRect(px, s, 36, 28, 43, 68);
            PaintRect(px, s, 42, 58, 56, 68);
            PaintRect(px, s, 42, 44, 56, 52);
            PaintCircle(px, s, 54, 56, 12f, 5f);
            // Outer curved brake shoe arcs
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = x - 48f;
                    float dy = y - 48f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d >= 39f && d <= 45f && Mathf.Abs(dx) > 26f && Mathf.Abs(dy) < 28f)
                        px[y * s + x] = Color.white;
                }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateCruiseIcon()
        {
            var t = NewIcon(out var px, out int s);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - 48f) * (x - 48f) + (y - 42f) * (y - 42f));
                    if (d <= 36f && d >= 29f && y >= 28) px[y * s + x] = Color.white;
                }
            PaintLine(px, s, new Vector2(48, 42), new Vector2(68, 66), 4.5f);
            PaintCircle(px, s, 48, 42, 7f, 0f);
            PaintLine(px, s, new Vector2(22, 68), new Vector2(36, 78), 3.2f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateDoorIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 18, 16, 44, 80);
            PaintRect(px, s, 52, 16, 78, 80);
            // Clear windows inside door leaves
            for (int y = 46; y <= 70; y++)
            {
                for (int x = 24; x <= 38; x++) px[y * s + x] = Color.clear;
                for (int x = 58; x <= 72; x++) px[y * s + x] = Color.clear;
            }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateCameraIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 14, 24, 82, 66);
            PaintRect(px, s, 32, 64, 62, 76);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - 48f) * (x - 48f) + (y - 45f) * (y - 45f));
                    if (d <= 16f && d >= 10f) px[y * s + x] = Color.clear;
                }
            PaintCircle(px, s, 48, 45, 9f, 0f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateSunMoonIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintCircle(px, s, 48, 48, 18f, 0f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                PaintLine(px, s, new Vector2(48, 48) + dir * 24f, new Vector2(48, 48) + dir * 36f, 3.2f);
            }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateCloudIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintCircle(px, s, 32, 42, 16f, 0f);
            PaintCircle(px, s, 50, 52, 20f, 0f);
            PaintCircle(px, s, 66, 40, 14f, 0f);
            PaintRect(px, s, 30, 26, 68, 42);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateFuelIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 22, 16, 60, 76);
            for (int y = 50; y <= 68; y++)
                for (int x = 30; x <= 52; x++)
                    px[y * s + x] = Color.clear;
            PaintLine(px, s, new Vector2(60, 62), new Vector2(74, 52), 4f);
            PaintLine(px, s, new Vector2(74, 52), new Vector2(74, 24), 4f);
            PaintLine(px, s, new Vector2(74, 24), new Vector2(60, 24), 4f);
            return FinishIcon(t, px);
        }

        private static Texture2D CreateSettingsIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintCircle(px, s, 48, 48, 28f, 12f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                PaintLine(px, s, new Vector2(48, 48) + dir * 24f, new Vector2(48, 48) + dir * 38f, 6f);
            }
            return FinishIcon(t, px);
        }

        private static Texture2D CreateExitIcon()
        {
            var t = NewIcon(out var px, out int s);
            PaintRect(px, s, 18, 16, 56, 24);
            PaintRect(px, s, 18, 72, 56, 80);
            PaintRect(px, s, 18, 16, 26, 80);
            PaintLine(px, s, new Vector2(36, 48), new Vector2(78, 48), 5f);
            PaintLine(px, s, new Vector2(62, 64), new Vector2(78, 48), 5f);
            PaintLine(px, s, new Vector2(62, 32), new Vector2(78, 48), 5f);
            return FinishIcon(t, px);
        }
    }
}
