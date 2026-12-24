using System;
using UnityEngine;

namespace BusGame.Core
{
    public enum QualityPreset
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    public enum SteeringInputMode
    {
        OnScreenWheel = 0,
        OnScreenButtons = 1,
        TiltAccelerometer = 2
    }

    [Serializable]
    public class GameSettingsData
    {
        public QualityPreset qualityPreset = QualityPreset.Medium;
        public SteeringInputMode steeringMode = SteeringInputMode.OnScreenWheel;
        public float steeringSensitivity = 1.0f;
        public float masterVolume = 0.85f;
        public float engineVolume = 0.8f;
        public float environmentVolume = 0.7f;
        public bool rightHandTraffic = false; // Default LEFT-hand traffic (India)
        public double defaultLat = 28.6139;   // New Delhi default if GPS denied
        public double defaultLon = 77.2090;
    }

    /// <summary>
    /// Persists and broadcasts player-configurable graphics, control, audio, and world settings.
    /// </summary>
    public static class GameSettings
    {
        private const string PrefsKey = "BusGame_Settings_V1";
        private static GameSettingsData _current;

        public static GameSettingsData Current
        {
            get
            {
                if (_current == null) Load();
                return _current;
            }
        }

        public static event Action<GameSettingsData> OnSettingsChanged;

        public static void Load()
        {
            string json = PlayerPrefs.GetString(PrefsKey, string.Empty);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    _current = JsonUtility.FromJson<GameSettingsData>(json);
                }
                catch
                {
                    _current = new GameSettingsData();
                }
            }
            if (_current == null) _current = new GameSettingsData();

            // One-time migration to India LEFT-hand traffic while preserving user audio/graphics settings
            if (PlayerPrefs.GetInt("BusGame_IndiaLHT_V1", 0) == 0)
            {
                _current.rightHandTraffic = false;
                PlayerPrefs.SetInt("BusGame_IndiaLHT_V1", 1);
                Save();
            }
        }

        public static void Save()
        {
            if (_current == null) return;
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(_current));
            PlayerPrefs.Save();
            OnSettingsChanged?.Invoke(_current);
        }
    }
}
