using System;
using BusGame.Core;
using BusGame.Map;
using BusGame.Vehicle;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Rock-solid multi-touch driving controls & Pause/Settings menu rendered natively via OnGUI
    /// using raw Input.touches (bypasses EventSystem/GraphicRaycaster completely so every button,
    /// steering wheel, gas/brake pedal, gear, camera, weather, and pause button works on 100% of Android devices).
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
        private float _guiSteerDir;
        private bool _guiGasHeld;
        private bool _guiBrakeHeld;
        private bool _guiHornHeld;
        private const float MaxSteerWheelDeg = 140f;

        private bool _isLoadingWorld;
        private string _mapStatusText = "";

        // Virtual 1280x720 coordinate rects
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
        private GUIStyle _btnStyle;
        private GUIStyle _bigBtnStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _titleStyle;
        private bool _stylesReady;

        // Control rectangles in virtual 1280x720 space (top-left origin)
        private readonly Rect _rectWheel = new Rect(30f, 480f, 200f, 200f);
        private readonly Rect _rectSteerL = new Rect(30f, 560f, 105f, 105f);
        private readonly Rect _rectSteerR = new Rect(150f, 560f, 105f, 105f);

        private readonly Rect _rectGas = new Rect(1135f, 495f, 115f, 185f);
        private readonly Rect _rectBrake = new Rect(1005f, 525f, 115f, 155f);
        private readonly Rect _rectHorn = new Rect(1135f, 425f, 115f, 54f);
        private readonly Rect _rectGear = new Rect(885f, 525f, 104f, 68f);
        private readonly Rect _rectPark = new Rect(885f, 610f, 104f, 68f);

        private readonly Rect _rectPause = new Rect(1196f, 18f, 66f, 48f);
        private readonly Rect _rectCam = new Rect(1112f, 18f, 76f, 48f);
        private readonly Rect _rectSky = new Rect(1028f, 18f, 76f, 48f);
        private readonly Rect _rectIndL = new Rect(956f, 76f, 68f, 44f);
        private readonly Rect _rectIndR = new Rect(1032f, 76f, 68f, 44f);
        private readonly Rect _rectLit = new Rect(1108f, 76f, 70f, 44f);
        private readonly Rect _rectDoor = new Rect(1186f, 76f, 76f, 44f);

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

            _texDark = MakeSolid(new Color(0.11f, 0.14f, 0.20f, 0.88f));
            _texGreen = MakeSolid(new Color(0.14f, 0.62f, 0.34f, 0.90f));
            _texRed = MakeSolid(new Color(0.76f, 0.20f, 0.18f, 0.90f));
            _texBlue = MakeSolid(new Color(0.20f, 0.44f, 0.74f, 0.90f));
            _texAmber = MakeSolid(new Color(0.86f, 0.60f, 0.12f, 0.90f));
            _texActive = MakeSolid(new Color(0.24f, 0.68f, 0.92f, 0.95f));
            _texCard = MakeSolid(new Color(0.08f, 0.11f, 0.16f, 0.94f));
            _texWheel = CreateWheelTexture();
        }

        public void SetWorldLoading(bool loading, string statusMessage = "")
        {
            _isLoadingWorld = loading;
            _mapStatusText = statusMessage;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _btnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _btnStyle.normal.textColor = Color.white;
            _btnStyle.active.textColor = Color.yellow;
            _btnStyle.hover.textColor = Color.white;

            _bigBtnStyle = new GUIStyle(_btnStyle) { fontSize = 19 };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _labelStyle.normal.textColor = Color.white;

            _titleStyle = new GUIStyle(_labelStyle) { fontSize = 26 };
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
                _input.SetUiThrottle(0f);
                _input.SetUiBrake(0f);
                _input.SetUiHorn(false);
                _input.SetUiSteering(0f);
                _steerFingerId = -1;
                return;
            }

            // Real multi-touch polling for simultaneous Gas/Brake + Steering + Horn
            float throttle = 0f;
            float brake = 0f;
            bool horn = false;
            float buttonSteer = 0f;
            bool steerFingerStillHeld = false;

            bool useWheel = GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel;
            bool useButtons = GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons;

            int count = Input.touchCount;
            if (count > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    Touch t = Input.GetTouch(i);
                    Vector2 p = ScreenToVirtualGui(t.position);

                    bool held = t.phase != TouchPhase.Ended && t.phase != TouchPhase.Canceled;
                    if (held)
                    {
                        if (_rectGas.Contains(p)) throttle = 1f;
                        if (_rectBrake.Contains(p)) brake = 1f;
                        if (_rectHorn.Contains(p)) horn = true;

                        if (useButtons)
                        {
                            if (_rectSteerL.Contains(p)) buttonSteer = -1f;
                            if (_rectSteerR.Contains(p)) buttonSteer = 1f;
                        }
                        else if (useWheel)
                        {
                            if (t.phase == TouchPhase.Began && _rectWheel.Contains(p) && _steerFingerId == -1)
                            {
                                _steerFingerId = t.fingerId;
                            }
                            if (t.fingerId == _steerFingerId)
                            {
                                steerFingerStillHeld = true;
                                UpdateWheelAngle(p);
                            }
                        }
                    }

                    // Tap actions are handled reliably via GUI.Button in OnGUI() (no double-firing here)
                }
            }
            else
            {
                // Desktop mouse fallback for Editor testing
                Vector2 mp = ScreenToVirtualGui(Input.mousePosition);
                if (Input.GetMouseButton(0))
                {
                    if (_rectGas.Contains(mp)) throttle = 1f;
                    if (_rectBrake.Contains(mp)) brake = 1f;
                    if (_rectHorn.Contains(mp)) horn = true;

                    if (useButtons)
                    {
                        if (_rectSteerL.Contains(mp)) buttonSteer = -1f;
                        if (_rectSteerR.Contains(mp)) buttonSteer = 1f;
                    }
                    else if (useWheel && _rectWheel.Contains(mp))
                    {
                        steerFingerStillHeld = true;
                        UpdateWheelAngle(mp);
                    }
                }
                // Tap actions handled via GUI.Button in OnGUI()
            }

            if (!steerFingerStillHeld)
            {
                _steerFingerId = -1;
                _steerAngleDeg = Mathf.MoveTowards(_steerAngleDeg, 0f, Time.unscaledDeltaTime * 340f);
            }

            _input.SetUiThrottle(Mathf.Max(throttle, _guiGasHeld ? 1f : 0f));
            _input.SetUiBrake(Mathf.Max(brake, _guiBrakeHeld ? 1f : 0f));
            _input.SetUiHorn(horn || _guiHornHeld);

            if (useWheel)
            {
                if (Mathf.Abs(_guiSteerDir) > 0.01f && !steerFingerStillHeld)
                {
                    _steerAngleDeg = Mathf.MoveTowards(_steerAngleDeg, _guiSteerDir * MaxSteerWheelDeg, Time.unscaledDeltaTime * 360f);
                }
                _input.SetUiSteering(_steerAngleDeg / MaxSteerWheelDeg);
            }
            else if (useButtons)
            {
                float finalSteer = Mathf.Abs(buttonSteer) > 0.01f ? buttonSteer : _guiSteerDir;
                _input.SetUiSteering(finalSteer);
            }

            // Reset per-frame GUI hold flags (re-asserted during OnGUI events while finger is pressed)
            if (Event.current == null || Event.current.type == EventType.Repaint)
            {
                _guiGasHeld = false;
                _guiBrakeHeld = false;
                _guiHornHeld = false;
                _guiSteerDir = 0f;
            }
        }

        private void UpdateWheelAngle(Vector2 virtualPt)
        {
            Vector2 center = _rectWheel.center;
            Vector2 delta = virtualPt - center;
            if (delta.sqrMagnitude < 16f) return;
            float angle = Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg;
            _steerAngleDeg = Mathf.Clamp(angle, -MaxSteerWheelDeg, MaxSteerWheelDeg);
        }

        private void HandleTapActions(Vector2 p)
        {
            if (_rectPause.Contains(p)) { _showSettings = false; _stateManager.TogglePause(); }
            else if (_rectCam.Contains(p)) { _camera?.CycleCameraMode(); }
            else if (_rectSky.Contains(p)) { OnCycleWeatherRequested?.Invoke(); }
            else if (_rectGear.Contains(p)) { _input?.TriggerGearCycle(); }
            else if (_rectPark.Contains(p)) { _input?.ToggleHandbrake(); }
            else if (_rectIndL.Contains(p)) { _input?.TriggerLeftIndicator(); }
            else if (_rectIndR.Contains(p)) { _input?.TriggerRightIndicator(); }
            else if (_rectLit.Contains(p)) { _input?.TriggerHeadlights(); }
            else if (_rectDoor.Contains(p)) { _input?.TriggerDoors(); }
        }

        private void OnGUI()
        {
            if (_stateManager == null) return;
            if (_stateManager.CurrentState != GameState.Playing && _stateManager.CurrentState != GameState.Paused)
                return;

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
                GUI.DrawTexture(new Rect(18f, 224f, 174f, 28f), _texDark);
                GUI.Label(new Rect(18f, 224f, 174f, 28f), _mapStatusText, _labelStyle);
            }

            if (_isLoadingWorld)
            {
                GUI.DrawTexture(new Rect(440f, 300f, 400f, 90f), _texCard);
                GUI.Label(new Rect(440f, 315f, 400f, 60f), "Loading roads & buildings...\nPlease wait a moment.", _labelStyle);
            }

            // Top-right utility buttons (GUI.Button guarantees clicks work via Event.current on every Android device)
            string camLabel = _camera == null ? "CAM" :
                (_camera.CurrentMode == BusCameraMode.ChaseView ? "CHASE" :
                (_camera.CurrentMode == BusCameraMode.CabinView ? "CABIN" : "FREE"));

            if (DrawClickBtn(_rectSky, "SKY", _texDark)) OnCycleWeatherRequested?.Invoke();
            if (DrawClickBtn(_rectCam, camLabel, _texDark)) _camera?.CycleCameraMode();
            if (DrawClickBtn(_rectPause, "||", _texDark)) { _showSettings = false; _stateManager.TogglePause(); }

            bool leftOn = _lights != null && (_lights.Indicators == IndicatorState.Left || _lights.Indicators == IndicatorState.Hazard);
            bool rightOn = _lights != null && (_lights.Indicators == IndicatorState.Right || _lights.Indicators == IndicatorState.Hazard);
            bool litOn = _lights != null && _lights.HeadlightsOn;
            bool doorOn = _lights != null && _lights.DoorsOpen;

            if (DrawClickBtn(_rectIndL, "<|", leftOn ? _texAmber : _texDark)) _input?.TriggerLeftIndicator();
            if (DrawClickBtn(_rectIndR, "|>", rightOn ? _texAmber : _texDark)) _input?.TriggerRightIndicator();
            if (DrawClickBtn(_rectLit, "LIT", litOn ? _texActive : _texDark)) _input?.TriggerHeadlights();
            if (DrawClickBtn(_rectDoor, "DOOR", doorOn ? _texActive : _texDark)) _input?.TriggerDoors();

            // Right side driving pedals & switches (RepeatButton for continuous hold + Event.current pointer tracking)
            if (DrawHoldBtn(_rectGas, "GAS", _texGreen, big: true)) _guiGasHeld = true;
            if (DrawHoldBtn(_rectBrake, "BRAKE", _texRed, big: true)) _guiBrakeHeld = true;
            if (DrawHoldBtn(_rectHorn, "HORN", _texAmber, big: false)) _guiHornHeld = true;
            if (DrawClickBtn(_rectGear, _bus != null ? $"GEAR\n{_bus.GearDisplayString}" : "GEAR", _texBlue)) _input?.TriggerGearCycle();
            if (DrawClickBtn(_rectPark, _bus != null && _bus.IsHandbrakeOn ? "PARK\nON" : "PARK\nOFF",
                _bus != null && _bus.IsHandbrakeOn ? _texRed : _texDark)) _input?.ToggleHandbrake();

            // Left side steering
            if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel)
            {
                // Left/Right invisible repeat zones across steering wheel for guaranteed Event.current steering
                Rect leftHalf = new Rect(_rectWheel.x, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);
                Rect rightHalf = new Rect(_rectWheel.x + _rectWheel.width * 0.5f, _rectWheel.y, _rectWheel.width * 0.5f, _rectWheel.height);
                if (CheckPointerInRect(leftHalf)) _guiSteerDir = -1f;
                else if (CheckPointerInRect(rightHalf)) _guiSteerDir = 1f;

                Matrix4x4 prevM = GUI.matrix;
                GUIUtility.RotateAroundPivot(_steerAngleDeg, _rectWheel.center);
                GUI.DrawTexture(_rectWheel, _texWheel);
                GUI.matrix = prevM;
            }
            else if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons)
            {
                if (DrawHoldBtn(_rectSteerL, "<<", _texDark, big: true)) _guiSteerDir = -1f;
                if (DrawHoldBtn(_rectSteerR, ">>", _texDark, big: true)) _guiSteerDir = 1f;
            }
        }

        private void DrawPauseOrSettingsMenu()
        {
            GUI.DrawTexture(new Rect(0f, 0f, RefW, RefH), MakeOverlayBg());
            Rect card = new Rect(400f, 110f, 480f, 500f);
            GUI.DrawTexture(card, _texCard);

            if (!_showSettings)
            {
                GUI.Label(new Rect(card.x, card.y + 22f, card.width, 46f), "PAUSED", _titleStyle);

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 92f, 340f, 56f), "Resume Drive", _texGreen))
                    _stateManager.SetState(GameState.Playing);

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 162f, 340f, 52f), "Reset Bus to Nearest Road", _texBlue))
                {
                    OnResetBusToRoadRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 228f, 340f, 52f), "Refill Diesel Tank", _texBlue))
                {
                    OnRefillFuelRequested?.Invoke();
                    _stateManager.SetState(GameState.Playing);
                }

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 294f, 340f, 52f), "Settings (Controls / Quality)", _texDark))
                    _showSettings = true;

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 360f, 340f, 52f), "Change Map Location", _texAmber))
                    _stateManager.SetState(GameState.LocationSelect);
            }
            else
            {
                GUI.Label(new Rect(card.x, card.y + 22f, card.width, 46f), "SETTINGS", _titleStyle);

                GUI.Label(new Rect(card.x + 20f, card.y + 88f, card.width - 40f, 28f), "Steering Controls", _labelStyle);
                if (DrawClickBtn(new Rect(card.x + 36f, card.y + 122f, 128f, 48f), "Wheel",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenWheel; GameSettings.Save(); }
                if (DrawClickBtn(new Rect(card.x + 176f, card.y + 122f, 128f, 48f), "Buttons",
                    GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenButtons; GameSettings.Save(); }
                if (DrawClickBtn(new Rect(card.x + 316f, card.y + 122f, 128f, 48f), "Tilt",
                    GameSettings.Current.steeringMode == SteeringInputMode.TiltAccelerometer ? _texActive : _texDark))
                { GameSettings.Current.steeringMode = SteeringInputMode.TiltAccelerometer; GameSettings.Save(); }

                GUI.Label(new Rect(card.x + 20f, card.y + 190f, card.width - 40f, 28f), "Graphics Quality", _labelStyle);
                if (DrawClickBtn(new Rect(card.x + 36f, card.y + 224f, 128f, 48f), "Low (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Low ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Low); GameSettings.Save(); }
                if (DrawClickBtn(new Rect(card.x + 176f, card.y + 224f, 128f, 48f), "Med (30)",
                    GameSettings.Current.qualityPreset == QualityPreset.Medium ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.Medium); GameSettings.Save(); }
                if (DrawClickBtn(new Rect(card.x + 316f, card.y + 224f, 128f, 48f), "High (60)",
                    GameSettings.Current.qualityPreset == QualityPreset.High ? _texActive : _texDark))
                { OnQualityPresetChanged?.Invoke(QualityPreset.High); GameSettings.Save(); }

                if (DrawClickBtn(new Rect(card.x + 70f, card.y + 300f, 340f, 50f),
                    $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}", _texBlue))
                {
                    GameSettings.Current.rightHandTraffic = !GameSettings.Current.rightHandTraffic;
                    GameSettings.Save();
                }

                if (DrawClickBtn(new Rect(card.x + 90f, card.y + 390f, 300f, 54f), "Back", _texGreen))
                    _showSettings = false;
            }
        }

        private bool DrawHoldBtn(Rect r, string label, Texture2D bg, bool big)
        {
            var s = new GUIStyle(big ? _bigBtnStyle : _btnStyle);
            s.normal.background = bg;
            s.hover.background = bg;
            s.active.background = bg;
            bool repeated = GUI.RepeatButton(r, label, s);
            return repeated || CheckPointerInRect(r);
        }

        private bool CheckPointerInRect(Rect r)
        {
            Event e = Event.current;
            if (e != null && (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || (Input.GetMouseButton(0) && e.type == EventType.Repaint)))
            {
                if (r.Contains(e.mousePosition)) return true;
            }
            return false;
        }

        private void DrawStyledBox(Rect r, string label, Texture2D bg, bool big = false)
        {
            GUI.DrawTexture(r, bg);
            GUI.Label(r, label, big ? _bigBtnStyle : _btnStyle);
        }

        private bool DrawClickBtn(Rect r, string label, Texture2D bg)
        {
            var s = new GUIStyle(_btnStyle);
            s.normal.background = bg;
            s.hover.background = bg;
            s.active.background = bg;
            return GUI.Button(r, label, s);
        }

        private Texture2D _overlayTex;
        private Texture2D MakeOverlayBg()
        {
            if (_overlayTex == null) _overlayTex = MakeSolid(new Color(0f, 0f, 0f, 0.65f));
            return _overlayTex;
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
                    else if (inRim || inHub || inSpoke || inBotSpoke) px[y * size + x] = new Color(0.16f, 0.19f, 0.24f, 0.92f);
                    else px[y * size + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
