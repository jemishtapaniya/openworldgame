using BusGame.Core;
using UnityEngine;

namespace BusGame.UI
{
    /// <summary>
    /// Full-screen polished Loading Screen (Bus Simulator Indonesia style) displayed while
    /// OpenStreetMap tiles, elevation data, roads, streetlights, and buildings are prepared.
    /// Automatically yields to the live driving HUD once the center tile is ready.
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

        private const float RefW = 1280f;
        private const float RefH = 720f;

        private static readonly string[] DrivingTips =
        {
            "TIP: Tap CAM to switch between CHASE, CABIN (with animated driver), and FREE views.",
            "TIP: Tap SKY anytime to cycle Clear, Rain (wet roads), and Fog weather.",
            "TIP: Hold HORN for the dual-tone bus air horn and tap DOOR to open passenger doors.",
            "TIP: Switch between Steering Wheel, Left/Right Buttons, or Tilt in Pause > Settings.",
            "TIP: Real-world streets & buildings are cached locally for faster loading next time.",
            "TIP: Use PARK (handbrake) on hills and GEAR to switch between D, N, and R."
        };

        private Texture2D _bgTex;
        private Texture2D _accentTex;
        private Texture2D _barBgTex;
        private Texture2D _barFillTex;
        private Texture2D _panelTex;
        private GUIStyle _titleStyle;
        private GUIStyle _subStyle;
        private GUIStyle _statusStyle;
        private GUIStyle _pctStyle;
        private GUIStyle _tipStyle;
        private bool _stylesReady;

        public void Initialize(GameStateManager stateManager)
        {
            _stateManager = stateManager;
            _bgTex = MakeSolid(new Color(0.04f, 0.07f, 0.13f, 1f));
            _panelTex = MakeSolid(new Color(0.08f, 0.12f, 0.20f, 0.96f));
            _accentTex = MakeSolid(new Color(0.95f, 0.65f, 0.10f, 1f));
            _barBgTex = MakeSolid(new Color(0.16f, 0.21f, 0.30f, 1f));
            _barFillTex = MakeSolid(new Color(0.96f, 0.68f, 0.14f, 1f));
        }

        public void BeginLoading(double lat, double lon)
        {
            _locationLabel = $"Location: {lat:F4}, {lon:F4}";
            _targetProgress = 0.12f;
            _displayedProgress = 0.04f;
            _statusMessage = "Connecting to OpenStreetMap...";
            _tipTimer = 0f;
        }

        public void SetProgress(float progress01, string status)
        {
            _targetProgress = Mathf.Clamp01(progress01);
            if (!string.IsNullOrEmpty(status)) _statusMessage = status;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 44,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _titleStyle.normal.textColor = Color.white;

            _subStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _subStyle.normal.textColor = new Color(0.96f, 0.72f, 0.20f);

            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                alignment = TextAnchor.MiddleLeft
            };
            _statusStyle.normal.textColor = new Color(0.86f, 0.90f, 0.96f);

            _pctStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight
            };
            _pctStyle.normal.textColor = new Color(0.98f, 0.78f, 0.26f);

            _tipStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };
            _tipStyle.normal.textColor = new Color(0.72f, 0.78f, 0.88f);
        }

        private void Update()
        {
            if (_stateManager == null || _stateManager.CurrentState != GameState.Loading) return;

            float dt = Time.unscaledDeltaTime;
            _displayedProgress = Mathf.MoveTowards(_displayedProgress, _targetProgress, dt * 0.45f);

            // Gently creep forward while downloading so the bar feels alive
            if (_targetProgress < 0.82f)
            {
                _targetProgress = Mathf.Min(0.82f, _targetProgress + dt * 0.055f);
                if (_displayedProgress > 0.30f && _displayedProgress < 0.55f)
                    _statusMessage = "Downloading roads, buildings & parks...";
                else if (_displayedProgress >= 0.55f && _displayedProgress < 0.72f)
                    _statusMessage = "Sampling terrain elevation...";
                else if (_displayedProgress >= 0.72f)
                    _statusMessage = "Building streets, streetlights & trees...";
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

            EnsureStyles();
            float scale = Mathf.Min(Screen.width / RefW, Screen.height / RefH);
            float offX = (Screen.width - RefW * scale) * 0.5f;
            float offY = (Screen.height - RefH * scale) * 0.5f;

            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _bgTex);

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(offX, offY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            // Top gold transit stripe
            GUI.DrawTexture(new Rect(0f, 0f, RefW, 8f), _accentTex);

            // Center title banner
            GUI.Label(new Rect(140f, 155f, 1000f, 68f), "CITY BUS OPEN WORLD", _titleStyle);
            GUI.Label(new Rect(240f, 224f, 800f, 34f), "REAL-WORLD FREE ROAM SIMULATOR", _subStyle);

            if (!string.IsNullOrEmpty(_locationLabel))
            {
                GUI.Label(new Rect(240f, 266f, 800f, 30f), _locationLabel, _tipStyle);
            }

            // Bottom loading card
            Rect card = new Rect(140f, 455f, 1000f, 190f);
            GUI.DrawTexture(card, _panelTex);
            GUI.DrawTexture(new Rect(card.x, card.y, card.width, 4f), _accentTex);

            GUI.Label(new Rect(card.x + 36f, card.y + 26f, 760f, 34f), _statusMessage, _statusStyle);
            GUI.Label(new Rect(card.x + 810f, card.y + 26f, 154f, 34f), $"{Mathf.RoundToInt(_displayedProgress * 100f)}%", _pctStyle);

            // Progress bar
            Rect barBg = new Rect(card.x + 36f, card.y + 72f, card.width - 72f, 26f);
            GUI.DrawTexture(barBg, _barBgTex);
            Rect barFill = new Rect(barBg.x + 3f, barBg.y + 3f, (barBg.width - 6f) * Mathf.Clamp01(_displayedProgress), barBg.height - 6f);
            GUI.DrawTexture(barFill, _barFillTex);

            // Rotating gameplay tip
            GUI.Label(new Rect(card.x + 36f, card.y + 118f, card.width - 72f, 52f), DrivingTips[_tipIndex], _tipStyle);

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
