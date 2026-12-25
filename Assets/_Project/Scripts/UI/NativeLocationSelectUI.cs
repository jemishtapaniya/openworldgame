using System;
using System.Globalization;
using BusGame.Core;
using BusGame.Map;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Native IMGUI (OnGUI) Location Selection screen scaled responsively to any Android screen size.
    /// Uses real Android precise GPS with loading progress, explicit error states, and a Retry button
    /// (NEVER silently falls back to New Delhi when GPS fails or is denied).
    /// </summary>
    public class NativeLocationSelectUI : MonoBehaviour
    {
        private GameStateManager _stateManager;
        private string _latText;
        private string _lonText;
        private string _statusText = "Choose a city, enter coordinates, or tap Use My Location.";
        private bool _isErrorStatus;
        private bool _showRetryGps;
        private bool _hasResumePosition;
        private bool _isAcquiringGps;
        private int _selectedPresetIndex = 0;

        public Action<double, double> OnStartDriveRequested;
        public Action OnResumeLastPositionRequested;

        private Texture2D _bgTex;
        private Texture2D _cardTex;
        private Texture2D _btnDarkTex;
        private Texture2D _btnSelectedTex;
        private Texture2D _btnGreenTex;
        private Texture2D _btnBlueTex;
        private Texture2D _btnOrangeTex;
        private Texture2D _btnRedTex;
        private Texture2D _errorBoxTex;

        private GUIStyle _titleStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _statusStyle;
        private GUIStyle _errorStyle;
        private GUIStyle _btnDarkStyle;
        private GUIStyle _btnSelectedStyle;
        private GUIStyle _btnGreenStyle;
        private GUIStyle _btnBlueStyle;
        private GUIStyle _btnOrangeStyle;
        private GUIStyle _btnRedStyle;
        private GUIStyle _inputStyle;
        private bool _stylesReady;

        public void Initialize(GameStateManager stateManager)
        {
            _stateManager = stateManager;
            _latText = GameSettings.Current.defaultLat.ToString("F4", CultureInfo.InvariantCulture);
            _lonText = GameSettings.Current.defaultLon.ToString("F4", CultureInfo.InvariantCulture);
            BuildTextures();
        }

        public void SetResumeAvailable(bool available)
        {
            _hasResumePosition = available;
        }

        private void BuildTextures()
        {
            _bgTex = MakeSolid(new Color(0.05f, 0.07f, 0.11f, 0.94f));
            _cardTex = MakeSolid(new Color(0.11f, 0.14f, 0.21f, 0.98f));
            _btnDarkTex = MakeSolid(new Color(0.20f, 0.24f, 0.34f, 1f));
            _btnSelectedTex = MakeSolid(new Color(0.26f, 0.50f, 0.80f, 1f));
            _btnGreenTex = MakeSolid(new Color(0.16f, 0.58f, 0.38f, 1f));
            _btnBlueTex = MakeSolid(new Color(0.20f, 0.44f, 0.74f, 1f));
            _btnOrangeTex = MakeSolid(new Color(0.90f, 0.52f, 0.10f, 1f));
            _btnRedTex = MakeSolid(new Color(0.76f, 0.20f, 0.18f, 1f));
            _errorBoxTex = MakeSolid(new Color(0.42f, 0.10f, 0.10f, 0.92f));
        }

        private static Texture2D MakeSolid(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 26,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _titleStyle.normal.textColor = Color.white;

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleRight
            };
            _labelStyle.normal.textColor = new Color(0.84f, 0.88f, 0.95f);

            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };
            _statusStyle.normal.textColor = new Color(0.82f, 0.88f, 0.96f);

            _errorStyle = new GUIStyle(_statusStyle) { fontStyle = FontStyle.Bold };
            _errorStyle.normal.textColor = new Color(1f, 0.82f, 0.78f);

            _btnDarkStyle = MakeButtonStyle(_btnDarkTex, 16, FontStyle.Bold);
            _btnSelectedStyle = MakeButtonStyle(_btnSelectedTex, 16, FontStyle.Bold);
            _btnGreenStyle = MakeButtonStyle(_btnGreenTex, 16, FontStyle.Bold);
            _btnBlueStyle = MakeButtonStyle(_btnBlueTex, 16, FontStyle.Bold);
            _btnOrangeStyle = MakeButtonStyle(_btnOrangeTex, 20, FontStyle.Bold);
            _btnRedStyle = MakeButtonStyle(_btnRedTex, 16, FontStyle.Bold);

            _inputStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter
            };
            _inputStyle.normal.textColor = Color.white;
        }

        private static GUIStyle MakeButtonStyle(Texture2D bg, int fontSize, FontStyle weight)
        {
            var s = new GUIStyle(GUI.skin.button)
            {
                fontSize = fontSize,
                fontStyle = weight,
                alignment = TextAnchor.MiddleCenter
            };
            s.normal.background = bg;
            s.hover.background = bg;
            s.active.background = bg;
            s.focused.background = bg;
            s.normal.textColor = Color.white;
            s.hover.textColor = Color.white;
            s.active.textColor = Color.yellow;
            return s;
        }

        private void OnGUI()
        {
            if (_stateManager == null || _stateManager.CurrentState != GameState.LocationSelect) return;

            EnsureStyles();

            const float refW = 1280f;
            const float refH = 720f;
            float scale = Mathf.Min(Screen.width / refW, Screen.height / refH);
            float offsetX = (Screen.width - refW * scale) * 0.5f;
            float offsetY = (Screen.height - refH * scale) * 0.5f;

            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _bgTex);

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, offsetY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            Rect card = new Rect(220f, 80f, 840f, 560f);
            GUI.DrawTexture(card, _cardTex);

            GUI.Label(new Rect(card.x + 20f, card.y + 18f, card.width - 40f, 44f), "CITY BUS OPEN WORLD — SELECT LOCATION", _titleStyle);
            GUI.Label(new Rect(card.x + card.width - 90f, card.y + 10f, 76f, 24f), "v2.8.0", _statusStyle);

            // Top Action Row: Use My Location (GPS) & Resume
            float topBtnW = _hasResumePosition ? 380f : 780f;
            GUI.enabled = !_isAcquiringGps;
            if (GUI.Button(new Rect(card.x + 30f, card.y + 76f, topBtnW, 56f),
                _isAcquiringGps ? "Finding Precise GPS Fix..." : "Use My Location (GPS)", _btnGreenStyle))
            {
                AcquireGpsAsync();
            }
            GUI.enabled = true;

            if (_hasResumePosition)
            {
                if (GUI.Button(new Rect(card.x + 430f, card.y + 76f, 380f, 56f), "Resume Last Saved Position", _btnBlueStyle))
                {
                    OnResumeLastPositionRequested?.Invoke();
                }
            }

            // 6 City Presets (3x2 grid)
            var presets = LocationProvider.GetPresetCities();
            float gap = 16f;
            float pW = (780f - gap * 2f) / 3f;
            float pH = 58f;
            for (int i = 0; i < presets.Length; i++)
            {
                var p = presets[i];
                int col = i % 3;
                int row = i / 3;
                Rect r = new Rect(card.x + 30f + col * (pW + gap), card.y + 150f + row * (pH + gap), pW, pH);
                GUIStyle style = i == _selectedPresetIndex ? _btnSelectedStyle : _btnDarkStyle;
                if (GUI.Button(r, p.label, style))
                {
                    _selectedPresetIndex = i;
                    _latText = p.lat.ToString("F4", CultureInfo.InvariantCulture);
                    _lonText = p.lon.ToString("F4", CultureInfo.InvariantCulture);
                    _isErrorStatus = false;
                    _showRetryGps = false;
                    _statusText = $"Selected: {p.label}";
                }
            }

            // Coordinates Row (explicitly Latitude first, Longitude second)
            GUI.Label(new Rect(card.x + 30f, card.y + 308f, 110f, 44f), "Latitude:", _labelStyle);
            _latText = GUI.TextField(new Rect(card.x + 150f, card.y + 308f, 220f, 44f), _latText, _inputStyle);

            GUI.Label(new Rect(card.x + 410f, card.y + 308f, 115f, 44f), "Longitude:", _labelStyle);
            _lonText = GUI.TextField(new Rect(card.x + 535f, card.y + 308f, 220f, 44f), _lonText, _inputStyle);

            // Primary Start Button
            GUI.enabled = !_isAcquiringGps;
            if (GUI.Button(new Rect(card.x + 180f, card.y + 378f, 480f, 64f), "START FREE ROAM", _btnOrangeStyle))
            {
                if (double.TryParse(_latText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                    double.TryParse(_lonText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon) &&
                    LocationProvider.IsValidCoordinate(lat, lon))
                {
                    _isErrorStatus = false;
                    _showRetryGps = false;
                    _statusText = "Loading OpenStreetMap world...";
                    OnStartDriveRequested?.Invoke(lat, lon);
                }
                else
                {
                    _isErrorStatus = true;
                    _statusText = "Invalid coordinates. Latitude must be -85..85 and Longitude -180..180.";
                }
            }
            GUI.enabled = true;

            // Status / Explicit Error Banner + Retry GPS Button
            if (_isErrorStatus)
            {
                Rect errRect = new Rect(card.x + 30f, card.y + 462f, _showRetryGps ? 600f : 780f, 74f);
                GUI.DrawTexture(errRect, _errorBoxTex);
                GUI.Label(new Rect(errRect.x + 14f, errRect.y + 6f, errRect.width - 28f, errRect.height - 12f), _statusText, _errorStyle);

                if (_showRetryGps && !_isAcquiringGps)
                {
                    if (GUI.Button(new Rect(card.x + 644f, card.y + 470f, 166f, 58f), "RETRY GPS", _btnRedStyle))
                    {
                        AcquireGpsAsync();
                    }
                }
            }
            else
            {
                GUI.Label(new Rect(card.x + 30f, card.y + 470f, 780f, 56f), _statusText, _statusStyle);
            }

            GUI.matrix = prevMatrix;
        }

        private async void AcquireGpsAsync()
        {
            if (_isAcquiringGps) return;
            _isAcquiringGps = true;
            _isErrorStatus = false;
            _showRetryGps = false;
            _statusText = "Requesting precise location permission...";

            try
            {
                var lp = new LocationProvider();
                GpsResult res = await lp.GetAccurateDeviceGpsAsync(
                    timeoutSeconds: 22f,
                    onProgress: msg => _statusText = msg);

                if (res.Success && LocationProvider.IsValidCoordinate(res.Latitude, res.Longitude))
                {
                    _selectedPresetIndex = -1;
                    _latText = res.Latitude.ToString("F6", CultureInfo.InvariantCulture);
                    _lonText = res.Longitude.ToString("F6", CultureInfo.InvariantCulture);
                    _isErrorStatus = false;
                    _showRetryGps = false;
                    _statusText = $"GPS acquired ({res.Latitude:F5}, {res.Longitude:F5}, ±{Mathf.RoundToInt(res.AccuracyMeters)} m). Loading map...";
                    OnStartDriveRequested?.Invoke(res.Latitude, res.Longitude);
                }
                else
                {
                    // NEVER overwrite _latText / _lonText with default New Delhi!
                    _isErrorStatus = true;
                    _showRetryGps = true;
                    _statusText = string.IsNullOrEmpty(res.ErrorMessage)
                        ? "Could not get your GPS location. Tap Retry or choose a city."
                        : res.ErrorMessage;
                }
            }
            catch (Exception ex)
            {
                _isErrorStatus = true;
                _showRetryGps = true;
                _statusText = "GPS error: " + ex.Message;
            }
            finally
            {
                _isAcquiringGps = false;
            }
        }
    }
}
