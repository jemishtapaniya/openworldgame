using System;
using System.Globalization;
using BusGame.Auth;
using BusGame.Core;
using BusGame.Map;
using BusGame.Utils;
using BusGame.Vehicle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BusGame.UI
{
    /// <summary>
    /// Builds and wires the complete responsive Android UI hierarchy:
    /// Login (Email OTP), Location Picker (GPS / Presets / Custom Lat-Lon),
    /// Minimal Driving HUD (Speedometer, OSM Minimap, Gear, Fuel, Indicators, Touch Controls),
    /// Settings Menu (Graphics, Controls, Sound), and Pause Menu.
    /// </summary>
    public class RuntimeUiBuilder : MonoBehaviour
    {
        private Font _font;
        private Canvas _canvas;

        private GameObject _loginPanel;
        private GameObject _locationPanel;
        private GameObject _hudPanel;
        private GameObject _settingsPanel;
        private GameObject _pausePanel;

        private InputField _emailInput;
        private InputField _otpInput;
        private Text _authStatusText;
        private GameObject _otpGroup;

        private InputField _latInput;
        private InputField _lonInput;
        private Text _locationStatusText;
        private Button _resumeLastPosBtn;

        private HUDController _hudController;
        private MinimapRenderer _minimap;

        public Action<double, double> OnStartDriveRequested;
        public Action OnResumeLastPositionRequested;
        public Action OnResetBusToRoadRequested;
        public Action OnRefillFuelRequested;
        public Action OnSignOutRequested;
        public Action<QualityPreset> OnQualityPresetChanged;
        public Action OnCycleWeatherRequested;

        public void BuildAll(
            GameStateManager stateManager,
            BusController bus,
            BusInputProvider input,
            BusLightsAndDoors lights,
            MapChunkManager map,
            WorldOriginShifter shifter)
        {
            _font = GetDefaultFont();
            EnsureEventSystem();

            GameObject canvasGo = new GameObject("GameUICanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            GraphicRaycaster raycaster = canvasGo.AddComponent<GraphicRaycaster>();
            raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
            raycaster.ignoreReversedGraphics = true;

            BuildHudPanel(bus, input, lights, map, shifter, stateManager);
            BuildLoginPanel(stateManager);
            BuildLocationPanel();
            BuildSettingsPanel();
            BuildPausePanel(stateManager);

            stateManager.OnStateChanged += (_, next) => RefreshPanelVisibility(next);
            RefreshPanelVisibility(stateManager.CurrentState);
        }

        public void SetResumeLastPositionAvailable(bool available)
        {
            if (_resumeLastPosBtn != null) _resumeLastPosBtn.gameObject.SetActive(available);
        }

        public void RefreshPanelVisibility(GameState state)
        {
            if (_loginPanel != null) _loginPanel.SetActive(state == GameState.Login);
            // LocationSelect, Driving Controls, and Pause/Settings are rendered via Native IMGUI for guaranteed Android multi-touch
            if (_locationPanel != null) _locationPanel.SetActive(false);
            if (_hudPanel != null) _hudPanel.SetActive(state == GameState.Playing);
            if (_pausePanel != null) _pausePanel.SetActive(false);
            if (_settingsPanel != null) _settingsPanel.SetActive(false);
        }

        private void BuildLoginPanel(GameStateManager stateManager)
        {
            _loginPanel = CreateOverlayPanel(_canvas.transform, "LoginPanel", new Color(0.06f, 0.08f, 0.12f, 0.94f));
            RectTransform card = CreateCard(_loginPanel.transform, 480f, 380f);

            CreateLabel(card, "CITY BUS OPEN WORLD", 26, TextAnchor.MiddleCenter, new Vector2(0, 145), new Vector2(440, 42), FontStyle.Bold);
            CreateLabel(card, "Passwordless Email Sign-In", 15, TextAnchor.MiddleCenter, new Vector2(0, 112), new Vector2(440, 26), color: new Color(0.72f, 0.78f, 0.88f));

            _emailInput = CreateInputField(card, "Enter email address...", new Vector2(0, 52), new Vector2(380, 48),
                InputField.ContentType.EmailAddress, TouchScreenKeyboardType.EmailAddress);
            Button sendBtn = CreateButton(card, "Send Verification Code", new Vector2(0, -2), new Vector2(380, 42), new Color(0.16f, 0.48f, 0.82f));

            _otpGroup = new GameObject("OtpGroup");
            _otpGroup.transform.SetParent(card, false);
            RectTransform otpRect = _otpGroup.AddComponent<RectTransform>();
            otpRect.sizeDelta = new Vector2(400, 120);
            otpRect.anchoredPosition = new Vector2(0, -82);

            _otpInput = CreateInputField(otpRect, "6-digit OTP code", new Vector2(-75, 16), new Vector2(220, 42),
                InputField.ContentType.IntegerNumber, TouchScreenKeyboardType.NumberPad);
            Button verifyBtn = CreateButton(otpRect, "Verify & Enter", new Vector2(115, 16), new Vector2(140, 42), new Color(0.18f, 0.65f, 0.36f));
            _otpGroup.SetActive(false);

            _authStatusText = CreateLabel(card, "", 14, TextAnchor.MiddleCenter, new Vector2(0, -148), new Vector2(440, 42), color: new Color(0.98f, 0.85f, 0.4f));

            sendBtn.onClick.AddListener(async () =>
            {
                if (!ServiceLocator.TryGet<IAuthService>(out var auth)) return;
                sendBtn.interactable = false;
                _authStatusText.text = "Sending verification code...";
                AuthResult res = await auth.SendOtpAsync(_emailInput.text);
                sendBtn.interactable = true;

                if (res.Success)
                {
                    _otpGroup.SetActive(true);
                    _authStatusText.text = string.IsNullOrEmpty(res.DebugOtpCode)
                        ? res.Message
                        : $"{res.Message}\n[Mock OTP: {res.DebugOtpCode}]";
                }
                else
                {
                    _authStatusText.text = res.Message;
                }
            });

            verifyBtn.onClick.AddListener(async () =>
            {
                if (!ServiceLocator.TryGet<IAuthService>(out var auth)) return;
                verifyBtn.interactable = false;
                AuthResult res = await auth.VerifyOtpAsync(_emailInput.text, _otpInput.text);
                verifyBtn.interactable = true;

                if (res.Success)
                {
                    _authStatusText.text = "Verified!";
                    stateManager.SetState(GameState.LocationSelect);
                }
                else
                {
                    _authStatusText.text = res.Message;
                }
            });
        }

        private void BuildLocationPanel()
        {
            _locationPanel = CreateOverlayPanel(_canvas.transform, "LocationPanel", new Color(0.06f, 0.08f, 0.12f, 0.94f));
            RectTransform card = CreateCard(_locationPanel.transform, 640f, 440f);

            CreateLabel(card, "SELECT STARTING WORLD LOCATION", 22, TextAnchor.MiddleCenter, new Vector2(0, 180), new Vector2(580, 36), FontStyle.Bold);

            Button gpsBtn = CreateButton(card, "Use Device GPS Location", new Vector2(-145, 125), new Vector2(270, 42), new Color(0.18f, 0.60f, 0.42f));
            _resumeLastPosBtn = CreateButton(card, "Resume Last Saved Position", new Vector2(145, 125), new Vector2(270, 42), new Color(0.24f, 0.48f, 0.78f));
            _resumeLastPosBtn.gameObject.SetActive(false);

            // City Presets
            var presets = LocationProvider.GetPresetCities();
            for (int i = 0; i < presets.Length; i++)
            {
                var p = presets[i];
                int col = i % 3;
                int row = i / 3;
                Vector2 pos = new Vector2(-190f + col * 190f, 60f - row * 50f);
                Button presetBtn = CreateButton(card, p.label, pos, new Vector2(180f, 40f), new Color(0.20f, 0.24f, 0.32f));
                presetBtn.onClick.AddListener(() =>
                {
                    _latInput.text = p.lat.ToString("F4", CultureInfo.InvariantCulture);
                    _lonInput.text = p.lon.ToString("F4", CultureInfo.InvariantCulture);
                });
            }

            CreateLabel(card, "Latitude:", 14, TextAnchor.MiddleRight, new Vector2(-210, -52), new Vector2(90, 34));
            _latInput = CreateInputField(card, "28.6139", new Vector2(-80, -52), new Vector2(150, 38),
                InputField.ContentType.DecimalNumber, TouchScreenKeyboardType.NumbersAndPunctuation);
            _latInput.text = GameSettings.Current.defaultLat.ToString("F4", CultureInfo.InvariantCulture);

            CreateLabel(card, "Longitude:", 14, TextAnchor.MiddleRight, new Vector2(55, -52), new Vector2(95, 34));
            _lonInput = CreateInputField(card, "77.2090", new Vector2(190, -52), new Vector2(150, 38),
                InputField.ContentType.DecimalNumber, TouchScreenKeyboardType.NumbersAndPunctuation);
            _lonInput.text = GameSettings.Current.defaultLon.ToString("F4", CultureInfo.InvariantCulture);

            Button driveBtn = CreateButton(card, "START FREE ROAM", new Vector2(0, -120), new Vector2(320, 48), new Color(0.88f, 0.52f, 0.10f));
            _locationStatusText = CreateLabel(card, "Map data streams live from OpenStreetMap & caches locally.", 13, TextAnchor.MiddleCenter, new Vector2(0, -176), new Vector2(580, 32), color: new Color(0.76f, 0.82f, 0.90f));

            gpsBtn.onClick.AddListener(async () =>
            {
                gpsBtn.interactable = false;
                _locationStatusText.text = "Acquiring GPS fix...";
                var lp = new LocationProvider();
                var res = await lp.GetAccurateDeviceGpsAsync(22f, msg => _locationStatusText.text = msg);
                gpsBtn.interactable = true;

                if (res.Success)
                {
                    _latInput.text = res.Latitude.ToString("F6", CultureInfo.InvariantCulture);
                    _lonInput.text = res.Longitude.ToString("F6", CultureInfo.InvariantCulture);
                    _locationStatusText.text = $"Device GPS acquired (±{Mathf.RoundToInt(res.AccuracyMeters)} m)!";
                }
                else
                {
                    _locationStatusText.text = res.ErrorMessage;
                }
            });

            _resumeLastPosBtn.onClick.AddListener(() => OnResumeLastPositionRequested?.Invoke());

            driveBtn.onClick.AddListener(() =>
            {
                if (double.TryParse(_latInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                    double.TryParse(_lonInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                {
                    lat = Mathf.Clamp((float)lat, -85f, 85f);
                    lon = Mathf.Clamp((float)lon, -180f, 180f);
                    OnStartDriveRequested?.Invoke(lat, lon);
                }
                else
                {
                    _locationStatusText.text = "Please enter valid numeric Latitude and Longitude.";
                }
            });
        }

        private void BuildHudPanel(
            BusController bus, BusInputProvider input, BusLightsAndDoors lights,
            MapChunkManager map, WorldOriginShifter shifter, GameStateManager stateManager)
        {
            _hudPanel = new GameObject("HUDPanel");
            _hudPanel.transform.SetParent(_canvas.transform, false);
            RectTransform hudRect = _hudPanel.AddComponent<RectTransform>();
            StretchFull(hudRect);

            // Top-Right: OSM Minimap + Coords (matches BUSSID layout)
            RectTransform minimapBox = CreatePanel(_hudPanel.transform, "MinimapBox", new Vector2(-18, -14), new Vector2(184, 184), new Vector2(1, 1), new Vector2(1, 1), new Color(0.06f, 0.08f, 0.12f, 0.84f));
            GameObject mapImgGo = new GameObject("MinimapRawImage");
            mapImgGo.transform.SetParent(minimapBox, false);
            RectTransform mapImgRect = mapImgGo.AddComponent<RectTransform>();
            mapImgRect.anchoredPosition = new Vector2(0, 10);
            mapImgRect.sizeDelta = new Vector2(168, 148);
            RawImage rawMap = mapImgGo.AddComponent<RawImage>();
            _minimap = mapImgGo.AddComponent<MinimapRenderer>();
            _minimap.Initialize(rawMap, map, bus.transform, shifter);
            Text coordsText = CreateLabel(minimapBox, "0.0000, 0.0000", 11, TextAnchor.MiddleCenter, new Vector2(0, -76), new Vector2(174, 20), color: new Color(0.84f, 0.88f, 0.95f));

            // Required OpenStreetMap ODbL attribution credit (clear top-center, touches zero HUD buttons)
            RectTransform osmCreditRt = CreatePanel(_hudPanel.transform, "OsmAttribution", new Vector2(0, -8), new Vector2(240, 20), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Color(0f, 0f, 0f, 0.35f));
            osmCreditRt.pivot = new Vector2(0.5f, 1f);
            CreateLabel(osmCreditRt, "© OpenStreetMap contributors", 11, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(236, 18), color: new Color(0.92f, 0.94f, 0.96f, 0.88f));

            // Old Top-Center Cluster hidden (replaced by bottom-center BUSSID telemetry strip in NativeHudControlsUI)
            RectTransform cluster = CreatePanel(_hudPanel.transform, "ClusterBox", new Vector2(0, -14), new Vector2(360, 84), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Color(0.06f, 0.08f, 0.12f, 0.82f));
            cluster.gameObject.SetActive(false);
            Text speedText = CreateLabel(cluster, "000\nKM/H", 26, TextAnchor.MiddleCenter, new Vector2(0, 4), new Vector2(110, 66), FontStyle.Bold);
            Text gearText = CreateLabel(cluster, "D1", 24, TextAnchor.MiddleCenter, new Vector2(-95, 6), new Vector2(64, 48), FontStyle.Bold, new Color(1f, 0.82f, 0.28f));

            Image leftInd = CreateBadge(cluster, "<", new Vector2(-150, 12), new Vector2(30, 26));
            Image rightInd = CreateBadge(cluster, ">", new Vector2(150, 12), new Vector2(30, 26));
            Image headIcon = CreateBadge(cluster, "L", new Vector2(95, 16), new Vector2(28, 24));
            Image hbIcon = CreateBadge(cluster, "P", new Vector2(128, 16), new Vector2(28, 24));

            // Fuel bar
            RectTransform fuelBg = CreatePanel(cluster, "FuelBg", new Vector2(105, -20), new Vector2(95, 10), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(0.2f, 0.22f, 0.26f));
            GameObject fuelFillGo = new GameObject("FuelFill");
            fuelFillGo.transform.SetParent(fuelBg, false);
            RectTransform fuelFillRect = fuelFillGo.AddComponent<RectTransform>();
            StretchFull(fuelFillRect);
            Image fuelFill = fuelFillGo.AddComponent<Image>();
            fuelFill.color = new Color(0.22f, 0.82f, 0.44f);
            fuelFill.type = Image.Type.Filled;
            fuelFill.fillMethod = Image.FillMethod.Horizontal;

            // Top-Right: Utility Buttons handled by NativeHudControlsUI (multi-touch OnGUI)
            RectTransform topRight = CreatePanel(_hudPanel.transform, "TopRightBar", new Vector2(-16, -16), new Vector2(290, 88), new Vector2(1, 1), new Vector2(1, 1), Color.clear);
            topRight.gameObject.SetActive(false);
            Button pauseBtn = CreateButton(topRight, "||", new Vector2(115, 22), new Vector2(46, 38), new Color(0.12f, 0.14f, 0.2f, 0.85f));
            Button camBtn = CreateButton(topRight, "CAM", new Vector2(58, 22), new Vector2(58, 38), new Color(0.12f, 0.14f, 0.2f, 0.85f));
            Button weatherBtn = CreateButton(topRight, "SKY", new Vector2(-4, 22), new Vector2(58, 38), new Color(0.12f, 0.14f, 0.2f, 0.85f));

            Button leftIndBtn = CreateButton(topRight, "<|", new Vector2(-66, -24), new Vector2(50, 36), new Color(0.12f, 0.14f, 0.2f, 0.85f));
            Button rightIndBtn = CreateButton(topRight, "|>", new Vector2(-12, -24), new Vector2(50, 36), new Color(0.12f, 0.14f, 0.2f, 0.85f));
            Button lightBtn = CreateButton(topRight, "LIT", new Vector2(44, -24), new Vector2(54, 36), new Color(0.12f, 0.14f, 0.2f, 0.85f));
            Button doorBtn = CreateButton(topRight, "DOOR", new Vector2(106, -24), new Vector2(62, 36), new Color(0.12f, 0.14f, 0.2f, 0.85f));

            pauseBtn.onClick.AddListener(() => stateManager.TogglePause());
            camBtn.onClick.AddListener(() => input.TriggerCameraCycle());
            weatherBtn.onClick.AddListener(() => OnCycleWeatherRequested?.Invoke());
            leftIndBtn.onClick.AddListener(() => input.TriggerLeftIndicator());
            rightIndBtn.onClick.AddListener(() => input.TriggerRightIndicator());
            lightBtn.onClick.AddListener(() => input.TriggerHeadlights());
            doorBtn.onClick.AddListener(() => input.TriggerDoors());

            // Bottom-Left: Touch Steering Wheel & Buttons handled by NativeHudControlsUI
            GameObject wheelContainer = new GameObject("SteeringWheelContainer");
            wheelContainer.transform.SetParent(_hudPanel.transform, false);
            wheelContainer.SetActive(false);
            RectTransform wheelContRect = wheelContainer.AddComponent<RectTransform>();
            wheelContRect.anchorMin = wheelContRect.anchorMax = new Vector2(0, 0);
            wheelContRect.anchoredPosition = new Vector2(125, 120);
            wheelContRect.sizeDelta = new Vector2(190, 190);

            Image wheelImg = wheelContainer.AddComponent<Image>();
            wheelImg.sprite = CreateSteeringWheelSprite();
            wheelImg.color = new Color(0.9f, 0.92f, 0.96f, 0.78f);
            TouchSteeringWheel wheelScript = wheelContainer.AddComponent<TouchSteeringWheel>();
            wheelScript.Bind(input, wheelContRect);

            GameObject buttonsContainer = new GameObject("SteerButtonsContainer");
            buttonsContainer.transform.SetParent(_hudPanel.transform, false);
            buttonsContainer.SetActive(false);
            RectTransform btnContRect = buttonsContainer.AddComponent<RectTransform>();
            btnContRect.anchorMin = btnContRect.anchorMax = new Vector2(0, 0);
            btnContRect.anchoredPosition = new Vector2(140, 95);
            btnContRect.sizeDelta = new Vector2(220, 90);

            Button steerLeftBtn = CreateButton(btnContRect, "<<", new Vector2(-55, 0), new Vector2(96, 80), new Color(0.12f, 0.14f, 0.2f, 0.8f));
            Button steerRightBtn = CreateButton(btnContRect, ">>", new Vector2(55, 0), new Vector2(96, 80), new Color(0.12f, 0.14f, 0.2f, 0.8f));
            steerLeftBtn.gameObject.AddComponent<HoldableUiButton>().OnHoldStateChanged += held =>
            {
                if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons)
                    input.SetUiSteering(held ? -1f : 0f);
            };
            steerRightBtn.gameObject.AddComponent<HoldableUiButton>().OnHoldStateChanged += held =>
            {
                if (GameSettings.Current.steeringMode == SteeringInputMode.OnScreenButtons)
                    input.SetUiSteering(held ? 1f : 0f);
            };

            // Bottom-Right: Pedals handled by NativeHudControlsUI
            RectTransform rightControls = CreatePanel(_hudPanel.transform, "RightControls", new Vector2(-18, 18), new Vector2(310, 200), new Vector2(1, 0), new Vector2(1, 0), Color.clear);
            rightControls.gameObject.SetActive(false);

            Button gasBtn = CreateButton(rightControls, "GAS", new Vector2(95, -28), new Vector2(88, 130), new Color(0.16f, 0.62f, 0.34f, 0.86f));
            Button brakeBtn = CreateButton(rightControls, "BRAKE", new Vector2(-4, -38), new Vector2(88, 110), new Color(0.75f, 0.20f, 0.18f, 0.86f));
            Button gearBtn = CreateButton(rightControls, "GEAR", new Vector2(-102, 10), new Vector2(78, 48), new Color(0.24f, 0.42f, 0.68f, 0.88f));
            Button hbBtn = CreateButton(rightControls, "PARK", new Vector2(-102, -48), new Vector2(78, 48), new Color(0.55f, 0.24f, 0.24f, 0.88f));
            Button hornBtn = CreateButton(rightControls, "HORN", new Vector2(95, 62), new Vector2(88, 40), new Color(0.82f, 0.62f, 0.16f, 0.88f));

            gasBtn.gameObject.AddComponent<HoldableUiButton>().OnHoldStateChanged += held => input.SetUiThrottle(held ? 1f : 0f);
            brakeBtn.gameObject.AddComponent<HoldableUiButton>().OnHoldStateChanged += held => input.SetUiBrake(held ? 1f : 0f);
            hornBtn.gameObject.AddComponent<HoldableUiButton>().OnHoldStateChanged += held => input.SetUiHorn(held);
            gearBtn.onClick.AddListener(() => input.TriggerGearCycle());
            hbBtn.onClick.AddListener(() => input.ToggleHandbrake());

            _hudController = _hudPanel.AddComponent<HUDController>();
            _hudController.Bind(
                bus, input, lights, map, shifter,
                speedText, gearText, coordsText,
                fuelFill, leftInd, rightInd, headIcon, hbIcon,
                wheelContainer, buttonsContainer);
        }

        private void BuildPausePanel(GameStateManager stateManager)
        {
            _pausePanel = CreateOverlayPanel(_canvas.transform, "PausePanel", new Color(0.05f, 0.06f, 0.09f, 0.86f));
            RectTransform card = CreateCard(_pausePanel.transform, 380f, 410f);

            CreateLabel(card, "PAUSED", 26, TextAnchor.MiddleCenter, new Vector2(0, 165), new Vector2(320, 38), FontStyle.Bold);

            Button resumeBtn = CreateButton(card, "Resume Drive", new Vector2(0, 102), new Vector2(280, 42), new Color(0.18f, 0.62f, 0.36f));
            Button resetRoadBtn = CreateButton(card, "Reset Bus to Nearest Road", new Vector2(0, 50), new Vector2(280, 40), new Color(0.22f, 0.44f, 0.72f));
            Button refuelBtn = CreateButton(card, "Refill Diesel Tank", new Vector2(0, 0), new Vector2(280, 40), new Color(0.22f, 0.44f, 0.72f));
            Button settingsBtn = CreateButton(card, "Settings", new Vector2(0, -50), new Vector2(280, 40), new Color(0.26f, 0.28f, 0.36f));
            Button changeLocBtn = CreateButton(card, "Change Map Location", new Vector2(0, -100), new Vector2(280, 40), new Color(0.26f, 0.28f, 0.36f));
            Button signOutBtn = CreateButton(card, "Sign Out", new Vector2(0, -152), new Vector2(280, 40), new Color(0.68f, 0.22f, 0.22f));

            resumeBtn.onClick.AddListener(() => stateManager.SetState(GameState.Playing));
            resetRoadBtn.onClick.AddListener(() => { OnResetBusToRoadRequested?.Invoke(); stateManager.SetState(GameState.Playing); });
            refuelBtn.onClick.AddListener(() => { OnRefillFuelRequested?.Invoke(); stateManager.SetState(GameState.Playing); });
            settingsBtn.onClick.AddListener(() => { _pausePanel.SetActive(false); _settingsPanel.SetActive(true); });
            changeLocBtn.onClick.AddListener(() => stateManager.SetState(GameState.LocationSelect));
            signOutBtn.onClick.AddListener(() => OnSignOutRequested?.Invoke());
        }

        private void BuildSettingsPanel()
        {
            _settingsPanel = CreateOverlayPanel(_canvas.transform, "SettingsPanel", new Color(0.05f, 0.06f, 0.09f, 0.92f));
            RectTransform card = CreateCard(_settingsPanel.transform, 540f, 440f);
            CreateLabel(card, "SETTINGS", 24, TextAnchor.MiddleCenter, new Vector2(0, 182), new Vector2(460, 36), FontStyle.Bold);

            // Graphics Preset
            CreateLabel(card, "Graphics Quality", 15, TextAnchor.MiddleLeft, new Vector2(-135, 125), new Vector2(180, 30));
            Button qLow = CreateButton(card, "Low (30)", new Vector2(10, 125), new Vector2(85, 34), new Color(0.25f, 0.3f, 0.38f));
            Button qMed = CreateButton(card, "Med (30)", new Vector2(102, 125), new Vector2(85, 34), new Color(0.25f, 0.3f, 0.38f));
            Button qHigh = CreateButton(card, "High (60)", new Vector2(194, 125), new Vector2(88, 34), new Color(0.25f, 0.3f, 0.38f));
            qLow.onClick.AddListener(() => { OnQualityPresetChanged?.Invoke(QualityPreset.Low); GameSettings.Save(); });
            qMed.onClick.AddListener(() => { OnQualityPresetChanged?.Invoke(QualityPreset.Medium); GameSettings.Save(); });
            qHigh.onClick.AddListener(() => { OnQualityPresetChanged?.Invoke(QualityPreset.High); GameSettings.Save(); });

            // Controls Mode
            CreateLabel(card, "Steering Controls", 15, TextAnchor.MiddleLeft, new Vector2(-135, 72), new Vector2(180, 30));
            Button cWheel = CreateButton(card, "Wheel", new Vector2(10, 72), new Vector2(85, 34), new Color(0.25f, 0.3f, 0.38f));
            Button cBtns = CreateButton(card, "Buttons", new Vector2(102, 72), new Vector2(85, 34), new Color(0.25f, 0.3f, 0.38f));
            Button cTilt = CreateButton(card, "Tilt", new Vector2(194, 72), new Vector2(88, 34), new Color(0.25f, 0.3f, 0.38f));
            cWheel.onClick.AddListener(() => { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenWheel; GameSettings.Save(); });
            cBtns.onClick.AddListener(() => { GameSettings.Current.steeringMode = SteeringInputMode.OnScreenButtons; GameSettings.Save(); });
            cTilt.onClick.AddListener(() => { GameSettings.Current.steeringMode = SteeringInputMode.TiltAccelerometer; GameSettings.Save(); });

            // Sliders
            Slider masterSlider = CreateLabeledSlider(card, "Master Volume", new Vector2(0, 14), GameSettings.Current.masterVolume);
            Slider engineSlider = CreateLabeledSlider(card, "Engine Volume", new Vector2(0, -34), GameSettings.Current.engineVolume);
            Slider sensSlider = CreateLabeledSlider(card, "Steer Sensitivity", new Vector2(0, -82), (GameSettings.Current.steeringSensitivity - 0.5f) / 1.5f);

            masterSlider.onValueChanged.AddListener(v => { GameSettings.Current.masterVolume = v; GameSettings.Save(); });
            engineSlider.onValueChanged.AddListener(v => { GameSettings.Current.engineVolume = v; GameSettings.Save(); });
            sensSlider.onValueChanged.AddListener(v => { GameSettings.Current.steeringSensitivity = 0.5f + v * 1.5f; GameSettings.Save(); });

            Button trafficSideBtn = CreateButton(card, $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}", new Vector2(0, -132), new Vector2(260, 36), new Color(0.24f, 0.32f, 0.44f));
            trafficSideBtn.onClick.AddListener(() =>
            {
                GameSettings.Current.rightHandTraffic = !GameSettings.Current.rightHandTraffic;
                trafficSideBtn.GetComponentInChildren<Text>().text = $"Traffic Side: {(GameSettings.Current.rightHandTraffic ? "Right-Hand" : "Left-Hand")}";
                GameSettings.Save();
            });

            Button closeBtn = CreateButton(card, "Back", new Vector2(0, -182), new Vector2(200, 40), new Color(0.18f, 0.62f, 0.36f));
            closeBtn.onClick.AddListener(() => { _settingsPanel.SetActive(false); _pausePanel.SetActive(true); });

            _settingsPanel.SetActive(false);
        }

        private static void EnsureEventSystem()
        {
            EventSystem es = UnityCompat.FindFirstObject<EventSystem>();
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }

            // Replace StandaloneInputModule immediately with TouchSafeInputModule so Android touches
            // never fail on missing InputManager axes in headless CI builds.
            var oldStandalone = es.GetComponent<StandaloneInputModule>();
            if (oldStandalone != null) DestroyImmediate(oldStandalone);

            if (es.GetComponent<TouchSafeInputModule>() == null)
            {
                es.gameObject.AddComponent<TouchSafeInputModule>();
            }
            es.UpdateModules();
            EventSystem.current = es;
        }

        private static Font GetDefaultFont()
        {
            try
            {
                Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (f != null) return f;
            }
            catch { }

            try
            {
                Font f = Resources.GetBuiltinResource<Font>("Arial.ttf");
                if (f != null) return f;
            }
            catch { }

            return Font.CreateDynamicFontFromOSFont("Arial", 16);
        }

        private static GameObject CreateOverlayPanel(Transform parent, string name, Color bg)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            StretchFull(rt);
            go.AddComponent<Image>().color = bg;
            return go;
        }

        private static RectTransform CreateCard(Transform parent, float w, float h)
        {
            return CreatePanel(parent, "Card", Vector2.zero, new Vector2(w, h), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(0.10f, 0.13f, 0.19f, 0.96f));
        }

        private static RectTransform CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Vector2 anchorMin, Vector2 anchorMax, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = anchorMin;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            if (color.a > 0.001f) go.AddComponent<Image>().color = color;
            return rt;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private Text CreateLabel(Transform parent, string text, int size, TextAnchor align, Vector2 pos, Vector2 box, FontStyle style = FontStyle.Normal, Color? color = null)
        {
            GameObject go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = box;
            Text t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.fontStyle = style;
            t.color = color ?? Color.white;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Vector2 pos, Vector2 size, Color bg)
        {
            GameObject go = new GameObject($"Btn_{label}");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = bg;
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;

            Text t = CreateLabel(rt, label, 15, TextAnchor.MiddleCenter, Vector2.zero, size, FontStyle.Bold);
            t.raycastTarget = false;
            return btn;
        }

        private InputField CreateInputField(
            Transform parent,
            string placeholder,
            Vector2 pos,
            Vector2 size,
            InputField.ContentType contentType = InputField.ContentType.Standard,
            TouchScreenKeyboardType keyboardType = TouchScreenKeyboardType.Default)
        {
            GameObject go = new GameObject("InputField");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.18f, 0.21f, 0.28f);
            bg.raycastTarget = true;

            Text ph = CreateLabel(rt, placeholder, 14, TextAnchor.MiddleLeft, Vector2.zero, size - new Vector2(16, 8), FontStyle.Italic, new Color(0.6f, 0.65f, 0.72f));
            ph.raycastTarget = false;

            Text txt = CreateLabel(rt, "", 15, TextAnchor.MiddleLeft, Vector2.zero, size - new Vector2(16, 8));
            txt.supportRichText = false;
            txt.raycastTarget = false;

            InputField field = go.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = txt;
            field.placeholder = ph;
            field.contentType = contentType;
            field.keyboardType = keyboardType;
            field.shouldHideMobileInput = false;
            field.interactable = true;

            // Ensure Android touch reliably activates the InputField and opens the native soft keyboard directly
            var activator = go.AddComponent<MobileInputFieldActivator>();
            activator.Initialize(field, keyboardType, placeholder);

            return field;
        }

        private class MobileInputFieldActivator : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
        {
            private InputField _field;
            private TouchScreenKeyboardType _keyboardType;
            private string _placeholder;
            private TouchScreenKeyboard _keyboard;

            public void Initialize(InputField field, TouchScreenKeyboardType keyboardType, string placeholder)
            {
                _field = field;
                _keyboardType = keyboardType;
                _placeholder = placeholder;
            }

            public void OnPointerDown(PointerEventData eventData)
            {
                OpenKeyboard();
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                OpenKeyboard();
            }

            private void OpenKeyboard()
            {
                if (_field == null || !_field.interactable) return;

                _field.Select();
                _field.ActivateInputField();

                if (TouchScreenKeyboard.isSupported)
                {
                    if (_keyboard == null || !_keyboard.active)
                    {
                        TouchScreenKeyboard.hideInput = false;
                        _keyboard = TouchScreenKeyboard.Open(
                            _field.text ?? string.Empty,
                            _keyboardType,
                            autocorrection: false,
                            multiline: false,
                            secure: false,
                            alert: false,
                            textPlaceholder: _placeholder);
                    }
                }
            }

            private void Update()
            {
                if (_keyboard == null || _field == null) return;

                if (_keyboard.status == TouchScreenKeyboard.Status.Visible ||
                    _keyboard.status == TouchScreenKeyboard.Status.Done)
                {
                    if (_field.text != _keyboard.text)
                    {
                        _field.text = _keyboard.text;
                        _field.ForceLabelUpdate();
                    }
                }

                if (_keyboard.status == TouchScreenKeyboard.Status.Done ||
                    _keyboard.status == TouchScreenKeyboard.Status.Canceled ||
                    _keyboard.status == TouchScreenKeyboard.Status.LostFocus)
                {
                    _keyboard = null;
                }
            }
        }

        private Image CreateBadge(Transform parent, string symbol, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject($"Badge_{symbol}");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = new Color(0.35f, 0.38f, 0.42f, 0.45f);
            Text t = CreateLabel(rt, symbol, 14, TextAnchor.MiddleCenter, Vector2.zero, size, FontStyle.Bold);
            t.raycastTarget = false;
            return img;
        }

        private Slider CreateLabeledSlider(Transform parent, string title, Vector2 pos, float initialVal)
        {
            CreateLabel(parent, title, 15, TextAnchor.MiddleLeft, new Vector2(-135, pos.y), new Vector2(180, 28));

            GameObject go = new GameObject($"Slider_{title}");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(95, pos.y);
            rt.sizeDelta = new Vector2(240, 24);

            GameObject bg = new GameObject("Background");
            bg.transform.SetParent(rt, false);
            RectTransform bgRt = bg.AddComponent<RectTransform>();
            StretchFull(bgRt);
            bg.AddComponent<Image>().color = new Color(0.22f, 0.25f, 0.32f);

            GameObject handleArea = new GameObject("HandleSlideArea");
            handleArea.transform.SetParent(rt, false);
            StretchFull(handleArea.AddComponent<RectTransform>());

            GameObject handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            RectTransform hRt = handle.AddComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(20, 28);
            Image hImg = handle.AddComponent<Image>();
            hImg.color = new Color(0.95f, 0.72f, 0.16f);

            Slider s = go.AddComponent<Slider>();
            s.targetGraphic = hImg;
            s.handleRect = hRt;
            s.value = Mathf.Clamp01(initialVal);
            return s;
        }

        private static Sprite CreateSteeringWheelSprite()
        {
            const int size = 128;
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
                    bool inHub = dist <= 16f;
                    bool inSpoke = Mathf.Abs(dy) < 7f && dist < rInner;
                    bool inBotSpoke = dx > -7f && dx < 7f && dy < 0f && dist < rInner;
                    bool topMark = inRim && dy > rOuter * 0.72f && Mathf.Abs(dx) < 8f;

                    if (topMark) px[y * size + x] = new Color(0.95f, 0.7f, 0.12f, 1f);
                    else if (inRim || inHub || inSpoke || inBotSpoke) px[y * size + x] = new Color(0.18f, 0.2f, 0.24f, 0.95f);
                    else px[y * size + x] = Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
