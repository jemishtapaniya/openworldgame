using System;
using BusGame.Core;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Full-screen polished Loading Screen displayed ALWAYS until the center OpenStreetMap
    /// tile finishes loading and the bus is placed squarely on the nearest road.
    /// Includes an error + Retry / Change Location state so players never drop into an empty void.
    /// </summary>
    public class NativeLoadingScreenUI : MonoBehaviour
    {
        private GameStateManager _stateManager;
        private float _targetProgress;
        private float _displayedProgress;
        private string _statusMessage = "Initializing world...";
        private string _locationLabel = "";
        private float _tipTimer;
        private int _tipIndex;

        private bool _hasError;
        private string _errorMessage = "";
        private Action _onRetry;
        private Action _onBackToSelect;

        private const float RefW = 1280f;
        private const float RefH = 720f;

        private static readonly string[] DrivingTips =
        {
            "TIP: Tap Camera under the minimap to switch between Chase, Driver Seat, and Free views.",
            "TIP: Open Pause menu to switch Time (Day/Dusk/Night) or Weather (Clear/Rain/Fog).",
            "TIP: Hold the Horn button briefly to choose Horn 1, 2, or 3.",
            "TIP: Switch between Steering Wheel, Left/Right Buttons, or Tilt in Pause > Settings.",
            "TIP: Real-world streets & buildings are cached locally for faster loading next time.",
            "TIP: Stop the bus to shift between D, N, and R or open/close passenger doors."
        };

        private Texture2D _bgTex;
        private Texture2D _accentTex;
        private Texture2D _barBgTex;
        private Texture2D _barFillTex;
        private Texture2D _panelTex;
        private Texture2D _btnAmberTex;
        private Texture2D _btnDarkTex;
        private GUIStyle _titleStyle;
        private GUIStyle _subStyle;
        private GUIStyle _statusStyle;
        private GUIStyle _errorStyle;
        private GUIStyle _pctStyle;
        private GUIStyle _tipStyle;
        private GUIStyle _btnAmberStyle;
        private GUIStyle _btnDarkStyle;
        private bool _stylesReady;

        public void Initialize(GameStateManager stateManager)
        {
            _stateManager = stateManager;
            _bgTex = MakeSolid(new Color(0.04f, 0.07f, 0.13f, 1f));
            _panelTex = MakeSolid(new Color(0.08f, 0.12f, 0.20f, 0.98f));
            _accentTex = MakeSolid(new Color(0.95f, 0.65f, 0.10f, 1f));
            _barBgTex = MakeSolid(new Color(0.16f, 0.21f, 0.30f, 1f));
            _barFillTex = MakeSolid(new Color(0.96f, 0.68f, 0.14f, 1f));
            _btnAmberTex = MakeSolid(new Color(0.88f, 0.54f, 0.10f, 1f));
            _btnDarkTex = MakeSolid(new Color(0.20f, 0.25f, 0.34f, 1f));
        }

        public void BeginLoading(double lat, double lon)
        {
            _hasError = false;
            _errorMessage = "";
            _onRetry = null;
            _onBackToSelect = null;
            _locationLabel = $"Latitude: {lat:F5}, Longitude: {lon:F5}";
            _targetProgress = 0.12f;
            _displayedProgress = 0.04f;
            _statusMessage = "Clearing previous map & connecting to OpenStreetMap...";
            _tipTimer = 0f;
        }

        public void SetProgress(float progress01, string status)
        {
            _hasError = false;
            _targetProgress = Mathf.Clamp01(progress01);
            if (!string.IsNullOrEmpty(status)) _statusMessage = status;
        }

        public void ShowError(string message, Action onRetry, Action onBackToSelect)
        {
            _hasError = true;
            _errorMessage = message;
            _onRetry = onRetry;
            _onBackToSelect = onBackToSelect;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 44, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _titleStyle.normal.textColor = Color.white;

            _subStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _subStyle.normal.textColor = new Color(0.96f, 0.72f, 0.20f);

            _statusStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleLeft };
            _statusStyle.normal.textColor = new Color(0.86f, 0.90f, 0.96f);

            _errorStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _errorStyle.normal.textColor = new Color(1f, 0.72f, 0.66f);

            _pctStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            _pctStyle.normal.textColor = new Color(0.98f, 0.78f, 0.26f);

            _tipStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _tipStyle.normal.textColor = new Color(0.72f, 0.78f, 0.88f);

            _btnAmberStyle = MakeBtnStyle(_btnAmberTex);
            _btnDarkStyle = MakeBtnStyle(_btnDarkTex);
        }

        private static GUIStyle MakeBtnStyle(Texture2D bg)
        {
            var s = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            s.normal.background = s.hover.background = s.active.background = s.focused.background = bg;
            s.normal.textColor = s.hover.textColor = Color.white;
            s.active.textColor = Color.yellow;
            return s;
        }

        private void Update()
        {
            if (_stateManager == null || _stateManager.CurrentState != GameState.Loading || _hasError) return;

            float dt = Time.unscaledDeltaTime;
            _displayedProgress = Mathf.MoveTowards(_displayedProgress, _targetProgress, dt * 0.45f);

            if (_targetProgress < 0.82f)
            {
                _targetProgress = Mathf.Min(0.82f, _targetProgress + dt * 0.045f);
                if (_displayedProgress > 0.28f && _displayedProgress < 0.55f)
                    _statusMessage = "Downloading roads, buildings & parks...";
                else if (_displayedProgress >= 0.55f && _displayedProgress < 0.72f)
                    _statusMessage = "Sampling terrain elevation...";
                else if (_displayedProgress >= 0.72f)
                    _statusMessage = "Building streets, junctions & bridges...";
            }

            _tipTimer += dt;
            if (_tipTimer >= 3.5f)
            {
                _tipTimer = 0f;
                _tipIndex = (_tipIndex + 1) % DrivingTips.Length;
            }
        }

        private void OnGUI()
        {
            if (_stateManager == null || _stateManager.CurrentState != GameState.Loading) return;

            GUI.depth = -20; // Always above world & HUD during loading
            EnsureStyles();
            float scale = Mathf.Min(Screen.width / RefW, Screen.height / RefH);
            float offX = (Screen.width - RefW * scale) * 0.5f;
            float offY = (Screen.height - RefH * scale) * 0.5f;

            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _bgTex);

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(offX, offY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            GUI.DrawTexture(new Rect(0f, 0f, RefW, 8f), _accentTex);
            GUI.Label(new Rect(140f, 150f, 1000f, 68f), "CITY BUS OPEN WORLD", _titleStyle);
            GUI.Label(new Rect(240f, 220f, 800f, 34f), "REAL-WORLD FREE ROAM SIMULATOR", _subStyle);

            if (!string.IsNullOrEmpty(_locationLabel))
                GUI.Label(new Rect(240f, 262f, 800f, 30f), _locationLabel, _tipStyle);

            Rect card = new Rect(140f, 445f, 1000f, 205f);
            GUI.DrawTexture(card, _panelTex);
            GUI.DrawTexture(new Rect(card.x, card.y, card.width, 4f), _accentTex);

            if (_hasError)
            {
                GUI.Label(new Rect(card.x + 36f, card.y + 22f, card.width - 72f, 70f), _errorMessage, _errorStyle);
                if (GUI.Button(new Rect(card.x + 170f, card.y + 112f, 310f, 58f), "RETRY MAP LOAD", _btnAmberStyle))
                    _onRetry?.Invoke();
                if (GUI.Button(new Rect(card.x + 520f, card.y + 112f, 310f, 58f), "CHANGE LOCATION", _btnDarkStyle))
                    _onBackToSelect?.Invoke();
            }
            else
            {
                GUI.Label(new Rect(card.x + 36f, card.y + 26f, 760f, 34f), _statusMessage, _statusStyle);
                GUI.Label(new Rect(card.x + 810f, card.y + 26f, 154f, 34f), $"{Mathf.RoundToInt(_displayedProgress * 100f)}%", _pctStyle);

                Rect barBg = new Rect(card.x + 36f, card.y + 72f, card.width - 72f, 26f);
                GUI.DrawTexture(barBg, _barBgTex);
                Rect barFill = new Rect(barBg.x + 3f, barBg.y + 3f, (barBg.width - 6f) * Mathf.Clamp01(_displayedProgress), barBg.height - 6f);
                GUI.DrawTexture(barFill, _barFillTex);

                GUI.Label(new Rect(card.x + 36f, card.y + 122f, card.width - 72f, 52f), DrivingTips[_tipIndex], _tipStyle);
            }

            GUI.matrix = prev;
        }

        private static Texture2D MakeSolid(Color col)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }
    }
}
